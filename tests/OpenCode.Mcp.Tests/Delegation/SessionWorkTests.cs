using System.IO.Pipelines;
using System.Net;
using System.Text;
using OpenCode.Mcp.Delegation;
using OpenCode.Mcp.Hosting.Models;
using OpenCode.Sdk;

namespace OpenCode.Mcp.Tests.Delegation;

/// <summary>Checks the cases of the rule that nobody can force from outside of the program.</summary>
public sealed class SessionWorkTests
{
    /// <summary>A look reads the jobs, then the turn starts one and ends, and then the look reads the rest and finds nothing. A job that has ended still counts until its report is in the inbox.</summary>
    [Test]
    [Arguments("running")]
    [Arguments("completed")]
    public async Task WaitAsync_Should_Look_Twice_Before_It_Calls_The_Work_Ended(string status)
    {
        using var handler = new QuietOpenCode { LateJob = status };
        using var client = new OpenCodeClient(new OpenCodeClientOptions { Endpoint = new Uri("http://127.0.0.1:1"), HttpHandler = handler });

        var ended = await new SessionWork(client, "ses_task", new OpenRequests(client, isOurs: true, new Interaction(InteractionMode.AskUser, InteractionMode.AskUser), dialog: null, isLooking: true, []), TimeProvider.System).WaitAsync(TimeSpan.Zero, CancellationToken.None);

        await Assert.That(ended).IsFalse();
    }

    /// <summary>A report can get lost, and after a crash a job never ends. No event tells that. So a job may be silent for fifteen seconds, counted from the look that finds it silent, and the next look comes when they are over.</summary>
    [Test]
    public async Task WaitAsync_Should_Give_A_Silent_Job_Fifteen_Seconds()
    {
        using var handler = new QuietOpenCode { LateJob = "running", LastJobList = 6, OpensLate = true };
        using var client = new OpenCodeClient(new OpenCodeClientOptions { Endpoint = new Uri("http://127.0.0.1:1"), HttpHandler = handler });
        var time = new JumpingTime();

        await Assert.That(await Create(client, time).WaitAsync(TimeSpan.FromHours(1), CancellationToken.None)).IsTrue();
        // It looks after 0, 0.5, 1.5, 4, 12.5 and 43 seconds, and the last of them finds the job silent. After 15 more it is given up, and a second look confirms it.
        await Assert.That(time.GetElapsedTime(0)).IsEqualTo(TimeSpan.FromSeconds(43 + 15 + 0.5));
    }

    /// <summary>Another client can leave a message that starts no turn, and the task must not wait for it.</summary>
    [Test]
    public async Task WaitAsync_Should_End_When_A_Message_Waits_And_Starts_Nothing()
    {
        using var handler = new QuietOpenCode { HasMessage = true };
        using var client = new OpenCodeClient(new OpenCodeClientOptions { Endpoint = new Uri("http://127.0.0.1:1"), HttpHandler = handler });
        var work = new SessionWork(client, "ses_task", new OpenRequests(client, isOurs: true, new Interaction(InteractionMode.AskUser, InteractionMode.AskUser), dialog: null, isLooking: true, []), TimeProvider.System);

        await Assert.That(await work.WaitAsync(TimeSpan.FromSeconds(30), CancellationToken.None)).IsTrue();
        await Assert.That(work.Waiting).IsEqualTo(1);
    }

    /// <summary>The user can have many tasks. They share one stream, none looks because of another one, and one that has ended or was given up does not go on listening.</summary>
    [Test]
    public async Task WaitAsync_Should_Listen_Only_For_Its_Own_Task_And_Only_Until_Its_End()
    {
        using var handler = new QuietOpenCode { Busy = ["ses_task", "ses_other"] };
        using var client = new OpenCodeClient(new OpenCodeClientOptions { Endpoint = new Uri("http://127.0.0.1:1"), HttpHandler = handler });
        using var user = new CancellationTokenSource();
        var (time, otherTime) = (new ShortTime(), new ShortTime());
        var waiting = Create(client, time).WaitAsync(TimeSpan.FromMinutes(1), user.Token);
        var other = Create(client, otherTime, "ses_other").WaitAsync(TimeSpan.FromMinutes(1), CancellationToken.None);
        await Task.WhenAll(time.WaitForOnlyEventsAsync(), otherTime.WaitForOnlyEventsAsync());

        var looks = handler.Looks;
        await handler.SendAsync("""{"id":"evt_1","created":1,"type":"experimental.job.updated","data":{"info":{"kind":"shell","id":"job_1","sessionID":"ses_task","shellID":"sh_1","command":"ls","status":"completed","time":{"started":1,"completed":2}}}}""");
        handler.Busy = ["ses_task"];
        await handler.SendAsync(Ended("ses_other"));
        await Assert.That(await other).IsTrue();
        await Assert.That(handler.Looks).IsEqualTo(looks + 2).Because("only the other task has looked, twice, although a command of this one has ended");
        await Assert.That(handler.Streams).IsEqualTo(1);

        await user.CancelAsync();
        await Assert.That(() => waiting.WaitAsync(TimeSpan.FromMinutes(1))).Throws<OperationCanceledException>();
        await handler.WaitUntilClosedAsync();
    }

