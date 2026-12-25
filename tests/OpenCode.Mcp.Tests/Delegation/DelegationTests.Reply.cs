using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol.Protocol;
using OpenCode.Mcp.Delegation;
using OpenCode.Sdk.Models;

namespace OpenCode.Mcp.Tests.Delegation;

public sealed partial class DelegationTests
{
    /// <summary>The user is not there and has let the calling agent answer. It must get all that it needs for the answer, and OpenCode must go on with it.</summary>
    [Test]
    [Arguments("""CALL shell {"command":"echo a > a.txt","description":"x","workdir":"."}""", "command: echo a > a.txt\\ndescription: x\\nworkdir: .", """{"decision":"once"}""", "a.txt")]
    [Arguments("""CALL shell {"command":"echo a > a.txt","description":"x"}""", "shell: echo a > a.txt", """{"decision":"reject","message":"Take the other way."}""", "Take the other way.")]
    [Arguments("""CALL write {"path":"a.txt","content":"the new line"}""", "+the new line", """{"decision":"once"}""", "a.txt")]
    [Arguments("""CALL question {"questions":[{"question":"Which one?","header":"Choice","options":[{"label":"A","description":"a"}]}]}""", "Which one?", """{"answers":{"q0_custom":"my own"}}""", "my own")]
    [Arguments("""CALL question {"questions":[{"question":"Which one?","header":"Choice","options":[{"label":"A","description":"a"}]}]}""", "Which one?", """{"decision":"reject","message":"Take what you like."}""", "Take what you like.")]
    [Arguments("CALL shop_eu_order {}", "The MCP server `shop_eu` asks: How many?", """{"answers":{"count":3}}""", "ordered")]
    public async Task Reply_Should_Answer_For_The_User(string step, string text, string answer, string expected)
    {
        await AddShopsAsync("orchestrator", "cautious");
        // It has another default directory than the task.
        using var service = await StartWithShopsAsync();
        var report = await DelegateAsync(step + "\nSAY done", waitSeconds: 3600);
        await Assert.That((string?)report["status"]).IsEqualTo("input_required").Because("the agent must not wait for itself");
        await Assert.That(report["requests"]!.AsArray().Single()!.ToJsonString(McpJson)).Contains(text);
        await Assert.That(((string)report["requests"]![0]!["text"]!).Contains("\nin " + Launch.WorkingDirectory, StringComparison.Ordinal)).IsEqualTo((string?)report["requests"]![0]!["kind"] == "permission");

        report = await ReadAsync(await ReplyAsync(report, answer));
        await Assert.That(Notes(report)).Contains("Sent `").And.DoesNotContain(Launch.WorkingDirectory).Because("the caller has just read all of the request");
        await Assert.That((string?)report["answer"]).IsEqualTo("done");
        await Assert.That(string.Concat(_files.Directory.GetFiles(Launch.WorkingDirectory)) + Model.Requests.Last()).Contains(expected);
        await Assert.That(_files.Directory.GetFiles(Launch.WorkingDirectory).Length).IsEqualTo(expected == "a.txt" ? 1 : 0);
        await EndAsync(service);
    }

    /// <summary>Only a person may allow what is marked as required, a secret must not go through a model, and the question of other work belongs to that work.</summary>
    [Test]
    public async Task Wait_Should_Keep_From_The_Agent_What_Is_Not_For_It()
    {
        await AddShopsAsync("orchestrator");
        using var service = await StartWithShopsAsync();
        using var user = await ConnectUserAsync();
        await AskAsUserAsync(user);
        var report = await DelegateAsync("HOLD\nSAY done", waitSeconds: 0);
        await Model.WaitUntilHeldAsync(_guard.Token);
        var session = user.Sessions.GetSessionClient((string)report["session_id"]!);
        await AskForSecretFileAsync(session, isRequired: true);
        await session.CreateFormAsync(new SessionFormCreateRequest { Title = "The password", Fields = [new FormStringField { Key = "value" }] }, cancellationToken: _guard.Token);
        await session.CreateFormAsync(new SessionFormCreateRequest { Title = "Input", Metadata = new Dictionary<string, JsonElement>(StringComparer.Ordinal) { ["message"] = JsonElement.Parse("\"Enter your password\"") }, Fields = [new FormStringField { Key = "value" }] }, cancellationToken: _guard.Token);
        var required = (await session.ListRequestsAsync(cancellationToken: _guard.Token)).Requests.Single().Id;
        await Assert.That(Text(await CallToolAsync("reply", "session_id", (string?)report["session_id"], "request_id", required, "decision", "once"))).Contains("[request_not_for_you]").And.Contains("`wait` settles it");
        report = await WaitAsync(report, waitSeconds: 0);

        await Assert.That(report["requests"]).IsNull();
        await Assert.That(Notes(report)).Contains("Refused").And.Contains("special.env").And.Contains("Nobody could answer a question").And.DoesNotContain("shop");
        Model.Release();
        await EndAsync(service);
    }

