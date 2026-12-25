using System.Collections.Concurrent;
using System.ComponentModel;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using OpenCode.Mcp.Hosting;
using OpenCode.Mcp.Tests.Support;

namespace OpenCode.Mcp.Tests.Hosting;

/// <summary>A tool that needs longer than one HTTP request, or a dialog, against the real server and a real client.</summary>
public sealed class KeptCallsTests : IAsyncDisposable
{
    private static readonly TimeSpan Request = TimeSpan.FromSeconds(50);
    private static readonly TimeSpan Absence = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan LongDialog = TimeSpan.FromHours(1);
    private const string Call = """
        {"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"arguments":{},"_meta":{"io.modelcontextprotocol/protocolVersion":"2026-07-28",
        "io.modelcontextprotocol/clientInfo":{"name":"t","version":"1"},"io.modelcontextprotocol/clientCapabilities":{}}}}
        """;
    private readonly Work _work = new();
    private readonly HurryingTime _time = new();
    private readonly CancellationTokenSource _guard = new(TimeSpan.FromSeconds(45));
    private WebApplication? _app;
    private HttpClientTransport? _transport;
    private McpClient? _client;

    /// <summary>The work must begin once, and its result must arrive as one answer, however often the client had to come back.</summary>
    [Test]
    public async Task RunAsync_Should_Go_On_With_The_Same_Work_When_The_Client_Comes_Back()
    {
        await StartAsync();
        for (var round = 0; round < 3; round++)
        {
            _time.Hurry(Request);
        }

        var call = CallAsync("wait");
        await _time.WaitAsync(_guard.Token);
        _work.Finish.TrySetResult();

        await Assert.That(await call).IsEqualTo("done");
        await Assert.That(_work.Starts).IsEqualTo(1);
    }

    /// <summary>Each dialog reaches the user once, and its answer reaches the tool that has asked.</summary>
    [Test]
    public async Task RunAsync_Should_Bring_Each_Answer_To_The_Tool_That_Asked()
    {
        await StartAsync();

        await Assert.That(await CallAsync("ask")).IsEqualTo("first: yes, second: no");
        await Assert.That(_work.Starts).IsEqualTo(1);
    }

    /// <summary>A number opens one call once. Otherwise a client could take the answer of another call, or end it.</summary>
    [Test]
    public async Task RunAsync_Should_Know_A_Number_Only_Once_And_Only_For_Its_Tool()
    {
        await StartAsync();
        _time.Hurry(Request);
        _time.Hurry(Request);
        var number = (await SendAsync("wait", state: null, _guard.Token)).State!;

        await Assert.That((await SendAsync("ask", number, _guard.Token)).Text).Contains("[unknown_call]");
        var both = await Task.WhenAll(SendAsync("wait", number, _guard.Token), SendAsync("wait", number, _guard.Token));
        await Assert.That(both.Count(static answer => answer.State is not null)).IsEqualTo(1).Because("the wrong tool has not ended the call");
        await Assert.That(both.Single(static answer => answer.State is null).Text).Contains("[unknown_call]");
        await Assert.That(_work.Starts).IsEqualTo(1);
    }

    /// <summary>Without an answer that we can read, nobody has said yes. The tool must hear that, and not wait for ever.</summary>
    [Test]
    [Arguments(null)]
    [Arguments("""{"dialog":{"action":5}}""")]
    public async Task RunAsync_Should_Cancel_A_Dialog_When_The_Client_Brings_No_Answer(string? answers)
    {
        await StartAsync();
        var first = await SendAsync("ask", state: null, _guard.Token);

        await Assert.That((await SendAsync("ask", first.State, _guard.Token, answers)).Text).Contains("second").And.DoesNotContain("first");
    }

    /// <summary>A client that is gone must not hold a tool for ever. OpenCode works on without us.</summary>
    [Test]
    [Arguments("stays away")]
    [Arguments("stays away from a dialog")]
    [Arguments("breaks the connection")]
    [Arguments("the server stops")]
    public async Task RunAsync_Should_Give_The_Call_Up(string reason)
    {
        await StartAsync();
        using var client = CancellationTokenSource.CreateLinkedTokenSource(_guard.Token);
        foreach (var pause in reason switch
        {
            "stays away" => [Request, Absence],
            "stays away from a dialog" => [LongDialog],
            "the server stops" => [Request],
            _ => Array.Empty<TimeSpan>(),
        })
        {
            _time.Hurry(pause);
        }

        var request = SendAsync(reason == "stays away from a dialog" ? "ask" : "wait", state: null, client.Token);
        await _work.Started.Task.WaitAsync(_guard.Token);
        if (reason == "breaks the connection")
        {
            await client.CancelAsync();
        }
        else if (reason == "the server stops")
        {
            await request;
            await _app!.StopAsync(_guard.Token);
        }

        await _work.GivenUp.Task.WaitAsync(_guard.Token);
    }

    public async ValueTask DisposeAsync()
    {
        await (_client?.DisposeAsync() ?? ValueTask.CompletedTask);
        await (_transport?.DisposeAsync() ?? ValueTask.CompletedTask);
        await (_app?.DisposeAsync() ?? ValueTask.CompletedTask);
        _guard.Dispose();
    }

