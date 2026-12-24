using System.IO.Enumeration;
using System.Text.Json;
using System.Text.RegularExpressions;
using ModelContextProtocol;
using OpenCode.Mcp.Hosting.Models;
using OpenCode.Sdk;
using OpenCode.Sdk.Models;

namespace OpenCode.Mcp.Delegation;

/// <summary>Prepares the session for a task: a new one, or one that goes on.</summary>
/// <param name="client">The client of the session's OpenCode.</param>
/// <param name="policy">What the session can do at most.</param>
/// <param name="mark">Marks what this server has started, for the metadata.</param>
/// <param name="time">Measures the waiting.</param>
/// <param name="notes">Gets a sentence for what the calling model must know.</param>
internal sealed partial class TaskStart(OpenCodeClient client, SessionPolicy policy, IReadOnlyDictionary<string, JsonElement> mark, TimeProvider time, ICollection<string> notes)
{
    /// <summary>The name of our mark in the metadata of a session or a prompt.</summary>
    public const string Mark = "opencode_mcp";

    /// <summary>All that a session which only looks can do. What is not named here is denied, also a tool that a later OpenCode brings.</summary>
    private static readonly string[] Looking = ["read", "glob", "grep", "question"];

    /// <summary>What a cautious session asks for.</summary>
    private static readonly string[] Changing = ["shell", "edit"];

    /// <summary>Begins the rules of a cautious session. The denied tools let something else work or write files, and OpenCode asks nobody for them.</summary>
    private static readonly PermissionRule[] Cautious =
        [.. ForAll(PermissionEffect.Deny, "opencode_session_prompt", "opencode_worktree_create", "automation_create", "automation_update", "automation_resume"), .. ForAll(PermissionEffect.Ask, Changing)];

    private static readonly PermissionRule DenyAll = new() { Action = "*", Resource = "*", Effect = PermissionEffect.Deny };

    /// <summary>Says whether nothing can be changed in a session.</summary>
    public static bool IsReadOnly(SessionInfo session) => session.Permissions is { } rules && rules.Contains(DenyAll)
        && rules.SkipWhile(static rule => rule != DenyAll).Skip(1).All(static rule => Looking.Contains(rule.Action, StringComparer.Ordinal));

    /// <summary>Says whether `delegate` has started a session. OpenCode copies our mark into a copy that the user makes of a session, and into its subagents.</summary>
    public static bool IsOurs(SessionInfo session) => session is { Fork: null, ParentId: null, Metadata: { } metadata } && metadata.ContainsKey(Mark);

    /// <summary>Refuses a path that only this server's own directory would give a meaning.</summary>
    public static void CheckDirectory(string directory)
    {
        if (!AbsolutePath().IsMatch(directory))
        {
            throw new McpException($"[invalid_arguments] `directory` must be an absolute path, not '{directory}'.");
        }
    }

    /// <summary>Says whether a session has the user's own policy or a stricter one.</summary>
    public static bool HasPolicy(SessionInfo session, SessionPolicy policy) => policy == SessionPolicy.Inherit || (HasRules(session) && (policy == SessionPolicy.Cautious || IsReadOnly(session)));

    /// <summary>A path of Windows begins with a drive or a share.</summary>
    private static bool IsOnWindows(string path) => !path.StartsWith('/') || path.StartsWith("//", StringComparison.Ordinal);

