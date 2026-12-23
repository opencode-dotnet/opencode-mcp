using OpenCode.Sdk;
using OpenCode.Sdk.Models;

namespace OpenCode.Mcp.Delegation;

/// <summary>What the calling model gets to know about a session.</summary>
/// <param name="SessionId">The handle for every later call.</param>
/// <param name="Directory">Where the session works.</param>
/// <param name="Status"><c>running</c> or <c>idle</c>.</param>
/// <param name="Outcome">How the last turn ended.</param>
/// <param name="Error">Why the last turn failed.</param>
/// <param name="Answer">The last answer. It is missing while the session works, so that nobody takes an old answer for the new one.</param>
/// <param name="Next">Which tool to call now, or that nothing is left to do.</param>
internal sealed record SessionReport(string SessionId, string Directory, string Status, string? Outcome, string? Error, string? Answer, string Next)
{
    /// <summary>Reads the session as it is now.</summary>
    /// <param name="client">The client of the session's OpenCode.</param>
    /// <param name="sessionId">The session.</param>
    /// <param name="ended">Whether its work has ended.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    public static async Task<SessionReport> ReadAsync(OpenCodeClient client, string sessionId, bool ended, CancellationToken cancellationToken)
    {
        var session = client.Sessions.GetSessionClient(sessionId);
        var info = (await session.GetAsync(cancellationToken: cancellationToken).ConfigureAwait(false)).Session;
        if (!ended)
        {
            return new SessionReport(sessionId, info.Location.Directory, "running", null, null, null, "Call `wait` to get the answer, or go on with other work.");
        }

        // The newest message comes first, and an answer before the last prompt belongs to an earlier task.
        var messages = await session.ListMessagesAsync(new SessionMessageListRequest { Limit = 50 }, cancellationToken: cancellationToken).ConfigureAwait(false);
        var turn = messages.Messages.TakeWhile(static message => message is not SessionMessageUser).ToArray();
        var answer = turn.OfType<SessionMessageAssistant>()
            .Select(static message => string.Concat(message.Content.OfType<SessionMessageAssistantText>().Select(static part => part.Text)))
            .FirstOrDefault(static text => text.Length > 0);
        var error = turn.OfType<SessionMessageIdle>().FirstOrDefault()?.Error ?? turn.OfType<SessionMessageAssistant>().FirstOrDefault()?.Error;
        // OpenCode writes no outcome when it was stopped during the turn.
        var outcome = info.Outcome?.Value ?? SessionInfoOutcome.Values.Interrupted;
        return new SessionReport(sessionId, info.Location.Directory, "idle", outcome, outcome == SessionInfoOutcome.Values.Failed ? error?.Message : null, answer, "Nothing is left to do.");
    }
}
