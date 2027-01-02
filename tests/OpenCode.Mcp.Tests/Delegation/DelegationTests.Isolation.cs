using System.Text.Json.Nodes;
using OpenCode.Mcp.Delegation;
using OpenCode.Sdk;
using OpenCode.Sdk.Models;

namespace OpenCode.Mcp.Tests.Delegation;

public sealed partial class DelegationTests
{
    /// <summary>Several tasks in one repository must not write into the same files. The user must learn where the work is, and the calling model goes on using the directory that it knows.</summary>
    [Test]
    public async Task Delegate_Should_Work_In_A_Worktree_Of_Its_Own()
    {
        await WriteAsync("opencode.json", """{"permissions":[{"action":"read","resource":"private/*","effect":"deny"}],"mcp":{"servers":{"off":{"type":"local","command":["node"],"disabled":true}}}}""");
        await WriteAsync(".opencode/plugin/guard.js", Plugin);
        await CommitAsync("shop/a.txt");
        var shop = _files.Path.Combine(Launch.WorkingDirectory, "shop");
        var report = await ReadAsync(await CallToolAsync("delegate", "prompt", "CALL write {\"path\":\"a.txt\",\"content\":\"changed\"}\nSAY done", "directory", shop, "isolation", "worktree"));
        var place = (string)report["directory"]!;

        await Assert.That(await _files.File.ReadAllTextAsync(_files.Path.Combine(shop, "a.txt"), _guard.Token)).IsEqualTo("first");
        await Assert.That(await _files.File.ReadAllTextAsync(_files.Path.Combine(place, "a.txt"), _guard.Token)).IsEqualTo("changed");
        await Assert.That(_files.Path.GetFileName(place)).IsEqualTo("shop").Because("the task works in the same folder of the worktree");
        await Assert.That((string?)report["next"]).Contains($"The work is in `{place}`, not in `{shop}`").And.Contains("git merge");

        var second = await ReadAsync(await CallToolAsync("delegate", "prompt", "HOLD\nSAY second", "directory", shop, "session_id", (string?)report["session_id"], "isolation", "worktree", "wait_seconds", 0));
        await Assert.That((string?)second["next"]).Contains($"The work is in `{place}`").And.DoesNotContain("git merge").Because("nobody should merge while it works");
        Model.Release();
        second = await WaitAsync(second);
        await Assert.That((string?)second["answer"]).IsEqualTo("second").Because("the models repeat both inputs");
        await Assert.That((await ReadAsync(await CallToolAsync("sessions", "directory", shop)))["sessions"]!.AsArray().Count).IsEqualTo(1);
    }

    /// <summary>A task that cannot start as asked must say why, and must not leave a session or a worktree behind.</summary>
    [Test]
    [Arguments("no Git", "inherit", null, "[no_worktree]")]
    [Arguments("read_only", "inherit", null, "only looks")]
    [Arguments("read_only", "read-only", null, "only looks")]
    [Arguments("uncommitted agent", "inherit", null, "no agent 'fresh'")]
    [Arguments("uncommitted folder", "inherit", null, "The last commit has no files")]
    [Arguments("start script", "cautious", "echo ok", "[policy_not_applicable]")]
    [Arguments("start script", "inherit", "exit 3", "[no_worktree]")]
    [Arguments("uncommitted agent", "inherit", "git worktree lock .", "is left, because")]
    public async Task Delegate_Should_Refuse_Isolation_And_Leave_Nothing(string kind, string policy, string? script, string expected)
    {
        Configure("{}", policy: policy);
        using var service = await StartServiceAsync();
        using var user = await ConnectUserAsync();
        if (kind != "no Git")
        {
            await CommitAsync("a.txt");
            await _files.File.WriteAllTextAsync(_files.Path.Combine(Launch.WorkingDirectory, "opencode.json"), """{"agents":{"fresh":{"mode":"primary"}}}""", _guard.Token);
            var project = (await user.GetLocationAsync(new LocationRequest { Location = new LocationSelector { Directory = Launch.WorkingDirectory } }, cancellationToken: _guard.Token)).ResolvedLocation.Project;
            await user.Projects.UpdateProjectAsync(project.Id, new ProjectUpdateRequest { Commands = new ProjectCommands { Start = script ?? "" } }, cancellationToken: _guard.Token);
        }

        var directory = _files.Path.Combine(Launch.WorkingDirectory, kind == "uncommitted folder" ? "new" : "");
        _files.Directory.CreateDirectory(directory);
        var result = await CallToolAsync("delegate", "prompt", "SAY no", "directory", directory, "isolation", "worktree", "read_only", kind == "read_only" && policy == "inherit", "agent", kind == "uncommitted agent" ? "fresh" : null);
        await Assert.That(Text(result)).Contains(expected);
        await Assert.That((await ReadAsync(await CallToolAsync("sessions")))["sessions"]!.AsArray()).IsEmpty();
        // Git keeps a folder here for each worktree, and removes none that is locked.
        await Assert.That(_files.Directory.Exists(_files.Path.Combine(Launch.WorkingDirectory, ".git", "worktrees"))).IsEqualTo(script?.Contains("lock", StringComparison.Ordinal) is true);
        await EndAsync(service);
    }

