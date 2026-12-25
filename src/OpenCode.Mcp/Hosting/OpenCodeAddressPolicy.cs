using System.Net;
using OpenCode.Mcp.Hosting.Models;

namespace OpenCode.Mcp.Hosting;

/// <summary>Reads which OpenCode the user has named. A refusal never repeats a value, because it can hold a password.</summary>
internal static class OpenCodeAddressPolicy
{
    internal const string UrlOption = "--opencode-url";
    internal const string UrlVariable = "OPENCODE_MCP_URL";
    internal const string PasswordVariable = "OPENCODE_MCP_PASSWORD";
    internal const string ProjectsVariable = "OPENCODE_MCP_PROJECTS";

    /// <summary>Returns null when the user has named none.</summary>
    /// <param name="url">The value of the option, which wins over the variable.</param>
    /// <param name="environment">Reads an environment variable.</param>
    /// <exception cref="InvalidOperationException">A value cannot be used.</exception>
    internal static OpenCodeAddress? Resolve(string? url, Func<string, string?> environment)
    {
        var (value, source) = url is null ? (environment(UrlVariable), UrlVariable) : (url, UrlOption);
        var password = environment(PasswordVariable);
        Uri? address = null;
        if (value is not null && (!Uri.TryCreate(value, UriKind.Absolute, out address) || !IsAllowed(address)))
        {
            throw new InvalidOperationException($"{source} needs the address of an OpenCode server, for example 'https://opencode.example:4096'. 'http://' works only for this machine: 'localhost', '127.0.0.1' or '[::1]'. Leave out a user name, a password, a path, a query and a fragment.");
        }

        return (address, password) switch
        {
            (_, "") => throw new InvalidOperationException($"{PasswordVariable} is empty. Set the password of the OpenCode server, or remove the variable."),
            (null, not null) => throw new InvalidOperationException($"{PasswordVariable} belongs to an address. Set {UrlOption} or {UrlVariable} too, or remove the variable."),
            (null, _) => null,
            _ => new OpenCodeAddress(address, password) { Projects = environment(ProjectsVariable) is { Length: > 0 } projects ? projects : null },
        };
    }

    /// <summary>Without encryption everybody on the way could read the password. No name is looked up, because the answer could change.</summary>
    private static bool IsAllowed(Uri address) => address is { UserInfo: "", AbsolutePath: "/", Query: "", Fragment: "" }
        && (address.Scheme == Uri.UriSchemeHttps || (address.Scheme == Uri.UriSchemeHttp && IsThisMachine(address)));

    private static bool IsThisMachine(Uri address) => address.Host == "localhost" || (IPAddress.TryParse(address.Host, out var ip) && IPAddress.IsLoopback(ip) && !ip.IsIPv4MappedToIPv6);
}
