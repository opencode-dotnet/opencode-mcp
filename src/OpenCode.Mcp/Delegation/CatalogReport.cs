namespace OpenCode.Mcp.Delegation;

/// <summary>What <c>delegate</c> accepts in a directory: the overview, or the models that a query has found.</summary>
/// <param name="Agents">The agents.</param>
/// <param name="Commands">The commands.</param>
/// <param name="DefaultModel">The model that works when nobody names one.</param>
/// <param name="Providers">The providers with models that can be used.</param>
/// <param name="Models">The models that the query has found.</param>
/// <param name="MoreModels">How many models are left out.</param>
/// <param name="Notes">Says when the lists can be incomplete.</param>
internal sealed record CatalogReport(IReadOnlyList<CatalogAgent>? Agents, IReadOnlyList<CatalogCommand>? Commands, string? DefaultModel, IReadOnlyList<string>? Providers, IReadOnlyList<CatalogModel>? Models, int? MoreModels,
    IReadOnlyList<string>? Notes);
