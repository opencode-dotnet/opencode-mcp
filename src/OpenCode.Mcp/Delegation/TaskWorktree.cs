using System.Text.Json;
using System.Text.RegularExpressions;
using ModelContextProtocol;
using OpenCode.Mcp.Hosting.Models;
using OpenCode.Sdk;
using OpenCode.Sdk.Models;

namespace OpenCode.Mcp.Delegation;

/// <summary>The Git worktree of a task that works beside others.</summary>
/// <param name="client">The client of the user's OpenCode.</param>
/// <param name="projectId">The project that it belongs to.</param>
/// <param name="root">Its top directory.</param>
/// <param name="directory">Where the task works in it.</param>
/// <param name="home">The directory of the caller, as OpenCode writes it.</param>
internal sealed partial class TaskWorktree(OpenCodeClient client, string projectId, string root, string directory, string home)
{
    /// <summary>Where our mark keeps the directory that the calling model has named.</summary>
    private const string HomeKey = "directory";

    /// <summary>Gets where the task works.</summary>
    public string Directory => directory;

    /// <summary>Gets the directory of the caller, as OpenCode writes it. A rule with another spelling would never fit.</summary>
    public string Home => home;

    /// <summary>Makes a worktree from the last commit of the directory. OpenCode refuses it outside of a Git repository.</summary>
    public static async Task<TaskWorktree> CreateAsync(OpenCodeClient client, SessionPolicy policy, string named, CancellationToken cancellationToken)
    {
        var place = (await client.GetLocationAsync(new LocationRequest { Location = new LocationSelector { Directory = named } }, cancellationToken: cancellationToken).ConfigureAwait(false)).ResolvedLocation;
        var projects = await client.Projects.ListProjectsAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        if (policy == SessionPolicy.Cautious && projects.Projects.Any(project => project.Id == place.Project.Id && !string.IsNullOrWhiteSpace(project.Commands?.Start)))
        {
            throw new McpException("[policy_not_applicable] OpenCode would run the start script of this project without asking, and the policy `cautious` does not allow that. Tell the user. Leave `isolation` out only when the user agrees to work in the directory itself.");
        }

        var folder = FindFolder(place.Directory, place.Project.Directory)
            ?? throw new McpException($"[invalid_arguments] OpenCode knows this project as '{place.Project.Directory}'. Pass `directory` with that path.");
        try
        {
            var root = (await client.Worktrees.CreateWorktreeAsync(new WorktreeCreateRequest { ProjectId = place.Project.Id, From = place.Project.Directory }, cancellationToken: cancellationToken).ConfigureAwait(false)).Worktree.Directory;
            return new TaskWorktree(client, place.Project.Id, root, root + folder, place.Directory);
        }
        catch (OpenCodeApiException error) when (error.Error is WorktreeError failed)
        {
            throw new McpException("[no_worktree] OpenCode could not make a Git worktree, and nothing was started: " + failed.Data.Message, error);
        }
    }

    /// <summary>
    /// Returns the folder inside the project, or null when the two paths do not fit. Git names a project by its real path, and on macOS a directory such as "/var" is a link to "/private/var", so the
    /// beginning can be missing.
    /// </summary>
    public static string? FindFolder(string directory, string project)
    {
        var top = directory;
        while (!project.EndsWith(top, StringComparison.OrdinalIgnoreCase))
        {
            top = top[..Math.Max(top.LastIndexOfAny(['/', '\\']), 0)];
        }

        return top.Length == 0 ? null : directory[top.Length..];
    }

    /// <summary>Returns the directory that the calling model has named, also when the session works in a worktree.</summary>
    public static string GetHome(SessionInfo session) => GetMarkedHome(session) ?? session.Location.Directory;

    /// <summary>Says whether a session works in a worktree of its own.</summary>
    public static bool IsIsolated(SessionInfo session) => GetMarkedHome(session) is not null;

    /// <summary>Adds the directory that the calling model has named to our mark.</summary>
    public static Dictionary<string, JsonElement> AddHome(IReadOnlyDictionary<string, JsonElement> mark, string home)
    {
        var values = mark[TaskStart.Mark].EnumerateObject().ToDictionary(static item => item.Name, static item => item.Value.ToString(), StringComparer.Ordinal);
        values[HomeKey] = home;
        return new(mark, StringComparer.Ordinal) { [TaskStart.Mark] = JsonSerializer.SerializeToElement(values, DelegationJson.Default.DictionaryStringString) };
    }

