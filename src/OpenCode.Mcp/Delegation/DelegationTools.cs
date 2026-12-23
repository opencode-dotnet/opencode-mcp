using System.ComponentModel;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.AI;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using OpenCode.Mcp.Hosting;
using OpenCode.Sdk;
using OpenCode.Sdk.Models;

namespace OpenCode.Mcp.Delegation;

/// <summary>Gives tasks to OpenCode and brings the answers back.</summary>
/// <param name="connection">The shared connection to OpenCode.</param>
/// <param name="identity">The name and version for our mark on a session.</param>
/// <param name="time">Measures the waiting.</param>
internal sealed partial class DelegationTools(OpenCodeConnection connection, ProductIdentity identity, TimeProvider time)
{
    private const int LongestWait = 3600;
    private const int LongestStop = 10;
    private const string Mark = "opencode_mcp";

#pragma warning disable MEAI001 // Microsoft marks the attribute as experimental. It gives an input the approved name, which our C# naming rules do not allow.
    /// <summary>Starts a session with the task and waits for its answer.</summary>
    [McpServerTool(Name = "delegate", Title = "OpenCode: delegate a task", ReadOnly = false, Destructive = true, Idempotent = false, OpenWorld = true)]
    [Description("Give a task to OpenCode, a separate coding agent, and get its answer. A longer task returns `running`; `next` says what to do. "
        + "OpenCode works with the user's own OpenCode permissions, not with this client's.")]
    public Task<SessionReport> DelegateAsync(
        [Description("The task. OpenCode does not see this conversation, so include what it needs to know. Name files by their path. "
            + "For a secret, name its file, never its value.")] string prompt,
        [Description("Absolute path of the project to work in.")] string directory,
        [AIParameterName("wait_seconds"), Description("How long to wait for the answer, at most 3600.")] int waitSeconds = 60,
        CancellationToken cancellationToken = default) =>
        RunAsync(prompt, directory, waitSeconds, cancellationToken);