    /// <summary>Says whether a directory is another one or below it, however the two are written.</summary>
    public static bool IsInside(string directory, string root)
    {
        static string Plain(string path) => path.Replace('\\', '/').TrimEnd('/') + "/";
        // Windows and macOS ignore the case.
        return Plain(directory).StartsWith(Plain(root), !IsOnWindows(root) && !OperatingSystem.IsMacOS() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Creates a session and returns its ID.</summary>
    public async Task<string> CreateAsync(string? directory, string? agent, string? model, bool readOnly, CancellationToken cancellationToken)
    {
        CheckDirectory(directory ?? throw new McpException("[invalid_arguments] Pass `directory` for a new session, or `session_id` for a follow-up."));

        readOnly |= policy == SessionPolicy.ReadOnly;
        var hasRules = readOnly || policy == SessionPolicy.Cautious;
        var (agentInfo, modelRef) = await new OpenCodeCatalog(client, directory, time).FindAsync(agent, model, needsAgent: hasRules, cancellationToken).ConfigureAwait(false);
        var created = await client.Sessions.CreateSessionAsync(new SessionCreateRequest
        {
            Location = new LocationPublicRef { Directory = directory },
            Metadata = new(mark),
            Agent = agentInfo is null ? default : new(agentInfo.Id),
            Model = modelRef is null ? default : new(modelRef),
            Permissions = hasRules && agentInfo is not null ? new(CreateRules(agentInfo, readOnly, directory)) : default,
        }, cancellationToken: cancellationToken).ConfigureAwait(false);
        return created.Session.Id;
    }

    /// <summary>Checks that a follow-up asks for nothing that only a new session can have, changes the agent and the model from now on, and returns its ID.</summary>
    public async Task<string> ContinueAsync(string sessionId, string? directory, string? agent, string? model, bool readOnly, bool restarts, CancellationToken cancellationToken)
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

        var hasRules = HasRules(info);
        if (!HasPolicy(info, policy))
        {
            throw new McpException("[policy_not_applicable] This session does not have the policy that the user has set for this server. For a new session leave `session_id` out and pass `directory`, or tell the user to go on in OpenCode.");
        }

        var (agentInfo, modelRef) = await new OpenCodeCatalog(client, info.Location.Directory, time).FindAsync(agent ?? (hasRules ? info.Agent : null), model, needsAgent: hasRules, cancellationToken).ConfigureAwait(false);
        var changesAgent = agentInfo is not null && agentInfo.Id != info.Agent;
        var changesModel = modelRef is not null && modelRef != info.Model;
        if (changesAgent && IsReadOnly(info))
        {
            throw new McpException($"[invalid_arguments] This session only looks, by the rules of the agent '{info.Agent}', so it keeps that agent. Leave `agent` out, or start a new session.");
        }

        // The rules of the session overrule those of the agent, so they must hold what the user has forbidden since then, and what a new agent forbids.
        // OpenCode reads them at each request, also in the middle of a turn.
        var rules = hasRules ? CreateRules(agentInfo!, IsReadOnly(info), info.Location.Directory) : null;
        var changesRules = rules is not null && !rules.SequenceEqual(info.Permissions!);
        if ((changesAgent || changesModel || changesRules) && await IsBusyAsync(session, sessionId, restarts, cancellationToken).ConfigureAwait(false))
        {
            throw new McpException("[session_busy] The session is working, and another agent, another model or changed permissions would take over the running task. Call `wait` first.");
        }

        // What comes next can meet the end of the old turn. OpenCode keeps it for the new one.
        if (restarts && (await session.InterruptAsync(cancellationToken: cancellationToken).ConfigureAwait(false)).Interrupt.Interrupted)
        {
            notes.Add(IsOurs(info) ? "The running turn was stopped." : "The running turn was stopped. The session is the user's own, not one that `delegate` has started.");
        }

        if (changesRules)
        {
            await session.UpdateAsync(new SessionUpdateRequest { Permissions = new(rules!) }, cancellationToken: cancellationToken).ConfigureAwait(false);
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
    /// OpenCode applies the rules of a session after those of the agent, and the last match wins. So what the agent's rules say about the same actions is said again: they
    /// contain what the user has forbidden. In a cautious session what they allow is asked.
    /// </summary>
    private static PermissionRule[] CreateRules(AgentInfo agent, bool isReadOnly, string directory) => isReadOnly
        ? [DenyAll, .. ForAll(PermissionEffect.Allow, Looking), .. Repeat(agent, Looking, directory)]
        : [.. Cautious, .. Repeat(agent, Changing, directory).Select(static rule => rule.Effect == PermissionEffect.Allow ? rule with { Effect = PermissionEffect.Ask } : rule)];

    private static IEnumerable<PermissionRule> ForAll(PermissionEffect effect, params string[] actions) =>
        actions.Select(action => new PermissionRule { Action = action, Resource = "*", Effect = effect });

    private static IEnumerable<PermissionRule> Repeat(AgentInfo agent, string[] actions, string directory) =>
        agent.Permissions.SelectMany(rule => actions.Where(action => IsAbout(rule, action, directory)).Select(action => rule with { Action = action }));

    /// <summary>Says whether `delegate` has started a session with rules of its own, for a cautious one or for one that only looks.</summary>
    private static bool HasRules(SessionInfo session) => IsOurs(session) && (IsReadOnly(session) || session.Permissions?.Take(Cautious.Length).SequenceEqual(Cautious) is true);

    /// <summary>Compares as OpenCode does, where "read *" also means "read". It ignores the case only when it runs on Windows, and there a directory begins with a drive or a share.</summary>
    private static bool IsAbout(PermissionRule rule, string action, string directory) =>
        FileSystemName.MatchesSimpleExpression(rule.Action.EndsWith(" *", StringComparison.Ordinal) ? rule.Action[..^2] : rule.Action, action, ignoreCase: IsOnWindows(directory));

    /// <summary>A prompt that waits would run with the new agent or model too. A turn does not count when it is stopped first.</summary>
    private async Task<bool> IsBusyAsync(SessionClient session, string sessionId, bool restarts, CancellationToken cancellationToken) =>
        (await session.ListInboxAsync(cancellationToken: cancellationToken).ConfigureAwait(false)).Inbox.Count > 0
        || (!restarts && (await client.Sessions.GetActiveAsync(cancellationToken: cancellationToken).ConfigureAwait(false)).Active.ContainsKey(sessionId));

    private static bool IsSamePath(string left, string right) => IsInside(left, right) && IsInside(right, left);

    /// <summary>A path of Windows or of another system, because OpenCode can run on another one than this server.</summary>
    [GeneratedRegex(@"^(?:/|\\\\|[A-Za-z]:[\\/])", RegexOptions.ExplicitCapture | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex AbsolutePath();
}