    /// <summary>A script in the background does not say which servers it calls. So the question can belong to the user's other work, and the calling agent must not answer it.</summary>
    [Test]
    public async Task Delegate_Should_Not_Route_A_Question_When_Only_A_Background_Script_Works()
    {
        await AddShopsAsync("orchestrator", flags: "full_codemode");
        using var service = await StartWithShopsAsync();
        using var user = await ConnectUserAsync();
        await AskAsUserAsync(user);
        var report = await DelegateAsync("CALL execute {\"background\":true,\"code\":\"await tools.shell({command:'node -e \\\"setTimeout(()=>0,3000)\\\"',description:'x'})\"}\nSAY done");

        await Assert.That((string?)report["status"]).IsEqualTo("idle").Because(report.ToJsonString(McpJson));
        await Assert.That(await CountOpenAsync(user)).IsEqualTo(1).Because("the user's own question must stay open");
        await EndAsync(service);
    }

    /// <summary>The calling agent must not say yes where the user has not let it, and a wrong answer must say what works.</summary>
    [Test]
    [Arguments("the user's", """{"decision":"once"}""", "[user_session]")]
    [Arguments("without the policy", """{"decision":"once"}""", "[policy_not_applicable]")]
    [Arguments("without the policy", """{"decision":"reject"}""", "Sent `reject`")]
    [Arguments("cautious", """{"decision":"once"}""", "[request_not_shown]")]
    [Arguments("cautious", """{"decision":"reject"}""", "No longer open after your answer: read: second.env")]
    [Arguments("cautious", """{"decision":"always"}""", "`once` or `reject`")]
    [Arguments("cautious", """{"answers":{"count":1}}""", "`once` or `reject`")]
    [Arguments("cautious", """{"decision":"once","request_id":"per_other"}""", "[request_not_found]")]
    [Arguments("cautious, an unknown call", """{"decision":"once"}""", "[request_not_shown]")]
    [Arguments("cautious, a question", """{"decision":"once"}""", "Pass `answers`")]
    [Arguments("cautious, a question", """{"answers":{"count":1.5}}""", "[invalid_answer]")]
    public async Task Reply_Should_Send_Only_What_The_User_Has_Let_It(string kind, string answer, string expected)
    {
        Configure("{}", "orchestrator", "cautious");
        using var service = await StartServiceAsync();
        using var user = await ConnectUserAsync();
        var report = await DelegateAsync("SAY first");
        var id = kind is not ("the user's" or "without the policy") ? (string)report["session_id"]! : await AddSessionAsync(user, "other", Launch.WorkingDirectory, isOurs: kind != "the user's");
        var session = user.Sessions.GetSessionClient(id);
        await session.PromptAsync(new SessionPromptRequest { Text = "HOLD\nSAY done" }, cancellationToken: _guard.Token);
        await Model.WaitUntilHeldAsync(_guard.Token);
        var source = kind == "cautious, an unknown call" ? new PermissionSourceTool { Type = "tool", MessageId = "msg_none", Id = "call_none" } : null;
        var request = kind == "cautious, a question"
            ? (await session.CreateFormAsync(new SessionFormCreateRequest { Title = "A number", Fields = [new FormIntegerField { Key = "count", Required = true }] }, cancellationToken: _guard.Token)).Form.Id
            : (await session.CreatePermissionAsync(new SessionPermissionCreateRequest { Action = "read", Resources = ["first.env"], Source = source }, cancellationToken: _guard.Token)).Permission.Id;
        await session.CreatePermissionAsync(new SessionPermissionCreateRequest { Action = "read", Resources = ["second.env"] }, cancellationToken: _guard.Token);

        report = new JsonObject { ["session_id"] = id, ["requests"] = new JsonArray(new JsonObject { ["request_id"] = request }) };
        await Assert.That(Text(await ReplyAsync(report, answer, waitSeconds: 0))).Contains(expected);
        Model.Release();
        await EndAsync(service);
    }

