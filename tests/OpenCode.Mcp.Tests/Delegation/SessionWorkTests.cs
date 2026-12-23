using System.Net;
using OpenCode.Mcp.Delegation;
using OpenCode.Mcp.Hosting.Models;
using OpenCode.Sdk;

namespace OpenCode.Mcp.Tests.Delegation;

/// <summary>Checks the cases of the rule that nobody can force from outside of the program.</summary>
public sealed class SessionWorkTests
{
    /// <summary>A look reads the jobs, then the turn starts one and ends, and then the look reads the rest and finds nothing.</summary>
    [Test]
    public async Task WaitAsync_Should_Look_Twice_Before_It_Calls_The_Work_Ended()
    {
        using var handler = new QuietOpenCode { HasLateJob = true };
        using var client = new OpenCodeClient(new OpenCodeClientOptions { Endpoint = new Uri("http://127.0.0.1:1"), HttpHandler = handler });

        var ended = await new SessionWork(client, "ses_task", new OpenRequests(client, isOurs: true, InteractionMode.AskUser, dialog: null, []), TimeProvider.System).WaitAsync(TimeSpan.Zero, CancellationToken.None);

        await Assert.That(ended).IsFalse();
    }

    /// <summary>Another client can leave a message that starts no turn, and the task must not wait for it.</summary>
    [Test]
    public async Task WaitAsync_Should_End_When_A_Message_Waits_And_Starts_Nothing()
    {
        using var handler = new QuietOpenCode();
        using var client = new OpenCodeClient(new OpenCodeClientOptions { Endpoint = new Uri("http://127.0.0.1:1"), HttpHandler = handler });
        var work = new SessionWork(client, "ses_task", new OpenRequests(client, isOurs: true, InteractionMode.AskUser, dialog: null, []), TimeProvider.System);

        await Assert.That(await work.WaitAsync(TimeSpan.FromSeconds(30), CancellationToken.None)).IsTrue();
        await Assert.That(work.Waiting).IsEqualTo(1);
    }

    /// <summary>
    /// An OpenCode in which no turn of the task runs and a message waits. The session of somebody else is active and already deleted. A job can be there from the
    /// second look on.
    /// </summary>
    private sealed class QuietOpenCode : HttpMessageHandler
    {
        private int _looks;

        public bool HasLateJob { get; init; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.RequestUri!.AbsolutePath switch
            {
                "/api/experimental/job" when HasLateJob && _looks++ > 0 => """{"data":[{"kind":"codemode","id":"job","sessionID":"ses_task","status":"running","time":{"started":1}}]}""",
                "/api/session/active" => """{"data":{"ses_gone":{"type":"running"}}}""",
                "/api/session/ses_gone" => """{"_tag":"SessionNotFoundError","sessionID":"ses_gone","message":"gone"}""",
                "/api/session/ses_task/inbox" when !HasLateJob => """{"data":[{"type":"left","id":"msg_left"}]}""",
                "/api/session" => """{"data":[],"cursor":{}}""",
                "/api/session/ses_task" => """{"data":{"id":"ses_task","projectID":"p","cost":0,"tokens":{"input":0,"output":0,"reasoning":0,"cache":{"read":0,"write":0}},"time":{"created":1,"updated":1},"location":{"directory":"/work"}}}""",
                _ => """{"location":{"directory":"/work"},"data":[]}""",
            };
            return Task.FromResult(new HttpResponseMessage(body.Contains("_tag", StringComparison.Ordinal) ? HttpStatusCode.NotFound : HttpStatusCode.OK) { Content = new StringContent(body, null, "application/json"), RequestMessage = request });
        }
    }
}
