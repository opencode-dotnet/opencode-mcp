using Microsoft.Extensions.DependencyInjection.Extensions;
using ModelContextProtocol.AspNetCore;
using ModelContextProtocol.Protocol;
using OpenCode.Mcp.Delegation;
using OpenCode.Mcp.Hosting;
using OpenCode.Mcp.Hosting.Models;
using OpenCode.Mcp.ServiceDefaults;
using OpenCode.Mcp.Tools.Bootstrap;

namespace OpenCode.Mcp;

/// <summary>Owns the shared production composition for both MCP transports.</summary>
public static class McpApp
{
    /// <summary>Constructs the launcher and forwards caller replacements to each host's composition.</summary>
    /// <param name="errors">The caller-owned selection diagnostic writer.</param>
    /// <param name="overrideServices">Optional replacements applied after production registrations.</param>
    /// <returns>The launcher, ready to validate arguments and run the selected host.</returns>
    /// <exception cref="ArgumentNullException">The error writer is null.</exception>
    public static McpApplication CreateApplication(TextWriter errors, Action<IServiceCollection>? overrideServices = null) =>
        CreateApplication(errors, overrideServices, Environment.GetEnvironmentVariable);

    internal static McpApplication CreateApplication(
        TextWriter errors, Action<IServiceCollection>? overrideServices, Func<string, string?> environment)
    {
        ArgumentNullException.ThrowIfNull(errors);
        return new McpApplication(new McpHostFactory(overrideServices), errors, environment);
    }

    /// <summary>Configures the selected MCP transport and shared services, applying caller overrides last.</summary>
    /// <param name="builder">The host receiving the production registrations.</param>
    /// <param name="mode">The validated transport selection.</param>
    /// <param name="overrideServices">Optional replacements applied after production registrations.</param>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> is null.</exception>
    /// <exception cref="InvalidOperationException">The product assembly has no informational version.</exception>
    public static void Configure(
        IHostApplicationBuilder builder, McpTransport mode, Action<IServiceCollection>? overrideServices = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Logging.ClearProviders();
        builder.Logging.AddConsole(static options => options.LogToStandardErrorThreshold = LogLevel.Trace);
        builder.AddServiceDefaults();

        var identity = new ProductIdentity();
        builder.Services.AddSingleton(identity);
        var mcp = builder.Services.AddMcpServer(options =>
        {
            options.ServerInfo = new Implementation { Name = identity.Name, Version = identity.Version };
            // Without a version, the MCP C# SDK also answers clients that start with the older handshake. HTTP does not.
            options.ProtocolVersion = mode == McpTransport.Http ? "2026-07-28" : null;
        }).WithTools<BootstrapTools>();

        if (mode == McpTransport.Stdio)
        {
            mcp.WithStdioServerTransport().WithTools<DelegationTools>(DelegationJson.CreateToolOptions());
            builder.Services.AddSingleton<OpenCodeConnection>();
            builder.Services.TryAddSingleton(TimeProvider.System);
        }
        else
        {
            mcp.WithHttpTransport(static options => options.SessionMode = HttpServerSessionMode.Stateless);
        }

        overrideServices?.Invoke(builder.Services);
    }
}
