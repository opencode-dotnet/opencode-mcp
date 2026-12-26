using System.Collections.Concurrent;
using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using ModelContextProtocol;
using OpenCode.Mcp.Delegation;
using OpenCode.Mcp.Hosting;
using OpenCode.Mcp.Hosting.Models;
using OpenCode.Sdk;

namespace OpenCode.Mcp.Tests.Delegation;

/// <summary>Checks when an own OpenCode is replaced, because no test can make a request to a real one fail while its process lives.</summary>
public sealed class OpenCodeConnectionTests
{
    /// <summary>All tasks share one OpenCode, so a failed request of one task must not end the work of another.</summary>
    [Test]
    public async Task GetAsync_Should_Keep_The_Own_OpenCode_When_A_Request_Fails()
    {
        using var requests = new Requests();
        await using var server = new OwnOpenCode(requests);
        await using var connection = new Connection(server);
        var tools = new DelegationTools(connection, new ProductIdentity(), new Interaction(InteractionMode.AskUser, InteractionMode.AskUser), SessionPolicy.Inherit, new LostCalls(TimeProvider.System), TimeProvider.System);
        var other = tools.WaitAsync(null!, "ses_other");
        await requests.WaitForOtherTaskAsync(CancellationToken.None);

        var report = await tools.WaitAsync(null!, "ses_unlucky", waitSeconds: 0);
        await Assert.That(requests.Failures).IsEqualTo(1);
        await Assert.That(report.Notes).IsNull().Because("OpenCode did not stop");
        await Assert.That(server.Ends).IsEqualTo(0);

        requests.OtherTaskWorks = false;
        await Assert.That((await other).Status).IsEqualTo("idle");
    }

    /// <summary>One crash of OpenCode must not break every later task until the user starts this server again.</summary>
    [Test]
    public async Task GetAsync_Should_Replace_The_Own_OpenCode_When_It_Has_Ended()
    {
        using var requests = new Requests();
        await using var ended = new OwnOpenCode(requests, hasEnded: true);
        await using var next = new OwnOpenCode(requests);
        await using var connection = new Connection(ended, next);
        var client = await connection.GetAsync(CancellationToken.None);

        await Assert.That(await connection.GetAsync(CancellationToken.None)).IsNotSameReferenceAs(client);
    }

    /// <summary>When the connection breaks, nobody knows whether an answer has arrived. A second one would be an error, or would answer something else.</summary>
    [Test]
    [Arguments("/reply", false, "input_required")]
    [Arguments("/reply", true, "running")]
    [Arguments("/active", false, "running")]
    public async Task ReplyAsync_Should_Send_Its_Answer_Once_When_The_Connection_Breaks(string path, bool hasArrived, string status)
    {
        using var requests = new AllocationTests.FinishedAtOnce { IsBusy = true, Asks = true, Breaks = path, ArrivesBroken = hasArrived };
        await using var server = new OwnOpenCode(requests);
        await using var connection = new Connection(server);
        var tools = new DelegationTools(connection, new ProductIdentity(), new Interaction(InteractionMode.Orchestrator, InteractionMode.Orchestrator), SessionPolicy.Inherit, new LostCalls(TimeProvider.System), TimeProvider.System);

        await Assert.That((await tools.ReplyAsync(null!, AllocationTests.FinishedAtOnce.Session, "per_1", "once", waitSeconds: 0)).Status).IsEqualTo(status);
        await Assert.That(requests.Answers).IsEqualTo(1);
    }

