using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using Aspire.Hosting.Dotnet;
using Microsoft.Extensions.DependencyInjection;

namespace OpenCode.Mcp.AppHost;

/// <summary>Puts an OpenCode with a home of its own and the MCP Inspector beside the server, so that one start is enough to try a change. The user's own OpenCode is never touched.</summary>
internal static class DevelopmentEnvironment
{
    private const int ServerPort = 5180;
    private const int InspectorPort = 6274;
    private const string Inspector = "@modelcontextprotocol/inspector@2.20.0";

    /// <summary>What OpenCode reads its configuration, logins and sessions from. The developer's real ones stay out.</summary>
    private static readonly string[] Homes = ["HOME", "USERPROFILE", "APPDATA", "LOCALAPPDATA", "XDG_CONFIG_HOME", "XDG_DATA_HOME", "XDG_STATE_HOME", "XDG_CACHE_HOME", "OPENCODE_CONFIG_DIR"];

    /// <summary>Adds OpenCode and the Inspector.</summary>
    /// <param name="builder">The distributed application.</param>
    /// <param name="server">The server.</param>
    /// <param name="configuration">The configuration that gives OpenCode its model.</param>
    public static void Add(IDistributedApplicationBuilder builder, IResourceBuilder<DotnetProjectResource> server, string configuration)
    {
        var root = Path.GetFullPath(Path.Combine(builder.AppHostDirectory, "..", ".."));
        var state = Path.Combine(root, ".dev");
        var password = builder.AddParameter("opencode-password", new GenerateParameterDefault { MinLength = 32, Special = false }, secret: true, persist: true);
        var openCode = AddOpenCode(builder, FindOpenCode(root), state)
            .WithEnvironment("OPENCODE_CONFIG_CONTENT", configuration)
            .WithEnvironment("OPENCODE_PASSWORD", password);

        // A client that knows the address and the token can go on after a restart.
        server.WithEndpoint("http", static endpoint => endpoint.Port = endpoint.TargetPort = ServerPort)
            .WithBuildEnvironment("RunAnalyzers", "false")
            .WithEnvironment("OPENCODE_MCP_URL", openCode.GetEndpoint("http"))
            .WithEnvironment("OPENCODE_MCP_PASSWORD", password);

        var file = Path.Combine(state, "inspector.json");
        builder.AddExecutable("inspector", OperatingSystem.IsWindows() ? "npx.cmd" : "npx", state, "-y", Inspector, "--config", file)
            .WithHttpEndpoint(port: InspectorPort, name: "http", env: "CLIENT_PORT", isProxied: false)
            .WithEnvironment("MCP_AUTO_OPEN_ENABLED", "false")
            .WithEnvironment("MCP_STORAGE_DIR", Path.Combine(state, "inspector"))
            .WithEnvironment("MCP_INSPECTOR_SECRET_STORE", "memory")
            .WaitFor(server)
            .OnBeforeResourceStarted(async (_, started, token) => await WriteServersAsync(file, builder, server, openCode, password, started.Services, token).ConfigureAwait(false));
    }

    private static IResourceBuilder<ExecutableResource> AddOpenCode(IDistributedApplicationBuilder builder, string program, string state)
    {
        var work = Directory.CreateDirectory(Path.Combine(state, "project")).FullName;
        var openCode = builder.AddExecutable("opencode", program, work, "serve", "--hostname=127.0.0.1")
            .WithHttpEndpoint(name: "http", isProxied: false)
            .WithEnvironment("OPENCODE_DISABLE_AUTOUPDATE", "1")
            .WithEnvironment("OPENCODE_DISABLE_MODELS_FETCH", "1")
            .WithOtlpExporter(OtlpProtocol.HttpProtobuf)
            .WithHttpHealthCheck("/api/info", 401, "http");
        openCode.WithArgs(context =>
        {
            context.Args.Add("--port");
            context.Args.Add(openCode.GetEndpoint("http").Property(EndpointProperty.TargetPort));
        });
        foreach (var name in Homes)
        {
            openCode.WithEnvironment(name, Directory.CreateDirectory(Path.Combine(state, "home", name)).FullName);
        }

        return openCode;
    }

    /// <summary>Finds the OpenCode that the tests use too.</summary>
    private static string FindOpenCode(string root)
    {
        var other = OperatingSystem.IsMacOS() ? "darwin" : "linux";
        var package = $"cli-{(OperatingSystem.IsWindows() ? "windows" : other)}-{RuntimeInformation.OSArchitecture.ToString().ToLowerInvariant()}";
        var program = Path.Combine(root, "tools", "opencode", "node_modules", "@opencode", package, "bin", OperatingSystem.IsWindows() ? "opencode.exe" : "opencode");
        return File.Exists(program) ? program
            : throw new InvalidOperationException("OpenCode is missing. Run: npm ci --prefix tools/opencode --ignore-scripts. To start only the server, add: --OpenCode false");
    }

    /// <summary>Gives the Inspector both transports. The file has the token and the password in it, so nobody else may read it.</summary>
    private static async Task WriteServersAsync(string file, IDistributedApplicationBuilder builder, IResourceBuilder<DotnetProjectResource> server, IResourceBuilder<ExecutableResource> openCode,
        IResourceBuilder<ParameterResource> password, IServiceProvider services, CancellationToken cancellationToken)
    {
        var environment = new JsonObject
        {
            ["OPENCODE_MCP_URL"] = openCode.GetEndpoint("http").Url,
            ["OPENCODE_MCP_PASSWORD"] = await password.Resource.GetValueAsync(cancellationToken).ConfigureAwait(false),
            ["OTEL_SERVICE_NAME"] = "mcp-stdio",
            ["DOTNET_ROOT"] = Environment.GetEnvironmentVariable("DOTNET_ROOT"),
        };
        if (services.GetRequiredService<DistributedApplicationModel>().Resources.OfType<IResourceWithEndpoints>().FirstOrDefault(static resource => resource.Name == "aspire-dashboard") is { } dashboard)
        {
            environment["OTEL_EXPORTER_OTLP_ENDPOINT"] = await dashboard.GetEndpoint("otlp-grpc").GetValueAsync(cancellationToken).ConfigureAwait(false);
            environment["OTEL_EXPORTER_OTLP_HEADERS"] = "x-otlp-api-key=" + builder.Configuration["AppHost:OtlpApiKey"];
        }

        var token = await builder.Resources.OfType<ParameterResource>().Single(static resource => resource.Name == AppHostComposition.Token).GetValueAsync(cancellationToken).ConfigureAwait(false);
        var program = Path.Combine(builder.AppHostDirectory, "..", "OpenCode.Mcp", "bin", "Debug", "net10.0", OperatingSystem.IsWindows() ? "OpenCode.Mcp.exe" : "OpenCode.Mcp");
        var servers = new JsonObject
        {
            ["opencode-mcp over HTTP"] = new JsonObject
            {
                ["type"] = "http",
                ["url"] = server.GetEndpoint("http").Url + "/mcp",
                ["protocolEra"] = "auto",
                ["headers"] = new JsonObject { ["Authorization"] = "Bearer " + token },
            },
            ["opencode-mcp over stdio"] = new JsonObject { ["type"] = "stdio", ["protocolEra"] = "auto", ["command"] = Path.GetFullPath(program), ["env"] = environment },
        };
        var options = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        var writer = new StreamWriter(file, options);
        await using (writer.ConfigureAwait(false))
        {
            await writer.WriteAsync(new JsonObject { ["mcpServers"] = servers }.ToJsonString().AsMemory(), cancellationToken).ConfigureAwait(false);
        }
    }
}
