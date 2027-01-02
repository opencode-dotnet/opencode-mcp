namespace OpenCode.Mcp.Hosting.Models;

/// <summary>What the sessions of this server can do at most. Only the user sets it. The calling model can only make a session stricter.</summary>
public enum SessionPolicy
{
    /// <summary>What the user's OpenCode configuration allows.</summary>
    Inherit,

    /// <summary>OpenCode asks before each command, each change of a file and each web page.</summary>
    Cautious,

    /// <summary>Nothing can be changed.</summary>
    ReadOnly,
}