    /// <summary>A worktree has only what is committed. What is missing there could be a denial, so nothing starts. A changed plugin has the same name in both places. A directory that has not loaded looks as if it had no limits.</summary>
    [Test]
    [Arguments("opencode.json", "{}", """{"policies":[{"action":"tool.use","resource":"shell:*","effect":"deny"}]}""", "Different: the policies.")]
    [Arguments("opencode.json", "{}", """{"agents":{"general":{"permissions":[{"action":"edit","resource":"secret/*","effect":"deny"}]}}}""", "Different: the agents or their permissions.")]
    [Arguments("opencode.json", """{"permissions":[{"action":"edit","resource":"*","effect":"allow"}],"agents":{"build":{"permissions":[{"action":"edit","resource":"secret/*","effect":"deny"},{"action":"edit","resource":"*","effect":"allow"}]}}}""", """{"permissions":[{"action":"edit","resource":"*","effect":"allow"}],"agents":{"build":{"permissions":[{"action":"edit","resource":"secret/*","effect":"deny"}]}}}""", "Different: the agents or their permissions.")]
    [Arguments("opencode.json", "{}", """{"mcp":{"servers":{"shop":{"type":"local","command":["node"],"disabled":true}}}}""", "Different: the MCP servers that are switched off.")]
    [Arguments("opencode.json", """{"plugins":["./a",{"package":"./guard","options":{"strict":false}}]}""", """{"plugins":["./a",{"package":"./guard","options":{"strict":true}}]}""", "Different: the plugins of the configuration, or their options.")]
    [Arguments(".opencode/plugin/guard.js", Plugin, Plugin + "// new", "Different: .opencode/plugin/guard.js.")]
    [Arguments(".OPENCODE/Plugins/guard.js", Plugin, Plugin + "// new", "Different: .OPENCODE/Plugins/guard.js.")]
    [Arguments(".opencode/plugin/guard.js", null, Plugin, "Different: the plugins.")]
    [Arguments(".opencode/plugin/guard.js", Slow, Slow, "[opencode_loading]")]
    public async Task Delegate_Should_Refuse_A_Worktree_With_Other_Limits(string file, string? before, string after, string expected)
    {
        Configure("""{"permissions":[]}""");
        await WriteAsync(before is null ? ".gitignore" : file, before ?? ".opencode/");
        await CommitAsync("shop/a.txt");
        await WriteAsync(file, after);
        var result = await CallToolAsync("delegate", "prompt", "SAY no", "directory", _files.Path.Combine(Launch.WorkingDirectory, "shop"), "isolation", "worktree");
        await Assert.That(Text(result)).Contains(expected);
        await Assert.That((await ReadAsync(await CallToolAsync("sessions")))["sessions"]!.AsArray()).IsEmpty();
        await Assert.That(_files.Directory.Exists(_files.Path.Combine(Launch.WorkingDirectory, ".git", "worktrees"))).IsFalse();
    }

