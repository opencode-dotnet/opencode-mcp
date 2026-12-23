using ModelContextProtocol;
using OpenCode.Mcp.Hosting;
using OpenCode.Sdk;

namespace OpenCode.Mcp.Delegation;

/// <summary>Holds the one connection to OpenCode that all calls share.</summary>
internal sealed class OpenCodeConnection : IAsyncDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private OpenCodeServer? _server;
    private OpenCodeClient? _client;

    /// <summary>Returns the client of a running OpenCode: the user's background service, or an own server that ends with this one.</summary>
    /// <exception cref="McpException">No OpenCode is running and none could be started.</exception>
    public async Task<OpenCodeClient> GetAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_client is { } current && _server is not { OwnsProcess: true, Exited.IsCompleted: true })
            {
                return current;
            }

            await EndServerAsync().ConfigureAwait(false);
            _server = await OpenCodeServer.DiscoverAsync(cancellationToken: cancellationToken).ConfigureAwait(false)
                ?? await StartAsync(cancellationToken).ConfigureAwait(false);
            _client = _server.CreateClient();
            return _client;
        }
        catch (OpenCodeServerException error)
        {
            throw new McpException("[opencode_unavailable] OpenCode is not running and did not start: " + error.Message
                + " Tell the user to install OpenCode or to start its background service.", error);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Makes the next call connect again, because this client's OpenCode does not answer any more.</summary>
    public void Forget(OpenCodeClient client) => Interlocked.CompareExchange(ref _client, null, client);

    public async ValueTask DisposeAsync()
    {
        await EndServerAsync().ConfigureAwait(false);
        _gate.Dispose();
    }

    private static Task<OpenCodeServer> StartAsync(CancellationToken cancellationToken) => OpenCodeServer.StartAsync(new OpenCodeServerOptions
    {
        ReadinessTimeout = TimeSpan.FromSeconds(25),
        // OpenCode's model could read the token of this server and call it.
        Environment = new Dictionary<string, string>(StringComparer.Ordinal) { [HttpAuthorizationPolicy.TokenVariable] = "" },
    }, cancellationToken);

    private async ValueTask EndServerAsync()
    {
        _client?.Dispose();
        _client = null;
        if (_server is { } server)
        {
            _server = null;
            await server.DisposeAsync().ConfigureAwait(false);
        }
    }
}
