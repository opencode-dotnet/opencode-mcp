using OpenCode.Mcp.Hosting.Abstractions;
using OpenCode.Mcp.Hosting.Models;

namespace OpenCode.Mcp.Hosting;

/// <summary>Runs the selected host and reports launch refusals.</summary>
public sealed class McpApplication
{
    private readonly IMcpHostFactory _factory;
    private readonly TextWriter _errors;
    private readonly Func<string, string?> _environment;

    /// <summary>Receives the host-creation and diagnostic-output boundaries.</summary>
    /// <param name="factory">Creates a host only after launch validation succeeds.</param>
    /// <param name="errors">Receives launch diagnostics; ownership stays with the caller.</param>
    /// <exception cref="ArgumentNullException">A dependency is null.</exception>
    public McpApplication(IMcpHostFactory factory, TextWriter errors)
        : this(factory, errors, Environment.GetEnvironmentVariable)
    {
    }

    internal McpApplication(IMcpHostFactory factory, TextWriter errors, Func<string, string?> environment)
    {
        ArgumentNullException.ThrowIfNull(factory);
        ArgumentNullException.ThrowIfNull(errors);
        ArgumentNullException.ThrowIfNull(environment);
        _factory = factory;
        _errors = errors;
        _environment = environment;
    }

    /// <summary>Validates the launch before running and disposing the selected host.</summary>
    /// <param name="arguments">The command-line tokens.</param>
    /// <param name="cancellationToken">Requests host shutdown and cancels diagnostic output.</param>
    /// <returns>Two for a launch refusal; zero after normal host shutdown.</returns>
    public async Task<int> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        LaunchOptions options;
        try
        {
            options = TransportSelector.Parse(arguments);
            options = options with { OpenCode = OpenCodeAddressPolicy.Resolve(options.NamedOpenCode, _environment) };
            if (options.Transport == McpTransport.Http)
            {
                var publicUrl = PublicAddressPolicy.Resolve(options.NamedPublicAddress, _environment);
                var isInContainer = _environment(PublicAddressPolicy.ContainerVariable) == "true";
                options = options with
                {
                    PublicUrl = publicUrl,
                    IsInContainer = isInContainer,
                    HttpToken = HttpAuthorizationPolicy.ResolveToken(_environment(HttpAuthorizationPolicy.TokenVariable), isOpen: isInContainer || publicUrl is not null),
                };
            }
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException)
        {
            await _errors.WriteLineAsync(error.Message.AsMemory(), cancellationToken).ConfigureAwait(false);
            return 2;
        }

        var host = _factory.Create(options);
        if (options.PublicUrl is { } address)
        {
            await _errors.WriteLineAsync(PublicAddressPolicy.Describe(address, options).AsMemory(), cancellationToken).ConfigureAwait(false);
        }

        await host.RunAsync(cancellationToken).ConfigureAwait(false);
        return 0;
    }
}
