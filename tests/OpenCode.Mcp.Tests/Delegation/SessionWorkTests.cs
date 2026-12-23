using System.Net;
using OpenCode.Mcp.Delegation;
using OpenCode.Sdk;

namespace OpenCode.Mcp.Tests.Delegation;

/// <summary>Checks the one case of the rule that nobody can force from outside of the program.</summary>
public sealed class SessionWorkTests
{
    /// <summary>A look reads the jobs, then the turn starts one and ends, and then the look reads the rest and finds nothing.</summary>
    [Test]
    public async Task WaitAsync_Should_Look_Twice_Before_It_Calls_The_Work_Ended()
    {
        using var handler = new LateJob();
        using var client = new OpenCodeClient(new OpenCodeClientOptions { Endpoint = new Uri("http://127.0.0.1:1"), HttpHandler = handler });

        var ended = await new SessionWork(client, "ses_task", TimeProvider.System).WaitAsync(TimeSpan.Zero, CancellationToken.None);

        await Assert.That(ended).IsFalse();
    }

    /// <summary>An OpenCode in which nothing works, except for a job that is there from the second look on.</summary>
    private sealed class LateJob : HttpMessageHandler
    {
        private int _looks;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.RequestUri!.AbsolutePath switch
            {
                "/api/experimental/job" when _looks++ > 0 => """{"data":[{"kind":"shell","id":"job","sessionID":"ses_task","status":"running","time":{"started":1},"shellID":"sh_1","command":"build"}]}""",
                "/api/session/active" => """{"data":{}}""",
                "/api/session" => """{"data":[],"cursor":{}}""",
                _ => """{"data":[]}""",
            };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, null, "application/json"), RequestMessage = request });
        }
    }
}
