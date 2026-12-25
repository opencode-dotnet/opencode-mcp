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
    /// <summary>A client reads it at the start. Claude Code shows only the names of the tools at first, and this text.</summary>
    private const string Instructions = "OpenCode is a separate coding agent on the user's machine. `delegate` gives it a task and returns the answer, or `running` with a `session_id`: "
        + "then `wait` brings the answer, `result` shows how far it is, and `cancel` stops it. For several tasks at once that do not change the same files, call `delegate` with "
        + "`wait_seconds: 0` for each one, then `wait` for each. OpenCode works with the user's own OpenCode permissions, not with this client's.";

    private const string UserAnswers = " The user answers its permission requests and questions in dialogs during `delegate` and `wait`. Where this client cannot show dialogs, they are "
        + "refused, and `notes` says which.";

    private const string AgentAnswers = " When `delegate` or `wait` returns `input_required`, answer OpenCode's requests with `reply`. Approve only what the user allowed.";

    private static string Describe(Interaction interaction) => interaction switch
    {
        { Permissions: InteractionMode.AskUser, Questions: InteractionMode.AskUser } => UserAnswers,
        { Permissions: InteractionMode.Orchestrator, Questions: InteractionMode.Orchestrator } => AgentAnswers,
        { Permissions: InteractionMode.Auto, Questions: InteractionMode.Auto } => "",
        _ => $" Permission requests: {Describe(interaction.Permissions)} Questions: {Describe(interaction.Questions)}",
    };

    /// <summary>The calling agent knows a project by its path on the user's machine, and an OpenCode in a container by another one.</summary>
    private static string Describe(OpenCodeAddress? openCode) => openCode?.Projects is { } folder
        ? $" OpenCode runs in a container. The folder `{folder}` of the user's machine is `/projects` there. In every `directory` and in every path that you write into a task, put `/projects` in its place. In every path that comes from OpenCode, put the folder back." : "";

    private static string Describe(InteractionMode mode) => mode switch
    {
        InteractionMode.Auto => "nobody is asked.",
        InteractionMode.Orchestrator => "the call returns `input_required`, and you answer with `reply`. Approve only what the user allowed.",
        InteractionMode.AskUserOrOrchestrator => "the user answers in a dialog. Where this client cannot show one, the call returns `input_required`, and you answer with `reply`. Approve only what the user allowed.",
        InteractionMode.AskUser => "the user answers in a dialog. Where this client cannot show one, they are refused.",
        _ => throw new ArgumentOutOfRangeException(nameof(mode)),
    };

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
    /// <param name="interaction">Who answers OpenCode, or null for the user.</param>
    /// <param name="sessionPolicy">What the sessions can do at most.</param>
    /// <param name="openCode">The OpenCode that the user has named, or null to find or start one.</param>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> is null.</exception>
    /// <exception cref="InvalidOperationException">The product assembly has no informational version.</exception>
    public static void Configure(
        IHostApplicationBuilder builder, McpTransport mode, Action<IServiceCollection>? overrideServices = null,
        Interaction? interaction = null, SessionPolicy sessionPolicy = SessionPolicy.Inherit, OpenCodeAddress? openCode = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Logging.ClearProviders();
        builder.Logging.AddConsole(static options => options.LogToStandardErrorThreshold = LogLevel.Trace);
        builder.AddServiceDefaults();

        interaction ??= new Interaction(InteractionMode.AskUser, InteractionMode.AskUser);
        var identity = new ProductIdentity();
        builder.Services.AddSingleton(identity);
        var mcp = builder.Services.AddMcpServer(options =>
        {
            options.ServerInfo = new Implementation { Name = identity.Name, Version = identity.Version };
            options.ServerInstructions = Instructions + Describe(interaction) + Describe(openCode);
            // Without a version, the MCP C# SDK also answers clients that start with the older handshake.
        }).WithTools<BootstrapTools>().WithTools<DelegationTools>(DelegationJson.CreateToolOptions());
        if (!interaction.Has(InteractionMode.Orchestrator) && !interaction.Has(InteractionMode.AskUserOrOrchestrator))
        {
            builder.Services.PostConfigure<ModelContextProtocol.Server.McpServerOptions>(static options => _ = options.ToolCollection is { } tools && tools.TryGetPrimitive("reply", out var reply) && tools.Remove(reply));
        }

        builder.Services.AddSingleton(interaction);
        builder.Services.Add(new ServiceDescriptor(typeof(SessionPolicy), sessionPolicy));
        builder.Services.AddSingleton(services => new OpenCodeConnection(services.GetRequiredService<TimeProvider>(), openCode));
        builder.Services.AddSingleton<LostCalls>();
        if (mode == McpTransport.Stdio)
        {
            mcp.WithStdioServerTransport();
        }
        else
        {
            mcp.WithHttpTransport(static options => options.SessionMode = HttpServerSessionMode.Stateless);
        }

        builder.Services.TryAddSingleton(TimeProvider.System);

        overrideServices?.Invoke(builder.Services);
    }
}
