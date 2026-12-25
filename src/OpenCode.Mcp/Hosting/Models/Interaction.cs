namespace OpenCode.Mcp.Hosting.Models;

/// <summary>Who answers each kind of request. Only the user sets it.</summary>
/// <param name="Permissions">Who answers permission requests.</param>
/// <param name="Questions">Who answers questions.</param>
public sealed record Interaction(InteractionMode Permissions, InteractionMode Questions)
{
    /// <summary>Says whether one of the two has a mode.</summary>
    public bool Has(InteractionMode mode) => Permissions == mode || Questions == mode;
}
