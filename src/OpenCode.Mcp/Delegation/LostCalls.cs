using System.Collections.Concurrent;

namespace OpenCode.Mcp.Delegation;

/// <summary>Remembers the calls of <c>delegate</c> that the client has given up before they had an answer. The calling model often repeats such a call, and the work must not be done twice.</summary>
/// <param name="time">Measures how old a call is.</param>
internal sealed class LostCalls(TimeProvider time)
{
    private static readonly TimeSpan Memory = TimeSpan.FromMinutes(10);

    private readonly ConcurrentDictionary<DelegateCall, (Task<string> SessionId, long Since)> _calls = new();

    /// <summary>Remembers the session of a call, which OpenCode can still be starting.</summary>
    public void Add(DelegateCall call, Task<string> sessionId) => _calls[call] = (sessionId, time.GetTimestamp());

    /// <summary>Finds the session of the same call and forgets it, so that the next one is new. A start that has failed is no session.</summary>
    public bool TryTake(DelegateCall call, out Task<string>? sessionId)
    {
        sessionId = _calls.TryRemove(call, out var found) && !found.SessionId.IsFaulted && (!found.SessionId.IsCompleted || time.GetElapsedTime(found.Since) < Memory) ? found.SessionId : null;
        return sessionId is not null;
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
