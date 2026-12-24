using System.Collections.Concurrent;

namespace OpenCode.Mcp.Delegation;

/// <summary>Remembers the calls of <c>delegate</c> that the client has given up before they had an answer. The calling model often repeats such a call, and the work must not be done twice.</summary>
/// <param name="time">Measures how old a call is.</param>
internal sealed class LostCalls(TimeProvider time)
{
    private static readonly TimeSpan Memory = TimeSpan.FromMinutes(10);

    private readonly ConcurrentDictionary<DelegateCall, (string SessionId, long Since)> _calls = new();

    /// <summary>Remembers the session of a call.</summary>
    public void Add(DelegateCall call, string sessionId) => _calls[call] = (sessionId, time.GetTimestamp());

    /// <summary>Returns the session of the same call and forgets it, so that the next one is new.</summary>
    public string? Take(DelegateCall call) => _calls.TryRemove(call, out var found) && time.GetElapsedTime(found.Since) < Memory ? found.SessionId : null;

    /// <summary>Forgets a session that was stopped on purpose.</summary>
    public void Forget(string sessionId)
    {
        foreach (var call in _calls.Where(item => item.Value.SessionId == sessionId))
        {
            _calls.TryRemove(call);
        }
    }
}
