namespace OpenCode.Mcp.Delegation;

/// <summary>The files that a turn has changed.</summary>
/// <param name="Files">The first of them.</param>
/// <param name="Total">How many there are.</param>
/// <param name="Added">The added lines in all of them.</param>
/// <param name="Removed">The removed lines in all of them.</param>
internal sealed record SessionChanges(IReadOnlyList<ChangedFile> Files, int Total, long Added, long Removed);
