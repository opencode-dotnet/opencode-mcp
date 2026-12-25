using System.Collections.Concurrent;
using System.Text.Json;
using OpenCode.Sdk;
using OpenCode.Sdk.Models;

namespace OpenCode.Mcp.Delegation;

/// <summary>Knows whether a session still works, its subagents and background jobs included.</summary>
/// <param name="client">The client of the session's OpenCode.</param>
/// <param name="sessionId">The session that got the task.</param>
/// <param name="requests">Settles what nobody can answer.</param>
/// <param name="time">Measures the waiting.</param>
internal sealed class SessionWork(OpenCodeClient client, string sessionId, OpenRequests requests, TimeProvider time)
{
    private static readonly TimeSpan ShortestPause = TimeSpan.FromSeconds(0.5);

    /// <summary>OpenCode says when something changes. This look is only for an event that has got lost.</summary>
    private static readonly TimeSpan LongestPause = TimeSpan.FromSeconds(30);

    /// <summary>OpenCode's own client gives a waiting message as much time to start a turn.</summary>
    private static readonly TimeSpan InboxLimit = TimeSpan.FromSeconds(2);

    /// <summary>After a restart the background service needed up to three seconds until its subagents worked again.</summary>
    private static readonly TimeSpan SilenceLimit = TimeSpan.FromSeconds(15);

    private static readonly RpcMethod<Dictionary<string, string>, SessionGoal> GetGoal = new RpcDefinition("opencode.goal").Method("get", DelegationJson.Default.DictionaryStringString, DelegationJson.Default.SessionGoal);

    /// <summary>The events are compared with it while a look fills it.</summary>
    private readonly ConcurrentDictionary<string, SessionInfo> _sessions = new(StringComparer.Ordinal);

    /// <summary>Since when each job gives no sign of life.</summary>
    private readonly Dictionary<string, long> _silent = [with(StringComparer.Ordinal)];
    private long? _onlyInboxSince;
    private bool _isLoaded;

    /// <summary>Gets the background jobs that the last look found alive.</summary>
    public IReadOnlyList<IJobInfo> Jobs { get; private set; } = [];

    /// <summary>Gets the jobs that OpenCode lists as running, although nothing runs any more. That happens after a crash.</summary>
    public IReadOnlyList<IJobInfo> DeadJobs { get; private set; } = [];

    /// <summary>Gets how many messages wait in an inbox.</summary>
    public int Waiting { get; private set; }

    /// <summary>Gets what the subagents have cost so far in USD. OpenCode does not count it for the session itself.</summary>
    public double SubagentCost { get; private set; }

    /// <summary>Gets the sessions in which a turn runs.</summary>
    public IReadOnlyCollection<string> Active { get; private set; } = [];

    /// <summary>Gets whether a turn runs or is about to start. Without one only the background jobs are left.</summary>
    public bool HasTurn { get; private set; }

    /// <summary>Gets the goal of the session, or null when it has none.</summary>
    public SessionGoal? Goal { get; private set; }

    /// <summary>Gets whether OpenCode goes on with the goal, also when nothing works at the moment.</summary>
    public bool HasOpenGoal => Goal?.Status == "active";

    /// <summary>Gets a sentence for each request that waits for the user.</summary>
    public IEnumerable<string> OpenRequests => requests.Open;

    /// <summary>Gets what waits for the calling agent.</summary>
    public IReadOnlyList<AgentRequest> ForAgent => requests.ForAgent;

    private bool IsWorking => HasTurn || Jobs.Any(static job => !IsPersistent(job));

    /// <summary>The agent marks a shell as persistent when it is meant to outlive the task.</summary>
    public static bool IsPersistent(IJobInfo job) => job is JobShell { Persistent: true };

