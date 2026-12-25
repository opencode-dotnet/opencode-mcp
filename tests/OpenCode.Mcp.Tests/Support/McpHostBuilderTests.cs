using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace OpenCode.Mcp.Tests.Support;

public sealed class McpHostBuilderTests
{
    [Test]
    public async Task Build_Should_Use_Product_Application_Name_With_Default_Providers_Disabled()
    {
        var builder = new McpHostBuilder().Build();
        using var services = builder.Services.BuildServiceProvider();

        await Assert.That(builder.Environment.ApplicationName).IsEqualTo("OpenCode.Mcp");
        await Assert.That(services.GetServices<ILoggerProvider>()).IsEmpty();
    }
}
