using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using Microsoft.Extensions.AI;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using OpenCode.Mcp.Hosting;
using OpenCode.Mcp.Hosting.Models;
using OpenCode.Sdk;
using OpenCode.Sdk.Models;

namespace OpenCode.Mcp.Delegation;

/// <summary>Gives tasks to OpenCode and brings the answers back.</summary>
/// <param name="connection">The shared connection to OpenCode.</param>
/// <param name="identity">The name and version for our mark on a session.</param>
/// <param name="interaction">Who answers OpenCode.</param>
/// <param name="policy">What the sessions can do at most.</param>
/// <param name="lost">The calls that the client has given up.</param>
/// <param name="time">Measures the waiting.</param>
/// <param name="lifetime">Says when the server stops.</param>
/// <param name="states">Signs what the client carries between two requests, or null over stdio.</param>
/// <param name="log">Tells whoever watches the server how the tasks end.</param>
internal sealed partial class DelegationTools(OpenCodeConnection connection, ProductIdentity identity, Interaction interaction, SessionPolicy policy, LostCalls lost, TimeProvider time, IHostApplicationLifetime? lifetime = null, CallStates? states = null, ILogger<DelegationTools>? log = null)
{
    private const int LongestWait = 3600;
    private const int LongestStop = 10;

    /// <summary>Many clients give up after 60 seconds.</summary>
    private static readonly TimeSpan LongestRead = TimeSpan.FromSeconds(50);

#pragma warning disable MEAI001 // Microsoft marks the attribute as experimental. It gives an input the approved name, which our C# naming rules do not allow.
    /// <summary>Starts a session with the task and waits for its answer.</summary>
    [McpServerTool(Name = "delegate", Title = "OpenCode: delegate a task", ReadOnly = false, Destructive = true, Idempotent = false, OpenWorld = true)]
    [Description("Give a task to OpenCode, a separate coding agent, and get its answer. New session: pass `directory`. Follow-up: pass the `session_id` of an earlier result. "
        + "A longer task returns `running`; `next` says what to do. OpenCode works with the user's own OpenCode permissions, not with this client's. "
        + "If the user wants nothing changed, set `read_only`.")]
    public Task<SessionReport> DelegateAsync(
        RequestContext<CallToolRequestParams> request,
        [Description("The task. OpenCode does not see this conversation, so include what it needs to know. Name files by their path. "
            + "For a secret, name its file, never its value.")] string prompt,
        [Description("Absolute path of the project to work in. New session only.")] string? directory = null,
        [AIParameterName("session_id"), Description("The session to continue.")] string? sessionId = null,
        [Description("Only when the user names an OpenCode agent. `catalog` lists them.")] string? agent = null,
        [Description("The model that does the work. When the user names one, use exactly that one. Otherwise choose one from `catalog`, or leave this out for the user's default. "
            + "Choose a free model, with the price 0, only when the user allows it: it can keep what it reads. Copy it: `provider/model` or `provider/model#variant`.")] string? model = null,
        [AIParameterName("read_only"), Description("OpenCode changes nothing. It can still read secrets in the project. New session only.")] bool readOnly = false,
        [Description("One of the user's OpenCode commands, without `/`. `catalog` lists them. `prompt` becomes its arguments. `goal` only when the user asks for one: it can work for hours.")] string? command = null,
        [Description("Work in a separate Git worktree that starts at the last commit, without uncommitted changes. For several tasks in one repository at the same time. "
            + "Name files in `prompt` relative to the project. The task's file tools cannot open the directory itself. New session only. One of: `worktree`.")] string? isolation = null,
        [AIParameterName("when_busy"), Description("When the session is still working: `queue` runs the prompt after the current turn, `steer` adds it to the current turn, `restart` stops the current turn first. "
            + "One of: `queue`, `steer`, `restart`. Default: `queue`.")] string whenBusy = "queue",
        [AIParameterName("wait_seconds"), Description("How long to wait for the answer, at most 3600.")] int waitSeconds = 60,
        CancellationToken cancellationToken = default) =>
        whenBusy is not ("queue" or "steer" or "restart") ? throw new McpException($"[invalid_arguments] `when_busy` is `queue`, `steer` or `restart`, not '{whenBusy}'.")
            : RunAsync(new DelegateCall(prompt, directory, sessionId, agent, model, readOnly, command, isolation, whenBusy), request, waitSeconds, cancellationToken);

