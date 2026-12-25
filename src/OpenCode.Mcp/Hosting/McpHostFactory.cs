using OpenCode.Mcp.Hosting.Abstractions;
using OpenCode.Mcp.Hosting.Models;
using OpenCode.Mcp.ServiceDefaults;

namespace OpenCode.Mcp.Hosting;

/// <summary>Builds the production hosts and their transport boundaries.</summary>
public sealed class McpHostFactory : IMcpHostFactory
{
    private readonly Action<IServiceCollection>? _overrideServices;

    /// <summary>Creates the production host adapter.</summary>
    /// <param name="overrideServices">Optional replacements applied after production host registrations.</param>
    public McpHostFactory(Action<IServiceCollection>? overrideServices = null) => _overrideServices = overrideServices;

    /// <summary>Creates the selected production host without starting it.</summary>
    /// <param name="options">The validated transport and remaining host arguments.</param>
    /// <returns>An unstarted host whose caller owns execution and disposal.</returns>
    /// <exception cref="ArgumentNullException">The options are null.</exception>
    /// <exception cref="ArgumentException">HTTP launch options have no credential.</exception>
    /// <exception cref="InvalidOperationException">HTTP configuration violates the local endpoint boundary.</exception>
    public IHost Create(LaunchOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.Transport == McpTransport.Stdio)
        {
            var host = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
            {
                Args = [.. options.HostArguments],
                ContentRootPath = AppContext.BaseDirectory,
            });
            McpApp.Configure(host, McpTransport.Stdio, _overrideServices, options.Interaction, options.SessionPolicy, options.OpenCode);
            return host.Build();
        }

        var token = options.HttpToken ?? throw new ArgumentException("HTTP launch options need a Bearer token.", nameof(options));
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
        {
            Args = [.. options.HostArguments],
            ContentRootPath = AppContext.BaseDirectory,
        });
        var addresses = HttpEndpointPolicy.ResolveUrls(builder.Configuration, options.IsInContainer);
        builder.WebHost.UseUrls(string.Join(';', addresses.Select(static address => address.GetLeftPart(UriPartial.Authority))));
        builder.WebHost.ConfigureKestrel(kestrel => kestrel.Configure(builder.Configuration.GetSection("Kestrel"), reloadOnChange: false));
        builder.Services.AddHostFiltering(filter =>
        {
            filter.AllowedHosts = ["localhost", "127.0.0.1", "[::1]"];
            if (options.PublicUrl is { } address)
            {
                filter.AllowedHosts.Add(address.IdnHost);
            }

            filter.AllowEmptyHosts = false;
        });
        builder.Services.AddSingleton(services => new CallStates(token.CreateStateKey(options.OpenCode?.Password), services.GetRequiredService<TimeProvider>()));
        McpApp.Configure(builder, McpTransport.Http, _overrideServices, options.Interaction, options.SessionPolicy, options.OpenCode);
        var app = builder.Build();
        app.Use((context, next) =>
        {
            if (!HttpEndpointPolicy.IsAllowedOrigin(context.Request.Headers.TryGetValue("Origin", out var origin) ? origin.ToString() : null, options.PublicUrl))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return Task.CompletedTask;
            }

            return next(context);
        });
        var development = app.Environment.IsDevelopment();
        app.Use((context, next) =>
        {
            if (HttpAuthorizationPolicy.RequiresAuthorization(context.Request.Path, development)
                && !HttpAuthorizationPolicy.IsAuthorized(context.Request.Headers.Authorization, token))
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                context.Response.Headers.WWWAuthenticate = HttpAuthorizationPolicy.Challenge(context.Request.Headers.Authorization);
                return Task.CompletedTask;
            }

            return next(context);
        });
        app.MapMcp("/mcp");
        app.MapDefaultEndpoints();
        return app;
    }
}
