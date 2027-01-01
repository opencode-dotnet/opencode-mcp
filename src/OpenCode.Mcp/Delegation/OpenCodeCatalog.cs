using ModelContextProtocol;
using OpenCode.Sdk;
using OpenCode.Sdk.Models;

namespace OpenCode.Mcp.Delegation;

/// <summary>The agents, commands and models that a directory offers: all of them for the calling model, or one by its name.</summary>
/// <param name="client">The client of the OpenCode that serves the directory.</param>
/// <param name="directory">The directory.</param>
/// <param name="time">Measures the waiting.</param>
internal sealed class OpenCodeCatalog(OpenCodeClient client, string directory, TimeProvider time)
{
    private const int MostModels = 50;
    private const string StillLoading = "OpenCode is still loading this directory, so the list can be incomplete. Try again in a moment.";

    /// <summary>OpenCode's own client waits as long for a directory that is loading.</summary>
    private static readonly TimeSpan LoadLimit = TimeSpan.FromSeconds(5);

    /// <summary>A task is refused when the names or the rules that it needs are not there yet, so it is worth waiting longer.</summary>
    private static readonly TimeSpan TaskLimit = TimeSpan.FromSeconds(20);

    private readonly LocationSelector _location = new() { Directory = directory };

    /// <summary>Reads the overview of a directory, or the models that a query finds.</summary>
    public async Task<CatalogReport> ReadAsync(string? query, CancellationToken cancellationToken)
    {
        IReadOnlyList<string>? notes = await WaitUntilLoadedAsync(cancellationToken).ConfigureAwait(false) ? null : [StillLoading];
        var models = await ListModelsAsync(cancellationToken).ConfigureAwait(false);
        if (query is not null)
        {
            var found = models.Where(model => Name(model).Contains(query, StringComparison.OrdinalIgnoreCase) || model.Name.Contains(query, StringComparison.OrdinalIgnoreCase)).ToArray();
            return new CatalogReport(null, null, null, null, [.. found.Take(MostModels).Select(Describe)], found.Length > MostModels ? found.Length - MostModels : null, notes);
        }

        var agents = await ListAgentsAsync(cancellationToken).ConfigureAwait(false);
        var standard = await client.LanguageModels.GetDefaultAsync(new ModelDefaultRequest { Location = _location }, cancellationToken: cancellationToken).ConfigureAwait(false);
        return new CatalogReport([.. agents.Select(static agent => new CatalogAgent(agent.Id, agent.Description))], [.. (await ListCommandsAsync(cancellationToken).ConfigureAwait(false)).Select(static command => new CatalogCommand(command.Name, command.Description))], standard.Default is { } model ? Name(model) : null,
            [.. models.Select(static model => model.ProviderId).Distinct(StringComparer.Ordinal)], null, null, notes);
    }

    /// <summary>OpenCode takes an unknown name, and only the turn fails. So the names are compared before anything starts.</summary>
    /// <param name="agent">The name of an agent.</param>
    /// <param name="model">The name of a model.</param>
    /// <param name="needsAgent">Whether to return OpenCode's default agent when nobody names one.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    public async Task<(AgentInfo? Agent, ModelRef? Model)> FindAsync(string? agent, string? model, bool needsAgent, CancellationToken cancellationToken)
    {
        if (agent is null && model is null && !needsAgent)
        {
            return (null, null);
        }

        var hint = await WaitUntilLoadedAsync(cancellationToken, TaskLimit).ConfigureAwait(false) ? "" : " " + StillLoading;
        AgentInfo? found = null;
        if (needsAgent && hint.Length > 0)
        {
            throw new McpException("[opencode_loading] " + StillLoading);
        }

        if (agent is not null || needsAgent)
        {
            var agents = await ListAgentsAsync(cancellationToken).ConfigureAwait(false);
            // OpenCode lists its default agent first.
            found = agents.FirstOrDefault(item => agent is null || string.Equals(item.Id, agent, StringComparison.OrdinalIgnoreCase))
                ?? throw new McpException($"[unknown_agent] OpenCode lists no agent '{agent}' here, only: {string.Join(", ", agents.Select(static item => item.Id))}.{hint}");
        }

        if (model is null)
        {
            return (found, null);
        }

        var parts = model.Split('#', 2);
        var models = await ListModelsAsync(cancellationToken).ConfigureAwait(false);
        var chosen = models.FirstOrDefault(item => Name(item) == parts[0])
            ?? throw new McpException($"[unknown_model] OpenCode lists no model '{parts[0]}' here. Look for it with `catalog` and `query`.{hint}");
        var variant = parts.ElementAtOrDefault(1);
        if (variant is not null && !chosen.Variants.Any(item => item.Id == variant))
        {
            throw new McpException($"[unknown_model] '{parts[0]}' has no variant '{variant}'. It has: {string.Join(", ", chosen.Variants.Select(static item => item.Id).DefaultIfEmpty("none"))}.");
        }

        return (found, new ModelRef { ProviderId = chosen.ProviderId, Id = chosen.Id, Variant = variant });
    }

    /// <summary>Lists the commands of OpenCode, of its plugins and of the user.</summary>
    public async Task<IReadOnlyList<CommandInfo>> ListCommandsAsync(CancellationToken cancellationToken) =>
        (await client.Commands.ListCommandsAsync(new CommandListRequest { Location = _location }, cancellationToken: cancellationToken).ConfigureAwait(false)).Commands;

    /// <summary>Names a model as <c>delegate</c> takes it.</summary>
    public static string Name(ModelRef model) => $"{model.ProviderId}/{model.Id}{(model.Variant is { } variant ? "#" + variant : "")}";

    private static string Name(ModelInfo model) => $"{model.ProviderId}/{model.Id}";

    /// <summary>The price is the one without a tier, as in OpenCode's own list. A long context can cost more.</summary>
    private static CatalogModel Describe(ModelInfo model)
    {
        var price = model.Cost.FirstOrDefault(static cost => cost.Tier is null);
        var reads = model.Capabilities.Input.Where(static kind => kind != "text").ToArray();
        return new CatalogModel(Name(model), model.Name, model.Variants.Count == 0 ? null : [.. model.Variants.Select(static variant => variant.Id)], model.Limit.Context,
            price?.Input, price?.Output, reads.Length == 0 ? null : reads, model.Capabilities.Tools ? null : false);
    }

    /// <summary>A directory that OpenCode opens for the first time lists only some of its agents and models until its plugins are active, and no plugin before that.</summary>
    /// <param name="cancellationToken">Stops the waiting.</param>
    /// <param name="limit">How long to wait, or null for as long as OpenCode's own client does.</param>
    /// <returns>False when the time was up before.</returns>
    public async Task<bool> WaitUntilLoadedAsync(CancellationToken cancellationToken, TimeSpan? limit = null)
    {
        var start = time.GetTimestamp();
        while ((await client.Plugins.ListPluginsAsync(new PluginListRequest { Location = _location }, cancellationToken: cancellationToken).ConfigureAwait(false)).Plugins.Count == 0)
        {
            if (time.GetElapsedTime(start) >= (limit ?? LoadLimit))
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
