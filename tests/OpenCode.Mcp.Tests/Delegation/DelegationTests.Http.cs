using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using OpenCode.Mcp.Delegation;
using OpenCode.Mcp.Hosting;
using OpenCode.Mcp.Hosting.Models;
using OpenCode.Mcp.Tests.ServiceDefaults;
using OpenCode.Mcp.Tests.Support;
using OpenCode.Sdk;
using OpenCode.Sdk.Models;
using OpenTelemetry.Trace;

namespace OpenCode.Mcp.Tests.Delegation;

public sealed partial class DelegationTests
{
    private const string SlowStep = """CALL shell {"command":"node -e \"setTimeout(()=>0,2000)\"","description":"slow"}""";
    private const string Yes = """{"dialog":{"action":"accept","content":{"decision":"once"}}}""";
    private readonly HttpClient _http = new();
    private readonly List<WebApplication> _servers = [];
    private bool _overHttp;

    /// <summary>What the user has set at the start holds over HTTP too: only the named OpenCode gets the task, and it changes nothing.</summary>
    [Test]
    public async Task Delegate_Should_Keep_The_Start_Options_Over_Http()
    {
        UseHttp();
        Configure("{}", policy: "read-only");
        using var named = await StartServiceAsync("right");
        UseNamed(_address, "right");
        var report = await DelegateAsync("CALL write {\"path\":\"new.txt\",\"content\":\"x\"}\nSAY done");
        await Assert.That((string?)report["answer"]).IsEqualTo("done");
        await Assert.That(_files.Directory.GetFiles(Launch.WorkingDirectory)).IsEmpty();

        await EndAsync(named);
        await CallToolAsync("sessions");
        await Assert.That(Text(await CallToolAsync("delegate", "prompt", "SAY no", "directory", Launch.WorkingDirectory))).Contains("no other OpenCode was tried");
    }

    /// <summary>
    /// One HTTP server has several clients, and nothing in a request says which one it is. Another window with the same task must not get the session of the first, and a model that repeats its
    /// call must not do the work twice.
    /// </summary>
    [Test]
    public async Task Delegate_Should_Ask_Whose_Call_It_Was_Over_Http()
    {
        UseHttp();
        await CallToolAsync("sessions");
        await GiveUpAsync(HeldAsync, "prompt", "HOLD\nSAY done", "directory", Launch.WorkingDirectory);
        var first = (await ReadAsync(await CallToolAsync("sessions")))["sessions"]!.AsArray().Single()!;
        var repeated = await CallToolAsync("delegate", "prompt", "HOLD\nSAY done", "directory", Launch.WorkingDirectory);
        await Assert.That(repeated.IsError).IsTrue();
        await Assert.That(Text(repeated)).Contains("[repeated_call]").And.Contains((string)first["session_id"]!);

        Model.Release();
        await Assert.That((string?)(await WaitAsync(first))["answer"]).IsEqualTo("done");
        await Assert.That((string?)(await DelegateAsync("HOLD\nSAY done"))["session_id"]).IsNotEqualTo((string?)first["session_id"]);
        await Assert.That((await ReadAsync(await CallToolAsync("sessions")))["sessions"]!.AsArray().Count).IsEqualTo(2);
    }

