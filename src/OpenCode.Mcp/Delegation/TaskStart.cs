using System.IO.Enumeration;
using System.Text.Json;
using System.Text.RegularExpressions;
using ModelContextProtocol;
using OpenCode.Sdk;
using OpenCode.Sdk.Models;

namespace OpenCode.Mcp.Delegation;

/// <summary>Prepares the session for a task: a new one, or one that goes on.</summary>
/// <param name="client">The client of the session's OpenCode.</param>
/// <param name="mark">Marks what this server has started, for the metadata.</param>
/// <param name="time">Measures the waiting.</param>
internal sealed partial class TaskStart(OpenCodeClient client, IReadOnlyDictionary<string, JsonElement> mark, TimeProvider time)
{
    /// <summary>All that a session which only looks can do. What is not named here is denied, also a tool that a later OpenCode brings.</summary>
    private static readonly string[] Looking = ["read", "glob", "grep", "question"];

    private static readonly PermissionRule DenyAll = new() { Action = "*", Resource = "*", Effect = PermissionEffect.Deny };

    /// <summary>Says whether nothing can be changed in a session.</summary>
    public static bool IsReadOnly(SessionInfo session) => session.Permissions is { } rules && rules.Contains(DenyAll)
        && rules.SkipWhile(static rule => rule != DenyAll).Skip(1).All(static rule => Looking.Contains(rule.Action, StringComparer.Ordinal));

    /// <summary>Refuses a path that only this server's own directory would give a meaning.</summary>
    public static void CheckDirectory(string directory)
    {
        if (!AbsolutePath().IsMatch(directory))
        {
            throw new McpException($"[invalid_arguments] `directory` must be an absolute path, not '{directory}'.");
        }
    }

    /// <summary>Creates a session and returns its ID.</summary>
    public async Task<string> CreateAsync(string? directory, string? agent, string? model, bool readOnly, CancellationToken cancellationToken)
    {
        CheckDirectory(directory ?? throw new McpException("[invalid_arguments] Pass `directory` for a new session, or `session_id` for a follow-up."));

        var (agentInfo, modelRef) = await new OpenCodeCatalog(client, directory, time).FindAsync(agent, model, needsAgent: readOnly, cancellationToken).ConfigureAwait(false);
        var created = await client.Sessions.CreateSessionAsync(new SessionCreateRequest
        {
            Location = new LocationPublicRef { Directory = directory },
            Metadata = new(mark),
            Agent = agentInfo is null ? default : new(agentInfo.Id),
            Model = modelRef is null ? default : new(modelRef),
            Permissions = readOnly && agentInfo is not null ? new(CreateReadOnlyRules(agentInfo)) : default,
        }, cancellationToken: cancellationToken).ConfigureAwait(false);
        return created.Session.Id;
    }

    /// <summary>Checks that a follow-up asks for nothing that only a new session can have, changes the agent and the model from now on, and returns its ID.</summary>
    public async Task<string> ContinueAsync(string sessionId, string? directory, string? agent, string? model, bool readOnly, CancellationToken cancellationToken)
    {
        var session = client.Sessions.GetSessionClient(sessionId);
        var info = (await session.GetAsync(cancellationToken: cancellationToken).ConfigureAwait(false)).Session;
        // Models often repeat what is true already.
        if (directory is not null && !IsSamePath(directory, info.Location.Directory))
        {
            throw new McpException($"[invalid_arguments] The session works in '{info.Location.Directory}'. Leave `directory` out, or leave `session_id` out for a new session.");
        }

        if (readOnly && !IsReadOnly(info))
        {
            throw new McpException("[invalid_arguments] This session can change files, and `read_only` works only for a new one. Leave `session_id` out.");
        }

        var (agentInfo, modelRef) = await new OpenCodeCatalog(client, info.Location.Directory, time).FindAsync(agent, model, needsAgent: false, cancellationToken).ConfigureAwait(false);
        var changesAgent = agentInfo is not null && agentInfo.Id != info.Agent;
        var changesModel = modelRef is not null && modelRef != info.Model;
        if (changesAgent && IsReadOnly(info))
        {
            throw new McpException($"[invalid_arguments] This session only looks, by the rules of the agent '{info.Agent}', so it keeps that agent. Leave `agent` out, or start a new session.");
        }

        if ((changesAgent || changesModel) && await IsBusyAsync(session, sessionId, cancellationToken).ConfigureAwait(false))
        {
            throw new McpException("[session_busy] The session is working, and another agent or model would take over the running task. Call `wait` first.");
        }

        if (changesAgent)
        {
            await session.SwitchAgentAsync(new SessionSwitchAgentRequest { Agent = agentInfo!.Id }, cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        if (changesModel)
        {
            await session.SwitchModelAsync(new SessionSwitchModelRequest { Model = modelRef! }, cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        return sessionId;
    }

    /// <summary>
    /// OpenCode applies the rules of a session after those of the agent, and the last match wins. So what the agent's rules say about looking is said again: they
    /// contain what the user has forbidden.
    /// </summary>
    private static PermissionRule[] CreateReadOnlyRules(AgentInfo agent) =>
    [
        DenyAll,
        .. Looking.Select(static action => new PermissionRule { Action = action, Resource = "*", Effect = PermissionEffect.Allow }),
        .. agent.Permissions.SelectMany(static rule => Looking.Where(action => IsAbout(rule, action)).Select(action => rule with { Action = action })),
    ];

    /// <summary>Compares as OpenCode does, where "read *" also means "read". It ignores the case only on Windows, so here only a rule that allows nothing does.</summary>
    private static bool IsAbout(PermissionRule rule, string action) =>
        FileSystemName.MatchesSimpleExpression(rule.Action.EndsWith(" *", StringComparison.Ordinal) ? rule.Action[..^2] : rule.Action, action, ignoreCase: rule.Effect != PermissionEffect.Allow);

    /// <summary>A prompt that waits would run with the new agent or model too.</summary>
    private async Task<bool> IsBusyAsync(SessionClient session, string sessionId, CancellationToken cancellationToken) =>
        (await session.ListInboxAsync(cancellationToken: cancellationToken).ConfigureAwait(false)).Inbox.Count > 0
        || (await client.Sessions.GetActiveAsync(cancellationToken: cancellationToken).ConfigureAwait(false)).Active.ContainsKey(sessionId);

    private static bool IsSamePath(string left, string right)
    {
        static string Plain(string path) => path.Replace('\\', '/').TrimEnd('/');
        // A path of Windows begins with a drive or a share, and Windows ignores the case.
        return string.Equals(Plain(left), Plain(right), right.StartsWith('/') ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>A path of Windows or of another system, because OpenCode can run on another one than this server.</summary>
    [GeneratedRegex(@"^(?:/|\\\\|[A-Za-z]:[\\/])", RegexOptions.ExplicitCapture | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex AbsolutePath();
}