    /// <summary>Waits for a session that a call has left running.</summary>
    [McpServerTool(Name = "wait", Title = "OpenCode: wait for a session", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Wait until an OpenCode session has finished, its background work included. If this client can show dialogs, the user answers OpenCode's questions in them during the wait. "
        + "`running` is not an error: call it again, or go on with other work.")]
    public Task<SessionReport> WaitAsync(
        RequestContext<CallToolRequestParams> request,
        [AIParameterName("session_id"), Description("The session to wait for.")] string sessionId,
        [AIParameterName("wait_seconds"), Description("At most 3600.")] int waitSeconds = 110,
        CancellationToken cancellationToken = default) =>
        ReportAsync(sessionId, waitSeconds, Begin(request, waitSeconds), cancellationToken);

    /// <summary>Reads a session as it is now.</summary>
    [McpServerTool(Name = "result", Title = "OpenCode: read a session", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Read an OpenCode session now, without waiting: its status, last answer, changed files and open requests. `cursor` goes back to earlier turns. "
        + "`offset` continues an answer that was cut. To wait for a running session, use `wait`.")]
    public Task<SessionReport> ReadAsync(
        RequestContext<CallToolRequestParams> request,
        [AIParameterName("session_id"), Description("The session to read.")] string sessionId,
        [Description("The `next_cursor` of an earlier `result`.")] string? cursor = null,
        [Description("The `next_offset` of an answer that was cut.")] int offset = 0,
        CancellationToken cancellationToken = default) =>
        ReadAsync(token => ReportAsync(sessionId, waitSeconds: 0, Begin(request, 0), token, isLooking: true, page: new ResultPage(cursor, offset)), cancellationToken);