    /// <summary>
    /// A client gets its answer although the next request meets another server, and the work is done once: when the work takes longer than a request, after a dialog, when the start itself takes longer, also with a
    /// worktree, and when the first server stops while it waits or while it starts the task.
    /// </summary>
    [Test]
    [Arguments(SlowStep, 1000, null, null)]
    [Arguments("CALL read {\"path\":\".env\"}", 50_000, null, null)]
    [Arguments(SlowStep, 1, null, null)]
    [Arguments(SlowStep, 1, "worktree", null)]
    [Arguments("HOLD", 50_000, null, "the model works")]
    [Arguments(SlowStep, 50_000, "worktree", "the worktree is there")]
    public async Task Delegate_Should_Go_On_At_Another_Server(string step, int longestRequest, string? isolation, string? stop)
    {
        await PrepareRepositoryAsync();
        using var service = await StartServiceAsync("right");
        var first = await StartServerAsync(TimeSpan.FromMilliseconds(longestRequest));
        var inputs = new JsonObject { ["prompt"] = step + "\nSAY done", ["directory"] = Launch.WorkingDirectory, ["isolation"] = isolation };
        string? state = null;
        async Task SendFirstAsync() => state = (await SendAsync(first, "delegate", inputs)).State;
        await Task.WhenAll(SendFirstAsync(), StopAsync(first, stop));
        await Assert.That(state).IsNotNull();

        var second = await StartServerAsync(TimeSpan.FromSeconds(50));
        var report = JsonNode.Parse((await SendAsync(second, "delegate", inputs, state, Yes)).Text)!;
        await Assert.That($"{report["status"]} {report["answer"]}").IsEqualTo("idle done");
        var session = JsonNode.Parse((await SendAsync(second, "result", new JsonObject { ["session_id"] = (string?)report["session_id"] })).Text)!;
        await Assert.That(session["next_cursor"]).IsNull().Because("the prompt must not be there twice");
        await Assert.That(JsonNode.Parse((await SendAsync(second, "sessions", [])).Text)!["sessions"]!.AsArray().Count).IsEqualTo(1);
        await Assert.That(await CountWorktreesAsync()).IsEqualTo(isolation is null ? 1 : 2);
        await EndAsync(service);
    }

    /// <summary>The server is restarted while a client waits, and the client loses what it was told. The calling model repeats its call, and the task must not run twice without a word. A call that had its answer looks the same to the new server.</summary>
    [Test]
    [Arguments("HOLD\nSAY done", "the model works")]
    [Arguments("SAY done", null)]
    public async Task Delegate_Should_Know_A_Call_From_Before_A_Restart(string prompt, string? stop)
    {
        using var service = await StartServiceAsync("right");
        var first = await StartServerAsync(TimeSpan.FromSeconds(50));
        var inputs = new JsonObject { ["prompt"] = prompt, ["directory"] = Launch.WorkingDirectory };
        await Task.WhenAll(SendAsync(first, "delegate", inputs), StopAsync(first, stop));
        await first.StopAsync(_guard.Token);

        var second = await StartServerAsync(TimeSpan.FromSeconds(50));
        var session = (string)JsonNode.Parse((await SendAsync(second, "sessions", [])).Text)!["sessions"]!.AsArray().Single()!["session_id"]!;
        inputs["wait_seconds"] = 30;
        await Assert.That((await SendAsync(second, "delegate", inputs)).Text).Contains("[repeated_call]").And.Contains(session);
        await Assert.That((await SendAsync(second, "wait", new JsonObject { ["session_id"] = session })).Text).Contains("\"done\"");
        await Assert.That((await SendAsync(second, "delegate", inputs)).Text).Contains("\"done\"").And.DoesNotContain(session);
        await EndAsync(service);
    }

    /// <summary>A server was killed after it had created the session and before it sent the prompt. Nobody works in that session, so the repeated call must start the task.</summary>
    [Test]
    public async Task Delegate_Should_Start_A_Task_That_A_Killed_Server_Never_Sent()
    {
        using var service = await StartServiceAsync("right");
        var server = await StartServerAsync(TimeSpan.FromSeconds(50));
        var call = new DelegateCall("SAY done", Launch.WorkingDirectory, SessionId: null, Agent: null, Model: null, ReadOnly: false, Command: null, Isolation: null, "queue");
        using var user = new OpenCodeClient(new OpenCodeClientOptions { Endpoint = new Uri(_address), Password = "right" });
        await user.Sessions.CreateSessionAsync(new SessionCreateRequest
        {
            Location = new LocationPublicRef { Directory = Launch.WorkingDirectory },
            Metadata = new(new Dictionary<string, JsonElement>(StringComparer.Ordinal) { [TaskStart.Mark] = JsonElement.Parse($$"""{"server":"killed","call":"{{call.Fingerprint}}"}""") }),
        }, cancellationToken: _guard.Token);

        await Assert.That((await SendAsync(server, "delegate", new JsonObject { ["prompt"] = "SAY done", ["directory"] = Launch.WorkingDirectory })).Text).Contains("\"done\"");
        await EndAsync(service);
    }

