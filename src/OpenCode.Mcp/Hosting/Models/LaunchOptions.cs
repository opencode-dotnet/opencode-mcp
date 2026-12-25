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

    /// <summary>Gets the validated credential for the local HTTP host.</summary>
    public HttpBearerToken? HttpToken { get; init; }
}
