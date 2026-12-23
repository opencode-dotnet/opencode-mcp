using System.Globalization;
using OpenCode.Sdk;
using OpenCode.Sdk.Models;

namespace OpenCode.Mcp.Delegation;

/// <summary>What the calling model gets to know about a session.</summary>
/// <param name="SessionId">The handle for every later call.</param>
/// <param name="Directory">Where the session works.</param>
/// <param name="Status"><c>running</c> or <c>idle</c>.</param>
/// <param name="Outcome">How the last turn ended.</param>
/// <param name="Error">Why the last turn failed.</param>
/// <param name="Answer">The last answer. It is missing while a turn runs, so that nobody takes an old answer for the new one.</param>
/// <param name="Background">What still works in the background.</param>
/// <param name="Next">Which tool to call now, or that nothing is left to do.</param>
/// <param name="Notes">What was refused, left out or changed.</param>
internal sealed record SessionReport(string SessionId, string Directory, string Status, string? Outcome, string? Error, string? Answer,
    IReadOnlyList<BackgroundJob>? Background, string Next, IReadOnlyList<string>? Notes)
{
    private const int LongestAnswer = 8000;
    private const int LongestList = 10;

    /// <summary>Reads the session as it is now.</summary>
    /// <param name="client">The client of the session's OpenCode.</param>
    /// <param name="sessionId">The session.</param>
    /// <param name="work">What the last look at the session has found.</param>
    /// <param name="ended">Whether the work has ended.</param>
    /// <param name="notes">What the caller has to say already.</param>
    /// <param name="now">The time, for the age of the jobs.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    public static async Task<SessionReport> ReadAsync(OpenCodeClient client, string sessionId, SessionWork work, bool ended, IEnumerable<string> notes, DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var session = client.Sessions.GetSessionClient(sessionId);
        var info = (await session.GetAsync(cancellationToken: cancellationToken).ConfigureAwait(false)).Session;
        List<string> all = [.. notes, .. work.OpenRequests, .. work.DeadJobs.Select(job => $"OpenCode lists a {Describe(job, now)} as running, but nothing runs any more. It does not count.")];
        if (ended && work.Waiting > 0)
        {
            all.Add(string.Create(CultureInfo.InvariantCulture, $"Messages that wait in OpenCode and start nothing: {work.Waiting}."));
        }

        var report = new SessionReport(sessionId, info.Location.Directory, ended ? "idle" : "running", Outcome: null, Error: null, Answer: null,
            work.Jobs.Count == 0 ? null : [.. work.Jobs.Take(LongestList).Select(job => new BackgroundJob(job.Kind, job.Title, AgeInSeconds(job, now)))],
            "Call `wait` to get the answer, or go on with other work.", Notes: null);
        if (work.Jobs.Count > LongestList)
        {
            all.Add(string.Create(CultureInfo.InvariantCulture, $"{work.Jobs.Count - LongestList} more background jobs work."));
        }

        if (!work.HasTurn)
        {
            report = await AddTurnAsync(report, session, info, all, cancellationToken).ConfigureAwait(false);
        }

        // The same request can come again and again, and its sentence helps only once.
        var distinct = all.Distinct(StringComparer.Ordinal).ToList();
        return report with { Notes = distinct.Count == 0 ? null : distinct };
    }

    private static async Task<SessionReport> AddTurnAsync(SessionReport report, SessionClient session, SessionInfo info, List<string> notes, CancellationToken cancellationToken)
    {
        // The newest message comes first, and an answer before the last prompt belongs to an earlier task.
        var messages = await session.ListMessagesAsync(new SessionMessageListRequest { Limit = 50 }, cancellationToken: cancellationToken).ConfigureAwait(false);
        var turn = messages.Messages.TakeWhile(static message => message is not SessionMessageUser).ToArray();
        var answer = turn.OfType<SessionMessageAssistant>()
            .Select(static message => string.Concat(message.Content.OfType<SessionMessageAssistantText>().Select(static part => part.Text)))
            .FirstOrDefault(static text => text.Length > 0);
        if (answer?.Length > LongestAnswer)
        {
            notes.Add(string.Create(CultureInfo.InvariantCulture, $"The answer has {answer.Length} characters, and only the first {LongestAnswer} are here. The user can read all of it in OpenCode."));
            answer = answer[..(char.IsHighSurrogate(answer[LongestAnswer - 1]) ? LongestAnswer - 1 : LongestAnswer)];
        }

        var error = turn.OfType<SessionMessageIdle>().FirstOrDefault()?.Error ?? turn.OfType<SessionMessageAssistant>().FirstOrDefault()?.Error;
        // OpenCode writes no outcome when it was stopped during the turn.
        var outcome = info.Outcome?.Value ?? SessionInfoOutcome.Values.Interrupted;
        var next = (report.Status, outcome) switch
        {
            ("running", _) => "The answer is there, and only the jobs in `background` still work. Call `wait` to wait for them too, or go on with other work.",
            (_, SessionInfoOutcome.Values.Succeeded) => "Nothing is left to do.",
            _ => "OpenCode did not finish the task. It can have changed files already, and nobody takes that back. `delegate` can start it again.",
        };
        return report with { Outcome = outcome, Error = outcome == SessionInfoOutcome.Values.Failed ? error?.Message : null, Answer = answer, Next = next };
    }

    private static string Describe(IJobInfo job, DateTimeOffset now) =>
        string.Create(CultureInfo.InvariantCulture, $"{job.Kind} \"{job.Title}\" that started {AgeInSeconds(job, now)} seconds ago");

    private static long? AgeInSeconds(IJobInfo job, DateTimeOffset now) => job.Time is { } started ? (now.ToUnixTimeMilliseconds() - (long)started.Started) / 1000 : null;
}
