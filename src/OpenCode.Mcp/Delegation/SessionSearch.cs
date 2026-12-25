using System.Buffers.Text;
using System.Globalization;
using System.Text;
using ModelContextProtocol;
using OpenCode.Sdk;
using OpenCode.Sdk.Models;

namespace OpenCode.Mcp.Delegation;

/// <summary>Finds the sessions of the user's OpenCode again.</summary>
/// <param name="client">The client of that OpenCode.</param>
internal sealed class SessionSearch(OpenCodeClient client)
{
    private const int MostPages = 10;
    private const int Enough = 20;

    /// <summary>Reads until there are enough sessions. OpenCode can neither filter by our mark nor find a directory that is written in another way.</summary>
    public async Task<SessionList> FindAsync(string? query, string? directory, bool all, string? cursor, CancellationToken cancellationToken)
    {
        if (cursor is not null)
        {
            if (query is not null || directory is not null || all)
            {
                throw new McpException("[invalid_arguments] Pass `cursor` alone. It already contains the first search.");
            }

            (all, directory, cursor) = ReadCursor(cursor);
        }

        var request = new SessionListRequest { Search = query, ParentId = SessionParentFilter.RootOnly, Archived = false, Limit = all && string.IsNullOrEmpty(directory) ? Enough : 50, Cursor = cursor };
        var found = new List<SessionInfo>();
        var others = 0;
        for (var page = 0; page < MostPages && found.Count < Enough && (page == 0 || request.Cursor is not null); page++)
        {
            var listed = await client.Sessions.ListSessionsAsync(request, cancellationToken: cancellationToken).ConfigureAwait(false);
            var matches = listed.Sessions.Where(session => string.IsNullOrEmpty(directory) || TaskStart.IsInside(TaskWorktree.GetHome(session), directory)).ToArray();
            found.AddRange(matches.Where(session => all || TaskStart.IsOurs(session)));
            others += matches.Count(session => !all && !TaskStart.IsOurs(session));
            request = new SessionListRequest { Limit = request.Limit, Cursor = listed.Cursor.Next };
        }

        string?[] notes =
        [
            request.Cursor is not null && found.Count < Enough ? "There are older sessions that were not searched. Call `sessions` with only `cursor` set to `next_cursor`." : null,
            found.Count == 0 && others > 0 ? string.Create(CultureInfo.InvariantCulture, $"`delegate` has started none that match here, but {others} of the user's own do. To see them, search again with `all: true` and without `cursor`.") : null,
            found.Count == 0 && others == 0 && query is not null ? "`query` must be one continuous part of a title. Try one distinctive word." : null,
        ];
        var running = found.Count == 0 ? [with(StringComparer.Ordinal)] : await FindRunningAsync(cancellationToken).ConfigureAwait(false);
        return new SessionList([.. found.Select(session => new FoundSession(session.Id, session.Title, session.Location.Directory, running.Contains(session.Id) ? "running" : "idle",
            session.Outcome?.Value, DateTimeOffset.FromUnixTimeSeconds((long)session.Time.Updated / 1000).UtcDateTime, TaskStart.IsOurs(session)))],
            WriteCursor(all, directory, request.Cursor), notes.OfType<string>().ToArray() is { Length: > 0 } said ? said : null);
    }

    /// <summary>OpenCode's cursor carries its own filters, but not ours.</summary>
    private static string? WriteCursor(bool all, string? directory, string? next) => next is null ? null : Base64Url.EncodeToString(Encoding.UTF8.GetBytes($"{all}\n{directory}\n{next}"));

    private static (bool All, string Directory, string Next) ReadCursor(string cursor) =>
        Base64Url.IsValid(cursor) && Encoding.UTF8.GetString(Base64Url.DecodeFromChars(cursor)).Split('\n') is [var all, var directory, var next] ? (all == bool.TrueString, directory, next)
            : throw new McpException("[invalid_arguments] `cursor` is not from `sessions`. Leave it out to start again.");

    /// <summary>A session also works while one of its subagents or background jobs does, as <c>wait</c> sees it.</summary>
    private async Task<HashSet<string>> FindRunningAsync(CancellationToken cancellationToken)
    {
#pragma warning disable OPENCODE001 // The SDK marks the list of background jobs as experimental, and nothing else has them.
        var jobs = (await client.Experimental.ListJobsAsync(cancellationToken: cancellationToken).ConfigureAwait(false)).Jobs;
#pragma warning restore OPENCODE001
        var active = (await client.Sessions.GetActiveAsync(cancellationToken: cancellationToken).ConfigureAwait(false)).Active.Keys;
        var running = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in active.Concat(jobs.Where(static job => job.Status == JobStatus.Running && !SessionWork.IsPersistent(job)).Select(static job => job.SessionId).OfType<string>()))
        {
            for (var current = id; current is not null && running.Add(current);)
            {
                current = await FindParentAsync(current, cancellationToken).ConfigureAwait(false);
            }
        }

        return running;
    }

    private async Task<string?> FindParentAsync(string id, CancellationToken cancellationToken)
    {
        try
        {
            return (await client.Sessions.GetSessionClient(id).GetAsync(cancellationToken: cancellationToken).ConfigureAwait(false)).Session.ParentId;
        }
        catch (OpenCodeApiException error) when (error.Error is SessionNotFoundError)
        {
            return null;
        }
    }
}
