using ModelContextProtocol;
using OpenCode.Mcp.Hosting;
using OpenCode.Mcp.Hosting.Models;
using OpenCode.Sdk;

namespace OpenCode.Mcp.Delegation;

/// <summary>Holds the one connection to OpenCode that all calls share.</summary>
/// <param name="time">Measures the waiting.</param>
/// <param name="address">The OpenCode that the user has named, or null.</param>
internal class OpenCodeConnection(TimeProvider time, OpenCodeAddress? address = null) : IAsyncDisposable
{
    /// <summary>OpenCode is away for a moment when it restarts: the user's background service after an update, or the one in our container after a crash.</summary>
    private static readonly TimeSpan RestartLimit = TimeSpan.FromSeconds(5);

    /// <summary>A request to a process that ends can fail before the end of the process is known.</summary>
    private static readonly TimeSpan ExitLimit = TimeSpan.FromSeconds(1);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private OpenCodeServer? _server;
    private OpenCodeClient? _client;
    private volatile bool _isDoubtful;

    /// <summary>Returns the client of a running OpenCode: the user's background service, or an own server that ends with this one.</summary>
    /// <exception cref="McpException">No OpenCode is running and none could be started.</exception>
    public async Task<OpenCodeClient> GetAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (address is not null)
            {
                return await GetNamedAsync(address, cancellationToken).ConfigureAwait(false);
            }

            if (_client is { } current && _server is { } server && await IsUsableAsync(server, cancellationToken).ConfigureAwait(false))
            {
                _isDoubtful = false;
                return current;
            }

            var next = await ConnectAsync(_server is { OwnsProcess: false } ? RestartLimit : TimeSpan.Zero, cancellationToken).ConfigureAwait(false);
            _isDoubtful = false;
            if (_client is { } same && next.Endpoint == _server?.Endpoint && next.Password == _server.Password)
            {
                return same;
            }

            await EndServerAsync().ConfigureAwait(false);
            _server = next;
            _client = next.CreateClient();
            return _client;
        }
        catch (OpenCodeServerException error) when (IsNotReady(error))
        {
            throw new McpException("[opencode_unavailable] OpenCode is starting or stopping and is not ready yet. Call again in a moment.", error);
        }
        catch (OpenCodeServerException error) when (address is not null)
        {
            // The SDK names its own option there, and nobody here can set it.
            var reason = error.Message.Replace("; set OpenCodeServerResolveOptions.Password", "", StringComparison.Ordinal).TrimEnd('.');
            throw new McpException($"[opencode_unavailable] {reason}. The user has set this address, so no other OpenCode was tried. Tell the user to check it, and the password in {OpenCodeAddressPolicy.PasswordVariable}.", error);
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

    /// <summary>Makes the next call check whether this client's OpenCode is still there, because a request to it has failed.</summary>
    public void Doubt(OpenCodeClient client) => _isDoubtful |= client == _client;

    public async ValueTask DisposeAsync()
    {
        await EndServerAsync().ConfigureAwait(false);
        _gate.Dispose();
    }

    /// <summary>Finds the background service, or starts an own OpenCode, which would not see the turns that the service runs.</summary>
    /// <param name="limit">How long the service may be away.</param>
    /// <param name="cancellationToken">Stops the search and the start.</param>
    protected virtual async Task<OpenCodeServer> ConnectAsync(TimeSpan limit, CancellationToken cancellationToken)
    {
        var start = time.GetTimestamp();
        while (true)
        {
            var found = await OpenCodeServer.DiscoverAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            if (found is not null || time.GetElapsedTime(start) >= limit)
            {
                return found ?? await StartAsync(cancellationToken).ConfigureAwait(false);
            }

            await Task.Delay(TimeSpan.FromSeconds(0.25), time, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Connects to the OpenCode that the user has named, and to no other one.</summary>
    private async Task<OpenCodeClient> GetNamedAsync(OpenCodeAddress named, CancellationToken cancellationToken)
    {
        var start = time.GetTimestamp();
        while (_client is null || _isDoubtful)
        {
            try
            {
                var found = await OpenCodeServer.ResolveAsync(new OpenCodeServerResolveOptions { Endpoint = named.Endpoint, Password = named.Password }, cancellationToken).ConfigureAwait(false);
                await using var _ = found.ConfigureAwait(false);
                _client ??= found.CreateClient();
                _isDoubtful = false;
            }
            catch (OpenCodeServerException error) when (IsRestarting(error) && time.GetElapsedTime(start) < RestartLimit)
            {
                await Task.Delay(TimeSpan.FromSeconds(0.25), time, cancellationToken).ConfigureAwait(false);
            }
        }

        return _client;
    }

    /// <summary>Before OpenCode can say that it is not ready, nobody answers. That can also be a wrong address when it has never worked.</summary>
    private bool IsRestarting(OpenCodeServerException error) =>
        IsNotReady(error) || (_client is not null && error.InnerException is OpenCodeTransportException { InnerException: HttpRequestException });

    private static bool IsNotReady(OpenCodeServerException error) => error.InnerException is OpenCodeApiException { Status: 503 };

    private static Task<OpenCodeServer> StartAsync(CancellationToken cancellationToken) => OpenCodeServer.StartAsync(new OpenCodeServerOptions
    {
        ReadinessTimeout = TimeSpan.FromSeconds(25),
        // OpenCode's model could read the token of this server and call it.
        Environment = new Dictionary<string, string>(StringComparer.Ordinal) { [HttpAuthorizationPolicy.TokenVariable] = "" },
    }, cancellationToken);

    /// <summary>An own OpenCode stays as long as its process lives. Other tasks can work in it, so one failed request must not end it.</summary>
    private async Task<bool> IsUsableAsync(OpenCodeServer server, CancellationToken cancellationToken)
    {
        if (!server.OwnsProcess)
        {
            return !_isDoubtful;
        }

        if (_isDoubtful)
        {
            await Task.Delay(ExitLimit, time, cancellationToken).ConfigureAwait(false);
        }

        return !server.Exited.IsCompleted;
    }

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
