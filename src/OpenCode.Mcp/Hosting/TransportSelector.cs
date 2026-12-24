using OpenCode.Mcp.Hosting.Models;

namespace OpenCode.Mcp.Hosting;

/// <summary>Selects the protocol channel and who answers OpenCode, before any host is composed.</summary>
public static class TransportSelector
{
    /// <summary>Consumes the options of this server and preserves the remaining host arguments.</summary>
    /// <param name="arguments">Command-line tokens to validate and separate.</param>
    /// <returns>The selection and a defensive read-only snapshot of the host arguments.</returns>
    /// <exception cref="ArgumentNullException">The argument list is null.</exception>
    /// <exception cref="ArgumentException">A token is null or a selection is invalid.</exception>
    public static LaunchOptions Parse(IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        const string invalidTransport = "Select 'stdio' or 'http' once using '--transport <value>'.";
        const string invalidMode = "Select 'ask-user', 'orchestrator' or 'auto' once using '--interaction-mode <value>'.";
        const string invalidPolicy = "Select 'inherit', 'cautious' or 'read-only' once using '--session-policy <value>'.";
        if (arguments.Any(static argument => argument is null))
        {
            throw new ArgumentException(invalidTransport, nameof(arguments));
        }

        var rest = arguments.ToList();
        var transport = Take(rest, "--transport", invalidTransport) switch
        {
            null or "stdio" => McpTransport.Stdio,
            "http" => McpTransport.Http,
            _ => throw new ArgumentException(invalidTransport, nameof(arguments)),
        };
        var mode = Take(rest, "--interaction-mode", invalidMode) switch
        {
            null or "ask-user" => InteractionMode.AskUser,
            "auto" => InteractionMode.Auto,
            "orchestrator" => InteractionMode.Orchestrator,
            "ask-user-or-orchestrator" => throw new ArgumentException("The interaction mode 'ask-user-or-orchestrator' does not exist yet. " + invalidMode, nameof(arguments)),
            _ => throw new ArgumentException(invalidMode, nameof(arguments)),
        };
        var policy = Take(rest, "--session-policy", invalidPolicy) switch
        {
            null or "inherit" => SessionPolicy.Inherit,
            "cautious" when mode == InteractionMode.Auto => throw new ArgumentException("'--session-policy cautious' asks before a command or a change, and '--interaction-mode auto' allows them without asking. Use only one of them.", nameof(arguments)),
            "cautious" => SessionPolicy.Cautious,
            "read-only" => SessionPolicy.ReadOnly,
            _ => throw new ArgumentException(invalidPolicy, nameof(arguments)),
        };
        return new LaunchOptions(transport, rest.AsReadOnly()) { InteractionMode = mode, SessionPolicy = policy };
    }

    /// <summary>Removes an option with its value, and returns the value. The host would read the option in more forms than this server allows.</summary>
    private static string? Take(List<string> arguments, string name, string refusal)
    {
        var index = arguments.IndexOf(name);
        if (index < 0 && !arguments.Exists(argument => argument.StartsWith(name + "=", StringComparison.Ordinal)))
        {
            return null;
        }

        if (index < 0 || index + 1 == arguments.Count || arguments.LastIndexOf(name) != index || arguments.Exists(argument => argument.StartsWith(name + "=", StringComparison.Ordinal)))
        {
            throw new ArgumentException(refusal, nameof(arguments));
        }

        var value = arguments[index + 1];
        arguments.RemoveRange(index, 2);
        return value;
    }
}
