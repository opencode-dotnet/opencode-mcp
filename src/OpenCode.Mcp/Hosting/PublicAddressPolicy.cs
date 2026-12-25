using OpenCode.Mcp.Hosting.Models;

namespace OpenCode.Mcp.Hosting;

/// <summary>Reads the address under which clients on other machines reach this server. A program in front ends the encryption.</summary>
internal static class PublicAddressPolicy
{
    internal const string UrlOption = "--public-url";
    internal const string UrlVariable = "OPENCODE_MCP_PUBLIC_URL";

    /// <summary>Every .NET image sets it to `true`. Then the server may listen on every address.</summary>
    internal const string ContainerVariable = "DOTNET_RUNNING_IN_CONTAINER";

    /// <summary>Returns null when only this machine can reach the server.</summary>
    /// <param name="url">The value of the option, which wins over the variable.</param>
    /// <param name="environment">Reads an environment variable.</param>
    /// <exception cref="InvalidOperationException">The address cannot be used.</exception>
    internal static Uri? Resolve(string? url, Func<string, string?> environment)
    {
        var (value, source) = url is null ? (environment(UrlVariable), UrlVariable) : (url, UrlOption);
        Uri? address = null;
        if (value is not null && (!Uri.TryCreate(value, UriKind.Absolute, out address) || address is not { UserInfo: "", AbsolutePath: "/", Query: "", Fragment: "" } || address.Scheme != Uri.UriSchemeHttps))
        {
            throw new InvalidOperationException($"{source} needs the address that clients use, for example 'https://mcp.example.com'. Only 'https://' works, because the token opens a shell. Leave out a user name, a password, a path, a query and a fragment.");
        }

        // Browsers and programs in front write a name with other letters in this form.
        return address is null ? null : new UriBuilder(address) { Host = address.IdnHost }.Uri;
    }

    /// <summary>Says to the person who starts the server what others can do with it.</summary>
    internal static string Describe(Uri address, LaunchOptions options) =>
        $"This server is open for other machines at {address}mcp. Whoever has its token can read files{(options.SessionPolicy == SessionPolicy.ReadOnly ? "" : " and run commands")} through OpenCode."
        + (options.Interaction.Permissions == InteractionMode.Auto ? " OpenCode asks nobody before that, because of the permission mode 'auto'." : "");
}
