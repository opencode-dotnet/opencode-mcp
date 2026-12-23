using System.Net;
using ModelContextProtocol;
using OpenCode.Mcp.Delegation;
using OpenCode.Sdk;

namespace OpenCode.Mcp.Tests.Delegation;

/// <summary>Checks what a user reads when a directory loads for too long, because no test can make a real OpenCode that slow.</summary>
public sealed class OpenCodeCatalogTests
{
    /// <summary>A correct name can be missing only because OpenCode is not ready, and then "unknown" alone would send the user away.</summary>
    [Test]
    public async Task FindAsync_Should_Say_That_OpenCode_Is_Loading_When_A_Name_Is_Missing()
    {
        using var handler = new LoadingOpenCode();
        using var client = new OpenCodeClient(new OpenCodeClientOptions { Endpoint = new Uri("http://127.0.0.1:1"), HttpHandler = handler });
        var catalog = new OpenCodeCatalog(client, "/shop", TimeProvider.System);

        await Assert.That(() => catalog.FindAsync(agent: null, "p/right", needsAgent: false, CancellationToken.None)).Throws<McpException>().WithMessageContaining("still loading", StringComparison.Ordinal);
    }

    /// <summary>An OpenCode whose plugins do not become active.</summary>
    private sealed class LoadingOpenCode : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"location":{"directory":"/shop"},"data":[]}""", null, "application/json"),
            RequestMessage = request,
        });
    }
}
