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

    /// <summary>A script of the model gets OpenCode's API with this, and a session that it makes there has no rules. It is not in <see cref="Cautious"/>, by which older sessions are known.</summary>
    public const string ScriptApi = "opencode_api";

    private static readonly PermissionRule DenyAll = new() { Action = "*", Resource = "*", Effect = PermissionEffect.Deny };

    /// <summary>Says whether nothing can be changed in a session.</summary>
    public static bool IsReadOnly(SessionInfo session) => session.Permissions is { } rules && rules.Contains(DenyAll)
        && rules.SkipWhile(static rule => rule != DenyAll).Skip(1).All(static rule => Looking.Contains(rule.Action, StringComparer.Ordinal));

    /// <summary>Says whether `delegate` has started a session. OpenCode copies our mark into a copy that the user makes of a session, and into its subagents.</summary>
    public static bool IsOurs(SessionInfo session) => session is { Fork: null, ParentId: null, Metadata: { } metadata } && metadata.ContainsKey(Mark);

    /// <summary>Reads what our mark says about a session that `delegate` has started.</summary>
    public static string? ReadMark(SessionInfo session, string name) =>
        IsOurs(session) && session.Metadata![Mark] is { ValueKind: JsonValueKind.Object } mark && mark.TryGetProperty(name, out var value) ? value.GetString() : null;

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

    /// <summary>Creates a session and returns its ID. When a second try brings the same ID, OpenCode returns the session of the first one.</summary>
    public async Task<string> CreateAsync(string? id, string? directory, string? agent, string? model, bool readOnly, string? command, string? isolation, CancellationToken cancellationToken)
    {
        CheckDirectory(directory ?? throw new McpException("[invalid_arguments] Pass `directory` for a new session, or `session_id` for a follow-up."));

        readOnly |= policy == SessionPolicy.ReadOnly;
        if (isolation is not (null or "worktree") || (isolation is not null && readOnly))
        {
            throw new McpException("[invalid_arguments] `isolation` is `worktree` or left out. A session that only looks needs none, so leave it out there.");
        }

        var needsRules = readOnly || policy == SessionPolicy.Cautious || isolation is not null;
        var (agentInfo, modelRef) = await new OpenCodeCatalog(client, directory, time).FindAsync(agent, model, needsRules || command is not null, cancellationToken).ConfigureAwait(false);
        var rules = needsRules ? CreateRules(agentInfo!, readOnly, policy == SessionPolicy.Cautious, old: [], directory) : [];
        await CheckCommandAsync(command, agentInfo, rules, directory, cancellationToken).ConfigureAwait(false);
        await NameOthersAsync(directory, isolation, cancellationToken).ConfigureAwait(false);
        var worktree = isolation is null ? null : await TaskWorktree.CreateAsync(client, policy, directory, cancellationToken).ConfigureAwait(false);
        try
        {
            // What is only in the uncommitted configuration is not there.
            if (worktree is not null)
            {
                var old = await CheckWorktreeAsync(agentInfo!.Id, model, worktree.Directory, worktree.Home, cancellationToken).ConfigureAwait(false);
                rules = CreateRules(agentInfo, readOnly, policy == SessionPolicy.Cautious, old, worktree.Home);
                await CheckCommandAsync(command, agentInfo, rules, worktree.Directory, cancellationToken).ConfigureAwait(false);
            }

            var created = await client.Sessions.CreateSessionAsync(new SessionCreateRequest
            {
                Id = id,
                Location = new LocationPublicRef { Directory = worktree?.Directory ?? directory },
                Metadata = new(worktree is null ? mark : TaskWorktree.AddHome(mark, worktree.Home)),
                Agent = agentInfo is null ? default : new(agentInfo.Id),
                Model = modelRef is null ? default : new(modelRef),
                Permissions = needsRules ? new(rules) : default,
            }, cancellationToken: cancellationToken).ConfigureAwait(false);
            return created.Session.Id;
        }
        catch (Exception failure) when (worktree is not null)
        {
            try
            {
                await worktree.RemoveAsync().ConfigureAwait(false);
            }
            catch (OpenCodeException left)
            {
                throw new McpException($"{failure.Message} The worktree in '{worktree.Directory}' is left, because OpenCode could not remove it: {left.Message}", failure);
            }

            throw failure is OpenCodeApiException { Error: LocationNotFoundError } ? new McpException($"[no_worktree] The last commit has no files in '{directory}', so a worktree would not have it. Ask the user whether to commit them.", failure) : failure;
        }
    }

    /// <summary>Two tasks can get in each other's way in one directory. Only the calling model knows whether they do.</summary>
    private async Task NameOthersAsync(string directory, string? isolation, CancellationToken cancellationToken)
    {
        if (isolation is null && (await client.Sessions.GetActiveAsync(cancellationToken: cancellationToken).ConfigureAwait(false)).Active is { Count: > 0 } active)
        {
            var newest = await client.Sessions.ListSessionsAsync(new SessionListRequest { ParentId = SessionParentFilter.RootOnly, Limit = 50 }, cancellationToken: cancellationToken).ConfigureAwait(false);
            foreach (var other in newest.Sessions.Where(other => active.ContainsKey(other.Id) && IsOurs(other) && !IsReadOnly(other) && IsSamePath(other.Location.Directory, directory)))
            {
                notes.Add($"The session {other.Id} works in this directory too. When both can change the same files, start the next one with `isolation`, or let one wait.");
            }
        }
    }

    /// <summary>Checks that a follow-up asks for nothing that only a new session can have, changes the agent and the model from now on, and returns its ID.</summary>
    public async Task<string> ContinueAsync(string sessionId, string? directory, string? agent, string? model, bool readOnly, string? command, string? isolation, bool restarts, CancellationToken cancellationToken)
    {
        var session = client.Sessions.GetSessionClient(sessionId);
        var info = (await session.GetAsync(cancellationToken: cancellationToken).ConfigureAwait(false)).Session;
        CheckFollowUp(info, directory, readOnly, isolation);
        var home = TaskWorktree.GetHome(info);
        var hasRules = HasRules(info) || TaskWorktree.IsIsolated(info);
        var needsAgent = hasRules || command is not null;
        var (agentInfo, modelRef) = await new OpenCodeCatalog(client, home, time).FindAsync(agent ?? (needsAgent ? info.Agent : null), model, needsAgent, cancellationToken).ConfigureAwait(false);
        var changesAgent = agentInfo is not null && agentInfo.Id != info.Agent;
        var changesModel = modelRef is not null && modelRef != info.Model;
        if (changesAgent && IsReadOnly(info))
        {
            throw new McpException($"[invalid_arguments] This session only looks, by the rules of the agent '{info.Agent}', so it keeps that agent. Leave `agent` out, or start a new session.");
        }

        // The rules of the session overrule those of the agent, so they must hold what the user has forbidden since then, and what a new agent forbids.
        // OpenCode reads them at each request, also in the middle of a turn.
        var old = TaskWorktree.IsIsolated(info) ? await CheckWorktreeAsync(agentInfo!.Id, model: null, info.Location.Directory, home, cancellationToken).ConfigureAwait(false) : [];
        var rules = hasRules ? CreateRules(agentInfo!, IsReadOnly(info), HasRules(info), old, home) : null;
        var changesRules = rules is not null && !rules.SequenceEqual(info.Permissions!);
        await CheckCommandAsync(command, agentInfo, rules ?? info.Permissions, info.Location.Directory, cancellationToken).ConfigureAwait(false);
        if ((changesAgent || changesModel || changesRules || command is not null) && await IsBusyAsync(session, sessionId, restarts, cancellationToken).ConfigureAwait(false))
        {
            throw new McpException("[session_busy] A turn is running or a prompt waits, and a command, another agent or model, or changed permissions must not meet it. Call `wait` first. Only when no prompt waits and the user wants to stop the turn: `when_busy`: `restart`.");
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

    /// <summary>Refuses a worktree in which the agent, the model or a denial of the user's directory is missing, and returns the denials for the old place.</summary>
    private async Task<PermissionRule[]> CheckWorktreeAsync(string agent, string? model, string directory, string home, CancellationToken cancellationToken)
    {
        await new OpenCodeCatalog(client, directory, time).FindAsync(agent, model, needsAgent: true, cancellationToken).ConfigureAwait(false);
        return await TaskWorktree.CheckAsync(client, time, directory, home, cancellationToken).ConfigureAwait(false);
    }

    private async Task<IEnumerable<ConfigInfoPolicies>> ReadPoliciesAsync(string directory, CancellationToken cancellationToken) =>
        (await client.Config.GetConfigAsync(new ConfigRequest { Location = new LocationSelector { Directory = directory } }, cancellationToken: cancellationToken).ConfigureAwait(false)).Config
            .OfType<ConfigDocument>().SelectMany(static document => document.Info.Policies ?? []);

    /// <summary>Runs one of the user's commands. It can bring an agent and a model of its own, and OpenCode does not say so before. Then they work instead of those of the call.</summary>
    public async Task<SessionInfo> RunCommandAsync(SessionClient session, string command, string text, CancellationToken cancellationToken)
    {
        var before = (await session.GetAsync(cancellationToken: cancellationToken).ConfigureAwait(false)).Session;
        await session.RunCommandAsync(new SessionCommandRequest { Name = command, Text = text }, cancellationToken: cancellationToken).ConfigureAwait(false);
        var after = (await session.GetAsync(cancellationToken: cancellationToken).ConfigureAwait(false)).Session;
        if ((before.Agent is not null && after.Agent != before.Agent) || (before.Model is not null && after.Model != before.Model))
        {
            notes.Add($"The agent or the model of the session has changed with the command. From now on it uses the agent '{after.Agent}' and the model '{(after.Model is { } model ? OpenCodeCatalog.Name(model) : "")}'.");
        }

        return after;
    }

    /// <summary>A command can have shell parts, and OpenCode runs them without asking, with the text of the calling model in them. So the session must be allowed to run everything already.</summary>
    private async Task CheckCommandAsync(string? command, AgentInfo? agent, IReadOnlyList<PermissionRule>? rules, string directory, CancellationToken cancellationToken)
    {
        if (command is null)
        {
            return;
        }

        var commands = await new OpenCodeCatalog(client, directory, time).ListCommandsAsync(cancellationToken).ConfigureAwait(false);
        var found = commands.FirstOrDefault(item => item.Name == command)
            ?? throw new McpException($"[unknown_command] OpenCode lists no command '{command}' here, only: {string.Join(", ", commands.Select(static item => item.Name))}.");
        // OpenCode's own goal has no shell parts, and each of its turns asks as always. A goal of the user takes its place in the list and has another description.
        if (found is { Name: "goal", Description: "keep working until an objective is met [pause|resume|clear]" })
        {
            return;
        }

        // A denial counts in any spelling, because the directory does not always say on which system OpenCode runs.
        var last = agent!.Permissions.Concat(rules ?? []).LastOrDefault(rule => rule.Effect == PermissionEffect.Allow ? rule.Resource == "*" && IsAbout(rule, "shell", IsOnWindows(directory)) : IsAbout(rule, "shell", ignoresCase: true));
        // The policies of the configuration count before all rules.
        if (last?.Effect != PermissionEffect.Allow || (await ReadPoliciesAsync(directory, cancellationToken).ConfigureAwait(false)).Any(static policy => policy.Effect != ConfigInfoPoliciesEffect.Allow
            && (policy.Action == ConfigInfoPoliciesAction.ToolUse || policy.Action == ConfigInfoPoliciesAction.ExperimentalToolAuto) && !OtherTool().IsMatch(policy.Resource)))
        {
            throw new McpException($"[command_not_allowed] A command can run a shell without asking, so it needs a session that may run every shell command. This one may not. Tell the user, who can look at `/{command}` and its arguments and then run it in OpenCode.");
        }
    }

    /// <summary>Refuses what only a new session can have, and a session without the policy of the user.</summary>
    private void CheckFollowUp(SessionInfo info, string? directory, bool readOnly, string? isolation)
    {
        if (isolation is not null && !TaskWorktree.IsIsolated(info))
        {
            throw new McpException("[invalid_arguments] A session cannot move into a worktree. For a new session leave `session_id` out, and pass `directory` and `isolation`.");
        }

        // Models often repeat what is true already.
        if (directory is not null && !IsSamePath(directory, info.Location.Directory) && !IsSamePath(directory, TaskWorktree.GetHome(info)))
        {
            throw new McpException($"[invalid_arguments] The session works in '{info.Location.Directory}'. Leave `directory` out, or leave `session_id` out for a new session.");
        }

        if (readOnly && !IsReadOnly(info))
        {
            throw new McpException("[invalid_arguments] This session can change files, and `read_only` works only for a new one. Leave `session_id` out.");
        }

        if (!HasPolicy(info, policy))
        {
            throw new McpException("[policy_not_applicable] This session does not have the policy that the user has set for this server. For a new session leave `session_id` out and pass `directory`, or tell the user to go on in OpenCode.");
        }
    }

    /// <summary>
    /// OpenCode applies the rules of a session after those of the agent, and the last match wins. So what the agent's rules say about the same actions is said again: they
    /// contain what the user has forbidden. In a cautious session what they allow is asked.
    /// </summary>
    private static PermissionRule[] CreateRules(AgentInfo agent, bool isReadOnly, bool isCautious, PermissionRule[] old, string directory) =>
        (isReadOnly, isCautious) switch
        {
            (true, _) => [DenyAll, .. ForAll(PermissionEffect.Allow, Looking), .. Repeat(agent.Permissions, Looking, directory)],
            (_, true) => [.. Cautious, .. ForAll(PermissionEffect.Deny, ScriptApi), .. ForAll(PermissionEffect.Ask, "webfetch"), .. Repeat(agent.Permissions, [.. Changing, "webfetch"], directory).Select(static rule => rule.Effect == PermissionEffect.Allow ? rule with { Effect = PermissionEffect.Ask } : rule), .. old],
            _ => old,
        };

    /// <summary>Makes one rule for each action, whatever it is about.</summary>
    public static IEnumerable<PermissionRule> ForAll(PermissionEffect effect, params string[] actions) =>
        actions.Select(action => new PermissionRule { Action = action, Resource = "*", Effect = effect });

    /// <summary>Says again what the rules say about some actions, each action by its own name.</summary>
    public static IEnumerable<PermissionRule> Repeat(IReadOnlyList<PermissionRule> rules, string[] actions, string directory) =>
        rules.SelectMany(rule => actions.Where(action => IsAbout(rule, action, IsOnWindows(directory))).Select(action => rule with { Action = action }));

    /// <summary>Says whether `delegate` has started a session with rules of its own, for a cautious one or for one that only looks.</summary>
    private static bool HasRules(SessionInfo session) => IsOurs(session) && (IsReadOnly(session) || session.Permissions?.Take(Cautious.Length).SequenceEqual(Cautious) is true);

    /// <summary>Compares as OpenCode does, where "read *" also means "read". It ignores the case only when it runs on Windows, and there a directory begins with a drive or a share.</summary>
    private static bool IsAbout(PermissionRule rule, string action, bool ignoresCase) =>
        FileSystemName.MatchesSimpleExpression(rule.Action.EndsWith(" *", StringComparison.Ordinal) ? rule.Action[..^2] : rule.Action, action, ignoresCase);

    /// <summary>A prompt that waits would run with the new agent or model too. A turn, and a report that a subagent leaves for it, do not count when the turn is stopped first.</summary>
    private async Task<bool> IsBusyAsync(SessionClient session, string sessionId, bool restarts, CancellationToken cancellationToken) =>
        (await session.ListInboxAsync(cancellationToken: cancellationToken).ConfigureAwait(false)).Inbox.Any(item => !restarts || item is not SessionInboxSynthetic)
        || (!restarts && (await client.Sessions.GetActiveAsync(cancellationToken: cancellationToken).ConfigureAwait(false)).Active.ContainsKey(sessionId));

    private static bool IsSamePath(string left, string right) => IsInside(left, right) && IsInside(right, left);

    /// <summary>A policy names the tool and what it gets, for example "webfetch:*". Everything that could be about the shell is no other tool.</summary>
    [GeneratedRegex(@"^(?!shell:)[\w-]+:", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex OtherTool();

    /// <summary>A path of Windows or of another system, because OpenCode can run on another one than this server.</summary>
    [GeneratedRegex(@"^(?:/|\\\\|[A-Za-z]:[\\/])", RegexOptions.ExplicitCapture | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex AbsolutePath();
}
