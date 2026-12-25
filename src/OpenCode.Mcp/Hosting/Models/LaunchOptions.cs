namespace OpenCode.Mcp.Hosting.Models;

/// <summary>Carries the selected protocol channel and the arguments left for host configuration.</summary>
/// <param name="Transport">The protocol channel for this launch.</param>
/// <param name="HostArguments">The host arguments in their original order.</param>
public sealed record LaunchOptions(McpTransport Transport, IReadOnlyList<string> HostArguments)
{
    /// <summary>Gets who answers OpenCode.</summary>
    public Interaction Interaction { get; init; } = new(InteractionMode.AskUser, InteractionMode.AskUser);

    /// <summary>Gets what the sessions can do at most.</summary>
    public SessionPolicy SessionPolicy { get; init; }

    /// <summary>Gets the value of `--opencode-url`, or null.</summary>
    public string? NamedOpenCode { get; init; }

    /// <summary>Gets the OpenCode that the user has named. Without one the server finds or starts one.</summary>
    public OpenCodeAddress? OpenCode { get; init; }

    /// <summary>Gets the value of `--public-url`, or null.</summary>
    public string? NamedPublicAddress { get; init; }

    /// <summary>Gets the address for clients on other machines, or null.</summary>
    public Uri? PublicUrl { get; init; }

    /// <summary>Gets whether the server runs in a container. Only the environment says it, because an argument could pretend it.</summary>
    public bool IsInContainer { get; init; }

    /// <summary>Gets the validated credential for the local HTTP host.</summary>
    public HttpBearerToken? HttpToken { get; init; }
}
