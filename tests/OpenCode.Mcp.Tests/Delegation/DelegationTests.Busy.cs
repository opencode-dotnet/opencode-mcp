using OpenCode.Sdk.Models;

namespace OpenCode.Mcp.Tests.Delegation;

public sealed partial class DelegationTests
{
    /// <summary>The user has something to say while OpenCode works. The running turn must hear it, or end first, or be left alone, and a new agent must never take over a running turn.</summary>
    [Test]
    [Arguments("queue", null, "", "second")]
    [Arguments("steer", null, "", "second")]
    [Arguments("steer", "reviewer", "[session_busy]", "first")]
    [Arguments("restart", null, "was stopped", "second")]
    [Arguments("restart", "reviewer", "was stopped", "second")]
    [Arguments("later", null, "`steer` or `restart`", "first")]
    public async Task Delegate_Should_Reach_A_Busy_Session_As_Asked(string whenBusy, string? agent, string text, string answer)
    {
        var report = await DelegateAsync("CALL shell {\"command\":\"node -e \\\"setTimeout(()=>0,3000)\\\"\",\"description\":\"a moment\"}\nSAY first", waitSeconds: 0);
        while (Model.Requests.All(static request => !request.Contains("CALL shell", StringComparison.Ordinal)))
        {
            await Task.Yield();
        }

        var second = await CallToolAsync("delegate", "prompt", "SAY second", "session_id", (string?)report["session_id"], "when_busy", whenBusy, "agent", agent);
        await Assert.That(Text(second)).Contains(text);
        await Assert.That((string?)(await WaitAsync(report))["answer"]).IsEqualTo(answer);
        await Assert.That(Model.Requests.Any(static request => request.Contains("\"content\":\"first\"", StringComparison.Ordinal))).IsEqualTo(whenBusy == "queue").Because("only then the first turn has its own answer");
    }

    /// <summary>
    /// After a stop the new prompt runs before the one that waits. With another agent it is refused, because the waiting one would run with that agent too. The user's own turn can be stopped like
    /// any other, but the calling model must know whose it was.
    /// </summary>
    [Test]
    public async Task Delegate_Should_Restart_Before_What_Waits_And_Say_Whose_Turn_It_Stopped()
    {
        using var service = await StartServiceAsync();
        using var user = await ConnectUserAsync();
        var id = await AddSessionAsync(user, "mine", Launch.WorkingDirectory, isOurs: false);
        await user.Sessions.GetSessionClient(id).PromptAsync(new SessionPromptRequest { Text = "HOLD\nSAY first" }, cancellationToken: _guard.Token);
        await Model.WaitUntilHeldAsync(_guard.Token);
        await CallToolAsync("delegate", "prompt", "SAY waiting", "session_id", id, "wait_seconds", 0);
        await Assert.That(Text(await CallToolAsync("delegate", "prompt", "SAY no", "session_id", id, "when_busy", "restart", "agent", "reviewer"))).Contains("[session_busy]");

        var report = await ReadAsync(await CallToolAsync("delegate", "prompt", "SAY urgent", "session_id", id, "when_busy", "restart"));
        await Assert.That(Notes(report)).Contains("the user's own");
        await Assert.That((string?)report["answer"]).IsEqualTo("waiting");
        await Assert.That(Model.Requests.First(static request => request.Contains("SAY urgent", StringComparison.Ordinal))).DoesNotContain("SAY waiting");
        await EndAsync(service);
    }

    /// <summary>A subagent that ends leaves a report in the inbox for a moment. That is no prompt of anybody, so a stop with another agent must not be refused for it.</summary>
    [Test]
    public async Task Delegate_Should_Restart_While_A_Report_Waits()
    {
        using var service = await StartServiceAsync();
        using var user = await ConnectUserAsync();
        var id = await AddSessionAsync(user, "mine", Launch.WorkingDirectory);
        var session = user.Sessions.GetSessionClient(id);
        await session.PromptAsync(new SessionPromptRequest { Text = "HOLD\nSAY first" }, cancellationToken: _guard.Token);
        await Model.WaitUntilHeldAsync(_guard.Token);
        await session.AddSyntheticMessageAsync(new SessionSyntheticRequest { Text = "A subagent has ended.", Delivery = new(SessionInboxDelivery.Queue) }, cancellationToken: _guard.Token);
        await Assert.That((await session.ListInboxAsync(cancellationToken: _guard.Token)).Inbox.Single()).IsTypeOf<SessionInboxSynthetic>();

        var report = await ReadAsync(await CallToolAsync("delegate", "prompt", "SAY second", "session_id", id, "when_busy", "restart", "agent", "reviewer"));
        await Assert.That(Notes(report)).Contains("was stopped");
        await Assert.That((string?)report["answer"]).IsEqualTo("second");
        await EndAsync(service);
    }

    /// <summary>A request holds the turn. A prompt for this turn waits behind it, and a stop ends it.</summary>
    [Test]
    [Arguments("steer", "input_required")]
    [Arguments("restart", "idle")]
    public async Task Delegate_Should_Not_Lose_An_Open_Request(string whenBusy, string status)
    {
        await WriteSecretAsync();
        Configure("{}", "orchestrator");
        var report = await DelegateAsync("CALL read {\"path\":\".env\"}\nSAY first");
        var second = await ReadAsync(await CallToolAsync("delegate", "prompt", "SAY second", "session_id", (string?)report["session_id"], "when_busy", whenBusy));

        await Assert.That((string?)second["status"]).IsEqualTo(status);
        await Assert.That((string?)second["requests"]?[0]?["request_id"]).IsEqualTo(whenBusy == "steer" ? (string?)report["requests"]![0]!["request_id"] : null);
        await Assert.That(Text(await ReplyAsync(report, """{"decision":"reject"}"""))).Contains(whenBusy == "steer" ? "Sent `reject`" : "[request_not_found]");
        await Assert.That((string?)(await WaitAsync(report))["answer"]).IsEqualTo("second");
    }
}