    /// <summary>Under <c>cautious</c> OpenCode asks for what the subagent's own agent forbids. The user has forbidden it, so the calling agent must not allow it.</summary>
    [Test]
    [Arguments("helper", "[forbidden_by_user]")]
    [Arguments("general", "Sent `once`")]
    public async Task Reply_Should_Not_Allow_What_The_Agent_Of_A_Subagent_Forbids(string agent, string expected)
    {
        Configure("""{"agents":{"helper":{"mode":"subagent","permissions":[{"action":"edit","resource":"*","effect":"deny"}]}}}""", "orchestrator", "cautious");
        var report = await DelegateAsync($$"""CALL subagent {"agent":"{{agent}}","description":"part","prompt":"CALL write {\"path\":\"new.txt\",\"content\":\"x\"}\nSAY part"}""" + "\nSAY done");

        await Assert.That(Text(await ReplyAsync(report, """{"decision":"once"}"""))).Contains(expected);
        await ReplyAsync(report, """{"decision":"reject"}""");
        await Assert.That(_files.Directory.GetFiles(Launch.WorkingDirectory).Length).IsEqualTo(agent == "general" ? 1 : 0);
    }

    /// <summary>OpenCode can restart while the call waits. The answer has arrived then, and a second one would be an error.</summary>
    [Test]
    public async Task Reply_Should_Send_Its_Answer_Once_When_OpenCode_Restarts()
    {
        Configure("{}", "orchestrator", "cautious");
        using var service = await StartServiceAsync();
        var report = await DelegateAsync("""CALL shell {"command":"echo a","description":"x"}""" + "\nHOLD\nSAY done");
        var reply = ReplyAsync(report, """{"decision":"once"}""");
        await Model.WaitUntilHeldAsync(_guard.Token);
        await EndAsync(service);
        using var next = await StartServiceAsync();
        Model.Release();

        await Assert.That(Text(await reply)).Contains("Sent `once`").And.Contains("was connected again");
        await EndAsync(next);
    }

    /// <summary>OpenCode's own comparison, so that a rule of the user means the same here.</summary>
    [Test]
    [Arguments("git *", "git", true)]
    [Arguments("git *", "git push", true)]
    [Arguments("git *", "gitk", false)]
    [Arguments("git  *", "git  status", true)]
    [Arguments("src/?.txt", @"src\a.txt", true)]
    [Arguments("*.env", "a.env.example", false)]
    [Arguments("git", "git\n", false)]
    public async Task IsMatch_Should_Compare_As_OpenCode_Does(string pattern, string text, bool expected) => await Assert.That(AgentReply.IsMatch(pattern, text, ignoresCase: false)).IsEqualTo(expected);

    /// <summary>The last rule that fits decides, and whether one fits depends on the system of the OpenCode. A denial on any of them must count.</summary>
    [Test]
    [Arguments("Secret/*", "secret/*", true)]
    [Arguments("secret/*", "other/*", true)]
    [Arguments("other/*", "secret/*", false)]
    [Arguments("*", "Secret/*", false)]
    public async Task IsForbidden_Should_Count_A_Denial_On_Any_System(string denied, string allowed, bool expected)
    {
        PermissionRule[] rules = [new() { Action = "edit", Resource = denied, Effect = PermissionEffect.Deny }, new() { Action = "edit", Resource = allowed, Effect = PermissionEffect.Allow }];
        await Assert.That(AgentReply.IsForbidden(rules, "edit", ["Secret/a"])).IsEqualTo(expected);
    }

