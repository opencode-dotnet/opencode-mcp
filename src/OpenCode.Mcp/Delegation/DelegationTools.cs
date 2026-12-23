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
        UseAsync(client => StartAsync(client, prompt, directory, waitSeconds, cancellationToken), cancellationToken);

    /// <summary>Waits for a session that a call has left running.</summary>
    [McpServerTool(Name = "wait", Title = "OpenCode: wait for a session", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Wait until an OpenCode session has finished, its background work included. `running` is not an error: call it again, or go on with other work.")]
    public Task<SessionReport> WaitAsync(
        [AIParameterName("session_id"), Description("The session to wait for.")] string sessionId,
        [AIParameterName("wait_seconds"), Description("At most 3600.")] int waitSeconds = 110,
        CancellationToken cancellationToken = default) =>
        UseAsync(client => WaitAsync(client, sessionId, waitSeconds, cancellationToken), cancellationToken);

#pragma warning restore MEAI001

    private async Task<SessionReport> StartAsync(OpenCodeClient client, string prompt, string directory, int waitSeconds, CancellationToken cancellationToken)
    {
        if (!AbsolutePath().IsMatch(directory))
        {
            throw new McpException($"[invalid_arguments] `directory` must be an absolute path, not '{directory}'.");
        }

        var created = await client.Sessions.CreateSessionAsync(new SessionCreateRequest
        {
            Location = new LocationPublicRef { Directory = directory },
            Metadata = new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["opencode_mcp"] = JsonElement.Parse($$"""{"created_by":"{{identity.Name}}","version":"{{identity.Version}}"}"""),
            },
        }, cancellationToken: cancellationToken).ConfigureAwait(false);
        var session = client.Sessions.GetSessionClient(created.Session.Id);
        try
        {
            await session.PromptAsync(new SessionPromptRequest { Text = prompt }, cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        catch (OpenCodeApiException error) when (error.Error is LocationNotFoundError)
        {
            // OpenCode creates a session in a directory that does not exist and says so only now.
            await session.RemoveAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            throw new McpException($"[directory_not_found] OpenCode does not find the directory '{directory}'.", error);
        }

        return await WaitAsync(client, created.Session.Id, waitSeconds, cancellationToken).ConfigureAwait(false);
    }

    private async Task<SessionReport> WaitAsync(OpenCodeClient client, string sessionId, int waitSeconds, CancellationToken cancellationToken)
    {
        var limit = TimeSpan.FromSeconds(Math.Clamp(waitSeconds, 0, LongestWait));
        var ended = await new SessionWork(client, sessionId, time).WaitAsync(limit, cancellationToken).ConfigureAwait(false);
        return await SessionReport.ReadAsync(client, sessionId, ended, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Runs a call and says in its errors what the calling model can do.</summary>
    private async Task<SessionReport> UseAsync(Func<OpenCodeClient, Task<SessionReport>> call, CancellationToken cancellationToken)
    {
        var client = await connection.GetAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await call(client).ConfigureAwait(false);
        }
        catch (Exception error) when (error is OpenCodeTransportException or ObjectDisposedException)
        {
            connection.Forget(client);
            throw new McpException("[opencode_unavailable] OpenCode does not answer any more: " + error.Message + " The next call connects again.", error);
        }
        catch (OpenCodeApiException error) when (error.Error is SessionNotFoundError)
        {
            throw new McpException("[session_not_found] OpenCode does not know this session.", error);
        }
        catch (OpenCodeException error)
        {
            throw new McpException("[opencode_error] " + error.Message, error);
        }
    }

    /// <summary>A path of Windows or of another system, because OpenCode can run on another one than this server.</summary>
    [GeneratedRegex(@"^(?:/|\\\\|[A-Za-z]:[\\/])", RegexOptions.ExplicitCapture | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex AbsolutePath();
}
