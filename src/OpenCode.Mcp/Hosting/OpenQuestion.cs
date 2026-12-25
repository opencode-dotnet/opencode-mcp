namespace OpenCode.Mcp.Hosting;

/// <summary>A question that the client shows to the user.</summary>
/// <param name="Id">The request in OpenCode.</param>
/// <param name="Reason">Why OpenCode did not take the answer before.</param>
/// <param name="Given">The answers that OpenCode did not take.</param>
internal sealed record OpenQuestion(string Id, string? Reason, IReadOnlyList<string> Given);
