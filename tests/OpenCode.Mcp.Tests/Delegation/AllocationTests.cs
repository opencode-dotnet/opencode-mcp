using System.Globalization;
using System.Net;
using System.Text;
using ModelContextProtocol;
using OpenCode.Mcp.Delegation;
using OpenCode.Mcp.Hosting;
using OpenCode.Mcp.Hosting.Models;

namespace OpenCode.Mcp.Tests.Delegation;

/// <summary>
/// Keeps the memory from growing unnoticed. A client can wait for hours, and each look at OpenCode costs again. The numbers are recorded, and a saving is recorded too. An update of the MCP SDK,
/// the OpenCode SDK or .NET can move them.
/// </summary>
public sealed class AllocationTests
{
    private const int TolerancePercent = 5;

    /// <summary>Counts the bytes of one call. More than five percent beside the recorded number is red, in both directions.</summary>
    [Test]
    [Arguments("wait", 54_560)]
    [Arguments("delegate", 72_088)]
    [Arguments("result", 72_736)]
    [Arguments("reply", 255_560)]
    public async Task Each_Tool_Should_Allocate_What_Is_Recorded(string tool, long recorded)
    {
        using var requests = new FinishedAtOnce { IsBusy = tool != "result", Asks = tool == "reply" };
        await using var server = new OpenCodeConnectionTests.OwnOpenCode(requests);
        await using var connection = new OpenCodeConnectionTests.Connection(server);
        var time = new NoTime();
        var measured = Count(tool, requests, new DelegationTools(connection, new ProductIdentity(), new Interaction(InteractionMode.Orchestrator, InteractionMode.Orchestrator), SessionPolicy.Inherit, new LostCalls(time), time));

        await Assert.That(Math.Abs(measured - recorded) * 100).IsLessThanOrEqualTo(recorded * TolerancePercent).Because(string.Create(CultureInfo.InvariantCulture, $"`{tool}` allocates {measured} bytes, and {recorded} are recorded"));
    }

    /// <summary>An OpenCode that hangs must not hold a call that only reads until the client gives up, because then the calling model learns nothing.</summary>
    [Test]
    [Arguments("result")]
    [Arguments("sessions")]
    [Arguments("catalog")]
    public async Task A_Call_That_Only_Reads_Should_End_When_OpenCode_Hangs(string tool)
    {
        using var requests = new Hanging();
        await using var server = new OpenCodeConnectionTests.OwnOpenCode(requests);
        await using var connection = new OpenCodeConnectionTests.Connection(server);
        var time = new NoTime { EndsLongWaits = true };
        var tools = new DelegationTools(connection, new ProductIdentity(), new Interaction(InteractionMode.Orchestrator, InteractionMode.Orchestrator), SessionPolicy.Inherit, new LostCalls(time), time);

        await Assert.That(async () => _ = tool switch
        {
            "result" => (object)await tools.ReadAsync(null!, "ses_task"),
            "sessions" => await tools.FindAsync(),
            _ => await tools.ListAsync("/work"),
        }).Throws<McpException>().WithMessageMatching("[opencode_slow]*");
    }

    /// <summary>
    /// The least of ten runs counts, because the first ones cost more. Each answer is there at once, so a call stays on this thread, and nothing that runs beside it counts.
    /// </summary>
    private static long Count(string tool, FinishedAtOnce requests, DelegationTools tools)
    {
        var least = long.MaxValue;
        for (var run = 0; run < 10; run++)
        {
            requests.IsAnswered = false;
            var before = GC.GetAllocatedBytesForCurrentThread();
            var call = tool switch
            {
                "delegate" => tools.DelegateAsync(null!, "Repair the test.", "/work", waitSeconds: 0),
                "wait" => tools.WaitAsync(null!, FinishedAtOnce.Session, waitSeconds: 0),
                "reply" => tools.ReplyAsync(null!, FinishedAtOnce.Session, "per_1", "once", waitSeconds: 0),
                _ => tools.ReadAsync(null!, FinishedAtOnce.Session),
            };
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
            if (!call.IsCompletedSuccessfully)
            {
                throw new InvalidOperationException("The call has left this thread or failed.", call.Exception);
            }
        }

        return least;
    }

    /// <summary>Every pause is over at once. The limit of a call is not, unless a test wants that.</summary>
    private sealed class NoTime : TimeProvider
    {
        public bool EndsLongWaits { get; init; }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            if (EndsLongWaits || dueTime < TimeSpan.FromSeconds(50))
            {
                callback(state);
            }

