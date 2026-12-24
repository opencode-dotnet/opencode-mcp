using OpenCode.Mcp.Delegation;
using OpenCode.Mcp.Hosting.Models;
using OpenCode.Sdk;
using OpenCode.Sdk.Models;

namespace OpenCode.Mcp.Tests.Delegation;

public sealed partial class DelegationTests
{
    private const string Later = "CALL shell {\"command\":\"node -e \\\"setTimeout(()=>0,3000)\\\"\",\"description\":\"a moment\"}\n";
    private const string Server = "CALL shell {\"command\":\"node -e \\\"setTimeout(()=>0,60000)\\\"\",\"description\":\"server\",\"background\":true}\n";
    private const string Asks = "CALL read {\"path\":\".env\"}\nSAY done";

    /// <summary>
    /// `wait` looks when OpenCode announces a change. The look every thirty seconds would hide an event that OpenCode names differently one day, so it never comes here, and each row needs its own event.
    /// </summary>
    [Test]
    [Arguments("permission.asked", Later + Asks, false)]
    [Arguments("form.created", Later + "CALL question {\"questions\":[{\"question\":\"Which one?\",\"header\":\"Choice\",\"options\":[{\"label\":\"the first\",\"description\":\"a\"}]}]}\nSAY done", false)]
    [Arguments("session.created", Later + "CALL subagent {\"agent\":\"general\",\"description\":\"part\",\"prompt\":\"CALL read {\\\"path\\\":\\\".env\\\"}\\nSAY part\"}\nHOLD\nSAY done", false)]
    [Arguments("session.execution.succeeded", Later + "SAY done", true)]
    [Arguments("session.execution.failed", Later + "FAIL\nSAY done", true)]
    [Arguments("session.execution.interrupted", "HOLD\nSAY done", true)]
    [Arguments("experimental.job.updated", Server + "SAY started", true)]
    [Arguments("rpc.opencode.goal.changed", "CALL shell {\"command\":\"node -e \\\"setTimeout(function(){},600000)\\\"\",\"description\":\"server\",\"background\":true,\"persistent\":true}\nSAY {\"verdict\":\"wait\",\"reason\":\"seen\"}", true)]
    [Arguments("no answer", "HOLD\nSAY done", null)]
    public async Task Wait_Should_Look_When_OpenCode_Announces_A_Change(string change, string prompt, bool? hasEnded)
    {
        var isGoal = change == "rpc.opencode.goal.changed";
        Configure("{}", flags: isGoal ? "subagent_join" : null);
        using var service = await StartServiceAsync();
        using var user = await ConnectUserAsync();
        var created = await user.Sessions.CreateSessionAsync(new SessionCreateRequest { Location = new LocationPublicRef { Directory = Launch.WorkingDirectory } }, cancellationToken: _guard.Token);
        var session = user.Sessions.GetSessionClient(created.Session.Id);
        await (isGoal ? session.RunCommandAsync(new SessionCommandRequest { Name = "goal", Text = prompt }, cancellationToken: _guard.Token) : (Task)session.PromptAsync(new SessionPromptRequest { Text = prompt }, cancellationToken: _guard.Token));
        var time = new SessionWorkTests.ShortTime();
        var requests = new OpenRequests(user, isOurs: true, new Interaction(InteractionMode.Orchestrator, InteractionMode.Orchestrator), dialog: null, isLooking: false, []);
        var work = new SessionWork(user, created.Session.Id, requests, time);
        var waiting = work.WaitAsync(TimeSpan.FromMinutes(1), _guard.Token);
        await Task.WhenAny(time.WaitForOnlyEventsAsync(), waiting);
        switch (change)
        {
            case "session.execution.interrupted":
                await session.InterruptAsync(cancellationToken: _guard.Token);
                break;
            case "experimental.job.updated":
                // `cancel` stops a job without a notice, so no turn follows.
                await new SessionCancellation(user, new SessionWork(user, created.Session.Id, requests, TimeProvider.System), "none", []).StopAsync(created.Session.Id, TimeSpan.FromSeconds(30), _guard.Token);
                break;
            case "rpc.opencode.goal.changed":
                // The goal waits, and then again only events help.
                var stops = 0;
                while (work is not { HasTurn: false, HasOpenGoal: true } || time.Stops == stops)
                {
                    stops = work is { HasTurn: false, HasOpenGoal: true } ? stops : time.Stops;
                    _guard.Token.ThrowIfCancellationRequested();
                    await Task.Yield();
                }

                await session.RunCommandAsync(new SessionCommandRequest { Name = "goal", Text = "pause" }, cancellationToken: _guard.Token);
                break;
            case "no answer":
                await EndAsync(service);
                await Assert.That(() => waiting.WaitAsync(_guard.Token)).Throws<OpenCodeTransportException>();
                return;
        }

        await Assert.That(await waiting).IsEqualTo(hasEnded!.Value);
        await Assert.That(work.ForAgent.Count).IsEqualTo(hasEnded.Value ? 0 : 1);
        await EndAsync(service);
    }
}
