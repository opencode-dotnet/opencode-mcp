using System.Collections.Concurrent;
using OpenCode.Sdk;

namespace OpenCode.Mcp.Delegation;

/// <summary>Remembers the calls of <c>delegate</c> that the client has given up before they had an answer. The calling model often repeats such a call, and the work must not be done twice.</summary>
/// <param name="time">Measures how old a call is.</param>
internal sealed class LostCalls(TimeProvider time)
{
    private static readonly TimeSpan Memory = TimeSpan.FromMinutes(10);

    private readonly ConcurrentDictionary<DelegateCall, (Task<string> SessionId, string? Chosen, long Since)> _calls = new();
    private readonly ConcurrentDictionary<string, bool> _named = new(StringComparer.Ordinal);

    /// <summary>Remembers the session of a call, which OpenCode can still be starting.</summary>
    /// <param name="call">The call.</param>
    /// <param name="sessionId">The session, when it has started.</param>
    /// <param name="chosen">Its ID, when we have chosen it before the start.</param>
    public void Add(DelegateCall call, Task<string> sessionId, string? chosen) => _calls[call] = (sessionId, chosen, time.GetTimestamp());

    /// <summary>Finds the session of the same call and forgets it, so that the next one is new. A start that has failed is no session.</summary>
    public bool TryTake(DelegateCall call, out Task<string>? sessionId)
    {
        var isKnown = _calls.TryRemove(call, out var found) && !found.SessionId.IsFaulted && (!found.SessionId.IsCompleted || time.GetElapsedTime(found.Since) < Memory);
        sessionId = isKnown && found.Chosen is { } chosen ? Task.FromResult(chosen) : null;
        sessionId ??= isKnown ? found.SessionId : null;
        return isKnown;
    }

    /// <summary>Gets the name of this memory. A session carries it, so that another server knows whose it is.</summary>
    public string Server { get; } = Guid.NewGuid().ToString("N");

    /// <summary>Finds the newest session that another server has started for the same call, for example this one before a restart. All of them are found only this once, so that the next call is new.</summary>
    public async Task<string?> FindAsync(OpenCodeClient client, DelegateCall call, CancellationToken cancellationToken)
    {
        var newest = await client.Sessions.ListSessionsAsync(new SessionListRequest { ParentId = SessionParentFilter.RootOnly, Limit = 50 }, cancellationToken: cancellationToken).ConfigureAwait(false);
        var fingerprint = call.Fingerprint;
        var oldest = (time.GetUtcNow() - Memory).ToUnixTimeMilliseconds();
        // A server that was killed before it had sent the prompt leaves a session that nobody has touched since.
        return newest.Sessions.Where(session => session.Time.Created > oldest && session.Time.Updated > session.Time.Created
            && TaskStart.ReadMark(session, "call") == fingerprint && TaskStart.ReadMark(session, "server") != Server && _named.TryAdd(session.Id, value: true)).MaxBy(static session => session.Time.Created)?.Id;
    }

    /// <summary>Forgets a session that was stopped on purpose.</summary>
    public async Task ForgetAsync(string sessionId)
    {
        foreach (var call in _calls.Where(static item => item.Value.SessionId.IsCompletedSuccessfully))
        {
            if (await call.Value.SessionId.WaitAsync(Memory, time).ConfigureAwait(false) == sessionId)
            {
                _calls.TryRemove(call);
            }
        }
    }
}
