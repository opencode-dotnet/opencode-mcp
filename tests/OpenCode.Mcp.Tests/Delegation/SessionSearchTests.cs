using System.Net;
using OpenCode.Mcp.Delegation;
using OpenCode.Sdk;

namespace OpenCode.Mcp.Tests.Delegation;

/// <summary>Checks what a test with a real OpenCode cannot make, or only on another system.</summary>
public sealed class SessionSearchTests
{
    /// <summary>Somebody with thousands of sessions must not read "none" when nobody has looked at the older ones.</summary>
    [Test]
    public async Task FindAsync_Should_Say_That_Older_Sessions_Are_Left()
    {
        using var handler = new EndlessOpenCode();
        using var client = new OpenCodeClient(new OpenCodeClientOptions { Endpoint = new Uri("http://127.0.0.1:1"), HttpHandler = handler });

        var list = await new SessionSearch(client).FindAsync(query: "shop", directory: null, all: false, cursor: null, CancellationToken.None);

        await Assert.That(list.NextCursor).IsNotNull();
        await Assert.That(string.Concat(list.Notes!)).Contains("with only `cursor` set");
    }

    /// <summary>The same directory can be written in many ways, and another one can begin with the same letters.</summary>
    [Test]
    [Arguments(@"C:\repos\shop\cart", "c:/Repos/shop/", true)]
    [Arguments(@"C:\repos\shop-old", @"C:\repos\shop", false)]
    [Arguments(@"C:\repos", @"C:\repos\shop", false)]
    [Arguments("/home/a/shop", "/home/a/shop/", true)]
    [Arguments("/home/a", "/", true)]
    [Arguments(@"\\SERVER\share\shop", "//server/share", true)]
    [Arguments("/home/a/Shop", "/home/a/shop", null)]
    public async Task IsInside_Should_Compare_Directories_And_Not_Text(string directory, string root, bool? expected) =>
        await Assert.That(TaskStart.IsInside(directory, root)).IsEqualTo(expected ?? OperatingSystem.IsMacOS()).Because("only Linux keeps the two cases apart");

    private sealed class EndlessOpenCode : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("""{"data":[],"cursor":{"next":"older"}}""", null, "application/json"),
            RequestMessage = request,
        });
    }
}
