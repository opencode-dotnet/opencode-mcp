using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Console;
using Microsoft.Extensions.Options;
using ModelContextProtocol.AspNetCore;
using ModelContextProtocol.Server;
using NSubstitute;
using OpenCode.Mcp.Hosting;
using OpenCode.Mcp.Hosting.Models;
using OpenCode.Mcp.Tests.Support;
using OpenTelemetry.Logs;
using TUnit.Assertions.Enums;

namespace OpenCode.Mcp.Tests;

/// <summary>Checks both transports through the shared production composition.</summary>
public sealed class McpAppTests
{
    private const string ProductName = "opencode-mcp";
    private const string InvalidSelector = "Select 'stdio' or 'http' once using '--transport <value>'. (Parameter 'arguments')";

    /// <summary>The caller's writer receives a selection refusal before host composition begins.</summary>
    [Test]
    public async Task CreateApplication_Should_Report_Refusal_Without_Composing_A_Host_When_Selection_Is_Invalid()
    {
        using var errors = new StringWriter(System.Globalization.CultureInfo.InvariantCulture);
        var compositions = 0;
        var application = McpApp.CreateApplication(errors, _ => compositions++);
        var context = await Assert.That(TestContext.Current).IsNotNull();

        await Assert.That(await application.RunAsync(["--transport", "HTTP"], context.Execution.CancellationToken)).IsEqualTo(2);
        await Assert.That(errors.ToString()).IsEqualTo(InvalidSelector + Environment.NewLine);
        await Assert.That(compositions).IsEqualTo(0);
    }

    /// <summary>A missing diagnostic writer fails at the composition boundary.</summary>
    [Test]
    public async Task CreateApplication_Should_Reject_Null_When_Error_Writer_Is_Missing()
    {
        // Deliberately violate the public precondition.
        await Assert.That(() => McpApp.CreateApplication(null!)).ThrowsExactly<ArgumentNullException>()
            .WithParameterName("errors");
    }

    /// <summary>Both modes advertise the product assembly's version and are open for every protocol version.</summary>
    [Test]
    [Arguments(McpTransport.Stdio)]
    [Arguments(McpTransport.Http)]
    public async Task Configure_Should_Register_Product_Identity_And_Protocol_When_Transport_Is_Selected(McpTransport mode)
    {
        var builder = new McpHostBuilder().Build();
        McpApp.Configure(builder, mode);
        using var services = builder.Services.BuildServiceProvider();
        var identity = services.GetRequiredService<ProductIdentity>();
        var options = services.GetRequiredService<IOptions<McpServerOptions>>().Value;
        var advertised = await Assert.That(options.ServerInfo).IsNotNull();
        var attribute = await Assert.That(typeof(ProductIdentity).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()).IsNotNull();
        var expectedVersion = attribute.InformationalVersion.Split('+')[0];

        await Assert.That(identity.Name).IsEqualTo(ProductName);
        await Assert.That(identity.Version).IsEqualTo(expectedVersion);
        await Assert.That(services.GetRequiredService<ProductIdentity>()).IsSameReferenceAs(identity);
        await Assert.That(advertised.Name).IsEqualTo(ProductName);
        await Assert.That(advertised.Version).IsEqualTo(expectedVersion);
        await Assert.That(options.ProtocolVersion).IsNull();
    }

    /// <summary>An agent that names a project by its path on the user's machine would only get `[directory_not_found]` from an OpenCode in a container.</summary>
    [Test]
    [Arguments(@"C:\Users\you\src", true)]
    [Arguments(null, false)]
    public async Task Configure_Should_Say_Where_The_Projects_Are_In_A_Container(string? projects, bool isSaid)
    {
        var builder = new McpHostBuilder().Build();
        var openCode = OpenCodeAddressPolicy.Resolve("http://127.0.0.1:4096", name => name == "OPENCODE_MCP_PROJECTS" ? projects : null);
        McpApp.Configure(builder, McpTransport.Http, openCode: openCode);
        using var services = builder.Services.BuildServiceProvider();

        var said = services.GetRequiredService<IOptions<McpServerOptions>>().Value.ServerInstructions;
        await Assert.That(said!.Contains($"`{projects}` of the user's machine is `/projects` there", StringComparison.Ordinal)).IsEqualTo(isSaid);
    }

