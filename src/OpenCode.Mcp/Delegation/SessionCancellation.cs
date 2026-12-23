using OpenCode.Sdk;

namespace OpenCode.Mcp.Delegation;

/// <summary>Stops a session with everything that works for it. OpenCode's interrupt stops only the session's own turn.</summary>
/// <param name="client">The client of the session's OpenCode.</param>
/// <param name="work">Finds what still works.</param>
/// <param name="notes">Gets what was stopped in the background.</param>
internal sealed class SessionCancellation(OpenCodeClient client, SessionWork work, ICollection<string> notes)
{
    /// <summary>What has ended by itself cannot be stopped any more, and the next look says whether something is left.</summary>
    private static readonly OpenCodeRequestOptions Lenient = OpenCodeRequestOptions.NoThrow;

    /// <summary>Stops the session, and says whether everything has ended.</summary>
    public async Task<bool> StopAsync(string sessionId, TimeSpan limit, CancellationToken cancellationToken)
    {
        // The turn first, so that it cannot start another job.
        await InterruptAsync(sessionId, cancellationToken).ConfigureAwait(false);
        return await work.WaitAsync(limit, cancellationToken, () => StopRestAsync(cancellationToken)).ConfigureAwait(false);
    }

    private async Task StopRestAsync(CancellationToken cancellationToken)
    {
        foreach (var job in work.Jobs.Where(static job => job.Id is not null && !SessionWork.IsPersistent(job)))
        {
            notes.Add($"Stopped in the background: {job.Kind} \"{job.Title}\"");
#pragma warning disable OPENCODE001 // The SDK marks the cancellation of a background job as experimental, and nothing else stops one.
            // Quiet, because the notice of a cancelled job starts a new turn.
            await client.Experimental.CancelJobAsync(job.Id!, new ExperimentalJobCancelRequest { Quiet = true }, Lenient, cancellationToken).ConfigureAwait(false);
#pragma warning restore OPENCODE001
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
