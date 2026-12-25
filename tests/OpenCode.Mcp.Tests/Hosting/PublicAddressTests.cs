using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NSubstitute;
using OpenCode.Mcp.Hosting;
using OpenCode.Mcp.Hosting.Abstractions;
using OpenCode.Mcp.Hosting.Models;

namespace OpenCode.Mcp.Tests.Hosting;

/// <summary>Checks what changes when clients on other machines can reach the server. Its token opens a shell, so each half-right setting stops the start.</summary>
public sealed class PublicAddressTests
{
    private const string LongToken = "0123456789abcdef0123456789abcdef";

    /// <summary>The person who starts it reads what others can do. In a container the published port can be open too, so the token must be long there without an address.</summary>
    [Test]
    [Arguments(new[] { "--public-url", "https://mcp.example" }, null, false, LongToken, 0, "open for other machines at https://mcp.example/mcp")]
    [Arguments(new[] { "--public-url", "https://mcp.example", "--interaction-mode", "auto" }, "https://other.example", false, LongToken, 0, "OpenCode asks nobody")]
    [Arguments(new[] { "--public-url", "https://mcp.example", "--session-policy", "read-only" }, null, false, LongToken, 0, "can read files through OpenCode")]
    [Arguments(new string[0], "https://mcp.example:8443/", false, LongToken, 0, "https://mcp.example:8443/mcp")]
    [Arguments(new[] { "--public-url", "https://bücher.example" }, null, false, LongToken, 0, "https://xn--bcher-kva.example/mcp")]
    [Arguments(new string[0], null, true, LongToken, 0, "")]
    [Arguments(new string[0], null, false, "short", 0, "")]
    [Arguments(new string[0], null, true, "0123456789abcdef0123456789abcde", 2, "at least 32 characters")]
    [Arguments(new[] { "--public-url", "https://mcp.example" }, null, false, "short", 2, "at least 32 characters")]
    [Arguments(new[] { "--public-url", "http://mcp.example" }, null, false, LongToken, 2, "--public-url needs")]
    [Arguments(new[] { "--public-url", "https://mcp.example/mcp" }, null, false, LongToken, 2, "--public-url needs")]
    [Arguments(new[] { "--public-url", "https://me:hidden@mcp.example" }, null, false, LongToken, 2, "--public-url needs")]
    [Arguments(new string[0], "", false, LongToken, 2, "OPENCODE_MCP_PUBLIC_URL needs")]
    [Arguments(new[] { "--transport", "stdio", "--public-url", "https://mcp.example" }, null, false, LongToken, 2, "needs '--transport http'")]
    public async Task RunAsync_Should_Open_The_Server_Only_With_Clear_Settings(string[] arguments, string? variable, bool isInContainer, string token, int code, string said)
    {
        string? Read(string name) => name switch
        {
            "OPENCODE_MCP_PUBLIC_URL" => variable,
            "OPENCODE_MCP_HTTP_TOKEN" => token,
            "DOTNET_RUNNING_IN_CONTAINER" when isInContainer => "true",
            _ => null,
        };
        var factory = Substitute.For<IMcpHostFactory>();
        var host = Substitute.For<IHost>();
        host.StartAsync(Arg.Any<CancellationToken>()).Returns(static _ => throw new TimeoutException("The host starts here."));
        factory.Create(Arg.Any<LaunchOptions>()).Returns(host);
        await using var errors = new StringWriter();
        var application = new McpApplication(factory, errors, Read);
        var all = arguments.Contains("--transport") ? arguments : ["--transport", "http", .. arguments];

        if (code == 0)
        {
            await Assert.That(() => application.RunAsync(all, CancellationToken.None)).Throws<TimeoutException>();
        }
        else
        {
            await Assert.That(await application.RunAsync(all, CancellationToken.None)).IsEqualTo(code);
        }

        await Assert.That(errors.ToString()).Contains(said).And.DoesNotContain(token).And.DoesNotContain("hidden");
        await Assert.That(errors.ToString().Length == 0).IsEqualTo(said is "");
    }

    /// <summary>An argument that pretends a container would open the server on every address, and the rule for the token would not hold.</summary>
    [Test]
    public async Task Create_Should_Not_Believe_An_Argument_That_It_Runs_In_A_Container()
    {
        var options = TransportSelector.Parse(["--transport", "http", "--urls", "http://0.0.0.0:0", "--DOTNET_RUNNING_IN_CONTAINER", "true"]) with { HttpToken = HttpAuthorizationPolicy.ResolveToken("short") };

        await Assert.That(() => new McpHostFactory().Create(options)).Throws<InvalidOperationException>().WithMessageContaining("loopback host", StringComparison.Ordinal);
    }

    /// <summary>A request that comes through the program in front names the public host. Every other name stays closed, as without an address.</summary>
    [Test]
    [Arguments("mcp.example", "https://mcp.example", HttpStatusCode.Unauthorized)]
    [Arguments("mcp.example", null, HttpStatusCode.Unauthorized)]
    [Arguments("localhost", null, HttpStatusCode.Unauthorized)]
    [Arguments("other.example", null, HttpStatusCode.BadRequest)]
    [Arguments("mcp.example", "http://mcp.example", HttpStatusCode.Forbidden)]
    [Arguments("mcp.example", "https://mcp.example.other", HttpStatusCode.Forbidden)]
    public async Task Create_Should_Accept_The_Public_Host_And_Origin_Only(string host, string? origin, HttpStatusCode expected)
    {
        var options = TransportSelector.Parse(["--transport", "http", "--urls", "http://127.0.0.1:0", "--OTEL_EXPORTER_OTLP_ENDPOINT="]) with
        {
            HttpToken = HttpAuthorizationPolicy.ResolveToken(LongToken),
            PublicUrl = new Uri("https://mcp.example"),
        };
        await using var app = (WebApplication)new McpHostFactory().Create(options);
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        using var sockets = new SocketsHttpHandler { UseProxy = false };
        using var client = new HttpClient(sockets);
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(new Uri(address), "/mcp"));
        request.Headers.Host = host;
        if (origin is not null)
        {
            request.Headers.Add("Origin", origin);
        }

        using var response = await client.SendAsync(request);
        await Assert.That(response.StatusCode).IsEqualTo(expected);
    }
}