    /// <summary>A client gives up while the task is still starting, and the calling model repeats its call. The first start goes on, so there must not be a second one.</summary>
    [Test]
    public async Task Delegate_Should_Name_The_Session_That_Is_Still_Starting()
    {
        await PrepareRepositoryAsync();
        using var service = await StartServiceAsync("right");
        var server = await StartServerAsync(TimeSpan.FromSeconds(50));
        var inputs = new JsonObject { ["prompt"] = "SAY done", ["directory"] = Launch.WorkingDirectory, ["isolation"] = "worktree" };
        using var client = CancellationTokenSource.CreateLinkedTokenSource(_guard.Token);
        async Task GiveUpAsync()
        {
            await WaitForWorktreeAsync();
            await client.CancelAsync();
        }

        await Assert.That(async () => await Task.WhenAll(GiveUpAsync(), SendAsync(server, "delegate", inputs, client: client))).Throws<OperationCanceledException>();
        // The server hears of the broken connection in its own time. A model needs longer than this for its next call.
        await SendAsync(server, "sessions", []);
        var repeated = (await SendAsync(server, "delegate", inputs)).Text;
        await Assert.That(repeated).Contains("[repeated_call]");
        while (JsonNode.Parse((await SendAsync(server, "sessions", [])).Text)!["sessions"]!.AsArray() is not [{ } session] || !repeated.Contains((string)session["session_id"]!, StringComparison.Ordinal))
        {
            _guard.Token.ThrowIfCancellationRequested();
        }

        await EndAsync(service);
    }

    /// <summary>The first server was killed before it had sent the prompt. Two others start the task again at the same moment, with the IDs that the first one had chosen, and OpenCode does it once.</summary>
    [Test]
    public async Task Delegate_Should_Start_Again_When_The_First_Server_Was_Killed()
    {
        using var service = await StartServiceAsync("right");
        WebApplication[] servers = [await StartServerAsync(TimeSpan.FromSeconds(50)), await StartServerAsync(TimeSpan.FromSeconds(50))];
        var inputs = new JsonObject { ["prompt"] = """CALL shell {"command":"node -e \"require('fs').appendFileSync('ran.txt','x')\"","description":"once"}""" + "\nSAY done", ["directory"] = Launch.WorkingDirectory };
        var call = new CallToolRequestParams { Name = "delegate", Arguments = inputs.ToDictionary(static input => input.Key, static input => JsonElement.Parse(input.Value!.ToJsonString()), StringComparer.Ordinal) };
        var state = CreateStates(TimeSpan.Zero).Write(new CallState(CallStates.Name(call), DateTimeOffset.UtcNow.AddMinutes(1))
        {
            Rounds = 1,
            SessionId = OpenCodeId.CreateSession(DateTimeOffset.UtcNow),
            MessageId = OpenCodeId.CreateMessage(DateTimeOffset.UtcNow),
        });

        var both = await Task.WhenAll(servers.Select(server => SendAsync(server, "delegate", inputs, state)));
        await Assert.That(both.Select(static answer => (string)JsonNode.Parse(answer.Text)!["answer"]!)).IsEquivalentTo(["done", "done"]);
        await Assert.That(await _files.File.ReadAllTextAsync(_files.Path.Combine(Launch.WorkingDirectory, "ran.txt"), _guard.Token)).IsEqualTo("x");
        await EndAsync(service);
    }