    /// <summary>Stops a session with everything that works for it.</summary>
    [McpServerTool(Name = "cancel", Title = "OpenCode: stop a session", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description("Stop an OpenCode session: its turn, its subagents, its background jobs and the prompts you queued. Files that it has changed stay changed. "
        + "`delegate` can continue the session later.")]
    public Task<SessionReport> CancelAsync(
        RequestContext<CallToolRequestParams> request,
        [AIParameterName("session_id"), Description("The session to stop.")] string sessionId,
        CancellationToken cancellationToken = default) =>
        ReportAsync(sessionId, LongestStop, Begin(request, LongestStop), cancellationToken, isLooking: true, stops: true);

    /// <summary>Answers for the user, who has allowed that with the interaction mode.</summary>
    [McpServerTool(Name = "reply", Title = "OpenCode: answer a request", ReadOnly = false, Destructive = true, Idempotent = false, OpenWorld = true)]
    [Description("Answer a permission request or a question that a result routed to you. Approve only what the user allowed. If unsure, reject and say what is missing. "
        + "A permission request (`per_…`) takes `decision`; a question (`frm_…`) takes `answers`, or `decision: reject` to decline it.")]
    public Task<SessionReport> ReplyAsync(
        RequestContext<CallToolRequestParams> request,
        [AIParameterName("session_id"), Description("The session of the result.")] string sessionId,
        [AIParameterName("request_id"), Description("The request's ID from the result.")] string requestId,
        [Description("`once` allows this one action. One of: `once`, `reject`.")] string? decision = null,
        [Description("One answer for each field of the question, by the field's name.")] IDictionary<string, JsonElement>? answers = null,
        [Description("The reason, for OpenCode's model.")] string? message = null,
        [AIParameterName("wait_seconds"), Description("At most 3600.")] int waitSeconds = 110,
        CancellationToken cancellationToken = default) =>
        ReportAsync(sessionId, waitSeconds, Begin(request, waitSeconds), cancellationToken, isLooking: true, reply: new AgentReply(requestId, decision, answers, message));

#pragma warning restore MEAI001

    /// <summary>Lists what <c>delegate</c> accepts in a directory.</summary>
    [McpServerTool(Name = "catalog", Title = "OpenCode: list agents, commands and models", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("List the agents, commands and models that `delegate` accepts in a directory. Without `query`: the agents, the commands, the default model and the providers. "
        + "With `query`: the models of that name or provider, each as the text that `delegate` takes, with its price in US dollars for a million tokens and what it can read besides text. "
        + "A model without a price has none that OpenCode knows, for example in a subscription. This starts the plugins and MCP servers of the directory.")]
    public Task<CatalogReport> ListAsync(
        [Description("Absolute path of the project.")] string directory,
        [Description("Part of a model's or provider's name.")] string? query = null,
        CancellationToken cancellationToken = default)
    {
        TaskStart.CheckDirectory(directory);
        return ReadAsync(async token =>
        {
            var client = await connection.GetAsync(token).ConfigureAwait(false);
            return await UseAsync(client, sessionId: null, () => new OpenCodeCatalog(client, directory, time).ReadAsync(query, token)).ConfigureAwait(false);
        }, cancellationToken);
    }

    /// <summary>Lists the sessions of the user's OpenCode.</summary>
    [McpServerTool(Name = "sessions", Title = "OpenCode: find a session", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("List OpenCode sessions, newest first; without `all`, only those started from here. `query` searches the titles.")]
    public Task<SessionList> FindAsync(
        [Description("Words from the title.")] string? query = null,
        [Description("Absolute path. Only sessions in this directory or below it, also when they work in a worktree of it.")] string? directory = null,
        [Description("Also the user's own sessions.")] bool all = false,
        [Description("The `next_cursor` of the page before. Pass nothing else with it.")] string? cursor = null,
        CancellationToken cancellationToken = default)
    {
        if (directory is not null)
        {
            TaskStart.CheckDirectory(directory);
        }

        return ReadAsync(async token =>
        {
            var client = await connection.GetAsync(token).ConfigureAwait(false);
            return await UseAsync(client, sessionId: null, () => new SessionSearch(client).FindAsync(query, directory, all, cursor, token)).ConfigureAwait(false);
        }, cancellationToken);
    }

    /// <summary>Ends a call that only reads before the client gives up, so that the calling model learns why.</summary>
    private async Task<T> ReadAsync<T>(Func<CancellationToken, Task<T>> read, CancellationToken cancellationToken)
    {
        using var limit = new CancellationTokenSource(LongestRead, time);
        using var end = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, limit.Token);
        try
        {
            return await read(end.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException error) when (limit.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            throw new McpException("[opencode_slow] OpenCode has not answered within 50 seconds. This call has started no task, so you can try it again.", error);
        }
    }

    private async Task<SessionReport> RunAsync(DelegateCall call, RequestContext<CallToolRequestParams> request, int waitSeconds, CancellationToken cancellationToken)
    {
        var turn = Begin(request, waitSeconds);
        // A state of a sent call always names its session.
        var sending = turn.State.IsSent || await HasArrivedAsync(turn, cancellationToken).ConfigureAwait(false) ? Task.FromResult(turn.State.SessionId!) : null;
        if (sending is null)
        {
            var isRepeated = lost.TryTake(call, out sending);
            // The client of a server that was stopped comes to another one. Over stdio both end together.
            if (!isRepeated && states is not null && call.SessionId is null && turn.State.SessionId is null
                && await connection.GetAsync(cancellationToken).ConfigureAwait(false) is var client
                && await UseAsync(client, sessionId: null, () => lost.FindAsync(client, call, cancellationToken)).ConfigureAwait(false) is { } other)
            {
                (isRepeated, sending) = (true, Task.FromResult(other));
            }

            // A call that was found always has its session. Over stdio each client has its own server. Over HTTP another window can have the same task, and only the calling model knows whose call it was.
            if (isRepeated && states is not null)
            {
                throw new McpException($"[repeated_call] Nothing was sent. A call with the same inputs started work in the session `{await sending!.ConfigureAwait(false)}` in the last ten minutes. If that was your call and you have no answer yet, call `wait` with this `session_id`. "
                    + "To do the task once more, call `delegate` again with the same inputs.");
            }

            if (isRepeated)
            {
                turn.Notes.Add("This client stopped waiting for the same call before, and this is its session. Nothing was sent again. To do the task once more, call `delegate` again with the same inputs.");
            }

            if (states is not null)
            {
                // Whoever repeats this start brings the same IDs, and OpenCode does nothing twice.
                turn.State = turn.State with { SessionId = call.SessionId ?? turn.State.SessionId ?? OpenCodeId.CreateSession(time.GetUtcNow()), MessageId = turn.State.MessageId ?? OpenCodeId.CreateMessage(time.GetUtcNow()) };
            }
        }

        // A client that gives up now must not leave a session that nobody knows. A command can need minutes until it has started, and OpenCode has no ID for it. So nobody may repeat it, and the request lasts as long as that.
        sending ??= SendAsync(call, turn, CancellationToken.None);
        await using var givenUp = cancellationToken.Register(() => lost.Add(call, sending, turn.State.SessionId)).ConfigureAwait(false);
        try
        {
            // A server that stops finishes this too, because OpenCode would leave half of a worktree behind.
            await (turn.IsOverHttp && call.Command is null ? sending.WaitAsync(turn.LeftOfRequest, time, cancellationToken) : sending).ConfigureAwait(false);
        }
        catch (TimeoutException) when (!sending.IsCompleted)
        {
            throw turn.ComeBack(isStarting: true);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // This can come before the callback above, and then nobody would remember the start.
            lost.Add(call, sending, turn.State.SessionId);
            throw;
        }

        var id = await sending.ConfigureAwait(false);
        turn.State = turn.State with { IsSent = true, SessionId = id };
        return await ReportAsync(id, waitSeconds, turn, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Says whether an earlier request of this call has brought the prompt to OpenCode. As long as the server that got it can still be at it, this waits.</summary>
    private async Task<bool> HasArrivedAsync(CallTurn turn, CancellationToken cancellationToken)
    {
        while (turn.State is { SessionId: { } id, MessageId: { } message, Rounds: > 0 })
        {
            if (await ExistsAsync(await connection.GetAsync(cancellationToken).ConfigureAwait(false), id, message, cancellationToken).ConfigureAwait(false))
            {
                return true;
            }

            if (!turn.State.IsStarting || turn.State.Rounds > 3)
            {
                return false;
            }

            if (turn.LeftOfRequest == TimeSpan.Zero || turn.Stopping.IsCancellationRequested)
            {
                throw turn.ComeBack(isStarting: true);
            }

            await Task.Delay(TimeSpan.FromSeconds(1), time, cancellationToken).ConfigureAwait(false);
        }

        return false;
    }

    /// <summary>Says whether OpenCode has a prompt. One that waits is in the inbox first and then among the messages.</summary>
    private static async Task<bool> ExistsAsync(OpenCodeClient client, string sessionId, string messageId, CancellationToken cancellationToken)
    {
        var session = client.Sessions.GetSessionClient(sessionId);
        try
        {
            var waiting = (await session.ListInboxAsync(cancellationToken: cancellationToken).ConfigureAwait(false)).Inbox;
            return waiting.Any(item => item.Id == messageId) || await session.GetMessageAsync(messageId, cancellationToken: cancellationToken).ConfigureAwait(false) is not null;
        }
        catch (OpenCodeApiException error) when (error.Error is SessionNotFoundError or MessageNotFoundError)
        {
            return false;
        }
    }

    /// <summary>Sends the task to a new session or to the one of the call, and returns its ID.</summary>
    private async Task<string> SendAsync(DelegateCall call, CallTurn turn, CancellationToken cancellationToken)
    {
        var notes = turn.Notes;
        var client = await connection.GetAsync(cancellationToken).ConfigureAwait(false);
        // Only another server over HTTP looks for it.
        var origin = states is null ? "" : $",\"server\":\"{lost.Server}\",\"call\":\"{call.Fingerprint}\"";
        var mark = new Dictionary<string, JsonElement>(StringComparer.Ordinal)
        {
            [TaskStart.Mark] = JsonElement.Parse($$"""{"created_by":"{{identity.Name}}","version":"{{identity.Version}}"{{origin}}}"""),
        };
        var start = new TaskStart(client, policy, mark, time, notes);
        var id = await UseAsync(client, call.SessionId, () => call.SessionId is null
            ? start.CreateAsync(turn.State.SessionId, call.Directory, call.Agent, call.Model, call.ReadOnly, call.Command, call.Isolation, cancellationToken)
            : start.ContinueAsync(call.SessionId, call.Directory, call.Agent, call.Model, call.ReadOnly, call.Command, call.Isolation, call.WhenBusy == "restart", cancellationToken)).ConfigureAwait(false);
        var session = client.Sessions.GetSessionClient(id);
        try
        {
            if (call.Command is not null)
            {
                await UseAsync(client, id, () => start.RunCommandAsync(session, call.Command, call.Prompt, cancellationToken)).ConfigureAwait(false);
                return id;
            }

            // Queued by default, because a prompt that joins a running turn shares one answer with it. After a stop it must run before the prompts that wait already.
            var request = new SessionPromptRequest { Id = turn.State.MessageId, Text = call.Prompt, Metadata = mark, Delivery = new(call.WhenBusy == "queue" ? SessionInboxDelivery.Queue : SessionInboxDelivery.Steer) };
            await UseAsync(client, id, () => session.PromptAsync(request, cancellationToken: cancellationToken)).ConfigureAwait(false);
        }
        catch (McpException error) when (call.SessionId is null && error.InnerException is OpenCodeApiException { Error: LocationNotFoundError })
        {
            // OpenCode creates a session in a directory that does not exist and says so only now.
            await UseAsync(client, id, () => session.RemoveAsync(cancellationToken: cancellationToken)).ConfigureAwait(false);
            throw;
        }

        return id;
    }

    private CallTurn Begin(RequestContext<CallToolRequestParams> request, int waitSeconds)
    {
        // A client with the older handshake cannot come back, so its request lasts as long as the call.
        var turn = new CallTurn(request, states is not null && request.Server.IsMrtrSupported ? states : null, TimeSpan.FromSeconds(Math.Clamp(waitSeconds, 0, LongestWait)), time, lifetime?.ApplicationStopping ?? CancellationToken.None);
        turn.Notes.AddRange(turn.State.Notes);
        turn.TakeAnswer();
        return turn;
    }

    private async Task<SessionReport> ReportAsync(string sessionId, int waitSeconds, CallTurn turn, CancellationToken cancellationToken, bool isLooking = false, bool stops = false,
        ResultPage? page = null, AgentReply? reply = null)
    {
        var notes = turn.Notes;
        if (waitSeconds > LongestWait && turn.State.Rounds == 0)
        {
            notes.Add($"`wait_seconds` was cut to {LongestWait}.");
        }

        reply = turn.State.IsSent ? null : reply;
        isLooking &= !turn.State.IsSent;
        OpenCodeClient? first = null;
        UserDialog? dialog = null;
        while (true)
        {
            var client = await connection.GetAsync(cancellationToken).ConfigureAwait(false);
            if (first is not null && first != client)
            {
                notes.Add("OpenCode stopped during this call and was connected again. A turn that it did not finish is `interrupted`.");
            }

            try
            {
                return await UseAsync(client, sessionId, async () =>
                {
                    var root = await client.Sessions.GetSessionClient(sessionId).GetAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
                    var isOurs = TaskStart.IsOurs(root.Session);
                    if (stops)
                    {
                        await lost.ForgetAsync(sessionId).ConfigureAwait(false);
                    }

                    if (stops && !isOurs)
                    {
                        notes.Add("The session is the user's own, not one that `delegate` has started.");
                    }

                    dialog ??= new UserDialog(turn, root.Session.Location.Directory);
                    OpenRequests Create() => new(client, isOurs, interaction, dialog, isLooking, notes);
                    var requests = Create();
                    var work = new SessionWork(client, sessionId, requests, time);
                    List<AgentRequest> before = [];
                    if (reply is { } answer)
                    {
                        await work.WaitAsync(TimeSpan.Zero, cancellationToken).ConfigureAwait(false);
                        // From here on the call is a `wait`. When the connection breaks, nobody knows whether the answer has arrived. It is not sent again, and the result shows a request that is still open.
                        (reply, isLooking, turn.State) = (null, false, turn.State with { IsSent = true });
                        notes.Add(await answer.SendAsync(client, requests, root.Session, TaskStart.HasPolicy(root.Session, policy), cancellationToken).ConfigureAwait(false));
                        before = requests.ForAgent.FindAll(item => item.RequestId != answer.RequestId);
                        work = new SessionWork(client, sessionId, Create(), time);
                    }

                    var ended = stops
                        ? await new SessionCancellation(client, work, TaskStart.Mark, notes).StopAsync(sessionId, turn.Left, cancellationToken).ConfigureAwait(false)
                        : await WaitAsync(work, turn, cancellationToken).ConfigureAwait(false);
                    notes.AddRange(before.Where(item => work.ForAgent.All(left => left.RequestId != item.RequestId)).Select(static item => $"No longer open after your answer: {DialogText.Show(item.Text, 200)}"));
                    if (!ended && !stops && turn.IsOverHttp && turn.Left > TimeSpan.Zero && work.ForAgent.Count == 0 && !requests.NeedsNewCall)
                    {
                        throw turn.ComeBack();
                    }

                    if (turn.State.Answers.Count > 0)
                    {
                        notes.Add("The answer of a dialog was not used, because the request was settled already.");
                    }

                    var report = await SessionReport.ReadAsync(client, sessionId, work, ended, notes, time.GetUtcNow(), page, cancellationToken).ConfigureAwait(false);
                    Tell(report, turn, isReading: stops || page is not null);
                    return stops && !ended ? report with { Status = "running", Requests = null, Next = "Something still works. Call `cancel` again, or tell the user to stop it in OpenCode." } : report;
                }).ConfigureAwait(false);
            }
            catch (McpException error) when (first is null && error.InnerException is OpenCodeTransportException or ObjectDisposedException)
            {
                first = client;
            }
        }
    }

    /// <summary>For MCP a task that failed is a call that worked, so the log and the trace would show a success. `result` and `cancel` also find what failed long ago.</summary>
    private void Tell(SessionReport report, CallTurn turn, bool isReading)
    {
        var hasFailed = !isReading && report.Outcome == SessionInfoOutcome.Values.Failed;
        for (var step = hasFailed ? Activity.Current : null; step is not null; step = step.Parent)
        {
            step.SetStatus(ActivityStatusCode.Error, report.Error);
        }

        if (log is not null)
        {
            LogOutcome(log, hasFailed ? LogLevel.Warning : LogLevel.Information, turn.Tool, report.SessionId, report.Outcome ?? report.Status, report.Error is null ? "" : " " + report.Error);
        }
    }

    [LoggerMessage("{Tool} in the session {SessionId}: {Outcome}.{Reason}")]
    private static partial void LogOutcome(ILogger log, LogLevel level, string tool, string sessionId, string outcome, string reason);

    /// <summary>Waits as long as this request can. When the server stops, another one goes on.</summary>
    private static async Task<bool> WaitAsync(SessionWork work, CallTurn turn, CancellationToken cancellationToken)
    {
        using var end = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, turn.Stopping);
        try
        {
            return await work.WaitAsync(turn.LeftNow, end.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (turn.Stopping.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }

    /// <summary>Runs a call and says in its errors what the calling model can do.</summary>
    private async Task<T> UseAsync<T>(OpenCodeClient client, string? sessionId, Func<Task<T>> call)
    {
        var session = sessionId is null ? "" : $" The session is {sessionId}.";
        try
        {
            return await call().ConfigureAwait(false);
        }
        catch (Exception error) when (error is OpenCodeTransportException or ObjectDisposedException)
        {
            connection.Doubt(client);
            throw new McpException("[opencode_unavailable] OpenCode does not answer: " + error.Message + " The next call tries again." + session, error);
        }
        catch (OpenCodeApiException error) when (error.Error is LocationNotFoundError missing)
        {
            throw new McpException($"[directory_not_found] OpenCode does not find the directory '{missing.Location.Directory}'." + session, error);
        }
        catch (OpenCodeApiException error) when (error.Error is SessionNotFoundError)
        {
            throw new McpException("[session_not_found] OpenCode does not know this session." + session, error);
        }
        catch (OpenCodeException error)
        {
            throw new McpException("[opencode_error] " + error.Message + session, error);
        }
    }
}
