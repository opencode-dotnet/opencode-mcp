using System.Buffers;
using Microsoft.Extensions.Primitives;
using OpenCode.Mcp.Hosting.Models;

namespace OpenCode.Mcp.Hosting;

/// <summary>Validates the local HTTP credential and determines which requests require it.</summary>
internal static class HttpAuthorizationPolicy
{
    internal const string TokenVariable = "OPENCODE_MCP_HTTP_TOKEN";
    private const string MissingToken =
        "HTTP needs a token. Set " + TokenVariable + "=<token> for the server, and let the client send 'Authorization: Bearer <token>'.";
    private const string InvalidToken = TokenVariable + " may have letters, digits and '-._~+/', and '=' at its end.";
    private const string BearerPrefix = "Bearer ";
    private static readonly SearchValues<char> TokenCharacters =
        SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-._~+/");

    /// <summary>Accepts a token that a Bearer header can carry; a refusal never repeats the value.</summary>
    /// <exception cref="InvalidOperationException">The token is missing or a header cannot carry it.</exception>
    internal static HttpBearerToken ResolveToken(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            throw new InvalidOperationException(MissingToken);
        }

        return IsBearerToken(value) ? new HttpBearerToken(value) : throw new InvalidOperationException(InvalidToken);
    }

    internal static bool IsAuthorized(StringValues authorization, HttpBearerToken token) =>
        HasBearerScheme(authorization) && token.Matches(authorization.ToString().AsSpan(BearerPrefix.Length));

    /// <summary>Tells a client with a wrong token apart from one without a token, as RFC 6750 asks.</summary>
    internal static string Challenge(StringValues authorization) =>
        HasBearerScheme(authorization) ? "Bearer error=\"invalid_token\"" : "Bearer";

    internal static bool RequiresAuthorization(PathString path, bool development) =>
        !development || path.Value is not ("/health" or "/alive");

    private static bool HasBearerScheme(StringValues authorization) =>
        authorization.ToString().StartsWith(BearerPrefix, StringComparison.OrdinalIgnoreCase);

    private static bool IsBearerToken(ReadOnlySpan<char> value)
    {
        var unpadded = value.TrimEnd('=');
        return !unpadded.IsEmpty && !unpadded.ContainsAnyExcept(TokenCharacters);
    }
}
