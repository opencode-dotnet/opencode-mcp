using System.Text.Json;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace OpenCode.Mcp.Hosting;

/// <summary>One request of a call. Over stdio there is only one. Over HTTP the client comes back after 50 seconds or with the answer to a dialog, and the call goes on from what it brings.</summary>
/// <param name="request">The request.</param>
/// <param name="states">Reads and writes what the client carries, or null over stdio.</param>
/// <param name="limit">How long the whole call waits.</param>
/// <param name="time">Measures the waiting.</param>
/// <param name="stopping">The server stops, and another one can go on.</param>
internal sealed class CallTurn(RequestContext<CallToolRequestParams> request, CallStates? states, TimeSpan limit, TimeProvider time, CancellationToken stopping)
{
    private readonly long _start = time.GetTimestamp();

    /// <summary>Gets or sets what the call knows.</summary>
    public CallState State { get; set; } = states?.Read(request.Params) ?? new CallState(states is null ? "" : CallStates.Name(request.Params), time.GetUtcNow() + limit);

    /// <summary>Gets the name of the tool.</summary>
    public string Tool => request.Params.Name;

    /// <summary>Gets the sentences for the calling model.</summary>
    public List<string> Notes { get; } = [];

    /// <summary>Gets the requests that this call has handled, with a sentence for what stays open.</summary>
    public Dictionary<string, string?> Handled { get; private set; } = [with(StringComparer.Ordinal)];

    /// <summary>Gets whether the client must come back when a request takes too long.</summary>
    public bool IsOverHttp => states is not null;

    /// <summary>Gets whether the client has said that it can show dialogs.</summary>
    public bool CanAsk => request.Server.ClientCapabilities?.Elicitation?.Form is not null;

    /// <summary>Gets what is left of the whole call.</summary>
    public TimeSpan Left => State.Until - time.GetUtcNow();

    /// <summary>Gets what is left of this request.</summary>
    public TimeSpan LeftOfRequest => states is not null && states.LongestRequest - time.GetElapsedTime(_start) is var left && left > TimeSpan.Zero ? left : TimeSpan.Zero;

    /// <summary>Gets what this request can still wait for the work.</summary>
    public TimeSpan LeftNow => IsOverHttp && LeftOfRequest < Left ? LeftOfRequest : Left;

    /// <summary>Gets the end of this request before the work has ended: the server stops.</summary>
    public CancellationToken Stopping => IsOverHttp ? stopping : CancellationToken.None;

    /// <summary>Begins a new look at the requests. What an earlier request of this call has left open stays so.</summary>
    public Dictionary<string, string?> Look() => Handled = new(State.Handled, StringComparer.Ordinal);

    /// <summary>Shows a dialog and returns what the user has said.</summary>
    public async Task<ElicitResult> AskAsync(OpenQuestion question, ElicitRequestParams dialog, CancellationToken cancellationToken)
    {
        if (!IsOverHttp)
        {
            State = State with { Shown = State.Shown + 1 };
            return await request.Server.ElicitAsync(dialog, cancellationToken).ConfigureAwait(false);
        }

        // Without an answer the same question comes again, as the protocol asks for.
        if (State.Answers.Remove(question.Id, out var answer))
        {
            return answer;
        }

        State = State with { Question = question, Shown = State.Shown + 1 };
        throw ComeBack(dialog);
    }

    /// <summary>Asks the client to come back, and gives it all that the next request needs. Only a call over HTTP does that, so there is somebody who signs the state.</summary>
    /// <param name="dialog">What the client shows to the user before.</param>
    /// <param name="isStarting">Whether this server goes on starting the task.</param>
    public InputRequiredException ComeBack(ElicitRequestParams? dialog = null, bool isStarting = false)
    {
        State = State with
        {
            Rounds = State.Rounds + 1,
            IsStarting = isStarting,
            Question = dialog is null ? null : State.Question,
            Notes = [.. Notes.Distinct(StringComparer.Ordinal)],
            Handled = Handled.Where(static item => item.Value is not null).ToDictionary(StringComparer.Ordinal),
        };
        return new InputRequiredException(dialog is null ? null : new Dictionary<string, InputRequest>(StringComparer.Ordinal) { ["dialog"] = InputRequest.ForElicitation(dialog) }, states!.Write(State));
    }

    /// <summary>Keeps what the user has said to the question that the client has shown.</summary>
    public void TakeAnswer()
    {
        if (State.Question is { } question && ReadAnswer(request.Params.InputResponses) is { } answer)
        {
            State.Answers[question.Id] = answer;
        }
    }

    /// <summary>Reads the answer. One that nobody can read is none, and the question comes again.</summary>
    private static ElicitResult? ReadAnswer(IDictionary<string, InputResponse>? answers)
    {
        try
        {
            return answers?.TryGetValue("dialog", out var given) is true ? given.Deserialize(InputResponse.ElicitResultJsonTypeInfo) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
