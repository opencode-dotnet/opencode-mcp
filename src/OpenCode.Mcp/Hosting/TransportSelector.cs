using OpenCode.Mcp.Hosting.Models;

namespace OpenCode.Mcp.Hosting;

/// <summary>Selects the protocol channel and who answers OpenCode, before any host is composed.</summary>
public static class TransportSelector
{
    private const string Known = "The options are --transport, --session-policy, --interaction-mode, --permission-mode, --question-mode, --opencode-url, --public-url, --urls and --environment.";

    /// <summary>Consumes the options of this server and preserves the remaining host arguments.</summary>
    /// <param name="arguments">Command-line tokens to validate and separate.</param>
    /// <returns>The selection and a defensive read-only snapshot of the host arguments.</returns>
    /// <exception cref="ArgumentNullException">The argument list is null.</exception>
    /// <exception cref="ArgumentException">A token is null or a selection is invalid.</exception>
    public static LaunchOptions Parse(IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        const string invalidTransport = "Select 'stdio' or 'http' once using '--transport <value>'.";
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
        var both = TakeMode(rest, "--interaction-mode") ?? InteractionMode.AskUser;
        var interaction = new Interaction(TakeMode(rest, "--permission-mode") ?? both, TakeMode(rest, "--question-mode") ?? both);
        var policy = Take(rest, "--session-policy", invalidPolicy) switch
        {
            null or "inherit" => SessionPolicy.Inherit,
            "cautious" when interaction.Permissions == InteractionMode.Auto => throw new ArgumentException("'--session-policy cautious' asks before a command or a change, and with the permission mode 'auto' they are allowed without asking. Use only one of them.", nameof(arguments)),
            "cautious" => SessionPolicy.Cautious,
            "read-only" => SessionPolicy.ReadOnly,
            _ => throw new ArgumentException(invalidPolicy, nameof(arguments)),
        };
        var url = Take(rest, OpenCodeAddressPolicy.UrlOption, $"Pass the address of an OpenCode server once using '{OpenCodeAddressPolicy.UrlOption} <url>'.");
        var publicUrl = Take(rest, PublicAddressPolicy.UrlOption, $"Pass the address that clients use once using '{PublicAddressPolicy.UrlOption} <url>'.");
        if (publicUrl is not null && transport == McpTransport.Stdio)
        {
            throw new ArgumentException($"'{PublicAddressPolicy.UrlOption}' needs '--transport http'.", nameof(arguments));
        }

        // The rest goes to the host. Its own settings have ':' in their names, or '_' and only capitals. Any other name is a mistake and must not look as if it worked.
        var unknown = rest.Where((argument, index) => argument.StartsWith("--", StringComparison.Ordinal)
            ? argument.Split('=')[0] is var name && name is not ("--urls" or "--environment") && !name.Contains(':', StringComparison.Ordinal) && (!name.Contains('_', StringComparison.Ordinal) || name.Any(char.IsLower))
            : index == 0 || !rest[index - 1].StartsWith("--", StringComparison.Ordinal) || rest[index - 1].Contains('=', StringComparison.Ordinal)).FirstOrDefault();
        if (unknown is not null)
        {
            throw new ArgumentException($"Unknown option {(unknown.StartsWith('-') || unknown.Contains('=', StringComparison.Ordinal) ? $"'{unknown.Split('=')[0]}'" : "(a value without a name)")}. {Known}", nameof(arguments));
        }

        return new LaunchOptions(transport, rest.AsReadOnly()) { Interaction = interaction, SessionPolicy = policy, NamedOpenCode = url, NamedPublicAddress = publicUrl };
    }

    private static InteractionMode? TakeMode(List<string> arguments, string name)
    {
        var invalidMode = $"Select 'ask-user', 'orchestrator', 'ask-user-or-orchestrator' or 'auto' once using '{name} <value>'.";
        return Take(arguments, name, invalidMode) switch
        {
            null => null,
            "ask-user" => InteractionMode.AskUser,
            "orchestrator" => InteractionMode.Orchestrator,
            "ask-user-or-orchestrator" => InteractionMode.AskUserOrOrchestrator,
            "auto" => InteractionMode.Auto,
            _ => throw new ArgumentException(invalidMode, nameof(arguments)),
        };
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
