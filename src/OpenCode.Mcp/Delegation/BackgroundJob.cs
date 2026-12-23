namespace OpenCode.Mcp.Delegation;

/// <summary>Work that goes on after the turn that started it.</summary>
/// <param name="Kind">What it is, for example <c>shell</c> or <c>subagent</c>.</param>
/// <param name="Title">What it does.</param>
/// <param name="RunningSeconds">How long it works already.</param>
internal sealed record BackgroundJob(string Kind, string? Title, long? RunningSeconds);
