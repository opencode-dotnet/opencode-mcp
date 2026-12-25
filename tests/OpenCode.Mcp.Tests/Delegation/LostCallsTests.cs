using System.Globalization;
using System.Net;
using OpenCode.Mcp.Delegation;
using OpenCode.Sdk;

namespace OpenCode.Mcp.Tests.Delegation;

/// <summary>Checks what would need several servers and restarts.</summary>
public sealed class LostCallsTests
{
    private static readonly DelegateCall Call = new("Run the tests.", "/work", SessionId: null, Agent: null, Model: null, ReadOnly: false, Command: null, Isolation: null, "queue");

    /// <summary>The same task was done twice before the restart. The next call is stopped once, with the newest session, and the one after it is new.</summary>
    [Test]
    public async Task FindAsync_Should_Stop_A_Call_Only_Once()
    {
        using var handler = new Sessions(("ses_old", 2), ("ses_new", 1), ("ses_too_old", 11));
        using var client = new OpenCodeClient(new OpenCodeClientOptions { Endpoint = new Uri("http://127.0.0.1:1"), HttpHandler = handler });
        var lost = new LostCalls(TimeProvider.System);

        await Assert.That(await lost.FindAsync(client, Call, CancellationToken.None)).IsEqualTo("ses_new");
        await Assert.That(await lost.FindAsync(client, Call, CancellationToken.None)).IsNull();
    }

    /// <summary>Answers with sessions of another server that were made so many minutes ago for the same call.</summary>
    private sealed class Sessions(params (string Id, int Minutes)[] sessions) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            static string Ago(int minutes, int seconds) => DateTimeOffset.UtcNow.AddMinutes(-minutes).AddSeconds(seconds).ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture);
            var data = sessions.Select(static session => (session.Id, Created: Ago(session.Minutes, 0), Updated: Ago(session.Minutes, 1))).Select(static session => $$$"""
                {"id":"{{{session.Id}}}","projectID":"p","cost":0,"tokens":{"input":0,"output":0,"reasoning":0,"cache":{"read":0,"write":0}},"time":{"created":{{{session.Created}}},"updated":{{{session.Updated}}}},
                "metadata":{"opencode_mcp":{"server":"other","call":"{{{Call.Fingerprint}}}"}},"location":{"directory":"/work"}}
                """);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent($$$"""{"data":[{{{string.Join(',', data)}}}],"cursor":{}}""", null, "application/json"), RequestMessage = request });
        }
    }
}