    /// <summary>The calling agent must see each part of a command and each line of a change, and nothing in them may look like a part of its own.</summary>
    [Test]
    public async Task Create_Should_Show_Everything()
    {
        var parts = Enumerable.Range(1, 12).Select(static number => new string('x', 200 + number)).ToArray();
        var request = new PermissionRequest { Id = "per_1", SessionId = "ses_1", Action = "shop_order", Resources = [.. parts, "a\n- b"] };
        var known = AgentRequest.Create(directory: "/shop", request: request with { Metadata = new Dictionary<string, JsonElement>(StringComparer.Ordinal) { ["input"] = JsonElement.Parse("""{"amount":999}""") } }, call: null);
        await Assert.That(known.Text).IsEqualTo("shop_order:\n- " + string.Join("\n- ", parts) + "\n- a \u23CE - b\nin /shop\ninput: {\"amount\":999}");
        await Assert.That(known.IsCut).IsFalse();
        await Assert.That(AgentRequest.Create(request, "/shop", call: null).IsCut).IsTrue().Because("nobody knows the inputs");
        var empty = new Dictionary<string, JsonElement>(StringComparer.Ordinal) { ["files"] = JsonElement.Parse("[]") };
        await Assert.That(AgentRequest.Create(request with { Action = "edit", Metadata = empty }, "/shop", call: null).IsCut).IsTrue().Because("no change is shown");
        var files = JsonElement.Parse("""[{"file":"new","status":"modified","patch":"+x"},{"file":"new","status":"modified","patch":"+y"}]""");
        var moved = AgentRequest.Create(request with { Action = "edit", Resources = ["old", "new"], Metadata = new Dictionary<string, JsonElement>(StringComparer.Ordinal) { ["files"] = files } }, "/shop", call: null);
        await Assert.That(moved.Text).IsEqualTo("edit:\n- old\n- new\nin /shop\nThis also moves a file: old will be gone.\n\nnew (modified)\n+x\n\nnew (modified)\n+y");
        files = JsonElement.Parse($$"""[{"file":"new","status":"modified","patch":"+{{new string('x', 900)}}"}]""");
        var dialog = UserDialog.Describe(moved.Permission! with { Metadata = new Dictionary<string, JsonElement>(StringComparer.Ordinal) { ["files"] = files } });
        await Assert.That(dialog).StartsWith("edit:\n- old\n- new\nThis also moves a file: old will be gone.\n").And.EndsWith("more characters are not shown]").Because("the user must read that a file disappears");
    }

    /// <summary>A long file is not checked line by line, so the calling agent must not allow it. OpenCode's model learns that smaller steps work. All requests together must fit into a result.</summary>
    [Test]
    public async Task Reply_Should_Not_Allow_A_Change_That_Is_Too_Long()
    {
        Configure("{}", "orchestrator", "cautious");
        var write = new JsonObject { ["path"] = "long.txt", ["content"] = new string('x', 13_000) }.ToJsonString();
        using var service = await StartServiceAsync();
        using var user = await ConnectUserAsync();
        var report = await DelegateAsync($"CALL write {write}\nSAY done");
        foreach (var file in new[] { "a", "b" })
        {
            await user.Sessions.GetSessionClient((string)report["session_id"]!).CreatePermissionAsync(new SessionPermissionCreateRequest { Action = "read", Resources = [new string('x', 11_000) + file + ".env"] }, cancellationToken: _guard.Token);
        }

        report = await ReadAsync(await CallToolAsync("result", "session_id", (string?)report["session_id"]));
        await Assert.That(report["requests"]!.AsArray().Count).IsEqualTo(2);
        await Assert.That(Notes(report)).Contains("More open requests: 1.");
        await Assert.That(Text(await ReplyAsync(report, """{"decision":"once"}"""))).Contains("[request_not_shown]");
        await ReplyAsync(report, """{"decision":"reject"}""");
        await Assert.That((string?)(await WaitAsync(report))["answer"]).IsEqualTo("done");
        await Assert.That(Model.Requests.Last()).Contains("make a large change in parts");

        var script = await DelegateAsync("CALL execute {\"code\":\"await tools.shell({command:'echo a > a.txt',description:'x'})\"}\nSAY done");
        await Assert.That(Text(await ReplyAsync(script, """{"decision":"once"}"""))).Contains("[request_not_shown]").Because("a script does not show the inputs of its calls");
        await EndAsync(service);
    }

    /// <summary>Answers the first request of a report.</summary>
    private async Task<CallToolResult> ReplyAsync(JsonNode report, string answer, int waitSeconds = 60)
    {
        var inputs = JsonNode.Parse(answer)!.AsObject();
        inputs.TryAdd("request_id", (string?)report["requests"]![0]!["request_id"]);
        return await CallToolAsync("reply", ["session_id", (string?)report["session_id"], "wait_seconds", waitSeconds, .. inputs.SelectMany(static pair => new object?[] { pair.Key, pair.Value })]);
    }
}
