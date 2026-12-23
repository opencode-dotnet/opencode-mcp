namespace OpenCode.Mcp.Delegation;

/// <summary>A model that <c>delegate</c> accepts.</summary>
/// <param name="Model">Its name, as <c>delegate</c> takes it.</param>
/// <param name="Name">Its name for people.</param>
/// <param name="Variants">What can follow after <c>#</c>.</param>
/// <param name="Context">How many tokens it can read.</param>
internal sealed record CatalogModel(string Model, string Name, IReadOnlyList<string>? Variants, long Context);
