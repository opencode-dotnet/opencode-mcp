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

    /// <summary>Where OpenCode keeps its configuration, logins, sessions and temporary files. The developer's own OpenCode shares none of them.</summary>
    private static readonly string[] Homes = ["HOME", "USERPROFILE", "APPDATA", "LOCALAPPDATA", "XDG_CONFIG_HOME", "XDG_DATA_HOME", "XDG_STATE_HOME", "XDG_CACHE_HOME", "XDG_RUNTIME_DIR", "OPENCODE_CONFIG_DIR", "TMPDIR", "TMP", "TEMP"];

    /// <summary>Words in the names of variables that can open a real account.</summary>
    private static readonly string[] Secrets = ["KEY", "TOKEN", "SECRET", "PASSWORD", "CREDENTIAL"];

    /// <summary>Beginnings of variables that go too, whatever their names say. OpenCode finds logins through AWS_CONFIG_FILE, CLOUDSDK_CONFIG and SNOWFLAKE_CORTEX_PAT.</summary>
    private static readonly string[] Families = ["OPENCODE_", "AWS_", "CLOUDSDK_", "SNOWFLAKE_"];

    /// <summary>Adds OpenCode and the Inspector.</summary>
    /// <param name="builder">The distributed application.</param>
    /// <param name="server">The server.</param>
    /// <param name="configuration">The configuration that gives OpenCode its model.</param>
    public static async Task AddAsync(IDistributedApplicationBuilder builder, IResourceBuilder<DotnetProjectResource> server, string configuration)
    {
        // Everything that starts here gets the variables of this process, and those of the shell can name the developer's own configuration, database and accounts.
        foreach (var name in Environment.GetEnvironmentVariables().Keys.Cast<string>().Where(static name =>
            Families.Any(family => name.StartsWith(family, StringComparison.OrdinalIgnoreCase)) || Secrets.Any(word => name.Contains(word, StringComparison.OrdinalIgnoreCase))).ToArray())
        {
            Environment.SetEnvironmentVariable(name, null);
        }

        var root = Path.GetFullPath(Path.Combine(builder.AppHostDirectory, "..", ".."));
        var state = Path.Combine(root, ".dev");
        var password = builder.AddParameter("opencode-password", new GenerateParameterDefault { MinLength = 32, Special = false }, secret: true, persist: true);
        var openCode = (await AddOpenCodeAsync(builder, FindOpenCode(root), state).ConfigureAwait(false))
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

    private static async Task<IResourceBuilder<ExecutableResource>> AddOpenCodeAsync(IDistributedApplicationBuilder builder, string program, string state)
    {
        var work = Directory.CreateDirectory(Path.Combine(state, "project")).FullName;
        // An empty Git repository. Without one, OpenCode would take this repository as the project, with its instructions and worktrees.
        Directory.CreateDirectory(Path.Combine(work, ".git", "objects"));
        Directory.CreateDirectory(Path.Combine(work, ".git", "refs"));
        var head = Path.Combine(work, ".git", "HEAD");
        if (!File.Exists(head))
        {
            await File.WriteAllTextAsync(head, "ref: refs/heads/main\n").ConfigureAwait(false);
        }

        var openCode = builder.AddExecutable("opencode", program, work, "serve", "--hostname=127.0.0.1").WithHttpEndpoint(name: "http", isProxied: false);
        openCode
            // Otherwise OpenCode also reads `.opencode`, `.claude`, `.agents` and `opencode.json` in every folder above, up to the root of the disk.
            .WithEnvironment("OPENCODE_CONFIG_PROJECT_DISABLE", "1")
            .WithEnvironment("OPENCODE_DISABLE_AUTOUPDATE", "1")
            .WithEnvironment("OPENCODE_DISABLE_MODELS_FETCH", "1")
            // OpenCode offers some models without a login, and a task must never leave this machine.
            .WithEnvironment("OPENCODE_DISABLE_FREE_MODELS", "1")
            .WithOtlpExporter(OtlpProtocol.HttpProtobuf)
            .WithHttpHealthCheck("/api/info", 401, "http")
            .WithArgs(context =>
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
        var program = Path.Combine(builder.AppHostDirectory, "..", "OpenCode.Mcp", "bin", builder.Configuration["AppHost:BuildConfiguration"] ?? "Debug", "net10.0", OperatingSystem.IsWindows() ? "OpenCode.Mcp.exe" : "OpenCode.Mcp");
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
