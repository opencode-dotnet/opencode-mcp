using OpenCode.Sdk;
using OpenCode.Sdk.Models;

namespace OpenCode.Mcp.Delegation;

/// <summary>Stops a session with everything that works for it. OpenCode's interrupt stops only the session's own turn.</summary>
/// <param name="client">The client of the session's OpenCode.</param>
/// <param name="work">Finds what still works.</param>
/// <param name="mark">Marks the prompts that this server has queued.</param>
/// <param name="notes">Gets what was stopped in the background.</param>
internal sealed class SessionCancellation(OpenCodeClient client, SessionWork work, string mark, ICollection<string> notes)
{
    /// <summary>What has ended by itself cannot be stopped any more, and the next look says whether something is left.</summary>
    private static readonly OpenCodeRequestOptions Lenient = OpenCodeRequestOptions.NoThrow;

    /// <summary>Stops the session, and says whether everything has ended.</summary>
    public async Task<bool> StopAsync(string sessionId, TimeSpan limit, CancellationToken cancellationToken)
    {
        // OpenCode keeps a queued prompt after an interrupt and runs it with the next one. The prompts of others stay.
        var session = client.Sessions.GetSessionClient(sessionId);
        var inbox = await session.ListInboxAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        foreach (var queued in inbox.Inbox.OfType<SessionInboxUser>().Where(item => item.Payload.Metadata?.ContainsKey(mark) is true))
        {
            await session.CancelInboxAsync(queued.Id, Lenient, cancellationToken).ConfigureAwait(false);
            notes.Add($"Taken back before it started: \"{(queued.Payload.Text.Length > 80 ? queued.Payload.Text[..80] + "..." : queued.Payload.Text)}\"");
        }

        // The turn first, so that it cannot start another job.
        await InterruptAsync(sessionId, cancellationToken).ConfigureAwait(false);
        return await work.WaitAsync(limit, cancellationToken, () => StopRestAsync(sessionId, cancellationToken)).ConfigureAwait(false);
    }

    private async Task StopRestAsync(string sessionId, CancellationToken cancellationToken)
    {
        foreach (var job in work.Jobs.Where(static job => job.Id is not null && job.Status == JobStatus.Running && !SessionWork.IsPersistent(job)))
        {
            notes.Add($"Stopped in the background: {job.Kind} \"{job.Title}\"");
#pragma warning disable OPENCODE001 // The SDK marks the cancellation of a background job as experimental, and nothing else stops one.
            // Quiet, because the notice of a cancelled job starts a new turn.
            await client.Experimental.CancelJobAsync(job.Id!, new ExperimentalJobCancelRequest { Quiet = true }, Lenient, cancellationToken).ConfigureAwait(false);
#pragma warning restore OPENCODE001
        }

        // OpenCode pauses a goal only together with a turn, and this one waits for something without a turn.
        if (work is { HasTurn: false, HasOpenGoal: true })
        {
            await client.Sessions.GetSessionClient(sessionId).RunCommandAsync(new SessionCommandRequest { Name = "goal", Text = "pause" }, Lenient, cancellationToken).ConfigureAwait(false);
        }

        // A subagent too, whose job is gone after its report, and the parent that OpenCode wakes when a subagent was stopped.
        foreach (var id in work.Active)
        {
            await InterruptAsync(id, cancellationToken).ConfigureAwait(false);
        }
    }

    private Task<SessionInterruptResponse> InterruptAsync(string sessionId, CancellationToken cancellationToken) =>
        client.Sessions.GetSessionClient(sessionId).InterruptAsync(requestOptions: Lenient, cancellationToken: cancellationToken);
}
