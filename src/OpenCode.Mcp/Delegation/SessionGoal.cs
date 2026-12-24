using System.Text.Json.Serialization;

namespace OpenCode.Mcp.Delegation;

/// <summary>What a session works towards, over as many turns as it needs.</summary>
/// <param name="Status"><c>active</c>, <c>paused</c> or <c>complete</c>.</param>
/// <param name="Reason">Why it is met or paused, or what is still missing.</param>
internal sealed record SessionGoal([property: JsonPropertyName("status")] string Status, [property: JsonPropertyName("reason")] string? Reason);
