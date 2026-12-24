namespace OpenCode.Mcp.Delegation;

/// <summary>A command that <c>delegate</c> accepts.</summary>
/// <param name="Command">Its name, as <c>delegate</c> takes it.</param>
/// <param name="Description">What it does.</param>
internal sealed record CatalogCommand(string Command, string? Description);