    /// <summary>
    /// Refuses a worktree in which OpenCode would forbid other things than in the user's directory, and returns the denials for the old place. A worktree has only what is committed. We do not carry
    /// over what is missing, because nobody could say that it is complete.
    /// </summary>
    public static async Task<PermissionRule[]> CheckAsync(OpenCodeClient client, TimeProvider time, string worktree, string home, CancellationToken cancellationToken)
    {
        var (agents, here) = await ReadLimitsAsync(client, home, cancellationToken).ConfigureAwait(false);
        var (_, there) = await ReadLimitsAsync(client, worktree, cancellationToken).ConfigureAwait(false);
        var different = here.Keys.FirstOrDefault(kind => !here[kind].SequenceEqual(there[kind], StringComparer.Ordinal));
        // A changed plugin has the same name in both places. OpenCode lists the changes only below the directory for which it is asked, and none before it has loaded. Its list without the
        // differences would also be empty when Git fails.
        var project = new LocationSelector { Directory = (await client.GetLocationAsync(new LocationRequest { Location = new LocationSelector { Directory = home } }, cancellationToken: cancellationToken).ConfigureAwait(false)).ResolvedLocation.Project.Directory };
        await new OpenCodeCatalog(client, project.Directory, time).FindAsync(agent: null, model: null, needsAgent: true, cancellationToken).ConfigureAwait(false);
        var changes = (await client.Vcs.GetDiffAsync(new VcsDiffRequest { Location = project, Mode = VcsMode.Working, Context = 0 }, cancellationToken: cancellationToken).ConfigureAwait(false)).Diffs;
        different = changes.Select(static change => change.File).FirstOrDefault(static file => PluginFile().IsMatch(file)) ?? different;
        return different is null ? [.. CreateRules(agents.SelectMany(static agent => agent.Permissions), home)]
            : throw new McpException($"[no_worktree] A worktree has only what is committed, and OpenCode would forbid other things there than in '{home}'. Different: {different}. Tell the user, who can commit that or put it into OpenCode's own configuration. Leave `isolation` out only when the user agrees to work in the directory itself.");
    }

    /// <summary>Reads everything that can forbid something, each kind by the name that the calling model gets.</summary>
    private static async Task<(IReadOnlyList<AgentInfo> Agents, Dictionary<string, IEnumerable<string>> Limits)> ReadLimitsAsync(OpenCodeClient client, string directory, CancellationToken cancellationToken)
    {
        var place = new LocationSelector { Directory = directory };
        var agents = (await client.Agents.ListAgentsAsync(new AgentListRequest { Location = place }, cancellationToken: cancellationToken).ConfigureAwait(false)).Agents;
        var config = (await client.Config.GetConfigAsync(new ConfigRequest { Location = place }, cancellationToken: cancellationToken).ConfigureAwait(false)).Config;
        var plugins = (await client.Plugins.ListPluginsAsync(new PluginListRequest { Location = place }, cancellationToken: cancellationToken).ConfigureAwait(false)).Plugins;
        var servers = (await client.McpServers.ListMcpServersAsync(new McpListRequest { Location = place }, cancellationToken: cancellationToken).ConfigureAwait(false)).McpServers;
        return (agents, new(StringComparer.Ordinal)
        {
            ["the agents or their permissions"] = agents.SelectMany(static agent => agent.Permissions.Select(static rule => $"{rule.Action}\n{rule.Resource}\n{rule.Effect.Value}").Prepend(agent.Id)),
            ["the policies"] = config.OfType<ConfigDocument>().SelectMany(static document => document.Info.Policies ?? []).Select(static policy => $"{policy.Action.Value}\n{policy.Resource}\n{policy.Effect.Value}"),
            ["the plugins of the configuration, or their options"] = config.OfType<ConfigDocument>().SelectMany(static document => document.Info.Plugins ?? [])
                .Select(static plugin => plugin.Kind == ConfigInfoPluginsKind.Text ? plugin.Text : $"{plugin.ConfigPluginEntry.Package}\n{string.Join('\n', plugin.ConfigPluginEntry.Options?.Select(static option => $"{option.Key}={option.Value}") ?? [])}"),
            // A plugin of the project has another path in the worktree, and one that needs an ignored folder does not start there.
            ["the plugins"] = plugins.Select(static plugin => $"{plugin.Id}\n{(plugin.Source as PluginSourcePackage)?.Version}\n{Path.GetFileName((plugin.Source as PluginSourceLocal)?.Path.Replace('\\', '/'))}\n{plugin.State.Status}").Order(StringComparer.Ordinal),
            ["the MCP servers that are switched off"] = servers.Where(static server => server.Status is McpStatusDisabled).Select(static server => server.Name).Order(StringComparer.Ordinal),
        });
    }

    /// <summary>
    /// A rule with a relative path does not fit a file at its old place any more, because that is outside now. So the session denies there what any agent may not do or must ask for. It never allows or
    /// asks for something, because OpenCode puts its rules behind those of each subagent, and a subagent can be stricter.
    /// </summary>
    private static IEnumerable<PermissionRule> CreateRules(IEnumerable<PermissionRule> rules, string home) =>
        rules.Where(static rule => rule.Effect != PermissionEffect.Allow && !rule.Resource.StartsWith('*') && !Path.IsPathRooted(rule.Resource))
            .SelectMany(rule => TaskStart.Repeat([rule], ["read", "edit"], home)).Select(rule => rule with { Resource = $"{home}/{rule.Resource}", Effect = PermissionEffect.Deny }).Distinct();

    /// <summary>Removes a worktree in which nobody has worked.</summary>
    public Task RemoveAsync() => client.Worktrees.RemoveWorktreeAsync(new WorktreeRemoveRequest { ProjectId = projectId, Directory = root, Force = true }, cancellationToken: CancellationToken.None);

    private static string? GetMarkedHome(SessionInfo session) =>
        TaskStart.IsOurs(session) && session.Metadata![TaskStart.Mark] is { ValueKind: JsonValueKind.Object } mark && mark.TryGetProperty(HomeKey, out var home) ? home.GetString() : null;

    [GeneratedRegex(@"(?:^|/)\.opencode/plugins?/", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex PluginFile();
}