    /// <summary>The calling agent has answered, and the client comes back at another server while the task works on. The answer must not be sent again.</summary>
    [Test]
    public async Task Reply_Should_Go_On_At_Another_Server_Without_A_Second_Answer()
    {
        await WriteSecretAsync();
        using var service = await StartServiceAsync("right");
        var agent = new Interaction(InteractionMode.Orchestrator, InteractionMode.Orchestrator);
        var second = await StartServerAsync(TimeSpan.FromSeconds(50), agent);
        var report = JsonNode.Parse((await SendAsync(second, "delegate", new JsonObject { ["prompt"] = "CALL read {\"path\":\".env\"}\n" + SlowStep + "\nSAY done", ["directory"] = Launch.WorkingDirectory })).Text)!;
        var inputs = new JsonObject { ["session_id"] = (string?)report["session_id"], ["request_id"] = (string?)report["requests"]![0]!["request_id"], ["decision"] = "once" };
        var state = await Assert.That((await SendAsync(await StartServerAsync(TimeSpan.FromSeconds(1), agent), "reply", inputs)).State).IsNotNull();

        report = JsonNode.Parse((await SendAsync(second, "reply", inputs, state)).Text)!;
        await Assert.That((string?)report["answer"]).IsEqualTo("done");
        await Assert.That(Notes(report)).Contains("Sent `once`").And.DoesNotContain("no longer open");
        await EndAsync(service);
    }

    /// <summary>A client can send the same yes again, also to two servers at once. It allows one action, and the next one is asked.</summary>
    [Test]
    public async Task Delegate_Should_Use_The_Answer_Of_The_User_Once()
    {
        await WriteSecretAsync();
        using var service = await StartServiceAsync("right");
        WebApplication[] servers = [await StartServerAsync(TimeSpan.FromSeconds(50)), await StartServerAsync(TimeSpan.FromSeconds(50))];
        var inputs = new JsonObject { ["prompt"] = "CALL read {\"path\":\".env\"}\nCALL read {\"path\":\".env\"}\nSAY done", ["directory"] = Launch.WorkingDirectory };
        var state = (await SendAsync(servers[0], "delegate", inputs)).State;

        var both = await Task.WhenAll(servers.Select(server => SendAsync(server, "delegate", inputs, state, Yes)));
        await Assert.That(both.Select(static answer => answer.State)).DoesNotContain((string?)null).Because("each one must ask for the second action");
        await Assert.That(Model.Requests.Count(static request => request.Contains("in-the-file", StringComparison.Ordinal))).IsEqualTo(1);
        await Assert.That((await SendAsync(servers[0], "delegate", inputs, both[1].State, Yes)).Text).Contains("\"done\"");
        await EndAsync(service);
    }

    /// <summary>The protocol asks for the same question again when the answer is missing. A client that never brings one must not stay in the call for ever.</summary>
    [Test]
    [Arguments(null)]
    [Arguments("""{"dialog":{"action":5}}""")]
    public async Task Delegate_Should_Ask_Again_When_The_Client_Brings_No_Answer(string? answer)
    {
        await WriteSecretAsync();
        using var service = await StartServiceAsync("right");
        var server = await StartServerAsync(TimeSpan.FromSeconds(50));
        var inputs = new JsonObject { ["prompt"] = "CALL read {\"path\":\".env\"}\nSAY done", ["directory"] = Launch.WorkingDirectory };
        var last = await SendAsync(server, "delegate", inputs);
        var dialogs = 0;
        while (last.State is not null)
        {
            await Assert.That(last.Text).Contains(".env");
            dialogs++;
            last = await SendAsync(server, "delegate", inputs, last.State, answer);
        }

        await Assert.That(dialogs).IsEqualTo(7);
        await Assert.That((string?)JsonNode.Parse(last.Text)!["status"]).IsEqualTo("running");
        await EndAsync(service);
    }

    /// <summary>A client with the older handshake cannot come back and cannot show a dialog here, because the server keeps no session for it. It gets its answer in one request, however long that takes.</summary>
    [Test]
    public async Task Delegate_Should_Answer_An_Older_Client_In_One_Request()
    {
        await WriteSecretAsync();
        using var service = await StartServiceAsync("right");
        var server = await StartServerAsync(TimeSpan.FromMilliseconds(1));
        AnswerWith("accept", """{"decision":"once"}""");
        await UseOlderClientAsync(server);
        var report = await DelegateAsync(SlowStep + "\nCALL read {\"path\":\".env\"}\nSAY done");
        await Assert.That((string?)report["answer"]).IsEqualTo("done");
        await Assert.That(Notes(report)).Contains("Refused, because nobody answered");
        await Assert.That(_dialogs).IsEmpty();
        await Assert.That(Client.SessionId).IsNull();
        await EndAsync(service);
    }

