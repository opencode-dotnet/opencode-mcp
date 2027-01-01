namespace OpenCode.Mcp.Delegation;

/// <summary>A model that <c>delegate</c> accepts.</summary>
/// <param name="Model">Its name, as <c>delegate</c> takes it.</param>
/// <param name="Name">Its name for people.</param>
/// <param name="Variants">What can follow after <c>#</c>.</param>
/// <param name="Context">How many tokens it can read.</param>
/// <param name="InputPrice">US dollars for a million tokens that it reads, or null when OpenCode knows no price, for example in a subscription. That is not free.</param>
/// <param name="OutputPrice">US dollars for a million tokens that it writes.</param>
/// <param name="Reads">What it can read besides text.</param>
/// <param name="Tools">False for a model that cannot use tools, and so can only answer.</param>
internal sealed record CatalogModel(string Model, string Name, IReadOnlyList<string>? Variants, long Context, double? InputPrice, double? OutputPrice, IReadOnlyList<string>? Reads, bool? Tools);