    /// <summary>Waits until the work has ended, and says whether it has.</summary>
    /// <param name="limit">How long to wait.</param>
    /// <param name="cancellationToken">Ends the waiting, not the work.</param>
    /// <param name="step">What to do after each look. The looks then come quickly.</param>
    public async Task<bool> WaitAsync(TimeSpan limit, CancellationToken cancellationToken, Func<Task>? step = null)
    {
        if (limit <= TimeSpan.Zero || step is not null)
        {
            return await WaitAsync(limit, events: null, step, cancellationToken).ConfigureAwait(false);
        }

        using var end = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var events = new SessionEvents(IsOfTask, time);
        var listening = events.ListenAsync(client, end.Token);
        try
        {
            return await WaitAsync(limit, events, step, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            await end.CancelAsync().ConfigureAwait(false);
            await listening.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    private async Task<bool> WaitAsync(TimeSpan limit, SessionEvents? events, Func<Task>? step, CancellationToken cancellationToken)
    {
        var start = time.GetTimestamp();
        var pause = ShortestPause;
        var quietLooks = 0;
        while (true)
        {
            events?.Reset();
            // A turn can start a job and end between two reads of one look, so only a second look that finds nothing is an answer.
            await LookAsync(cancellationToken).ConfigureAwait(false);
            await (step?.Invoke() ?? Task.CompletedTask).ConfigureAwait(false);
            // `cancel` is there to end the one who asks.
            if ((ForAgent.Count > 0 || requests.NeedsNewCall) && step is null)
            {
                return false;
            }

            quietLooks = IsWorking || HasOpenGoal ? 0 : quietLooks + 1;
            if (quietLooks == 2)
            {
                return true;
            }

            var left = limit - time.GetElapsedTime(start);
            if (quietLooks == 0 && left <= TimeSpan.Zero)
            {
                return false;
            }

            // What happens together is one look, and OpenCode can show something a moment after its event.
            await Task.Delay(quietLooks > 0 || left > ShortestPause ? ShortestPause : left, time, cancellationToken).ConfigureAwait(false);
            if (events is not null && quietLooks == 0)
            {
                // No event says that the time of a silent job is over.
                var next = _silent.Values.Select(since => SilenceLimit - time.GetElapsedTime(since)).Where(static rest => rest > TimeSpan.Zero).Append(pause).Append(left - ShortestPause).Min();
                pause = await events.WaitAsync(TimeSpan.FromTicks(Math.Max(next.Ticks, 0)), cancellationToken).ConfigureAwait(false) ? ShortestPause : TimeSpan.FromTicks(Math.Min(pause.Ticks * 4, LongestPause.Ticks));
            }
        }
    }

    /// <summary>Reads in the order in which work moves: from a job into an inbox, and from there into a turn.</summary>
    private async Task LookAsync(CancellationToken cancellationToken)
    {
        // It can have moved to another directory since the last look. Its subagents are read again below.
        _sessions.TryRemove(sessionId, out _);
#pragma warning disable OPENCODE001 // The SDK marks the list of background jobs as experimental, and nothing else has them.
        var listed = await client.Experimental.ListJobsAsync(new ExperimentalJobListRequest { SessionId = sessionId, Descendants = true },
            cancellationToken: cancellationToken).ConfigureAwait(false);
#pragma warning restore OPENCODE001
        // OpenCode lists a job also between its end and its report in the inbox.
        var jobs = listed.Jobs;
        Waiting = await CountInboxesAsync(cancellationToken).ConfigureAwait(false);

        // A subagent that works again after its report has no job any more, so each active session leads to its parents.
        var active = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in (await client.Sessions.GetActiveAsync(cancellationToken: cancellationToken).ConfigureAwait(false)).Active.Keys)
        {
            if (await IsInTreeAsync(id, cancellationToken).ConfigureAwait(false))
            {
                active.Add(id);
            }
        }

        requests.Open.Clear();
        foreach (var id in active.Union(jobs.Select(static job => job.SessionId).OfType<string>(), StringComparer.Ordinal))
        {
            await UnlessGoneAsync(id, () => requests.SettleAsync(id, cancellationToken)).ConfigureAwait(false);
        }

        // A script in the background does not say which servers it calls. The user sees whose question it is, but the calling agent could answer for other work.
        var scripts = jobs.OfType<JobCodeMode>().Select(static job => job.SessionId).ToHashSet(StringComparer.Ordinal);
        foreach (var id in active.Union(scripts, StringComparer.Ordinal))
        {
            if (await FindAsync(id, cancellationToken).ConfigureAwait(false) is { } session)
            {
                await UnlessGoneAsync(id, () => requests.SettleServersAsync(session.Location.Directory,
                    async server => (scripts.Contains(id) && !requests.IsForAgent) || await IsCallingAsync(session, server, cancellationToken).ConfigureAwait(false), cancellationToken)).ConfigureAwait(false);
            }
        }

        var dead = await FindDeadAsync(jobs, active, cancellationToken).ConfigureAwait(false);
        DeadJobs = [.. jobs.Where(job => job.Status == JobStatus.Running && dead.Contains(job))];
        Jobs = [.. jobs.Where(job => !dead.Contains(job))];
        Active = active;
        HasTurn = active.Count > 0;
        _onlyInboxSince = Waiting > 0 && !IsWorking ? _onlyInboxSince ?? time.GetTimestamp() : null;
        HasTurn |= _onlyInboxSince is { } since && time.GetElapsedTime(since) < InboxLimit;
        // The goal last, because the end of its last turn decides about it.
        Goal = await ReadGoalAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<SessionGoal?> ReadGoalAsync(CancellationToken cancellationToken)
    {
        var directory = (await FindAsync(sessionId, cancellationToken).ConfigureAwait(false))!.Location.Directory;
        try
        {
            _isLoaded = _isLoaded || await new OpenCodeCatalog(client, directory, time).WaitUntilLoadedAsync(cancellationToken).ConfigureAwait(false);
            return await client.Rpc.CallAsync(GetGoal, new(StringComparer.Ordinal) { ["sessionID"] = sessionId }, new LocationSelector { Directory = directory }, cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        catch (OpenCodeApiException error) when (error is OpenCodeRpcException rpc ? rpc.ErrorType == "rpc.unavailable" : error.Error is LocationNotFoundError)
        {
            // The user has switched the plugin off, or the directory is gone.
            return null;
        }
    }

    /// <summary>OpenCode names the MCP server and the directory of a question, but not the call. So a session of the task must be calling a tool of that server at this moment.</summary>
    private async Task<bool> IsCallingAsync(SessionInfo session, string server, CancellationToken cancellationToken)
    {
        // The running call is in the newest answer, and only a few messages can follow it.
        var newest = await client.Sessions.GetSessionClient(session.Id).ListMessagesAsync(new SessionMessageListRequest { Limit = 10 }, cancellationToken: cancellationToken).ConfigureAwait(false);
        // "shop_eu_order" begins like a tool of "shop" too, so the longest name of a server counts.
        var servers = await client.McpServers.ListMcpServersAsync(new McpListRequest { Location = new LocationSelector { Directory = session.Location.Directory } }, cancellationToken: cancellationToken).ConfigureAwait(false);
        var others = servers.McpServers.Select(static other => Plain(other.Name)).Where(other => other.Length > Plain(server).Length).ToArray();
        return newest.Messages.OfType<SessionMessageAssistant>().SelectMany(static message => message.Content).OfType<SessionMessageAssistantTool>()
            .Where(static tool => tool.State is SessionMessageToolStateRunning).SelectMany(ListRunning)
            .Any(name => name.StartsWith(Plain(server) + ".", StringComparison.Ordinal)
                || (name.StartsWith(Plain(server) + "_", StringComparison.Ordinal) && !others.Any(other => name.StartsWith(other + "_", StringComparison.Ordinal))));
    }

    /// <summary>Lists the tool itself, for example "shop_order", and for a script the calls that it has open, for example "shop.order".</summary>
    private static IEnumerable<string> ListRunning(SessionMessageAssistantTool tool) =>
        tool is { Name: "execute", State: SessionMessageToolStateRunning state } && state.Metadata.TryGetValue("toolCalls", out var calls) && calls.ValueKind == JsonValueKind.Array
            ? calls.EnumerateArray().Where(static call => call.GetProperty("status").ValueEquals("running")).Select(static call => call.GetProperty("tool").ToString())
            : [tool.Name];

    /// <summary>OpenCode writes the name of a server so in the names of its tools.</summary>
    private static string Plain(string name) => string.Concat(name.Select(static letter => char.IsAsciiLetterOrDigit(letter) || letter is '_' or '-' ? letter : '_'));

    /// <summary>
    /// A shell that runs is in OpenCode's list of shells, and a subagent that runs is active. The other kinds of jobs give no sign, so they
    /// always count as alive.
    /// </summary>
    private async Task<HashSet<IJobInfo>> FindDeadAsync(IReadOnlyCollection<IJobInfo> running, HashSet<string> active, CancellationToken cancellationToken)
    {
        var shells = new HashSet<string>(StringComparer.Ordinal);
        var directories = new HashSet<string>(StringComparer.Ordinal);
        foreach (var job in running.OfType<JobShell>())
        {
            var directory = (await FindAsync(job.SessionId, cancellationToken).ConfigureAwait(false))?.Location.Directory;
            if (directory is not null && directories.Add(directory))
            {
                var listed = await client.Shells.ListShellsAsync(new ShellListRequest { Location = new LocationSelector { Directory = directory } }, cancellationToken: cancellationToken).ConfigureAwait(false);
                shells.UnionWith(listed.Shells.Select(static shell => shell.Id));
            }
        }

        var dead = new HashSet<IJobInfo>();
        foreach (var job in running)
        {
            var isAlive = job.Status == JobStatus.Running && job switch
            {
                JobShell shell => shells.Contains(shell.ShellId),
                JobSubagent subagent => active.Contains(subagent.ChildSessionId),
                _ => true,
            };
            var id = job.Id ?? job.Kind;
            if (isAlive)
            {
                _silent.Remove(id);
            }
            else if (!_silent.TryAdd(id, time.GetTimestamp()) && time.GetElapsedTime(_silent[id]) >= SilenceLimit)
            {
                dead.Add(job);
            }
        }

        return dead;
    }

    private async Task<int> CountInboxesAsync(CancellationToken cancellationToken)
    {
        var count = 0;
        var cost = 0.0;
        var tree = new List<string> { sessionId };
        for (var next = 0; next < tree.Count; next++)
        {
            var id = tree[next];
            await UnlessGoneAsync(id, async () => count += (await client.Sessions.GetSessionClient(id).ListInboxAsync(cancellationToken: cancellationToken).ConfigureAwait(false)).Inbox.Count).ConfigureAwait(false);
            var children = client.Sessions.EnumerateSessionsAsync(new SessionListRequest { ParentId = SessionParentFilter.Of(id) }, cancellationToken: cancellationToken);
            await foreach (var child in children.ConfigureAwait(false))
            {
                _sessions[child.Id] = child;
                cost += child.Cost;
                tree.Add(child.Id);
            }
        }

        SubagentCost = cost;
        return count;
    }

    /// <summary>Another session of the user can be busy, and that is no reason to look.</summary>
    private bool IsOfTask(IEvent change) => change switch
    {
        SessionCreated created => IsKnown(created.Data.ParentId),
        ISessionScopedEvent scoped => IsKnown(scoped.SessionId),
        // OpenCode announces the end of every command so, and the turn that waits for one goes on.
        ExperimentalJobUpdated job => !HasTurn && IsKnown(job.Data.Info.SessionId),
        EventRpc goal => IsKnown(FormDialog.ReadText(goal.Data, "sessionID")),
        // The question of an MCP server belongs to a directory. And what happens before the stream opens, the first time or after a break, has no event but the one that says so.
        _ => true,
    };

    private bool IsKnown(string? id)
    {
        while (id is not null && id != sessionId)
        {
            id = _sessions.GetValueOrDefault(id)?.ParentId;
        }

        return id is not null;
    }

    private async Task<bool> IsInTreeAsync(string id, CancellationToken cancellationToken)
    {
        var current = id;
        while (current is not null && current != sessionId)
        {
            current = (await FindAsync(current, cancellationToken).ConfigureAwait(false))?.ParentId;
        }

        return current is not null;
    }

    /// <summary>Returns null for a session that is gone.</summary>
    private async Task<SessionInfo?> FindAsync(string id, CancellationToken cancellationToken)
    {
        if (!_sessions.ContainsKey(id))
        {
            await UnlessGoneAsync(id, async () => _sessions[id] = (await client.Sessions.GetSessionClient(id).GetAsync(cancellationToken: cancellationToken).ConfigureAwait(false)).Session).ConfigureAwait(false);
        }

        return _sessions.GetValueOrDefault(id);
    }

    /// <summary>Somebody can delete a session while a look reads it. Then it has no work any more, unless it is the session of the task.</summary>
    private async Task UnlessGoneAsync(string id, Func<Task> read)
    {
        try
        {
            await read().ConfigureAwait(false);
        }
        catch (OpenCodeApiException error) when (error.Error is SessionNotFoundError && id != sessionId)
        {
            _sessions.TryRemove(id, out _);
        }
    }
}