    /// <summary>Waits for a session that a call has left running.</summary>
    [McpServerTool(Name = "wait", Title = "OpenCode: wait for a session", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Wait until an OpenCode session has finished, its background work included. `running` is not an error: call it again, or go on with other work.")]
    public Task<SessionReport> WaitAsync(
        [AIParameterName("session_id"), Description("The session to wait for.")] string sessionId,
        [AIParameterName("wait_seconds"), Description("At most 3600.")] int waitSeconds = 110,
        CancellationToken cancellationToken = default) =>
        ReportAsync(sessionId, waitSeconds, settles: true, cancellationToken);

    /// <summary>Reads a session as it is now.</summary>
    [McpServerTool(Name = "result", Title = "OpenCode: read a session", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Read an OpenCode session now, without waiting: its status, last answer and open requests. To wait for a running session, use `wait`.")]
    public Task<SessionReport> ReadAsync(
        [AIParameterName("session_id"), Description("The session to read.")] string sessionId,
        CancellationToken cancellationToken = default) =>
        ReportAsync(sessionId, waitSeconds: 0, settles: false, cancellationToken);

    /// <summary>Stops a session with everything that works for it.</summary>
    [McpServerTool(Name = "cancel", Title = "OpenCode: stop a session", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
    [Description("Stop an OpenCode session: its turn, its subagents and its background jobs. Files that it has changed stay changed.")]
    public Task<SessionReport> CancelAsync(
        [AIParameterName("session_id"), Description("The session to stop.")] string sessionId,
        CancellationToken cancellationToken = default) =>
        ReportAsync(sessionId, LongestStop, settles: false, cancellationToken, stops: true);

#pragma warning restore MEAI001

    private async Task<SessionReport> RunAsync(string prompt, string directory, int waitSeconds, CancellationToken cancellationToken)
    {
        if (!AbsolutePath().IsMatch(directory))
        {
            throw new McpException($"[invalid_arguments] `directory` must be an absolute path, not '{directory}'.");
        }

        var client = await connection.GetAsync(cancellationToken).ConfigureAwait(false);
        var created = await UseAsync(client, sessionId: null, () => client.Sessions.CreateSessionAsync(new SessionCreateRequest
        {
            Location = new LocationPublicRef { Directory = directory },
            Metadata = new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                [Mark] = JsonElement.Parse($$"""{"created_by":"{{identity.Name}}","version":"{{identity.Version}}"}"""),
            },
        }, cancellationToken: cancellationToken)).ConfigureAwait(false);
        var id = created.Session.Id;
        var session = client.Sessions.GetSessionClient(id);
        try
        {
            await UseAsync(client, id, () => session.PromptAsync(new SessionPromptRequest { Text = prompt }, cancellationToken: cancellationToken)).ConfigureAwait(false);
        }
        catch (McpException error) when (error.InnerException is OpenCodeApiException { Error: LocationNotFoundError })
        {
            // OpenCode creates a session in a directory that does not exist and says so only now.
            await UseAsync(client, id, () => session.RemoveAsync(cancellationToken: cancellationToken)).ConfigureAwait(false);
            throw new McpException($"[directory_not_found] OpenCode does not find the directory '{directory}'.", error);
        }

        return await ReportAsync(id, waitSeconds, settles: true, cancellationToken).ConfigureAwait(false);
    }

    private async Task<SessionReport> ReportAsync(string sessionId, int waitSeconds, bool settles, CancellationToken cancellationToken, bool stops = false)
    {
        var limit = TimeSpan.FromSeconds(Math.Clamp(waitSeconds, 0, LongestWait));
        var notes = new List<string>();
        if (waitSeconds > LongestWait)
        {
            notes.Add($"`wait_seconds` was cut to {LongestWait}.");
        }

        var start = time.GetTimestamp();
        OpenCodeClient? first = null;
        while (true)
        {
            var client = await connection.GetAsync(cancellationToken).ConfigureAwait(false);
            if (first is not null && first != client)
            {
                notes.Add("OpenCode stopped during this call and was connected again. A turn that it did not finish is `interrupted`.");
            }

            try
            {
                return await UseAsync(client, sessionId, async () =>
                {
                    var root = await client.Sessions.GetSessionClient(sessionId).GetAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
                    var isOurs = root.Session.Metadata?.ContainsKey(Mark) is true;
                    if (stops && !isOurs)
                    {
                        notes.Add("The session is the user's own, not one that `delegate` has started.");
                    }

                    var requests = new OpenRequests(client, isOurs, settles, notes);
                    var work = new SessionWork(client, sessionId, requests, time);
                    var left = limit - time.GetElapsedTime(start);
                    var ended = stops
                        ? await new SessionCancellation(client, work, notes).StopAsync(sessionId, left, cancellationToken).ConfigureAwait(false)
                        : await work.WaitAsync(left, cancellationToken).ConfigureAwait(false);
                    var report = await SessionReport.ReadAsync(client, sessionId, work, ended, notes, time.GetUtcNow(), cancellationToken).ConfigureAwait(false);
                    return stops && !ended ? report with { Next = "Something still works. Call `cancel` again, or tell the user to stop it in OpenCode." } : report;
                }).ConfigureAwait(false);
            }
            catch (McpException error) when (first is null && error.InnerException is OpenCodeTransportException or ObjectDisposedException)
            {
                first = client;
            }
        }
    }

    /// <summary>Runs a call and says in its errors what the calling model can do.</summary>
    private async Task<T> UseAsync<T>(OpenCodeClient client, string? sessionId, Func<Task<T>> call)
    {
        var session = sessionId is null ? "" : $" The session is {sessionId}.";
        try
        {
            return await call().ConfigureAwait(false);
        }
        catch (Exception error) when (error is OpenCodeTransportException or ObjectDisposedException)
        {
            connection.Doubt(client);
            throw new McpException("[opencode_unavailable] OpenCode does not answer: " + error.Message + " The next call tries again." + session, error);
        }
        catch (OpenCodeApiException error) when (error.Error is SessionNotFoundError)
        {
            throw new McpException("[session_not_found] OpenCode does not know this session." + session, error);
        }
        catch (OpenCodeException error)
        {
            throw new McpException("[opencode_error] " + error.Message + session, error);
        }
    }

    /// <summary>A path of Windows or of another system, because OpenCode can run on another one than this server.</summary>
    [GeneratedRegex(@"^(?:/|\\\\|[A-Za-z]:[\\/])", RegexOptions.ExplicitCapture | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex AbsolutePath();
}