    /// <summary>What the user has forbidden with a path inside the project must hold in the worktree too. The user's own directory is closed, also when nobody is asked and the prompt names it. A later change stops the next prompt, not the work.</summary>
    [Test]
    [Arguments("inherit", "read", "")]
    [Arguments("inherit", "*", "/")]
    [Arguments("cautious", "*", "")]
    public async Task Delegate_Should_Keep_What_Is_Forbidden_In_A_Worktree(string policy, string action, string end)
    {
        Configure("{}", policy == "inherit" ? "auto" : "ask-user", policy);
        AnswerWith("accept", """{"decision":"once"}""");
        await WriteAsync("opencode.json", """{"permissions":[{"action":"ACTION","resource":"private/*","effect":"deny"}]}""".Replace("ACTION", action, StringComparison.Ordinal));
        await CommitAsync("private/key.txt");
        var key = _files.Path.Combine(Launch.WorkingDirectory, "private", "key.txt");
        var old = new JsonObject { ["path"] = key, ["content"] = "changed" }.ToJsonString();
        var shell = new JsonObject { ["command"] = "echo x > made.txt", ["description"] = "a file", ["workdir"] = Launch.WorkingDirectory }.ToJsonString();
        var there = new JsonObject { ["directory"] = Launch.WorkingDirectory, ["prompt"] = "CALL write {\"path\":\"made.txt\",\"content\":\"x\"}\nSAY made" }.ToJsonString();
        var move = new JsonObject { ["directory"] = Launch.WorkingDirectory }.ToJsonString();
        var report = await ReadAsync(await CallToolAsync("delegate", "prompt", $"CALL read {{\"path\":\"private/key.txt\"}}\nCALL read {old}\nCALL write {old}\nCALL shell {shell}\nCALL opencode_session_move {move}\nCALL opencode_session_create {there}\n{LetAnotherSessionWrite(_files.Path.Combine(Launch.WorkingDirectory, "made.txt"))}\nCALL write {{\"path\":\"new.txt\",\"content\":\"x\"}}\nSAY done", "directory", Launch.WorkingDirectory + end, "isolation", "worktree"));
        await Assert.That((string?)report["answer"]).IsEqualTo("done");
        await Assert.That(string.Concat(Model.Requests)).DoesNotContain("1: first");
        await Assert.That(await _files.File.ReadAllTextAsync(key, _guard.Token)).IsEqualTo("first");
        await Assert.That(_files.File.Exists(_files.Path.Combine(Launch.WorkingDirectory, "made.txt"))).IsFalse();
        await Assert.That(_dialogs.Count(static dialog => dialog.Message.Contains("\n\nedit: new.txt\n", StringComparison.Ordinal))).IsEqualTo(policy == "cautious" ? 1 : 0);

        await WriteAsync("opencode.json", "{}");
        // OpenCode needs a moment until it has read its configuration again.
        while (!Text(await CallToolAsync("delegate", "prompt", "SAY second", "session_id", (string?)report["session_id"])).Contains("Different: the agents", StringComparison.Ordinal))
        {
            await Task.Yield();
        }

        await Assert.That(_files.File.Exists(_files.Path.Combine((string)report["directory"]!, "new.txt"))).IsTrue();
    }

    /// <summary>Nobody knows whether two tasks get in each other's way, so the calling model must know that there are two.</summary>
    [Test]
    public async Task Delegate_Should_Name_Another_Task_In_The_Same_Directory()
    {
        await CommitAsync("a.txt");
        var first = await DelegateAsync("HOLD\nSAY first", waitSeconds: 0);
        await Model.WaitUntilHeldAsync(_guard.Token);
        await Assert.That(Notes(await DelegateAsync("SAY second"))).Contains($"The session {first["session_id"]} works in this directory too");
        var alone = await ReadAsync(await CallToolAsync("delegate", "prompt", "SAY third", "directory", Launch.WorkingDirectory, "isolation", "worktree"));
        await Assert.That(Notes(alone)).DoesNotContain("works in this directory too");
        Model.Release();
    }

