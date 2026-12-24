namespace OpenCode.Mcp.Delegation;

/// <summary>A session in the list of <c>sessions</c>.</summary>
/// <param name="SessionId">The handle for every other tool.</param>
/// <param name="Title">What OpenCode or the user has called it. A new one has none.</param>
/// <param name="Directory">Where it works.</param>
/// <param name="Status"><c>running</c> or <c>idle</c>.</param>
/// <param name="Outcome">How the last turn ended.</param>
/// <param name="UpdatedAt">The last change.</param>
/// <param name="Ours">Whether <c>delegate</c> has started it.</param>
internal sealed record FoundSession(string SessionId, string? Title, string Directory, string Status, string? Outcome, DateTime UpdatedAt, bool Ours);
