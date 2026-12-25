using System.Text.Json;
using System.Threading.Channels;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace OpenCode.Mcp.Hosting;

/// <summary>A tool call whose work goes on while the client is away between two requests. It takes the dialogs of the tool, and a later request brings the answers.</summary>
internal sealed class KeptCall : IDisposable
{
    private readonly CancellationTokenSource _end;
    private readonly Task<CallToolResult> _work;

    /// <summary>Gets something when the tool shows a dialog or has ended.</summary>
    private readonly Channel<bool> _news = Channel.CreateUnbounded<bool>();
    private Dialog? _open;
    private Dialog? _withClient;

    /// <summary>Starts the work. The services of the first request end with it, so the tool gets those of the server.</summary>
    /// <param name="tool">The tool.</param>
    /// <param name="request">The first request of the call.</param>
    /// <param name="services">The services of the server.</param>
    /// <param name="stopping">The server stops.</param>
    public KeptCall(McpRequestHandler<CallToolRequestParams, CallToolResult> tool, RequestContext<CallToolRequestParams> request, IServiceProvider services, CancellationToken stopping)
    {
        _end = CancellationTokenSource.CreateLinkedTokenSource(stopping);
        Tool = request.Params.Name;
        Capabilities = request.Server.ClientCapabilities;
        request.Services = services;
        request.Items[nameof(KeptCall)] = this;
        _work = WorkAsync(tool, request);
    }

    /// <summary>Gets what the client can do.</summary>
    public ClientCapabilities? Capabilities { get; }

    /// <summary>Gets how often the client was asked to come back. Clients end a call after the tenth time.</summary>
    public int Rounds { get; private set; }

    /// <summary>Gets the name of the tool.</summary>
    public string Tool { get; }

    /// <summary>Gets whether the work has ended.</summary>
    public bool HasEnded { get; private set; }

    /// <summary>Finds the kept call of a request. Over stdio there is none, because the client stays connected.</summary>
    public static KeptCall? Of(RequestContext<CallToolRequestParams>? request) => request?.Items.TryGetValue(nameof(KeptCall), out var call) is true ? call as KeptCall : null;

    /// <summary>Shows a dialog with the next answer to the client, and waits until the client brings what the user has said.</summary>
    public Task<ElicitResult> AskAsync(ElicitRequestParams dialog, CancellationToken cancellationToken)
    {
        var open = new Dialog(dialog);
        _open = open;
        _news.Writer.TryWrite(true);
        return open.Answer.Task.WaitAsync(cancellationToken);
    }

    /// <summary>Waits until the client must hear something, or until the time is over.</summary>
    public async Task WaitAsync(TimeSpan limit, TimeProvider time, CancellationToken cancellationToken)
    {
        using var end = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        await Task.WhenAny(_news.Reader.WaitToReadAsync(end.Token).AsTask(), Task.Delay(limit, time, end.Token)).ConfigureAwait(false);
        await end.CancelAsync().ConfigureAwait(false);
    }

    /// <summary>Gets the result of the call.</summary>
    public Task<CallToolResult> ReadAsync() => _work.WaitAsync(CancellationToken.None);

    /// <summary>Tells the client to come back with this number, and with the answer of the user when a dialog is open.</summary>
    public InputRequiredException ComeBack(string number)
    {
        Rounds++;
        // The tool can open a dialog at any moment, so this is the only look at it.
        _withClient = _open;
        return new InputRequiredException(_withClient is null ? null : new Dictionary<string, InputRequest>(StringComparer.Ordinal) { ["dialog"] = InputRequest.ForElicitation(_withClient.Params) }, number);
    }

    /// <summary>Gives an answer to the dialog that the client has got, and to no other one that the tool has opened since. A client that brings none has not asked the user.</summary>
    public void Take(IDictionary<string, InputResponse>? answers)
    {
        if (_withClient is { } dialog)
        {
            _withClient = null;
            Interlocked.CompareExchange(ref _open, null, dialog);
            _news.Reader.TryRead(out _);
            dialog.Answer.TrySetResult(Read(answers) ?? new ElicitResult { Action = "cancel" });
        }
    }

    /// <summary>Ends the waiting of the tool, as when a client over stdio gives up. The work in OpenCode goes on.</summary>
    public Task GiveUpAsync() => _end.CancelAsync();

    public void Dispose() => _end.Dispose();

    private static ElicitResult? Read(IDictionary<string, InputResponse>? answers)
    {
        try
        {
            return answers?.TryGetValue("dialog", out var given) is true ? given.Deserialize(InputResponse.ElicitResultJsonTypeInfo) : null;
        }
        catch (JsonException)
        {
            // Nobody can say what the user wanted, and the tool must not wait for ever.
            return null;
        }
    }

    private async Task<CallToolResult> WorkAsync(McpRequestHandler<CallToolRequestParams, CallToolResult> tool, RequestContext<CallToolRequestParams> request)
    {
        try
        {
            return await tool(request, _end.Token).ConfigureAwait(false);
        }
        finally
        {
            // Whoever waits must see the end, not only the news of it.
            HasEnded = true;
            _news.Writer.TryComplete();
        }
    }

    /// <summary>A dialog and the place for its answer, together, so that an answer never reaches another dialog.</summary>
    private sealed record Dialog(ElicitRequestParams Params)
    {
        public TaskCompletionSource<ElicitResult> Answer { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