    /// <summary>For MCP a task that failed is a call that worked. Whoever watches the server must still see the failure and its reason, in the log and in the trace, and neither the task nor the answer.</summary>
    [Test]
    [Arguments("FAIL\nSAY secret-words", "failed", LogLevel.Warning, ActivityStatusCode.Error)]
    [Arguments("SAY secret-words", "succeeded", LogLevel.Information, ActivityStatusCode.Unset)]
    public async Task Delegate_Should_Tell_The_Log_And_The_Trace_How_The_Task_Ended(string prompt, string outcome, LogLevel level, ActivityStatusCode status)
    {
        using var log = new ToolLog();
        var traces = new ConcurrentQueue<Activity>();
        using var service = await StartServiceAsync("right");
        var server = await StartServerAsync(TimeSpan.FromSeconds(50), more: services => services.AddSingleton<ILoggerProvider>(log)
            .AddOpenTelemetry().WithTracing(tracing => tracing.AddAspNetCoreInstrumentation().AddProcessor(new ServiceDefaultsExtensionsTests.RecordingActivityProcessor(traces))));
        var report = JsonNode.Parse((await SendAsync(server, "delegate", new JsonObject { ["prompt"] = prompt, ["directory"] = Launch.WorkingDirectory })).Text)!;
        var port = new Uri(server.Urls.Single()).Port;
        await server.StopAsync(_guard.Token);
        await EndAsync(service);

        var error = (string?)report["error"];
        await Assert.That((string?)report["outcome"]).IsEqualTo(outcome);
        await Assert.That(log.Entries).IsEquivalentTo([(level, $"delegate in the session {report["session_id"]}: {outcome}.{(error is null ? "" : " " + error)}")]);
        await Assert.That(traces.Where(trace => trace.GetTagItem("server.port") is int own && own == port).Select(static trace => (trace.Status, trace.StatusDescription))).IsEquivalentTo([(status, error)]);
        await Assert.That($"{error}").DoesNotContain("secret-words");
    }

