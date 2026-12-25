using OpenCode.Mcp.Hosting;

namespace OpenCode.Mcp.Tests.Hosting;

/// <summary>Checks which OpenCode the server uses. A wrong setting stops the start, and nothing is guessed.</summary>
public sealed class OpenCodeAddressPolicyTests
{
    /// <summary>A password must not travel unencrypted to another machine, and a setting that is ignored would be believed.</summary>
    [Test]
    [Arguments(null, null, null, null)]
    [Arguments(null, "https://box.example:4096", "secret", "https://box.example:4096/")]
    [Arguments("http://127.0.0.1:4096", "https://box.example", null, "http://127.0.0.1:4096/")]
    [Arguments("http://LOCALHOST:4096/", null, "secret", "http://localhost:4096/")]
    [Arguments("http://[::1]:4096", null, null, "http://[::1]:4096/")]
    [Arguments("http://box.example:4096", null, null, "--opencode-url needs")]
    [Arguments("http://127.0.0.1.example", null, null, "--opencode-url needs")]
    [Arguments("http://[::ffff:127.0.0.1]:4096", null, null, "--opencode-url needs")]
    [Arguments("https://me:secret@box.example", null, null, "--opencode-url needs")]
    [Arguments("https://box.example/api", null, null, "--opencode-url needs")]
    [Arguments("https://box.example?x=secret", null, null, "--opencode-url needs")]
    [Arguments("box.example:4096", null, null, "--opencode-url needs")]
    [Arguments("", "https://box.example", null, "--opencode-url needs")]
    [Arguments(null, "", null, "OPENCODE_MCP_URL needs")]
    [Arguments(null, null, "secret", "OPENCODE_MCP_PASSWORD belongs to an address")]
    [Arguments(null, "https://box.example", "", "OPENCODE_MCP_PASSWORD is empty")]
    public async Task Resolve_Should_Accept_Only_A_Clear_Address(string? option, string? variable, string? password, string? expected)
    {
        string? Read(string name) => name switch { "OPENCODE_MCP_URL" => variable, "OPENCODE_MCP_PASSWORD" => password, _ => null };
        if (expected?.Contains(' ', StringComparison.Ordinal) is true)
        {
            var error = await Assert.That(() => OpenCodeAddressPolicy.Resolve(option, Read)).Throws<InvalidOperationException>();
            await Assert.That(error!.Message).StartsWith(expected).And.DoesNotContain("secret");
            return;
        }

        var address = OpenCodeAddressPolicy.Resolve(option, Read);
        await Assert.That(address?.Endpoint.ToString()).IsEqualTo(expected);
        await Assert.That(address?.Password).IsEqualTo(expected is null ? null : password);
    }
}
