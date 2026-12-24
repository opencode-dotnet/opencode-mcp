namespace OpenCode.Mcp.Delegation;

/// <summary>What <c>sessions</c> has found.</summary>
/// <param name="Sessions">The sessions, the newest first.</param>
/// <param name="NextCursor">The way to older ones.</param>
/// <param name="Notes">Says when there is more than the list shows.</param>
internal sealed record SessionList(IReadOnlyList<FoundSession> Sessions, string? NextCursor, IReadOnlyList<string>? Notes);
