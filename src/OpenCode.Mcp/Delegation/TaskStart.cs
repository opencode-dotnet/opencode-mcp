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
    /// <summary>
    /// OpenCode applies them after the rules of the agent, and the last match wins. A subagent gets them too. What is not named here is denied, also a tool that
    /// a later OpenCode brings.
    /// </summary>
    private static readonly PermissionRule[] ReadOnlyRules =
    [
        new() { Action = "*", Resource = "*", Effect = PermissionEffect.Deny },
        new() { Action = "read", Resource = "*", Effect = PermissionEffect.Allow },
        new() { Action = "glob", Resource = "*", Effect = PermissionEffect.Allow },
        new() { Action = "grep", Resource = "*", Effect = PermissionEffect.Allow },
        new() { Action = "question", Resource = "*", Effect = PermissionEffect.Allow },
        new() { Action = "read", Resource = "*.env", Effect = PermissionEffect.Ask },
        new() { Action = "read", Resource = "*.env.*", Effect = PermissionEffect.Ask },
    ];

    /// <summary>Says whether nothing can be changed in a session.</summary>
    public static bool IsReadOnly(SessionInfo session) => session.Permissions?.TakeLast(ReadOnlyRules.Length).SequenceEqual(ReadOnlyRules) is true;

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

        var (agentId, modelRef) = await new OpenCodeCatalog(client, directory, time).FindAsync(agent, model, cancellationToken).ConfigureAwait(false);
        var created = await client.Sessions.CreateSessionAsync(new SessionCreateRequest
        {
            Location = new LocationPublicRef { Directory = directory },
            Metadata = new(mark),
            Agent = agentId is null ? default : new(agentId),
            Model = modelRef is null ? default : new(modelRef),
            Permissions = readOnly ? new(ReadOnlyRules) : default,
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

        var (agentId, modelRef) = await new OpenCodeCatalog(client, info.Location.Directory, time).FindAsync(agent, model, cancellationToken).ConfigureAwait(false);
        if (agentId is not null)
        {
            await session.SwitchAgentAsync(new SessionSwitchAgentRequest { Agent = agentId }, cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        if (modelRef is not null)
        {
            await session.SwitchModelAsync(new SessionSwitchModelRequest { Model = modelRef }, cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        return sessionId;
    }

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
