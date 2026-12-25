using System.Collections.Concurrent;
using System.Security.Cryptography;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace OpenCode.Mcp.Hosting;

/// <summary>
/// Keeps the calls that work while no request waits for them. Over HTTP nothing connects two requests, and a client gives up a request that takes too long. So a request is answered in time with a
/// number, and the client comes back with it by itself.
/// </summary>
/// <param name="services">The services of the server.</param>
/// <param name="lifetime">Says when the server stops.</param>
/// <param name="time">Measures the waiting.</param>
internal sealed class KeptCalls(IServiceProvider services, IHostApplicationLifetime lifetime, TimeProvider time)
{
    /// <summary>Many clients give up after 60 seconds.</summary>
    private static readonly TimeSpan LongestRequest = TimeSpan.FromSeconds(50);

    /// <summary>A client that is there comes back at once.</summary>
    private static readonly TimeSpan LongestAbsence = TimeSpan.FromMinutes(1);

    /// <summary>A user may think about a dialog, but not for ever.</summary>
    private static readonly TimeSpan LongestDialog = TimeSpan.FromHours(1);

    private readonly ConcurrentDictionary<string, KeptCall> _away = new(StringComparer.Ordinal);

    /// <summary>Runs a tool, and keeps its work when it needs more than this request.</summary>
    /// <exception cref="InputRequiredException">The client must come back.</exception>
    /// <exception cref="McpException">Nobody knows the number.</exception>
    public async ValueTask<CallToolResult> RunAsync(McpRequestHandler<CallToolRequestParams, CallToolResult> tool, RequestContext<CallToolRequestParams> request, CancellationToken cancellationToken)
    {
        var call = await FindAsync(tool, request).ConfigureAwait(false);
        await call.WaitAsync(call.Rounds < 10 ? LongestRequest : Timeout.InfiniteTimeSpan, time, cancellationToken).ConfigureAwait(false);
        if (!call.HasEnded && !cancellationToken.IsCancellationRequested)
        {
            var number = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
            var answer = call.ComeBack(number);
            _away[number] = call;
            _ = ForgetAsync(number, answer.Result.InputRequests is null ? LongestAbsence : LongestDialog);
            throw answer;
        }

        using (call)
        {
            // A request that breaks is a client that gives up, as over stdio.
            await (call.HasEnded ? Task.CompletedTask : call.GiveUpAsync()).ConfigureAwait(false);
            return await call.ReadAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Finds the call that the client comes back to, or starts a new one.</summary>
    private async Task<KeptCall> FindAsync(McpRequestHandler<CallToolRequestParams, CallToolResult> tool, RequestContext<CallToolRequestParams> request)
    {
        if (request.Params.RequestState is not { } number)
        {
            return new KeptCall(tool, request, services, lifetime.ApplicationStopping);
        }

        if (_away.TryRemove(number, out var call) && call.Tool == request.Params.Name)
        {
            call.Take(request.Params.InputResponses);
            return call;
        }

        await DropAsync(call).ConfigureAwait(false);
        throw new McpException("[unknown_call] This server does not know this call any more. `sessions` finds the task, and `wait` waits for it.");
    }

    /// <summary>Gives a call up when its client does not come back.</summary>
    private async Task ForgetAsync(string number, TimeSpan limit)
    {
        await Task.Delay(limit, time, lifetime.ApplicationStopping).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        _away.TryRemove(number, out var call);
        await DropAsync(call).ConfigureAwait(false);
    }

    private static async Task DropAsync(KeptCall? call)
    {
        using (call)
        {
            await (call?.GiveUpAsync() ?? Task.CompletedTask).ConfigureAwait(false);
        }
    }
}
