using System.Threading.Channels;
using OpenCode.Sdk;
using OpenCode.Sdk.Models;

namespace OpenCode.Mcp.Delegation;

/// <summary>Listens to OpenCode during a wait, and says when to look again. The events decide nothing else, so one that is missed costs only time.</summary>
/// <param name="isOfTask">Whether an event is about the task. It is called while a look runs.</param>
/// <param name="time">Measures the waiting.</param>
internal sealed class SessionEvents(Func<IEvent, bool> isOfTask, TimeProvider time)
{
    /// <summary>All others stay outside, for example each word of an answer.</summary>
    private static readonly EventSubscribeRequest Changes = new()
    {
        Types =
        [
            EventType.SessionCreated, EventType.SessionExecutionSucceeded, EventType.SessionExecutionFailed, EventType.SessionExecutionInterrupted,
            EventType.PermissionAsked, EventType.FormCreated, EventType.ExperimentalJobUpdated,
            // The user can pause a goal while nothing works.
            new("rpc.opencode.goal.changed"),
        ],
    };

    /// <summary>Holds at most one change, because one look sees all of them.</summary>
    private readonly Channel<bool> _changes = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });

    /// <summary>Listens until it is cancelled. All waits on one client share one stream.</summary>
    public Task ListenAsync(OpenCodeClient client, CancellationToken cancellationToken) => Task.WhenAll(ReadAsync(client, cancellationToken), WatchAsync(client, cancellationToken));

    /// <summary>Forgets what has happened, because a look sees all of it.</summary>
    public void Reset() => _changes.Reader.TryRead(out _);

    /// <summary>Waits until something has happened since the last look began, and says whether it has.</summary>
    public async Task<bool> WaitAsync(TimeSpan limit, CancellationToken cancellationToken)
    {
        using var timer = new CancellationTokenSource(limit, time);
        using var end = CancellationTokenSource.CreateLinkedTokenSource(timer.Token, cancellationToken);
        var change = _changes.Reader.WaitToReadAsync(end.Token).AsTask();
        await ((Task)change).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        cancellationToken.ThrowIfCancellationRequested();
        return !change.IsCanceled && await change.ConfigureAwait(false);
    }

    private async Task ReadAsync(OpenCodeClient client, CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var change in client.Events.SubscribeAsync(Changes, cancellationToken: cancellationToken).ConfigureAwait(false))
            {
                if (isOfTask(change))
                {
                    _changes.Writer.TryWrite(true);
                }
            }
        }
        catch (Exception error)
        {
            _changes.Writer.TryComplete(error);
            throw;
        }
    }

    /// <summary>The SDK connects again for ever. Only a look says whether OpenCode is gone.</summary>
    private async Task WatchAsync(OpenCodeClient client, CancellationToken cancellationToken)
    {
        await foreach (var state in client.Events.WatchConnectionAsync(cancellationToken).ConfigureAwait(false))
        {
            if (state.Status == EventConnectionStatus.Reconnecting)
            {
                _changes.Writer.TryWrite(true);
            }
        }
    }
}
