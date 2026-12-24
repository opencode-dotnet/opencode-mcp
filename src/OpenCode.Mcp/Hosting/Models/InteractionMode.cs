namespace OpenCode.Mcp.Hosting.Models;

/// <summary>Who answers OpenCode's permission requests and questions. Only the user sets it, never the calling model.</summary>
public enum InteractionMode
{
    /// <summary>The user, in dialogs of the MCP client.</summary>
    AskUser,

    /// <summary>The agent that calls this server, with <c>reply</c>.</summary>
    Orchestrator,

    /// <summary>Nobody. What the user has not forbidden is approved once, and questions are cancelled.</summary>
    Auto,
}