    /// <summary>Git names a project by its real path, and the user can come through a link.</summary>
    [Test]
    [Arguments("/home/a/shop", "/home/a/shop", "")]
    [Arguments("/home/a/shop/shop", "/home/a/shop", "/shop")]
    [Arguments("/var/a/shop/cart", "/private/var/a/shop", "/cart")]
    [Arguments(@"C:\repos\shop\cart", @"C:\repos\shop", @"\cart")]
    [Arguments("/home/a/link/cart", "/home/a/shop", null)]
    public async Task FindFolder_Should_Find_The_Same_Place(string directory, string project, string? expected) => await Assert.That(TaskWorktree.FindFolder(directory, project)).IsEqualTo(expected);

    /// <summary>OpenCode puts the rules of the session behind those of a subagent. What the subagent may not do, it may not do in a worktree either, nor at the old place, also when nobody is asked.</summary>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Delegate_Should_Not_Give_A_Subagent_More(bool isIsolated)
    {
        static string Ask(string agent, string step) => $"CALL subagent {new JsonObject { ["agent"] = agent, ["description"] = "part", ["prompt"] = step + "\nSAY part" }.ToJsonString()}\n";
        Configure("""{"permissions":[]}""", "auto");
        await WriteAsync("opencode.json", """{"agents":{"general":{"permissions":[{"action":"read","resource":"a.txt","effect":"deny"}]}}}""");
        await CommitAsync("a.txt");
        using var service = await StartServiceAsync();
        using var user = await ConnectUserAsync();
        var report = await ReadAsync(await CallToolAsync("delegate", "prompt", "SAY ready", "directory", Launch.WorkingDirectory, "isolation", isIsolated ? "worktree" : null));
        await Assert.That((await user.Sessions.GetSessionClient((string)report["session_id"]!).GetAsync(cancellationToken: _guard.Token)).Session.Permissions?.Contains(new() { Action = "opencode_api", Resource = "*", Effect = PermissionEffect.Deny }) is true).IsEqualTo(isIsolated);
        if (!isIsolated)
        {
            // The user can have started the server with the policy `cautious` before.
            await user.Sessions.GetSessionClient((string)report["session_id"]!).UpdateAsync(new SessionUpdateRequest { Permissions = new([new() { Action = "edit", Resource = "*", Effect = PermissionEffect.Ask }]) }, cancellationToken: _guard.Token);
        }

        var old = new JsonObject { ["path"] = _files.Path.Combine(Launch.WorkingDirectory, "a.txt") }.ToJsonString();
        var prompt = Ask("explore", "CALL write {\"path\":\"sub.txt\",\"content\":\"x\"}") + Ask("general", $"CALL read {old}") + "CALL write {\"path\":\"own.txt\",\"content\":\"x\"}\nSAY done";
        report = await ReadAsync(await CallToolAsync("delegate", "prompt", prompt, "session_id", (string?)report["session_id"]));
        await Assert.That(report["changes"]!["files"]!.AsArray().Select(static file => $"{file!["path"]}")).IsEquivalentTo(["own.txt"]);
        await Assert.That(string.Concat(Model.Requests)).DoesNotContain("1: first").And.Contains("SAY part");
        await EndAsync(service);
    }

    private const string Slow = "export default { id: \"slow\", async setup(ctx) { await new Promise((end) => setTimeout(end, 60000)) } }\n";
    private const string Plugin = "export default { id: \"guard\", async setup(ctx) {} }\n";

    private async Task WriteAsync(string file, string text)
    {
        var path = _files.Path.Combine(Launch.WorkingDirectory, file);
        _files.Directory.CreateDirectory(_files.Path.GetDirectoryName(path)!);
        await _files.File.WriteAllTextAsync(path, text, _guard.Token);
    }

    /// <summary>Makes a repository with one file that says "first".</summary>
    private async Task CommitAsync(string file)
    {
        await WriteAsync(file, "first");
        await GitAsync("init", "--quiet");
        await GitAsync("add", ".");
        await GitAsync("-c", "user.name=t", "-c", "user.email=t@example.invalid", "commit", "--quiet", "-m", "first");
    }
}
