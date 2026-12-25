using Aspire.Hosting.Dotnet;

namespace OpenCode.Mcp.AppHost;

/// <summary>Declares the product's local development resource.</summary>
public static class AppHostComposition
{
    internal const string Token = "mcp-http-token";

    /// <summary>Connects the real HTTP product to its discovered endpoint and readiness check.</summary>
    /// <param name="builder">The distributed application receiving the product resource.</param>
    /// <param name="keepsToken">Keeps the token in the home of the user, for the next start.</param>
    /// <returns>The server.</returns>
    /// <exception cref="ArgumentNullException">The builder is null.</exception>
    public static IResourceBuilder<DotnetProjectResource> Configure(IDistributedApplicationBuilder builder, bool keepsToken)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var token = builder.AddParameter(Token,
            new GenerateParameterDefault { MinLength = 32, Special = false }, secret: true, persist: keepsToken);
        var server = builder.AddDotnetProject("mcp", "../OpenCode.Mcp/OpenCode.Mcp.csproj", static options => options.ExcludeLaunchProfile = true)
            .WithArgs("--transport", "http")
            .WithHttpEndpoint(name: "http", isProxied: false)
            .WithEndpoint("http", static endpoint => endpoint.TargetHost = "127.0.0.1")
            .WithEnvironment("ASPNETCORE_ENVIRONMENT", "Development")
            .WithEnvironment("OPENCODE_MCP_HTTP_TOKEN", token)
            .DisableForwardedHeaders()
            .WithHttpHealthCheck("/health", endpointName: "http");

        return server.WithEnvironment("ASPNETCORE_URLS", ReferenceExpression.Create(
            $"http://127.0.0.1:{server.GetEndpoint("http").Property(EndpointProperty.TargetPort)}"));
    }
}