    private async Task StartAsync()
    {
        var options = TransportSelector.Parse(["--transport", "http", "--urls", "http://127.0.0.1:0", "--OTEL_EXPORTER_OTLP_ENDPOINT="]) with { HttpToken = HttpAuthorizationPolicy.ResolveToken(BootstrapAssertions.HttpToken) };
        _app = (WebApplication)new McpHostFactory(services =>
        {
            services.AddSingleton(_work).AddSingleton<TimeProvider>(_time);
            services.AddMcpServer().WithTools<Tools>();
        }).Create(options);
        await _app.StartAsync(_guard.Token);
    }

    private async Task<string> CallAsync(string tool)
    {
        var answers = new Queue<string>(["yes", "no"]);
        var headers = new Dictionary<string, string>(StringComparer.Ordinal) { ["Authorization"] = "Bearer " + BootstrapAssertions.HttpToken };
        _transport = new HttpClientTransport(new HttpClientTransportOptions { Endpoint = Endpoint, AdditionalHeaders = headers });
        _client = await McpClient.CreateAsync(
            _transport,
            new McpClientOptions
            {
                Handlers = new() { ElicitationHandler = (_, _) => ValueTask.FromResult(new ElicitResult { Action = "accept", Content = new Dictionary<string, JsonElement>(StringComparer.Ordinal) { ["say"] = JsonElement.Parse($"\"{answers.Dequeue()}\"") } }) },
            }, cancellationToken: _guard.Token);
        return ((TextContentBlock)(await _client.CallToolAsync(tool, cancellationToken: _guard.Token)).Content.Single()).Text;
    }

    private Uri Endpoint => new(new Uri(_app!.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single()), "/mcp");

    /// <summary>Sends one request, as a client would that does not come back by itself.</summary>
    private async Task<(string? State, string Text)> SendAsync(string tool, string? state, CancellationToken cancellationToken, string? answers = null)
    {
        using var sockets = new SocketsHttpHandler { UseProxy = false };
        using var http = new HttpClient(sockets);
        var call = JsonNode.Parse(Call)!;
        call["params"]!["name"] = tool;
        call["params"]!["requestState"] = state;
        call["params"]!["inputResponses"] = answers is null ? null : JsonNode.Parse(answers);
        using var request = new HttpRequestMessage(HttpMethod.Post, Endpoint) { Content = new StringContent(call.ToJsonString()) };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        foreach (var (name, value) in new[] { ("Authorization", "Bearer " + BootstrapAssertions.HttpToken), ("Accept", "application/json, text/event-stream"), ("MCP-Protocol-Version", "2026-07-28"), ("Mcp-Method", "tools/call"), ("Mcp-Name", tool) })
        {
            request.Headers.Add(name, value);
        }

        using var response = await http.SendAsync(request, cancellationToken);
        var text = await response.Content.ReadAsStringAsync(cancellationToken);
        var json = JsonElement.Parse(text[text.IndexOf('{', StringComparison.Ordinal)..]);
        return (json.TryGetProperty("result", out var result) && result.TryGetProperty("requestState", out var next) ? next.GetString() : null, text);
    }

    /// <summary>Some pauses are over at once, and all others take as long as they do for a user.</summary>
    private sealed class HurryingTime : TimeProvider
    {
        private readonly ConcurrentQueue<TimeSpan> _hurried = new();

        /// <summary>The next pause of this length is over at once.</summary>
        public void Hurry(TimeSpan pause) => _hurried.Enqueue(pause);

        /// <summary>Waits until each hurried pause has begun.</summary>
        public async Task WaitAsync(CancellationToken token)
        {
            while (!_hurried.IsEmpty)
            {
                token.ThrowIfCancellationRequested();
                await Task.Yield();
            }
        }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var isHurried = _hurried.TryPeek(out var next) && next == dueTime && _hurried.TryDequeue(out _);
            return System.CreateTimer(callback, state, isHurried ? TimeSpan.FromMilliseconds(1) : dueTime, period);
        }
    }

    private sealed class Work
    {
        private int _starts;

        public int Starts => _starts;

        public TaskCompletionSource Finish { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource GivenUp { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>Notes when the call was given up.</summary>
        public async Task WaitAsync(Task step)
        {
            try
            {
                await step.WaitAsync(CancellationToken.None);
            }
            catch (OperationCanceledException)
            {
                GivenUp.TrySetResult();
                throw;
            }
        }

        public void Start()
        {
            Interlocked.Increment(ref _starts);
            Started.TrySetResult();
        }
    }

    private sealed class Tools(Work work)
    {
        [McpServerTool(Name = "wait"), Description("Waits.")]
        public async Task<string> WaitAsync(CancellationToken cancellationToken)
        {
            work.Start();
            await work.WaitAsync(work.Finish.Task.WaitAsync(cancellationToken));
            return "done";
        }

        [McpServerTool(Name = "ask"), Description("Asks twice.")]
        public async Task<string> AskAsync(RequestContext<CallToolRequestParams> request, CancellationToken cancellationToken)
        {
            work.Start();
            var said = new List<string>();
            foreach (var question in new[] { "first", "second" })
            {
                var asked = KeptCall.Of(request)!.AskAsync(new ElicitRequestParams { Message = question, RequestedSchema = new() { Properties = { ["say"] = new ElicitRequestParams.StringSchema() } } }, cancellationToken);
                await work.WaitAsync(asked);
                var answer = await asked;
                said.Add($"{question}: {(answer.Content is { } content ? content["say"].GetString() : answer.Action)}");
            }

            return string.Join(", ", said);
        }
    }
}
