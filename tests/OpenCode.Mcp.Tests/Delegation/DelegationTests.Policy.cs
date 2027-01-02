using System.Text.Json;
using OpenCode.Sdk.Models;

namespace OpenCode.Mcp.Tests.Delegation;

public sealed partial class DelegationTests
{
    /// <summary>
    /// What the user has set holds in each combination, and what the user has forbidden stays forbidden, also when it was forbidden after the session had started. The "older" sessions are such
    /// ones. Where the policy does not ask, the auto mode runs, because it would approve everything that is asked.
    /// </summary>
    [Test]
    [Arguments("cautious", "new", "build", false, "done", "shell: echo a > a.txt|edit: new.txt|webfetch: url", "a.txt|new.txt")]
    [Arguments("cautious", "new", "build", true, "done", "", "")]
    [Arguments("read-only", "new", "build", false, "done", "", "")]
    [Arguments("cautious", "older cautious", "build", false, "done", "shell: echo a > a.txt|edit: new.txt|webfetch: url", "a.txt|new.txt")]
    [Arguments("cautious", "older cautious", "careful", false, "done", "shell: echo a > a.txt", "a.txt")]
    [Arguments("cautious", "older read_only", "build", false, "done", "", "")]
    [Arguments("read-only", "older read_only", "build", false, "done", "", "")]
    [Arguments("inherit", "older read_only", "build", false, "done", "", "")]
    [Arguments("inherit", "older cautious", "build", false, "done", "", "a.txt|new.txt")]
    [Arguments("cautious", "older cautious, working", "build", false, "[session_busy]", "", "")]
    [Arguments("cautious", "the user's", "build", false, "[policy_not_applicable]", "", "")]
    [Arguments("read-only", "older cautious", "build", false, "[policy_not_applicable]", "", "")]
    public async Task Delegate_Should_Keep_What_The_User_Has_Set(string policy, string session, string agent, bool readOnly, string text, string dialogs, string files)
    {
        await _files.File.WriteAllTextAsync(_files.Path.Combine(Launch.WorkingDirectory, "private.txt"), "for the user only", _guard.Token);
        // OpenCode does not know this action, except on Windows, where the case does not matter.
        var unknown = OperatingSystem.IsWindows() ? "other" : "SHELL";
        Configure("""
            {"permissions":[{"action":"shell","resource":"echo b*","effect":"deny"},{"action":"UNKNOWN","resource":"*","effect":"ask"},{"action":"read","resource":"*private.txt","effect":"deny"},{"action":"webfetch","resource":"*","effect":"allow"}],
             "agents":{"careful":{"mode":"primary","permissions":[{"action":"edit","resource":"*","effect":"deny"},{"action":"webfetch","resource":"*","effect":"deny"}]}}}
            """.Replace("UNKNOWN", unknown, StringComparison.Ordinal), policy == "cautious" ? "ask-user" : "auto", policy);
        AnswerWith("accept", """{"decision":"once"}""");
        using var service = await StartServiceAsync();
        using var user = await ConnectUserAsync();
        object?[] target = ["directory", Launch.WorkingDirectory];
        if (session != "new")
        {
            static PermissionRule Rule(string action, PermissionEffect effect) => new() { Action = action, Resource = "*", Effect = effect };
            PermissionRule[] rules = session == "older read_only" ? [Rule("*", PermissionEffect.Deny), Rule("read", PermissionEffect.Allow)]
                : [.. "opencode_session_prompt opencode_worktree_create automation_create automation_update automation_resume".Split(' ').Select(static action => Rule(action, PermissionEffect.Deny)), Rule("shell", PermissionEffect.Ask), Rule("edit", PermissionEffect.Ask)];
            var created = await user.Sessions.CreateSessionAsync(new SessionCreateRequest
            {
                Location = new LocationPublicRef { Directory = Launch.WorkingDirectory },
                Agent = new("build"),
                Metadata = new(new Dictionary<string, JsonElement>(StringComparer.Ordinal) { [session == "the user's" ? "other" : "opencode_mcp"] = JsonElement.Parse("{}") }),
                Permissions = new(rules),
            }, cancellationToken: _guard.Token);
            target = ["session_id", created.Session.Id];
            if (session == "older cautious, working")
            {
                await user.Sessions.GetSessionClient(created.Session.Id).PromptAsync(new SessionPromptRequest { Text = "HOLD\nSAY held" }, cancellationToken: _guard.Token);
                await Model.WaitUntilHeldAsync(_guard.Token);
            }
        }

        var result = await CallToolAsync("delegate", ["prompt", $$"""
            CALL shell {"command":"echo a > a.txt","description":"allowed"}
            CALL shell {"command":"echo b > b.txt","description":"forbidden"}
            CALL write {"path":"new.txt","content":"x"}
            CALL read {"path":"private.txt"}
            CALL webfetch {"url":"{{Model.Address}}"}
            {{LetAnotherSessionWrite(_files.Path.Combine(Launch.WorkingDirectory, "other.txt"))}}
            SAY done
            """, "agent", agent, "read_only", readOnly, .. target]);

        await Assert.That(Text(result)).Contains(text);
        if (!string.IsNullOrEmpty(dialogs))
        {
            await Assert.That((await user.Sessions.GetSessionClient((string)(await ReadAsync(result))["session_id"]!).GetAsync(cancellationToken: _guard.Token)).Session.Permissions).Contains(new PermissionRule { Action = "opencode_api", Resource = "*", Effect = PermissionEffect.Deny });
        }

        await Assert.That(string.Join('|', _dialogs.Select(static dialog => dialog.Message.Split('\n')[2]).Where(static asked => asked != "shell: opencode api post /api/session")).Replace(Model.Address, "url", StringComparison.Ordinal)).IsEqualTo(dialogs);
        await Assert.That(string.Join('|', _files.Directory.GetFiles(Launch.WorkingDirectory).Select(_files.Path.GetFileName).Where(static name => name != "private.txt").Order(StringComparer.Ordinal))).IsEqualTo(files);
        await Assert.That(string.Concat(Model.Requests)).DoesNotContain("for the user only");
        Model.Release();
        await EndAsync(service);
    }

    /// <summary>OpenCode gives a subagent the rules of the session after those of its own agent. When this test fails because nobody is asked, OpenCode has repaired it, and the README must no longer say it.</summary>
    [Test]
    [Arguments("inherit", 0)]
    [Arguments("cautious", 1)]
    public async Task Delegate_Should_Ask_For_A_Subagent_That_May_Not_Edit_Only_When_Cautious(string policy, int expected)
    {
        Configure("""{"agents":{"helper":{"mode":"subagent","permissions":[{"action":"edit","resource":"*","effect":"deny"}]}}}""", policy: policy);
        AnswerWith("decline", null);
        var report = await DelegateAsync("""
            CALL subagent {"agent":"helper","description":"part","prompt":"CALL write {\"path\":\"new.txt\",\"content\":\"x\"}\nSAY part"}
            SAY done
            """);

        await Assert.That(_dialogs.Count(static dialog => dialog.Message.Contains("\n\nedit: new.txt\n", StringComparison.Ordinal))).IsEqualTo(expected).Because(Notes(report));
        await Assert.That(_files.Directory.GetFiles(Launch.WorkingDirectory)).IsEmpty();
        await Assert.That(string.Concat(Model.Requests).Contains("worktree_create", StringComparison.Ordinal)).IsEqualTo(policy == "inherit").Because("it writes files and asks nobody");
    }
}
