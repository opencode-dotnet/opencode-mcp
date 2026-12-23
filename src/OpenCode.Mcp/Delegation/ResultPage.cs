namespace OpenCode.Mcp.Delegation;

/// <summary>Which part of a session <c>result</c> shows.</summary>
/// <param name="Cursor">The turn before this one, or null for the last turn.</param>
/// <param name="Offset">Where in the answer to begin.</param>
internal sealed record ResultPage(string? Cursor, int Offset);
