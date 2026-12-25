namespace OpenCode.Mcp.Hosting.Models;

/// <summary>The one OpenCode that the user has named.</summary>
/// <param name="endpoint">Its address.</param>
/// <param name="password">Its password, or null when it has none.</param>
public sealed class OpenCodeAddress(Uri endpoint, string? password)
{
    /// <summary>Gets its address.</summary>
    public Uri Endpoint => endpoint;

    /// <summary>Gets its password, or null when it has none.</summary>
    internal string? Password => password;

    /// <summary>Gets the folder of the user's machine that this OpenCode has as `/projects`, or null when both see the same paths.</summary>
    internal string? Projects { get; init; }
}
