using OpenCode.Mcp;
using OpenCode.Mcp.Hosting;

// Every client in this process takes the proxy from here, so this comes before the first one.
HttpClient.DefaultProxy = new LocalBypassProxy(HttpClient.DefaultProxy);

// The generic host lifetime owns Ctrl+C and SIGTERM; the selector runs before any host exists.
return await McpApp.CreateApplication(Console.Error).RunAsync(args, CancellationToken.None).ConfigureAwait(false);
