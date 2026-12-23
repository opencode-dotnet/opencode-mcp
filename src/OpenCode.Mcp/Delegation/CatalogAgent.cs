namespace OpenCode.Mcp.Delegation;

/// <summary>An agent that <c>delegate</c> accepts.</summary>
/// <param name="Agent">Its name, as <c>delegate</c> takes it.</param>
/// <param name="Description">What it is for.</param>
internal sealed record CatalogAgent(string Agent, string? Description);