    /// <summary>What happens before the stream opens has no event, and later one can get lost. Then the result comes later, but it comes.</summary>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task WaitAsync_Should_Find_What_No_Event_Has_Announced(bool opensLate)
    {
        using var handler = new QuietOpenCode { Busy = ["ses_task"], OpensLate = opensLate };
        using var client = new OpenCodeClient(new OpenCodeClientOptions { Endpoint = new Uri("http://127.0.0.1:1"), HttpHandler = handler });
        var time = new ShortTime(speed: opensLate ? 1 : 100);
        var waiting = Create(client, time).WaitAsync(TimeSpan.FromHours(1), CancellationToken.None);
        await time.WaitForOnlyEventsAsync();
        handler.Busy = [];
        await handler.SendAsync(opensLate ? QuietOpenCode.Connected : Ended("ses_other"));
        // The SDK connects again after 45 seconds without a sign of life, and that would hide the fault.
        await Assert.That(await waiting.WaitAsync(TimeSpan.FromSeconds(30))).IsTrue();
    }

    private static SessionWork Create(OpenCodeClient client, TimeProvider time, string session = "ses_task") => new(client, session, new OpenRequests(client, isOurs: true, new Interaction(InteractionMode.AskUser, InteractionMode.AskUser), dialog: null, isLooking: false, []), time);

    private static string Ended(string session) => $$$"""{"id":"evt_2","created":1,"type":"session.execution.succeeded","data":{"sessionID":"{{{session}}}"},"durable":{"aggregateID":"{{{session}}}","seq":1,"version":1}}""";

    /// <summary>A pause of more than a second never ends, so that only an event leads to the next look. With a speed, each pause is shorter by it and ends.</summary>
    internal sealed class ShortTime(int speed = 1) : TimeProvider
    {
        private readonly TaskCompletionSource _onlyEvents = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task WaitForOnlyEventsAsync() => _onlyEvents.Task.WaitAsync(TimeSpan.FromMinutes(1));

        public override long GetTimestamp() => base.GetTimestamp() * speed;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            if (dueTime == TimeSpan.FromSeconds(2))
            {
                _onlyEvents.TrySetResult();
            }

            return System.CreateTimer(callback, state, speed == 1 && dueTime > TimeSpan.FromSeconds(1) ? Timeout.InfiniteTimeSpan : dueTime / speed, period);
        }
    }

    /// <summary>Every pause is over at once, and the clock has moved on by just as much.</summary>
    private sealed class JumpingTime : TimeProvider
    {
        private long _now;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => _now;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            _now += dueTime.Ticks;
            callback(state);
            return System.CreateTimer(static _ => { }, null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>
    /// An OpenCode in which no turn of the task runs and a message waits. The session of somebody else is active and already deleted. A job can be there from the
    /// second look on.
    /// </summary>
    private sealed class QuietOpenCode : HttpMessageHandler
    {
        public const string Connected = """{"id":"evt_0","type":"server.connected","data":{"stream":"s"}}""";

        private readonly Pipe _events = new();
        private int _jobLists;
        private int _looks;

        public string? LateJob { get; init; }

        /// <summary>Gets from which look on the job has ended.</summary>
        public int LastJobList { get; init; } = int.MaxValue;

        public bool HasMessage { get; init; }

        public IReadOnlyList<string> Busy { get; set; } = [];

        public bool OpensLate { get; init; }

        public int Looks => _looks;

        public int Streams { get; private set; }

        public async Task SendAsync(string change) => await _events.Writer.WriteAsync(Encoding.UTF8.GetBytes($"data: {change}\n\n"));

        public async Task WaitUntilClosedAsync()
        {
            while (!(await _events.Writer.WriteAsync(": still there\n\n"u8.ToArray())).IsCompleted)
            {
                await Task.Yield();
            }
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path == "/api/event")
            {
                Streams++;
                _ = OpensLate ? Task.CompletedTask : SendAsync(Connected);
                return Task.FromResult(new HttpResponseMessage { Content = new StreamContent(_events.Reader.AsStream()) { Headers = { ContentType = new("text/event-stream") } }, RequestMessage = request });
            }

            Interlocked.Add(ref _looks, path == "/api/session/active" ? 1 : 0);
            var body = path switch
            {
                "/api/experimental/job" when LateJob is not null && _jobLists++ > 0 => """{"data":[{"kind":"codemode","id":"job","sessionID":"ses_task","status":"STATUS","time":{"started":1}}]}""".Replace("STATUS", _jobLists < LastJobList ? LateJob : "completed", StringComparison.Ordinal),
                "/api/session/active" when Busy.Count > 0 => "{\"data\":{" + string.Join(',', Busy.Select(static id => $"\"{id}\":{{\"type\":\"running\"}}")) + "}}",
                "/api/session/active" => """{"data":{"ses_gone":{"type":"running"}}}""",
                "/api/session/ses_gone" => """{"_tag":"SessionNotFoundError","sessionID":"ses_gone","message":"gone"}""",
                "/api/session/ses_task/inbox" when HasMessage => """{"data":[{"type":"left","id":"msg_left"}]}""",
                "/api/session" => """{"data":[],"cursor":{}}""",
                "/api/session/ses_task" or "/api/session/ses_other" => """{"data":{"id":"ses_task","projectID":"p","cost":0,"tokens":{"input":0,"output":0,"reasoning":0,"cache":{"read":0,"write":0}},"time":{"created":1,"updated":1},"location":{"directory":"/work"}}}""",
                _ => """{"location":{"directory":"/work"},"data":[]}""",
            };
            return Task.FromResult(new HttpResponseMessage(body.Contains("_tag", StringComparison.Ordinal) ? HttpStatusCode.NotFound : HttpStatusCode.OK) { Content = new StringContent(body, null, "application/json"), RequestMessage = request });
        }
    }
}