    /// <summary>Both transports offer the same tools, and the connectivity probe has its safety metadata.</summary>
    [Test]
    [Arguments(McpTransport.Stdio, InteractionMode.AskUser, new[] { "bootstrap_ping", "cancel", "catalog", "delegate", "result", "sessions", "wait" })]
    [Arguments(McpTransport.Stdio, InteractionMode.Orchestrator, new[] { "bootstrap_ping", "cancel", "catalog", "delegate", "reply", "result", "sessions", "wait" })]
    [Arguments(McpTransport.Stdio, InteractionMode.AskUserOrOrchestrator, new[] { "bootstrap_ping", "cancel", "catalog", "delegate", "reply", "result", "sessions", "wait" })]
    [Arguments(McpTransport.Http, InteractionMode.AskUser, new[] { "bootstrap_ping", "cancel", "catalog", "delegate", "result", "sessions", "wait" })]
    [Arguments(McpTransport.Http, InteractionMode.Orchestrator, new[] { "bootstrap_ping", "cancel", "catalog", "delegate", "reply", "result", "sessions", "wait" })]
    public async Task Configure_Should_Register_Only_The_Tools_That_Work_When_Transport_Is_Selected(McpTransport mode, InteractionMode interaction, string[] expected)
    {
        var builder = new McpHostBuilder().Build();
        McpApp.Configure(builder, mode, interaction: new Interaction(InteractionMode.AskUser, interaction));
        using var services = builder.Services.BuildServiceProvider();
        var options = services.GetRequiredService<IOptions<McpServerOptions>>().Value;
        var tools = options.ToolCollection;
        Assert.NotNull(tools);
        await Assert.That(options.ServerInstructions?.Contains("Permission requests: the user answers", StringComparison.Ordinal) is true).IsEqualTo(interaction != InteractionMode.AskUser);

        await Assert.That(tools.Select(static tool => tool.ProtocolTool.Name))
            .IsEquivalentTo(expected);
        var tool = tools["bootstrap_ping"].ProtocolTool;
        await Assert.That(tool.Description)
            .IsEqualTo("Returns pong with this server's name and version to verify connectivity; performs no external work.");
        var annotations = await Assert.That(tool.Annotations).IsNotNull();
        await Assert.That(annotations.ReadOnlyHint).IsTrue();
        await Assert.That(annotations.IdempotentHint).IsTrue();
        await Assert.That(annotations.DestructiveHint).IsFalse();
        await Assert.That(annotations.OpenWorldHint).IsFalse();
    }

    /// <summary>HTTP explicitly replaces a valid stateful seed with stateless sessions.</summary>
    [Test]
    public async Task Configure_Should_Select_Stateless_Http_When_Http_Is_Requested()
    {
        var builder = new McpHostBuilder().Build();
        builder.Services.Configure<HttpServerTransportOptions>(static options =>
            options.SessionMode = HttpServerSessionMode.Stateful);
        McpApp.Configure(builder, McpTransport.Http);
        using var services = builder.Services.BuildServiceProvider();

        await Assert.That(services.GetRequiredService<IOptions<HttpServerTransportOptions>>().Value.SessionMode)
            .IsEqualTo(HttpServerSessionMode.Stateless);
    }

    /// <summary>Clearing precedes defaults, preserving OTel after the stderr console provider.</summary>
    [Test]
    [Arguments(McpTransport.Stdio)]
    [Arguments(McpTransport.Http)]
    public async Task Configure_Should_Preserve_OpenTelemetry_And_Route_Console_To_Standard_Error_When_Transport_Is_Selected(
        McpTransport mode)
    {
        var builder = new McpHostBuilder().Build();
        using var oldProvider = Substitute.For<ILoggerProvider>();
        builder.Logging.AddProvider(oldProvider);
        McpApp.Configure(builder, mode);
        using var services = builder.Services.BuildServiceProvider();
        var providers = services.GetServices<ILoggerProvider>().ToArray();

        await Assert.That(providers.Select(static provider => provider.GetType()))
            .IsEquivalentTo([typeof(ConsoleLoggerProvider), typeof(OpenTelemetryLoggerProvider)], CollectionOrdering.Matching);
        await Assert.That(providers).DoesNotContain(oldProvider);
        await Assert.That(services.GetRequiredService<IOptions<ConsoleLoggerOptions>>().Value.LogToStandardErrorThreshold)
            .IsEqualTo(LogLevel.Trace);
    }

    /// <summary>Caller replacements survive production configuration and win single-service resolution.</summary>
    [Test]
    public async Task Configure_Should_Apply_Overrides_Last_When_Logging_Provider_Is_Replaced()
    {
        var builder = new McpHostBuilder().Build();
        using var replacement = Substitute.For<ILoggerProvider>();
        McpApp.Configure(builder, McpTransport.Stdio, services => services.AddSingleton(replacement));
        using var services = builder.Services.BuildServiceProvider();
        var providers = services.GetServices<ILoggerProvider>().ToArray();

        await Assert.That(providers.Select(static provider => provider.GetType()))
            .IsEquivalentTo([typeof(ConsoleLoggerProvider), typeof(OpenTelemetryLoggerProvider), replacement.GetType()],
                CollectionOrdering.Matching);
        await Assert.That(providers[^1]).IsSameReferenceAs(replacement);
        await Assert.That(services.GetRequiredService<ILoggerProvider>()).IsSameReferenceAs(replacement);
    }

    /// <summary>Caller transport options override the final production registration.</summary>
    [Test]
    public async Task Configure_Should_Apply_Overrides_Last_When_Transport_Options_Are_Replaced()
    {
        var builder = new McpHostBuilder().Build();
        McpApp.Configure(builder, McpTransport.Http, static services =>
            services.Configure<HttpServerTransportOptions>(static options =>
                options.SessionMode = HttpServerSessionMode.Stateful));
        using var services = builder.Services.BuildServiceProvider();

        await Assert.That(services.GetRequiredService<IOptions<HttpServerTransportOptions>>().Value.SessionMode)
            .IsEqualTo(HttpServerSessionMode.Stateful);
    }

    /// <summary>A missing builder fails at the public boundary.</summary>
    [Test]
    public async Task Configure_Should_Refuse_Null_When_Builder_Is_Missing()
    {
        // Deliberately violate the non-null builder precondition.
        await Assert.That(() => McpApp.Configure(null!, McpTransport.Stdio))
            .ThrowsExactly<ArgumentNullException>().WithParameterName("builder");
    }
}
