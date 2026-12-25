using ModelContextProtocol.Protocol;

namespace OpenCode.Mcp.Tests.Delegation;

public sealed partial class DelegationTests
{
    /// <summary>
    /// A command of the user gets the prompt as its arguments. Its shell parts run before OpenCode answers, so a client can give up before that, and they must not run twice. A command can work
    /// only in a subagent, and then an old answer must not look like the new one. When it brings its own agent, the calling model must know that its choice did not count.
    /// </summary>
    [Test]
    public async Task Delegate_Should_Run_A_Command_Of_The_User()
    {
        Configure("""
            {"permissions":[],"commands":{"slow":{"template":"!`node -e \"require('fs').appendFileSync('ran.txt','x');setTimeout(function(){},3000)\"`\nSAY $ARGUMENTS"},
            "check":{"template":"HOLD\nSAY checked","agent":"reviewer"},"part":{"template":"HOLD\nSAY part","subtask":true}}}
            """);
        var ran = _files.Path.Combine(Launch.WorkingDirectory, "ran.txt");
        await CallToolAsync("sessions");
        await GiveUpAsync(async () =>
        {
            while (!_files.File.Exists(ran))
            {
                await Task.Yield();
            }
        }, "prompt", "hello", "command", "slow", "directory", Launch.WorkingDirectory);
        var report = await ReadAsync(await CallToolAsync("delegate", "prompt", "hello", "command", "slow", "directory", Launch.WorkingDirectory));
        await Assert.That((string?)report["answer"]).IsEqualTo("hello");
        await Assert.That(await _files.File.ReadAllTextAsync(ran, _guard.Token)).IsEqualTo("x");

        async Task<CallToolResult> RunAsync(string command, params object?[] more) => await CallToolAsync("delegate", ["prompt", "", "command", command, "session_id", (string?)report["session_id"], .. more]);
        var part = await ReadAsync(await RunAsync("part", "wait_seconds", 3));
        await Assert.That((string?)part["status"]).IsEqualTo("running");
        await Assert.That(part["answer"]).IsNull();
        await RunAsync("check", "wait_seconds", 0);
        await Assert.That(Text(await RunAsync("slow"))).Contains("[session_busy]").Because("its shell parts would run in the middle of a turn");
        Model.Release();
        var check = await ReadAsync(await RunAsync("check", "agent", "build", "when_busy", "restart"));
        await Assert.That((string?)check["answer"]).IsEqualTo("checked");
        await Assert.That(Notes(check)).Contains("the agent 'reviewer'");
    }

    /// <summary>OpenCode runs the shell parts of a command without asking. So a command is no way around what the user has forbidden or wants to be asked for.</summary>
    [Test]
    [Arguments("inherit", """{"action":"shell","resource":"rm *","effect":"deny"}""", "run", "[command_not_allowed]")]
    [Arguments("inherit", """{"action":"SHELL","resource":"*","effect":"deny"}""", "run", "[command_not_allowed]")]
    [Arguments("inherit", """{"action":"*","resource":"*","effect":"ask"}""", "run", "[command_not_allowed]")]
    [Arguments("inherit", """],"policies":[{"action":"tool.use","resource":"shell:*","effect":"deny"}""", "run", "[command_not_allowed]")]
    [Arguments("cautious", "", "run", "[command_not_allowed]")]
    [Arguments("read-only", "", "run", "[command_not_allowed]")]
    [Arguments("cautious", "", "goal", "[command_not_allowed]")]
    [Arguments("inherit", "", "/run", "only: ")]
    [Arguments("inherit", "", "fresh", "[unknown_command]")]
    public async Task Delegate_Should_Refuse_A_Command_When_The_Shell_Is_Restricted(string policy, string rule, string command, string expected)
    {
        Configure("""{"permissions":[RULE],"commands":{"NAME":{"template":"!`echo x>ran.txt`\nSAY no"}}}""".Replace("RULE", rule, StringComparison.Ordinal).Replace("NAME", command == "goal" ? "goal" : "run", StringComparison.Ordinal), policy: policy);
        await CommitAsync("a.txt");
        await _files.File.WriteAllTextAsync(_files.Path.Combine(Launch.WorkingDirectory, "opencode.json"), """{"commands":{"fresh":{"template":"SAY no"}}}""", _guard.Token);
        var result = await CallToolAsync("delegate", "prompt", "", "command", command, "directory", Launch.WorkingDirectory, "isolation", command == "fresh" ? "worktree" : null);
        await Assert.That(Text(result)).Contains(expected);
        await Assert.That(_files.File.Exists(_files.Path.Combine(Launch.WorkingDirectory, "ran.txt"))).IsFalse();
        await Assert.That((await ReadAsync(await CallToolAsync("sessions")))["sessions"]!.AsArray()).IsEmpty();
        await Assert.That(_files.Directory.Exists(_files.Path.Combine(Launch.WorkingDirectory, ".git", "worktrees"))).IsFalse();
    }

    /// <summary>A goal takes as many turns as it needs. Its state must be in the report, also while it only waits, and `cancel` must end it then too.</summary>
    [Test]
    [Arguments("done", "idle", "complete", "Nothing is left")]
    [Arguments("blocked", "idle", "paused", "Tell the user")]
    [Arguments("wait", "running", "active", "not met yet")]
    [Arguments("wait", "running", "active", "not met yet", true)]
    public async Task Delegate_Should_Work_Until_The_Goal_Is_Met(string verdict, string status, string goal, string next, bool restarts = false)
    {
        Configure("""{"permissions":[]}""", policy: verdict == "done" ? "cautious" : "inherit", flags: "subagent_join");
        using var service = await StartServiceAsync();
        var objective = $$"""
            CALL shell {"command":"node -e \"setTimeout(function(){},60000)\"","description":"server","background":true,"persistent":true}
            SAY {"verdict":"{{verdict}}","reason":"seen"}
            """;
        var report = await ReadAsync(await CallToolAsync("delegate", "prompt", objective, "command", "goal", "directory", Launch.WorkingDirectory, "wait_seconds", 10));
        await Assert.That((string?)report["status"]).IsEqualTo(status).Because(report.ToJsonString());
        await Assert.That((string?)report["goal"]!["status"]).IsEqualTo(goal);
        await Assert.That((string?)report["next"]).Contains(next);
        if (goal != "active")
        {
            await Assert.That((string?)report["goal"]!["reason"]).IsEqualTo("seen");
        }

        if (restarts)
        {
            await EndAsync(service);
        }

        using var other = restarts ? await StartServiceAsync() : null;
        report = await ReadAsync(await CallToolAsync(restarts ? "wait" : "cancel", "session_id", (string?)report["session_id"]));
        await Assert.That((string?)report["status"]).IsEqualTo("idle");
        await Assert.That((string?)report["goal"]!["status"]).IsEqualTo(goal == "active" ? "paused" : goal);
        await EndAsync(other ?? service);
    }
}
