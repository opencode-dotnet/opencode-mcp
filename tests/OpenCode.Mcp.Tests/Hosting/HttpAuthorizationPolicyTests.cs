using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;
using OpenCode.Mcp.Hosting;

namespace OpenCode.Mcp.Tests.Hosting;

/// <summary>Checks which tokens the server accepts and which requests need one.</summary>
public sealed class HttpAuthorizationPolicyTests
{
    internal const string MissingToken = "HTTP needs a token. Set OPENCODE_MCP_HTTP_TOKEN=<token> for the server, "
        + "and let the client send 'Authorization: Bearer <token>'.";
    internal const string InvalidToken = "OPENCODE_MCP_HTTP_TOKEN may have letters, digits and '-._~+/', and '=' at its end.";

    /// <summary>The refusal says what to set and what the client must send.</summary>
    [Test]
    [Arguments(null)]
    [Arguments("")]
    public async Task ResolveToken_Should_Explain_The_Setting_When_The_Token_Is_Missing(string? value) =>
        await Assert.That(() => HttpAuthorizationPolicy.ResolveToken(value))
            .ThrowsExactly<InvalidOperationException>().WithMessage(MissingToken, StringComparison.Ordinal);

    /// <summary>A header cannot carry these tokens; the refusal does not repeat them.</summary>
    [Test]
    [Arguments(" t")]
    [Arguments("t\n")]
    [Arguments("a b")]
    [Arguments("tä")]
    [Arguments("t=a")]
    [Arguments("=")]
    public async Task ResolveToken_Should_Refuse_Without_The_Value_When_A_Header_Cannot_Carry_The_Token(string value) =>
        await Assert.That(() => HttpAuthorizationPolicy.ResolveToken(value))
            .ThrowsExactly<InvalidOperationException>().WithMessage(InvalidToken, StringComparison.Ordinal);

    /// <summary>Only one header with exactly the token opens the server; the scheme's case does not matter.</summary>
    [Test]
    [Arguments(new[] { "Bearer A-z0.9_~+/==" }, true)]
    [Arguments(new[] { "bearer A-z0.9_~+/==" }, true)]
    [Arguments(new[] { "Bearer A-z0.9_~+/=" }, false)]
    [Arguments(new[] { "Bearer a-z0.9_~+/==" }, false)]
    [Arguments(new[] { "Bearer  A-z0.9_~+/==" }, false)]
    [Arguments(new[] { "Bearer " }, false)]
    [Arguments(new[] { "Bearer" }, false)]
    [Arguments(new[] { "Basic A-z0.9_~+/==" }, false)]
    [Arguments(new[] { "Bearer A-z0.9_~+/==", "Bearer A-z0.9_~+/==" }, false)]
    [Arguments(new string[0], false)]
    public async Task IsAuthorized_Should_Accept_Only_One_Exact_Bearer_Token(string[] headers, bool expected) =>
        await Assert.That(HttpAuthorizationPolicy.IsAuthorized(new StringValues(headers), HttpAuthorizationPolicy.ResolveToken("A-z0.9_~+/==")))
            .IsEqualTo(expected);

    /// <summary>Only the two exact health paths are open, and only in Development.</summary>
    [Test]
    [Arguments("/health", true, false)]
    [Arguments("/alive", true, false)]
    [Arguments("/health", false, true)]
    [Arguments("/health/", true, true)]
    [Arguments("/mcp", true, true)]
    [Arguments("/", true, true)]
    public async Task RequiresAuthorization_Should_Exempt_Only_The_Development_Health_Paths(string path, bool development, bool expected) =>
        await Assert.That(HttpAuthorizationPolicy.RequiresAuthorization(new PathString(path), development)).IsEqualTo(expected);

    /// <summary>A token object in a log line or an exception shows no part of the token.</summary>
    [Test]
    public async Task ToString_Should_Not_Show_The_Token() =>
        await Assert.That(HttpAuthorizationPolicy.ResolveToken("secret").ToString()).IsEqualTo("HttpBearerToken");
}
