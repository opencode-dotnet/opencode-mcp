namespace OpenCode.Mcp.Delegation;

/// <summary>A file that a turn has changed.</summary>
/// <param name="Path">Where it is in the project.</param>
/// <param name="Added">Its added lines.</param>
/// <param name="Removed">Its removed lines.</param>
internal sealed record ChangedFile(string Path, long Added, long Removed);
