using System.Net;

namespace OpenCode.Mcp.Hosting;

/// <summary>Keeps requests to this machine off the user's proxy, as OpenCode's own program does. They carry OpenCode's password.</summary>
/// <param name="proxy">The user's proxy, which gets all other requests. If a Windows setup names several for one address, .NET uses only the first through this class.</param>
internal sealed class LocalBypassProxy(IWebProxy proxy) : IWebProxy
{
    public ICredentials? Credentials { get => proxy.Credentials; set => proxy.Credentials = value; }

    public Uri? GetProxy(Uri destination) => IsBypassed(destination) ? null : proxy.GetProxy(destination);

    /// <summary>Decides by the letters of the address, not by a lookup.</summary>
    public bool IsBypassed(Uri host) => host.IsLoopback || proxy.IsBypassed(host);
}