            return System.CreateTimer(static _ => { }, null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>An OpenCode that takes every request and answers none.</summary>
    private sealed class Hanging : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            new TaskCompletionSource<HttpResponseMessage>().Task.WaitAsync(cancellationToken);
    }

    /// <summary>An OpenCode with one session that works, asks for a change of 10,000 characters, or has finished.</summary>
    internal sealed class FinishedAtOnce : HttpMessageHandler
    {
        public const string Session = "ses_task";
        private const string Info = """
            {"id":"ses_task","projectID":"p","cost":0.1,"tokens":{"input":0,"output":0,"reasoning":0,"cache":{"read":0,"write":0}},"time":{"created":1,"updated":1},"outcome":"succeeded",
            "metadata":{"opencode_mcp":{}},"location":{"directory":"/work"}}
            """;
        private static readonly string Patch = string.Concat(Enumerable.Repeat("+    var total = lines.Sum(line => line.Amount * rate);\\n", 180));

        private readonly Dictionary<string, byte[]> _bodies = new(StringComparer.Ordinal)
        {
            ["/api/session/ses_task"] = Data(Info),
            ["/api/session/ses_task/message"] = Data("""
                [{"id":"msg_3","type":"idle","outcome":"succeeded","time":{"created":1}},
                {"id":"msg_2","type":"assistant","agent":"build","model":{"id":"m","providerID":"p"},"time":{"created":1},"content":[{"type":"text","text":"Done."}]},
                {"id":"msg_1","type":"user","text":"Repair the test.","time":{"created":1}}]
                """),
            ["/api/session/ses_task/diff"] = Data("""[{"file":"a.cs","patch":"+x","additions":1,"deletions":0,"status":"modified"}]"""),
            ["/api/session/ses_task/prompt"] = Data("""{"id":"msg_1","sessionID":"ses_task","time":{"created":1},"type":"user","payload":{"text":"x"},"delivery":"queue"}"""),
            ["busy"] = Data("""{"ses_task":{"type":"running"}}"""),
            ["idle"] = Data("{}"),
            ["asking"] = Data("""[{"id":"per_1","sessionID":"ses_task","action":"edit","resources":["a.cs"],"metadata":{"files":[{"file":"a.cs","status":"modified","patch":"PATCH"}]}}]"""
                .Replace("PATCH", Patch, StringComparison.Ordinal)),
            ["/api/plugin"] = Data("""[{"id":"opencode.goal","source":{"type":"internal"},"features":{},"state":{"status":"active"}}]"""),
            ["/api/rpc/opencode.goal/get"] = """{"output":null}"""u8.ToArray(),
            ["nothing"] = Data("[]"),
        };

        public bool IsBusy { get; init; }

        public bool Asks { get; init; }

        public bool IsAnswered { get; set; }

        /// <summary>Gets the end of the path whose request loses its connection once, from the answer on.</summary>
        public string? Breaks { get; set; }

        /// <summary>Gets whether the answer has an effect although its connection breaks.</summary>
        public bool ArrivesBroken { get; init; }

        /// <summary>Gets how often an answer was sent.</summary>
        public int Answers { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            var isReply = path.EndsWith("/reply", StringComparison.Ordinal);
            Answers += isReply ? 1 : 0;
            if (Answers > 0 && Breaks is { } end && path.EndsWith(end, StringComparison.Ordinal))
            {
                Breaks = null;
                IsAnswered |= ArrivesBroken;
                throw new HttpRequestException("The connection broke.");
            }

            IsAnswered |= isReply;
            var name = path switch
            {
                "/api/session/active" => IsBusy ? "busy" : "idle",
                "/api/session/ses_task/permission" when Asks && !IsAnswered => "asking",
                "/api/session" when request.Method == HttpMethod.Post => "/api/session/ses_task",
                _ => _bodies.ContainsKey(path) ? path : "nothing",
            };
            return Task.FromResult(new HttpResponseMessage(isReply ? HttpStatusCode.NoContent : HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(_bodies[name]) { Headers = { ContentType = new("application/json") } },
                RequestMessage = request,
            });
        }

        private static byte[] Data(string data) => Encoding.UTF8.GetBytes("""{"location":{"directory":"/work"},"cursor":{},"data":""" + data + "}");
    }
}
