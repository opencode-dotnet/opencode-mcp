using ModelContextProtocol.Protocol;

namespace OpenCode.Mcp.Hosting;

/// <summary>What a call over HTTP must know when it goes on in another request. The client carries it, so that any copy of the server can go on.</summary>
/// <param name="Call">Says which tool and which inputs it belongs to.</param>
/// <param name="Until">When the waiting ends.</param>
internal sealed record CallState(string Call, DateTimeOffset Until)
{
    /// <summary>Gets when nobody can use it any more.</summary>
    public DateTimeOffset Expires { get; init; }

    /// <summary>Gets how often the client was asked to come back. Clients end a call after the tenth time.</summary>
    public int Rounds { get; init; }

    /// <summary>Gets how many dialogs the call has shown.</summary>
    public int Shown { get; init; }

    /// <summary>Gets the session. Its ID is chosen before OpenCode creates it, so a second try cannot start the work twice.</summary>
    public string? SessionId { get; init; }

    /// <summary>Gets the ID of the prompt, chosen in the same way.</summary>
    public string? MessageId { get; init; }

    /// <summary>Gets whether the server that got the first request can still be starting the task.</summary>
    public bool IsStarting { get; init; }

    /// <summary>Gets whether the prompt, the command or the answer of the calling agent has been sent.</summary>
    public bool IsSent { get; init; }

    /// <summary>Gets the question that the client shows to the user.</summary>
    public OpenQuestion? Question { get; init; }

    /// <summary>Gets what the user has answered and OpenCode has not got yet, by the request. Another request can come first.</summary>
    public Dictionary<string, ElicitResult> Answers { get; init; } = [with(StringComparer.Ordinal)];

    /// <summary>Gets the requests that this call leaves open, with a sentence for each.</summary>
    public Dictionary<string, string?> Handled { get; init; } = [with(StringComparer.Ordinal)];

    /// <summary>Gets the sentences for the calling model so far.</summary>
    public IReadOnlyList<string> Notes { get; init; } = [];
}
