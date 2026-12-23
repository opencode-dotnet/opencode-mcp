using OpenCode.Sdk;
using OpenCode.Sdk.Models;

namespace OpenCode.Mcp.Delegation;

/// <summary>Knows whether a session still works, its subagents and background jobs included.</summary>
/// <param name="client">The client of the session's OpenCode.</param>
/// <param name="sessionId">The session that got the task.</param>
/// <param name="time">Measures the waiting.</param>
internal sealed class SessionWork(OpenCodeClient client, string sessionId, TimeProvider time)
{
    private static readonly TimeSpan ShortestPause = TimeSpan.FromSeconds(0.5);
    private static readonly TimeSpan LongestPause = TimeSpan.FromSeconds(2);

    /// <summary>The parent of each session that a look has met. A session without a parent has null.</summary>
    private readonly Dictionary<string, string?> _parents = [with(StringComparer.Ordinal)];

    /// <summary>Waits until the work has ended, and says whether it has.</summary>
    public async Task<bool> WaitAsync(TimeSpan limit, CancellationToken cancellationToken)
    {
        var start = time.GetTimestamp();
        var pause = ShortestPause;
        var quietLooks = 0;
        while (true)
        {
            // A turn can start a job and end between two reads of one look, so only a second look that finds nothing is an answer.
            quietLooks = await IsWorkingAsync(cancellationToken).ConfigureAwait(false) ? 0 : quietLooks + 1;
            if (quietLooks == 2)
            {
                return true;
            }

            var left = limit - time.GetElapsedTime(start);
            if (quietLooks == 0 && left <= TimeSpan.Zero)
            {
                return false;
            }

            await Task.Delay(quietLooks > 0 ? ShortestPause : TimeSpan.FromTicks(Math.Min(pause.Ticks, left.Ticks)), time, cancellationToken).ConfigureAwait(false);
            pause = pause < LongestPause ? pause * 1.5 : LongestPause;
        }
    }

    /// <summary>Reads in the order in which work moves: from a job into an inbox, and from there into a turn.</summary>
    private async Task<bool> IsWorkingAsync(CancellationToken cancellationToken)
    {
#pragma warning disable OPENCODE001 // The SDK marks the list of background jobs as experimental, and nothing else has them.
        var jobs = await client.Experimental.ListJobsAsync(new ExperimentalJobListRequest { SessionId = sessionId, Descendants = true },
            cancellationToken: cancellationToken).ConfigureAwait(false);
#pragma warning restore OPENCODE001
        // The agent marks a shell as persistent when it is meant to outlive the task.
        if (jobs.Jobs.Any(static job => job.Status == JobStatus.Running && job is not JobShell { Persistent: true }))
        {
            return true;
        }

        foreach (var id in await ListTreeAsync(cancellationToken).ConfigureAwait(false))
        {
            var inbox = await client.Sessions.GetSessionClient(id).ListInboxAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            if (inbox.Inbox.Count > 0)
            {
                return true;
            }
        }

        // A subagent that works again after its report has no job any more, so each active session leads to its parents.
        var active = await client.Sessions.GetActiveAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        foreach (var id in active.Active.Keys)
        {
            if (await IsInTreeAsync(id, cancellationToken).ConfigureAwait(false))
            {
                return true;
            }
        }

        return false;
    }

    private async Task<List<string>> ListTreeAsync(CancellationToken cancellationToken)
    {
        var tree = new List<string> { sessionId };
        for (var next = 0; next < tree.Count; next++)
        {
            var children = client.Sessions.EnumerateSessionsAsync(new SessionListRequest { ParentId = SessionParentFilter.Of(tree[next]) }, cancellationToken: cancellationToken);
            await foreach (var child in children.ConfigureAwait(false))
            {
                _parents[child.Id] = child.ParentId;
                tree.Add(child.Id);
            }
        }

        return tree;
    }

    private async Task<bool> IsInTreeAsync(string id, CancellationToken cancellationToken)
    {
        var current = id;
        while (current is not null && current != sessionId)
        {
            if (!_parents.TryGetValue(current, out var parent))
            {
                var response = await client.Sessions.GetSessionClient(current).GetAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
                parent = response.Session.ParentId;
                _parents.Add(current, parent);
            }

            current = parent;
        }

        return current is not null;
    }
}
