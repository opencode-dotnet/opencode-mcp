using System.Globalization;
using OpenCode.Sdk;
using OpenCode.Sdk.Models;

namespace OpenCode.Mcp.Delegation;

/// <summary>What the calling model gets to know about a session.</summary>
/// <param name="SessionId">The handle for every later call.</param>
/// <param name="Directory">Where the session works.</param>
/// <param name="Status"><c>running</c>, <c>input_required</c> or <c>idle</c>.</param>
/// <param name="Requests">What waits for the calling agent.</param>
/// <param name="Outcome">How the last turn ended.</param>
/// <param name="Goal">What the session works towards, when it has a goal.</param>
/// <param name="Error">Why the last turn failed.</param>
/// <param name="Answer">The last answer. It is missing while a turn runs, so that nobody takes an old answer for the new one.</param>
/// <param name="NextOffset">Where the answer goes on when it was cut.</param>
/// <param name="Changes">The files that the turn has changed.</param>
/// <param name="Model">The model that worked in the turn. A subagent can have another one.</param>
/// <param name="Cost">What the session has cost so far in USD, its subagents included, when OpenCode knows it.</param>
/// <param name="Background">What still works in the background.</param>
/// <param name="NextCursor">The way to the turn before.</param>
/// <param name="Next">Which tool to call now, or that nothing is left to do.</param>
/// <param name="Notes">What was refused, left out or changed.</param>
internal sealed record SessionReport(string SessionId, string Directory, string Status, IReadOnlyList<AgentRequest>? Requests, string? Outcome, SessionGoal? Goal, string? Error, string? Answer,
    int? NextOffset, SessionChanges? Changes, string? Model, double? Cost, IReadOnlyList<BackgroundJob>? Background, string? NextCursor, string Next, IReadOnlyList<string>? Notes)
{
    private const int LongestAnswer = 8000;
    private const int LongestList = 10;
    private const int MostFiles = 50;

    /// <summary>Reads the session as it is now.</summary>
    /// <param name="client">The client of the session's OpenCode.</param>
    /// <param name="sessionId">The session.</param>
    /// <param name="work">What the last look at the session has found.</param>
    /// <param name="ended">Whether the work has ended.</param>
    /// <param name="notes">What the caller has to say already.</param>
    /// <param name="now">The time, for the age of the jobs.</param>
    /// <param name="page">Which part <c>result</c> shows, or null for the other tools.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    public static async Task<SessionReport> ReadAsync(OpenCodeClient client, string sessionId, SessionWork work, bool ended, IEnumerable<string> notes, DateTimeOffset now,
        ResultPage? page, CancellationToken cancellationToken)
    {
        var session = client.Sessions.GetSessionClient(sessionId);
        var info = (await session.GetAsync(cancellationToken: cancellationToken).ConfigureAwait(false)).Session;
        List<string> all = [.. notes, .. work.OpenRequests, .. work.DeadJobs.Select(job => $"OpenCode lists a {Describe(job, now)} as running, but nothing runs any more. It does not count.")];
        if (ended && work.Waiting > 0)
        {
            all.Add(string.Create(CultureInfo.InvariantCulture, $"Messages that wait in OpenCode and start nothing: {work.Waiting}."));
        }

        var report = new SessionReport(sessionId, info.Location.Directory, ended ? "idle" : "running", Requests: null, Outcome: null, work.Goal, Error: null, Answer: null, NextOffset: null, Changes: null, Model: null,
            info.Cost + work.SubagentCost is > 0 and var cost ? Math.Round(cost, 4) : null, work.Jobs.Count == 0 ? null : [.. work.Jobs.Take(LongestList).Select(job => new BackgroundJob(job.Kind, job.Title, AgeInSeconds(job, now)))],
            NextCursor: null, "Call `wait` to get the answer, or go on with other work.", Notes: null);
        if (work.Jobs.Count > LongestList)
        {
            all.Add(string.Create(CultureInfo.InvariantCulture, $"{work.Jobs.Count - LongestList} more background jobs work."));
        }

        string? promptId = null;
        if (!work.HasTurn || page?.Cursor is not null)
        {
            (report, promptId) = await AddTurnAsync(report, session, info, all, page, cancellationToken).ConfigureAwait(false);
        }

        if (page?.Cursor is null && !work.HasTurn && work.Goal is { Status: not "complete" })
        {
            report = report with { Next = work.HasOpenGoal ? "The goal is not met yet. Call `wait`, or go on with other work." : "The goal is paused. Tell the user why, from `goal`. `background` shows what may still run." };
        }

        if (!ended && work.ForAgent.Count > 0)
        {
            var shown = work.ForAgent.TakeWhile((_, index) => index == 0 || work.ForAgent.Take(index + 1).Sum(static request => request.Size) <= 2 * AgentRequest.LongestText).ToArray();
            if (shown.Length < work.ForAgent.Count)
            {
                all.Add(string.Create(CultureInfo.InvariantCulture, $"More open requests: {work.ForAgent.Count - shown.Length}. Look at `requests` again after each `reply`."));
            }

            report = report with { Status = "input_required", Requests = shown, Next = "OpenCode waits for you. Answer one of `requests` with `reply`, then do what `next` says in the new result." };
        }

        if (TaskWorktree.IsIsolated(info))
        {
            var next = $"{report.Next} The work is in `{info.Location.Directory}`, not in `{TaskWorktree.GetHome(info)}`.";
            // While something works, nobody should merge.
            report = report with { Next = ended ? next + " It began at the last commit, without uncommitted changes. Show the user what has changed. Only when the user wants to keep it: commit in the first directory, and run `git merge <new commit>` in the second." : next };
        }

        report = report with { Changes = await ReadChangesAsync(session, promptId, all, cancellationToken).ConfigureAwait(false) };

        // The same request can come again and again, and its sentence helps only once.
        var distinct = all.Distinct(StringComparer.Ordinal).ToList();
        return report with { Notes = distinct.Count == 0 ? null : distinct };
    }

    private static async Task<(SessionReport Report, string? PromptId)> AddTurnAsync(SessionReport report, SessionClient session, SessionInfo info, List<string> notes,
        ResultPage? page, CancellationToken cancellationToken)
    {
        var turn = await SessionTurn.ReadAsync(session, page?.Cursor, cancellationToken).ConfigureAwait(false);
        var steps = turn.Messages.OfType<SessionMessageAssistant>().ToArray();
        var (answer, nextOffset) = CutAnswer(steps, page?.Offset ?? 0, notes);
        // OpenCode takes them only in a Git repository, and not when the user has switched them off.
        if (!TaskStart.IsReadOnly(info) && steps.All(static step => step.Snapshot?.Start is null) && steps.Any(static step => step.Content.OfType<SessionMessageAssistantTool>().Any()))
        {
            notes.Add("OpenCode did not record which files it changed, because the directory is in no Git repository or its snapshots are off.");
        }

        var idle = turn.Messages.OfType<SessionMessageIdle>().FirstOrDefault();
        var error = idle?.Error ?? steps.FirstOrDefault()?.Error;
        // OpenCode writes no outcome when it was stopped during the turn.
        var outcome = (page?.Cursor is null ? info.Outcome?.Value : idle?.Outcome.Value) ?? SessionInfoOutcome.Values.Interrupted;
        var next = (report.Status, outcome) switch
        {
            _ when page?.Cursor is not null => "This is an earlier turn. `result` without `cursor` shows the last one.",
            ("running", _) => "The answer is there, and only the jobs in `background` still work. Call `wait` to wait for them too, or go on with other work.",
            (_, SessionInfoOutcome.Values.Succeeded) => "Nothing is left to do.",
            _ => "OpenCode did not finish the task. It can have changed files already, and nobody takes that back. `delegate` can continue the session.",
        };
        return (report with
        {
            Outcome = outcome,
            Error = outcome == SessionInfoOutcome.Values.Failed ? error?.Message : null,
            Answer = answer,
            Model = steps.FirstOrDefault() is { } step ? OpenCodeCatalog.Name(step.Model) : null,
            NextOffset = nextOffset,
            NextCursor = page is not null && turn.HasEarlier ? turn.PromptId : null,
            Next = next,
        }, turn.PromptId);
    }

    private static (string? Answer, int? NextOffset) CutAnswer(IEnumerable<SessionMessageAssistant> steps, int offset, List<string> notes)
    {
        var answer = steps.Select(static step => string.Concat(step.Content.OfType<SessionMessageAssistantText>().Select(static part => part.Text))).FirstOrDefault(static text => text.Length > 0);
        var start = Math.Clamp(offset, 0, answer?.Length ?? 0);
        if (answer is null || answer.Length - start <= LongestAnswer)
        {
            return (answer?[start..], null);
        }

        // Never between the two halves of one character.
        var end = start + LongestAnswer - (char.IsHighSurrogate(answer[start + LongestAnswer - 1]) ? 1 : 0);
        notes.Add(string.Create(CultureInfo.InvariantCulture, $"The answer is cut, {answer.Length - end} characters are left. `result` with `offset` {end} continues it."));
        return (answer[start..end], end);
    }

    private static async Task<SessionChanges?> ReadChangesAsync(SessionClient session, string? promptId, List<string> notes, CancellationToken cancellationToken)
    {
        try
        {
            var diffs = (await session.GetDiffAsync(new SessionDiffRequest { From = promptId, Context = 0 }, cancellationToken: cancellationToken).ConfigureAwait(false)).Diffs;
            return diffs.Count == 0 ? null : new SessionChanges([.. diffs.Take(MostFiles).Select(static file => new ChangedFile(file.File, file.Additions, file.Deletions))],
                diffs.Count, diffs.Sum(static file => file.Additions), diffs.Sum(static file => file.Deletions));
        }
        catch (OpenCodeApiException error) when (error.Error is not SessionNotFoundError)
        {
            notes.Add("OpenCode cannot say which files were changed: " + error.Message);
            return null;
        }
    }

    private static string Describe(IJobInfo job, DateTimeOffset now) =>
        string.Create(CultureInfo.InvariantCulture, $"{job.Kind} \"{job.Title}\" that started {AgeInSeconds(job, now)} seconds ago");

    private static long? AgeInSeconds(IJobInfo job, DateTimeOffset now) => job.Time is { } started ? (now.ToUnixTimeMilliseconds() - (long)started.Started) / 1000 : null;
}
