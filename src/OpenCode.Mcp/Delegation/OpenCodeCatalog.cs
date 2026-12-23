using ModelContextProtocol;
using OpenCode.Sdk;
using OpenCode.Sdk.Models;

namespace OpenCode.Mcp.Delegation;

/// <summary>The agents and models that a directory offers: all of them for the calling model, or one by its name.</summary>
/// <param name="client">The client of the OpenCode that serves the directory.</param>
/// <param name="directory">The directory.</param>
/// <param name="time">Measures the waiting.</param>
internal sealed class OpenCodeCatalog(OpenCodeClient client, string directory, TimeProvider time)
{
    private const int MostModels = 50;
    private const string StillLoading = "OpenCode is still loading this directory, so the list can be incomplete. Try again in a moment.";

    /// <summary>OpenCode's own client waits as long for a directory that is loading.</summary>
    private static readonly TimeSpan LoadLimit = TimeSpan.FromSeconds(5);

    private readonly LocationSelector _location = new() { Directory = directory };

    /// <summary>Reads the overview of a directory, or the models that a query finds.</summary>
    public async Task<CatalogReport> ReadAsync(string? query, CancellationToken cancellationToken)
    {
        IReadOnlyList<string>? notes = await WaitUntilLoadedAsync(cancellationToken).ConfigureAwait(false) ? null : [StillLoading];
        var models = await ListModelsAsync(cancellationToken).ConfigureAwait(false);
        if (query is not null)
        {
            var found = models.Where(model => Name(model).Contains(query, StringComparison.OrdinalIgnoreCase) || model.Name.Contains(query, StringComparison.OrdinalIgnoreCase)).ToArray();
            return new CatalogReport(null, null, null, [.. found.Take(MostModels).Select(static model => new CatalogModel(Name(model), model.Name,
                model.Variants.Count == 0 ? null : [.. model.Variants.Select(static variant => variant.Id)], model.Limit.Context))], found.Length > MostModels ? found.Length - MostModels : null, notes);
        }

        var agents = await ListAgentsAsync(cancellationToken).ConfigureAwait(false);
        var standard = await client.LanguageModels.GetDefaultAsync(new ModelDefaultRequest { Location = _location }, cancellationToken: cancellationToken).ConfigureAwait(false);
        return new CatalogReport([.. agents.Select(static agent => new CatalogAgent(agent.Id, agent.Description))], standard.Default is { } model ? Name(model) : null,
            [.. models.Select(static model => model.ProviderId).Distinct(StringComparer.Ordinal)], null, null, notes);
    }

    /// <summary>OpenCode takes an unknown name, and only the turn fails. So the names are compared before anything starts.</summary>
    public async Task<(string? Agent, ModelRef? Model)> FindAsync(string? agent, string? model, CancellationToken cancellationToken)
    {
        if (agent is null && model is null)
        {
            return (null, null);
        }

        var hint = await WaitUntilLoadedAsync(cancellationToken).ConfigureAwait(false) ? "" : " " + StillLoading;
        string? agentId = null;
        if (agent is not null)
        {
            var agents = await ListAgentsAsync(cancellationToken).ConfigureAwait(false);
            agentId = agents.FirstOrDefault(item => string.Equals(item.Id, agent, StringComparison.OrdinalIgnoreCase))?.Id
                ?? throw new McpException($"[unknown_agent] OpenCode lists no agent '{agent}' here, only: {string.Join(", ", agents.Select(static item => item.Id))}.{hint}");
        }

        if (model is null)
        {
            return (agentId, null);
        }

        var parts = model.Split('#', 2);
        var models = await ListModelsAsync(cancellationToken).ConfigureAwait(false);
        var found = models.FirstOrDefault(item => Name(item) == parts[0])
            ?? throw new McpException($"[unknown_model] OpenCode lists no model '{parts[0]}' here. Look for it with `catalog` and `query`.{hint}");
        var variant = parts.ElementAtOrDefault(1);
        if (variant is not null && !found.Variants.Any(item => item.Id == variant))
        {
            throw new McpException($"[unknown_model] '{parts[0]}' has no variant '{variant}'. It has: {string.Join(", ", found.Variants.Select(static item => item.Id).DefaultIfEmpty("none"))}.");
        }

        return (agentId, new ModelRef { ProviderId = found.ProviderId, Id = found.Id, Variant = variant });
    }

    private static string Name(ModelInfo model) => $"{model.ProviderId}/{model.Id}";

    /// <summary>A directory that OpenCode opens for the first time lists only some of its agents and models until its plugins are active, and no plugin before that.</summary>
    /// <returns>False when the time was up before.</returns>
    private async Task<bool> WaitUntilLoadedAsync(CancellationToken cancellationToken)
    {
        var start = time.GetTimestamp();
        while ((await client.Plugins.ListPluginsAsync(new PluginListRequest { Location = _location }, cancellationToken: cancellationToken).ConfigureAwait(false)).Plugins.Count == 0)
        {
            if (time.GetElapsedTime(start) >= LoadLimit)
            {
                return false;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(25), time, cancellationToken).ConfigureAwait(false);
        }

        return true;
    }

    private async Task<IReadOnlyList<ModelInfo>> ListModelsAsync(CancellationToken cancellationToken) =>
        (await client.LanguageModels.ListModelsAsync(new ModelListRequest { Location = _location }, cancellationToken: cancellationToken).ConfigureAwait(false)).Models;

    /// <summary>The hidden agents do OpenCode's own work, for example the titles.</summary>
    private async Task<IReadOnlyList<AgentInfo>> ListAgentsAsync(CancellationToken cancellationToken)
    {
        var listed = await client.Agents.ListAgentsAsync(new AgentListRequest { Location = _location }, cancellationToken: cancellationToken).ConfigureAwait(false);
        return [.. listed.Agents.Where(static agent => !agent.Hidden)];
    }
}
