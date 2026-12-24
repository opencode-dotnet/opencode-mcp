namespace OpenCode.Mcp.Delegation;

/// <summary>The inputs of <c>delegate</c> that say what to do. Two calls with the same ones are the same task. How long to wait is not among them.</summary>
internal sealed record DelegateCall(string Prompt, string? Directory, string? SessionId, string? Agent, string? Model, bool ReadOnly, string? Command, string? Isolation, string WhenBusy);
