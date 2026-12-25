using System.Collections.Concurrent;

namespace OpenCode.Mcp.Delegation;

/// <summary>Remembers the calls of <c>delegate</c> that the client has given up before they had an answer. The calling model often repeats such a call, and the work must not be done twice.</summary>
/// <param name="time">Measures how old a call is.</param>
internal sealed class LostCalls(TimeProvider time)
{
    private static readonly TimeSpan Memory = TimeSpan.FromMinutes(10);

    private readonly ConcurrentDictionary<DelegateCall, (Task<string> SessionId, string? Chosen, long Since)> _calls = new();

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