    private async Task PrepareRepositoryAsync()
    {
        await WriteSecretAsync();
        await GitAsync("init", "--quiet");
        await GitAsync("-c", "user.name=x", "-c", "user.email=x@example.invalid", "commit", "--quiet", "--allow-empty", "-m", "first");
        // Git runs it while it makes a worktree, so another server that does not wait would make a second one.
        var hook = _files.Path.Combine(Launch.WorkingDirectory, ".git", "hooks", "post-checkout");
        await _files.File.WriteAllTextAsync(hook, "#!/bin/sh\nsleep 2\n", _guard.Token);
        if (!OperatingSystem.IsWindows())
        {
            _files.File.SetUnixFileMode(hook, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    private async Task StopAsync(WebApplication server, string? when)
    {
        if (when is null)
        {
            return;
        }

        await (when == "the model works" ? HeldAsync() : WaitForWorktreeAsync());
        await server.StopAsync(_guard.Token);
        Model.Release();
    }

    private async Task WaitForWorktreeAsync()
    {
        while (await CountWorktreesAsync() == 1)
        {
            _guard.Token.ThrowIfCancellationRequested();
        }
    }

    private async Task<int> CountWorktreesAsync()
    {
        using var git = Process.Start(new ProcessStartInfo("git", ["worktree", "list"]) { WorkingDirectory = Launch.WorkingDirectory, CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true })!;
        return (await git.StandardOutput.ReadToEndAsync(_guard.Token)).Split('\n', StringSplitOptions.RemoveEmptyEntries).Length;
    }

    private static CallStates CreateStates(TimeSpan longestRequest) =>
        new(HttpAuthorizationPolicy.ResolveToken(BootstrapAssertions.HttpToken).CreateStateKey("right"), TimeProvider.System) { LongestRequest = longestRequest };

    /// <summary>Starts another copy of the server in this process. All of them use the OpenCode of the test.</summary>
    private async Task<WebApplication> StartServerAsync(TimeSpan longestRequest, Interaction? interaction = null, Action<IServiceCollection>? more = null)
    {
        var token = HttpAuthorizationPolicy.ResolveToken(BootstrapAssertions.HttpToken);
        var server = (WebApplication)new McpHostFactory(services =>
            {
                services.AddSingleton(CreateStates(longestRequest));
                more?.Invoke(services);
            })
            .Create(TransportSelector.Parse(["--transport", "http", "--urls", "http://127.0.0.1:0", "--OTEL_EXPORTER_OTLP_ENDPOINT="]) with { HttpToken = token, OpenCode = new OpenCodeAddress(new Uri(_address), "right"), Interaction = interaction ?? new Interaction(InteractionMode.AskUser, InteractionMode.AskUser) });
        _servers.Add(server);
        await server.StartAsync(_guard.Token);
        return server;
    }

    /// <summary>Sends one request, as a client would that does not come back by itself.</summary>
    private async Task<(string? State, string Text)> SendAsync(WebApplication server, string tool, JsonObject inputs, string? state = null, string? answers = null, CancellationTokenSource? client = null)
    {
        var call = new JsonObject
        {
            ["name"] = tool,
            ["arguments"] = inputs.DeepClone(),
            ["requestState"] = state,
            ["inputResponses"] = answers is null ? null : JsonNode.Parse(answers),
            ["_meta"] = JsonNode.Parse("""{"io.modelcontextprotocol/protocolVersion":"2026-07-28","io.modelcontextprotocol/clientInfo":{"name":"t","version":"1"},"io.modelcontextprotocol/clientCapabilities":{"elicitation":{"form":{}}}}"""),
        };
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(new Uri(server.Urls.Single()), "/mcp")) { Content = new StringContent(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = "tools/call", ["params"] = call }.ToJsonString()) };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        foreach (var (name, value) in new[] { ("Authorization", "Bearer " + BootstrapAssertions.HttpToken), ("Accept", "application/json, text/event-stream"), ("MCP-Protocol-Version", "2026-07-28"), ("Mcp-Method", "tools/call"), ("Mcp-Name", tool) })
        {
            request.Headers.Add(name, value);
        }

        using var response = await _http.SendAsync(request, client?.Token ?? _guard.Token);
        var text = await response.Content.ReadAsStringAsync(_guard.Token);
        var result = JsonNode.Parse(text[text.IndexOf('{', StringComparison.Ordinal)..])!["result"]!;
        return ((string?)result["requestState"], (string?)result["content"]?[0]?["text"] ?? text);
    }

    private void UseHttp()
    {
        _overHttp = true;
        _launch = Launch with { Arguments = [.. Launch.Arguments, "--transport", "http"] };
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", BootstrapAssertions.HttpToken);
    }

    private async Task UseOlderClientAsync(WebApplication server)
    {
        UseHttp();
        _client = await ConnectHttpAsync(new Uri(server.Urls.Single()), "2025-11-25");
    }

    private async Task<McpClient> ConnectHttpAsync(Uri server, string protocol = ProtocolData.Revision)
    {
        var endpoint = new Uri(server, "/mcp");
        await using var transport = new HttpClientTransport(new HttpClientTransportOptions { Endpoint = endpoint, TransportMode = HttpTransportMode.StreamableHttp }, _http);
        return await McpClient.CreateAsync(transport, new McpClientOptions
        {
            ProtocolVersion = protocol,
            Handlers = new McpClientHandlers { ElicitationHandler = LatestUser },
        }, cancellationToken: _guard.Token);
    }

    /// <summary>Keeps the lines of the tools. A substitute is too late for them, because .NET uses the object of a line again.</summary>
    private sealed class ToolLog : ILoggerProvider, ILogger
    {
        public ConcurrentQueue<(LogLevel Level, string Text)> Entries { get; } = [];

        public ILogger CreateLogger(string categoryName) => categoryName == typeof(DelegationTools).FullName ? this : NullLogger.Instance;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) => Entries.Enqueue((logLevel, formatter(state, exception)));

        public void Dispose()
        {
        }
    }
}