    /// <summary>After a crash OpenCode starts again in our container. First nobody answers, then it answers 503 until it is ready. Its address and its password were right all the time.</summary>
    [Test]
    public async Task GetAsync_Should_Wait_While_The_Named_OpenCode_Starts_Again()
    {
        const int nobody = 0;
        var answers = new ConcurrentQueue<int>([503, 200, nobody, 503, 200]);
        var builder = WebApplication.CreateSlimBuilder(["--urls", "http://127.0.0.1:0"]);
        builder.Logging.ClearProviders();
        await using var openCode = builder.Build();
        openCode.Run(context =>
        {
            answers.TryDequeue(out var status);
            if (status == nobody)
            {
                context.Abort();
                return Task.CompletedTask;
            }

            context.Response.StatusCode = status;
            return context.Response.WriteAsJsonAsync(new { version = "2.6.7", pid = 1, urls = Array.Empty<string>(), paths = new { tmp = "/tmp" } });
        });
        await openCode.StartAsync();
        await using var connection = new OpenCodeConnection(TimeProvider.System, new OpenCodeAddress(new Uri(openCode.Urls.Single()), "right"));

        var client = await connection.GetAsync(CancellationToken.None);
        await Assert.That(answers.Count).IsEqualTo(3);
        connection.Doubt(client);
        await Assert.That(await connection.GetAsync(CancellationToken.None)).IsSameReferenceAs(client);
        await Assert.That(answers).IsEmpty();

        answers.Enqueue(503);
        await using var late = new OpenCodeConnection(new HurriedTime(), new OpenCodeAddress(new Uri(openCode.Urls.Single()), "right"));
        await Assert.That(() => late.GetAsync(CancellationToken.None)).Throws<McpException>().WithMessage("[opencode_unavailable] OpenCode is starting or stopping and is not ready yet. Call again in a moment.", StringComparison.Ordinal);
    }

    /// <summary>Ten seconds pass between two looks at the clock.</summary>
    private sealed class HurriedTime : TimeProvider
    {
        private int _looks;

        public override long GetTimestamp() => 10 * TimestampFrequency * _looks++;
    }

    internal sealed class Connection(params OpenCodeServer[] servers) : OpenCodeConnection(TimeProvider.System)
    {
        private int _next;

        protected override Task<OpenCodeServer> ConnectAsync(TimeSpan limit, CancellationToken cancellationToken) => Task.FromResult(servers[_next++]);
    }

    /// <summary>An own OpenCode whose process lives, or has ended after its start.</summary>
    internal sealed class OwnOpenCode(HttpMessageHandler requests, bool hasEnded = false) : OpenCodeServer
    {
        public int Ends { get; private set; }

        public override bool OwnsProcess => true;

        public override Uri Endpoint { get; } = new("http://127.0.0.1:1");

        public override string Password { get; } = Guid.NewGuid().ToString();

        public override Task<OpenCodeServerExit> Exited { get; } = hasEnded
            ? Task.FromCanceled<OpenCodeServerExit>(new CancellationToken(canceled: true))
            : new TaskCompletionSource<OpenCodeServerExit>().Task;

        public override OpenCodeClient CreateClient(Action<OpenCodeClientOptions>? configure = null) => new(new OpenCodeClientOptions { Endpoint = Endpoint, HttpHandler = requests });

        public override ValueTask DisposeAsync()
        {
            Ends++;
            return base.DisposeAsync();
        }
    }

    /// <summary>Breaks the first request about one session, while the task of another one works.</summary>
    private sealed class Requests : HttpMessageHandler
    {
        private readonly TaskCompletionSource _otherTaskIsRead = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public bool OtherTaskWorks { get; set; } = true;

        public int Failures { get; private set; }

        public Task WaitForOtherTaskAsync(CancellationToken token) => _otherTaskIsRead.Task.WaitAsync(token);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!;
            if (Failures == 0 && uri.PathAndQuery.Contains("ses_unlucky", StringComparison.Ordinal))
            {
                Failures++;
                throw new HttpRequestException("The connection was lost.");
            }

            var works = OtherTaskWorks && uri.AbsolutePath == "/api/experimental/job" && uri.Query.Contains("ses_other", StringComparison.Ordinal);
            if (works)
            {
                _otherTaskIsRead.TrySetResult();
            }

            var body = uri.AbsolutePath switch
            {
                _ when works => """{"data":[{"kind":"codemode","id":"job","sessionID":"ses_other","status":"running","time":{"started":1}}]}""",
                "/api/session/active" => """{"data":{}}""",
                "/api/session/ses_other" or "/api/session/ses_unlucky" => """
                    {"data":{"id":"ses_x","projectID":"p","cost":0,"tokens":{"input":0,"output":0,"reasoning":0,"cache":{"read":0,"write":0}},
                    "outcome":"succeeded","time":{"created":1,"updated":1},"location":{"directory":"/work"}}}
                    """,
                _ => """{"location":{"directory":"/work"},"data":[],"cursor":{}}""",
            };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, null, "application/json"), RequestMessage = request });
        }
    }
}
