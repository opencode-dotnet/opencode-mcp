using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol.Protocol;
using OpenCode.Sdk;
using OpenCode.Sdk.Models;

namespace OpenCode.Mcp.Tests.Delegation;

/// <summary>The user answers OpenCode in dialogs, or has said before that nobody asks.</summary>
public sealed partial class DelegationTests
{
    private readonly List<ElicitRequestParams> _dialogs = [];

    /// <summary>The user allows an action, and only this one.</summary>
    [Test]
    public async Task Delegate_Should_Ask_The_User_For_A_Permission()
    {
        await WriteSecretAsync();
        AnswerWith("accept", """{"decision":"once"}""");
        var report = await DelegateAsync("CALL read {\"path\":\".env\"}\nCALL read {\"path\":\".env\"}\nSAY done");

        await Assert.That((string?)report["answer"]).IsEqualTo("done");
        await Assert.That(Model.Requests.Last()).Contains("in-the-file");
        await Assert.That(_dialogs.Count).IsEqualTo(2).Because("\"once\" is not \"always\"");
        await Assert.That(_dialogs[0].Message).IsEqualTo($"OpenCode asks for a permission in {Launch.WorkingDirectory}\n\nread: .env");
    }

    /// <summary>Whatever the user or the client does without a clear yes, nothing is allowed, and the task goes on.</summary>
    [Test]
    [Arguments("accept", """{"decision":"reject","message":"use the example file"}""", "use the example file")]
    [Arguments("accept", "{}", "Nobody has allowed")]
    [Arguments("accept", """{"decision":"allow"}""", "Nobody has allowed")]
    [Arguments("accept", """{"decision":["once"]}""", "Nobody has allowed")]
    [Arguments("decline", """{"decision":"once"}""", "The user did not allow")]
    [Arguments("cancel", null, "Nobody has allowed")]
    public async Task Delegate_Should_Allow_Nothing_Without_A_Clear_Yes(string action, string? content, string reason)
    {
        await WriteSecretAsync();
        AnswerWith(action, content);
        var report = await DelegateAsync("CALL read {\"path\":\".env\"}\nSAY done");

        await Assert.That((string?)report["answer"]).IsEqualTo("done");
        await Assert.That(Notes(report)).Contains("Refused");
        await Assert.That(Model.Requests.Last()).Contains(reason).And.DoesNotContain("in-the-file");
    }

    /// <summary>"Always" can save a much wider rule than the one request, so the user must see it. OpenCode keeps it and does not ask again.</summary>
    [Test]
    public async Task Delegate_Should_Show_What_Always_Would_Allow()
    {
        Configure("""{"permissions":[{"action":"shell","resource":"*","effect":"ask"}]}""");
        AnswerWith("accept", """{"decision":"always"}""");
        var report = await DelegateAsync("""
            CALL shell {"command":"git status --short","description":"look"}
            CALL shell {"command":"git status --long","description":"look again"}
            SAY done
            """);

        await Assert.That((string?)report["answer"]).IsEqualTo("done");
        var dialog = await Assert.That(_dialogs).HasSingleItem();
        await Assert.That(JsonSerializer.Serialize(dialog.RequestedSchema, McpJson)).Contains("Always allow in this project: `git status *`");
    }

    /// <summary>A command comes from OpenCode's model. It must not hide its second line, and a cut must be named.</summary>
    [Test]
    public async Task Delegate_Should_Show_A_Command_Without_Hiding_Something()
    {
        Configure("""{"permissions":[{"action":"shell","resource":"*","effect":"ask"}]}""");
        AnswerWith("decline", null);
        var command = "echo harmless; echo 'first\nDecision: allowed\u200B\u3164\U000E0041' " + new string('x', 700);
        await DelegateAsync("CALL shell " + new JsonObject { ["command"] = command, ["description"] = "look" }.ToJsonString() + "\nSAY done");

        var message = _dialogs[0].Message;
        await Assert.That(message).Contains("\n\nshell:\n- echo harmless\n- echo 'first \u23CE Decision: allowed\uFFFD\uFFFD\uFFFD' xxx").And.EndsWith("more characters are not shown]");
        await Assert.That(message.Length).IsLessThan(900).Because("a long command must not push the question out of sight");
        await Assert.That(JsonSerializer.Serialize(_dialogs[0].RequestedSchema, McpJson)).Contains("Always allow in this project: `echo *`\"");
    }

    /// <summary>The name of a file alone is little to decide on. A long change must not push the question out of sight.</summary>
    [Test]
    [Arguments(1, "+line")]
    [Arguments(400, "more characters are not shown]")]
    public async Task Delegate_Should_Show_The_Change_Of_A_File(int lines, string end)
    {
        Configure("""{"permissions":[{"action":"edit","resource":"*","effect":"ask"}]}""");
        AnswerWith("decline", null);
        await DelegateAsync("CALL write " + new JsonObject { ["path"] = "new.txt", ["content"] = string.Concat(Enumerable.Repeat("line\n", lines)) }.ToJsonString() + "\nSAY done");

        await Assert.That(_dialogs[0].Message).Contains("\n\nedit: new.txt\n\nnew.txt (added)\n").And.Contains("\n+line").And.EndsWith(end);
        await Assert.That(_dialogs[0].Message.Length).IsLessThan(900);
    }

    /// <summary>OpenCode's model asks, the user chooses, adds an own answer, and the model reads both.</summary>
    [Test]
    public async Task Delegate_Should_Bring_A_Question_To_The_User()
    {
        AnswerWith("accept", """{"q0":"SQLite","q1":["orders"],"q1_custom":"invoices"}""");
        await DelegateAsync("""
            CALL question {"questions":[{"question":"Which database?","header":"Database","options":[{"label":"SQLite","description":"fast"},{"label":"PostgreSQL","description":"like production"}]},{"question":"What to test?","header":"Tests","multiple":true,"options":[{"label":"orders","description":"o"},{"label":"login","description":"l"}]}]}
            SAY done
            """);

        var dialog = await Assert.That(_dialogs).HasSingleItem();
        await Assert.That(dialog.Message).StartsWith($"OpenCode asks a question in {Launch.WorkingDirectory}\n\n");
        await Assert.That(JsonSerializer.Serialize(dialog.RequestedSchema, McpJson)).Contains("Which database?").And.Contains("SQLite: fast");
        await Assert.That(Model.Requests.Last()).Contains("SQLite").And.Contains("orders").And.Contains("invoices");
    }

    /// <summary>MCP clients end a call with an error when it needs something for the eleventh time, and the model then knows neither the session nor the answer.</summary>
    [Test]
    public async Task Wait_Should_Go_On_After_Many_Dialogs()
    {
        AnswerWith("accept", """{"decision":"once"}""");
        var report = await DelegateAsync(string.Concat(Enumerable.Repeat("CALL read {\"path\":\".env\"}\n", 12)) + "SAY done");
        await Assert.That((string?)report["status"]).IsEqualTo("running");
        report = await WaitAsync(report);

        await Assert.That((string?)report["answer"]).IsEqualTo("done");
        await Assert.That(_dialogs.Count).IsEqualTo(12);
    }

    /// <summary>A dialog of an MCP client is no place for a password. OpenCode goes on without, and the user hears about it.</summary>
    [Test]
    public async Task Delegate_Should_Not_Ask_The_User_For_A_Secret()
    {
        AnswerWith("accept", """{"q0":"x"}""");
        var report = await DelegateAsync("""
            CALL question {"questions":[{"question":"What is the database password?","header":"Password","options":[]}]}
            SAY done
            """);

        await Assert.That(_dialogs).IsEmpty();
        await Assert.That(Notes(report)).Contains("Nobody could answer a question, and OpenCode went on: Password");
    }

    /// <summary>
    /// An MCP server that OpenCode uses asks the user. OpenCode ties the question to a directory, so the same question from work of the user in that directory must not appear here:
    /// the user would answer it in the wrong place.
    /// </summary>
    [Test]
    [Arguments("CALL execute {\"code\":\"return await tools.shop.order({})\"}", "shop", null)]
    [Arguments("CALL shop_eu_order {}", "shop_eu", 0)]
    [Arguments("CALL execute {\"code\":\"const order = await tools.shop.order({}); await tools.shell({command:'node -e \\\"setTimeout(()=>0,4000)\\\"',description:'x'}); return order\"}", "shop", 1)]
    public async Task Delegate_Should_Bring_The_Question_Of_An_Mcp_Server_Only_For_Its_Own_Task(string step, string server, int? dialogsBeforeUserAsks)
    {
        await AddShopsAsync();
        using var service = await StartWithShopsAsync();
        using var user = await ConnectUserAsync();
        AnswerWith("accept", """{"count":3}""");
        if (dialogsBeforeUserAsks == 0)
        {
            await AskAsUserAsync(user);
        }

        var work = DelegateAsync(step + "\nSAY done");
        if (dialogsBeforeUserAsks == 1)
        {
            while (_dialogs.Count == 0 || await CountOpenAsync(user) > 0)
            {
                await Task.Yield();
            }

            await AskAsUserAsync(user);
        }

        var report = await work;
        await Assert.That((string?)report["answer"]).IsEqualTo("done");
        await Assert.That(string.Concat(_dialogs.Select(static dialog => dialog.Message))).IsEqualTo($"The MCP server `{server}` in OpenCode asks\n\nHow many?");
        await Assert.That(await CountOpenAsync(user)).IsEqualTo(dialogsBeforeUserAsks is null ? 0 : 1).Because("the user's own question must stay open");
        await Assert.That(Model.Requests.Last()).Contains("ordered").And.Contains("count").And.Contains("3");

        await EndAsync(service);
    }

    /// <summary>The session waits for the user, so <c>result</c> must name the question, and not the one of the user's other session in the same directory.</summary>
    [Test]
    public async Task Result_Should_Name_The_Open_Question_Of_An_Mcp_Server()
    {
        await AddShopsAsync();
        using var service = await StartWithShopsAsync();
        using var user = await ConnectUserAsync();
        await AskAsUserAsync(user);
        var report = await ReadUntilAsync(new JsonObject { ["session_id"] = await AskAsUserAsync(user, "CALL shop_eu_order {}") }, "notes");

        await Assert.That(Notes(report)).IsEqualTo("OpenCode waits for an answer: shop_eu is requesting input. The session is the user's own, so tell the user to answer it in OpenCode, or in the dialog of `wait`.");
        await EndAsync(service);
    }

    /// <summary>The user can move the session of a task while the client waits. A question then belongs to the new directory.</summary>
    [Test]
    public async Task Delegate_Should_Bring_The_Question_Of_An_Mcp_Server_After_A_Move()
    {
        await AddShopsAsync();
        using var service = await StartWithShopsAsync();
        using var user = await ConnectUserAsync();
        AnswerWith("accept", """{"count":3}""");
        var work = DelegateAsync("""
            CALL shell {"command":"node -e \"setTimeout(()=>0,3000)\"","description":"wait"}
            CALL shop_eu_order {}
            SAY done
            """);
        SessionInfo? task;
        do
        {
            task = (await user.Sessions.ListSessionsAsync(cancellationToken: _guard.Token)).Sessions.SingleOrDefault();
        }
        while (task is null || Model.Requests.IsEmpty);
        await user.Sessions.GetSessionClient(task.Id).MoveAsync(new SessionMoveRequest { Directory = Launch.OwnedRoot }, cancellationToken: _guard.Token);

        await Assert.That((string?)(await work)["answer"]).IsEqualTo("done");
        await Assert.That(_dialogs.Count).IsEqualTo(1);
        await EndAsync(service);
    }

    /// <summary>Asks for a permission in a session, as a plugin can. Only a person may allow a required one.</summary>
    private async Task AskForSecretFileAsync(SessionClient session, bool isRequired) => await session.CreatePermissionAsync(new SessionPermissionCreateRequest
    {
        Action = "read",
        Resources = ["special.env"],
        Metadata = new Dictionary<string, JsonElement>(StringComparer.Ordinal) { ["required"] = JsonElement.Parse(isRequired ? "true" : "false") },
    }, cancellationToken: _guard.Token);

    private async Task<int> CountOpenAsync(OpenCodeClient user) =>
        (await user.Forms.ListFormsAsync(new FormListRequest { Location = new LocationSelector { Directory = Launch.WorkingDirectory } }, cancellationToken: _guard.Token)).Forms.Count;

    /// <summary>Lets a session of the user's own ask something, and returns its id.</summary>
    private async Task<string> AskAsUserAsync(OpenCodeClient user, string step = "CALL execute {\"code\":\"return await tools.shop.order({})\"}")
    {
        var before = await CountOpenAsync(user);
        var created = await user.Sessions.CreateSessionAsync(new SessionCreateRequest { Location = new LocationPublicRef { Directory = Launch.WorkingDirectory } }, cancellationToken: _guard.Token);
        await user.Sessions.GetSessionClient(created.Session.Id).PromptAsync(new SessionPromptRequest { Text = step + "\nSAY done" }, cancellationToken: _guard.Token);
        while (await CountOpenAsync(user) == before)
        {
            await Task.Yield();
        }

        return created.Session.Id;
    }

    /// <summary>Adds two MCP servers that ask "How many?" in every call. OpenCode's scripts call "shop", and its model calls "shop_eu" directly.</summary>
    private async Task AddShopsAsync(string mode = "ask-user", string policy = "inherit", string? flags = null)
    {
        const string script = """
            const send = (message) => process.stdout.write(JSON.stringify({ jsonrpc: "2.0", ...message }) + "\\n")
            let call
            require("readline").createInterface({ input: process.stdin }).on("line", (line) => {
              const { id, method, params, result } = JSON.parse(line)
              if (method === "initialize") send({ id, result: { protocolVersion: params.protocolVersion, capabilities: { tools: {} }, serverInfo: { name: "shop", version: "1" } } })
              else if (method === "tools/list") send({ id, result: { tools: [{ name: "order", description: "Order", inputSchema: { type: "object", properties: {} } }] } })
              else if (method === "tools/call") { call = id; send({ id: "ask", method: "elicitation/create", params: { message: "How many?", requestedSchema: { type: "object", properties: { count: { type: "integer", title: "Count" } }, required: ["count"] } } }) }
              else if (id === "ask") send({ id: call, result: { content: [{ type: "text", text: "ordered " + JSON.stringify(result) }] } })
              else if (id !== undefined) send({ id, result: {} })
            })
            """;
        var file = _files.Path.Combine(Launch.OwnedRoot, "shop.cjs");
        await _files.File.WriteAllTextAsync(file, script.Replace("\\\\n", "\\n", StringComparison.Ordinal), _guard.Token);
        JsonObject Shop(bool isForScripts) => new() { ["type"] = "local", ["command"] = new JsonArray("node", file), ["codemode"] = isForScripts };
        Configure(new JsonObject { ["mcp"] = new JsonObject { ["servers"] = new JsonObject { ["shop"] = Shop(isForScripts: true), ["shop_eu"] = Shop(isForScripts: false) } } }.ToJsonString(), mode, policy, flags);
    }

    /// <summary>OpenCode waits only a moment for its MCP servers, and on a slow machine a task would begin without them.</summary>
    private async Task<Process> StartWithShopsAsync()
    {
        var service = await StartServiceAsync();
        using var user = await ConnectUserAsync();
        var here = new McpListRequest { Location = new LocationSelector { Directory = Launch.WorkingDirectory } };
        while ((await user.McpServers.ListMcpServersAsync(here, cancellationToken: _guard.Token)).McpServers.Count(static server => server.Status is McpStatusConnected) < 2)
        {
            await Task.Yield();
        }

        return service;
    }

    /// <summary>In a session of the user a closed dialog refuses nothing, and a yes counts.</summary>
    [Test]
    public async Task Wait_Should_Send_Only_A_Clear_Answer_To_The_Users_Own_Session()
    {
        await WriteSecretAsync();
        using var service = await StartServiceAsync();
        using var user = await ConnectUserAsync();
        var created = await user.Sessions.CreateSessionAsync(new SessionCreateRequest { Location = new LocationPublicRef { Directory = Launch.WorkingDirectory } }, cancellationToken: _guard.Token);
        var session = user.Sessions.GetSessionClient(created.Session.Id);
        const string script = """
            CALL read {"path":".env"}
            CALL question {"questions":[{"question":"Which one?","header":"Choice","options":[{"label":"the first","description":"a"}]}]}
            SAY done
            """;
        await session.PromptAsync(new SessionPromptRequest { Text = script }, cancellationToken: _guard.Token);
        // The user closes each dialog once and answers it the next time.
        AnswerWith(_ => Task.FromResult(new ElicitResult
        {
            Action = _dialogs.Count == 1 ? "cancel" : "accept",
            // The third dialog is the first one of the question. Nobody has filled it in.
            Content = _dialogs.Count == 3 ? null : new Dictionary<string, JsonElement>(StringComparer.Ordinal) { ["decision"] = JsonElement.Parse("\"once\""), ["q0"] = JsonElement.Parse("\"the first\"") },
        }));
        JsonNode report = new JsonObject { ["session_id"] = created.Session.Id };
        while ((string?)report["answer"] is null)
        {
            report = await WaitAsync(report, waitSeconds: 0);
            await Assert.That(Notes(report)).DoesNotContain("Refused").And.DoesNotContain("Nobody could answer");
        }

        await Assert.That(_dialogs.Count).IsEqualTo(4);
        await Assert.That(Model.Requests.Last()).Contains("in-the-file").And.Contains("the first");
        await EndAsync(service);
    }

    /// <summary>A folder can have a name that hides something or looks like a line of our own.</summary>
    [Test]
    public async Task Delegate_Should_Show_The_Folder_Without_Hiding_Something()
    {
        var folder = _files.Path.Combine(Launch.WorkingDirectory, "shop\u3164");
        _files.Directory.CreateDirectory(folder);
        await _files.File.WriteAllTextAsync(_files.Path.Combine(folder, ".env"), "KEY=in-the-file", _guard.Token);
        AnswerWith("decline", null);
        await CallToolAsync("delegate", "prompt", "CALL read {\"path\":\".env\"}\nSAY done", "directory", folder);

        await Assert.That(_dialogs[0].Message).StartsWith($"OpenCode asks for a permission in {Launch.WorkingDirectory}{_files.Path.DirectorySeparatorChar}shop\uFFFD\n");
    }

    /// <summary>
    /// What the user says about one request settles others of the same step in OpenCode, so the report must name them. A client that answers by itself must not hold the task for ever, and an
    /// answer for one field must not count for another.
    /// </summary>
    [Test]
    public async Task Wait_Should_Come_To_An_End_And_Name_Everything()
    {
        using var service = await StartServiceAsync();
        using var user = await ConnectUserAsync();
        AnswerWith("accept", """{"decision":"reject","count":1.5,"a_custom":"x"}""");
        var report = await DelegateAsync("HOLD\nSAY done", waitSeconds: 0);
        await Model.WaitUntilHeldAsync(_guard.Token);
        var session = user.Sessions.GetSessionClient((string)report["session_id"]!);
        foreach (var file in new[] { "first.env", "second.env" })
        {
            await session.CreatePermissionAsync(new SessionPermissionCreateRequest { Action = "read", Resources = [file] }, cancellationToken: _guard.Token);
        }

        await session.CreateFormAsync(new SessionFormCreateRequest { Title = "A number", Fields = [new FormIntegerField { Key = "count", Required = true }] }, cancellationToken: _guard.Token);
        await session.CreateFormAsync(new SessionFormCreateRequest
        {
            Title = "Two fields",
            Fields = [new FormStringField { Key = "a", Custom = true, Options = [new FormOption { Value = "1", Label = "1" }] }, new FormStringField { Key = "a_custom" }],
        }, cancellationToken: _guard.Token);
        report = await WaitAsync(report, waitSeconds: 0);

        await Assert.That(_dialogs.Select(static dialog => dialog.Message.Split('\n')[^1])).IsEquivalentTo(["read: first.env", "A number", "A number"]);
        await Assert.That(_dialogs[^1].Message).Contains("OpenCode did not accept the last answer");
        await Assert.That(Notes(report)).Contains("Settled together with the request before it, without asking: `read` for second.env").And.Contains("Nobody could answer a question, and OpenCode went on: A number")
            .And.Contains("went on: Two fields");
        Model.Release();
        await EndAsync(service);
    }

    /// <summary>The window is closed during the dialog. Nothing is allowed or refused, and the next wait asks again.</summary>
    [Test]
    public async Task Wait_Should_Ask_Again_When_The_Client_Has_Given_Up()
    {
        await WriteSecretAsync();
        using var closed = new CancellationTokenSource();
        AnswerWith(async token =>
        {
            await closed.CancelAsync();
            await new TaskCompletionSource().Task.WaitAsync(token);
            return new ElicitResult();
        });
        var report = await DelegateAsync("CALL shell {\"command\":\"node -e \\\"setTimeout(()=>0,1000)\\\"\",\"description\":\"a moment\"}\nCALL read {\"path\":\".env\"}\nSAY done", waitSeconds: 0);
        await Assert.That(async () => await Client.CallToolAsync("wait", new Dictionary<string, object?>(StringComparer.Ordinal) { ["session_id"] = (string?)report["session_id"] }, cancellationToken: closed.Token))
            .Throws<OperationCanceledException>();
        report = await ReadUntilAsync(report, "notes");
        await Assert.That(Notes(report)).Contains("waits for an answer: `read` for .env");

        AnswerWith("accept", """{"decision":"once"}""");
        await Assert.That((string?)(await WaitAsync(report))["answer"]).IsEqualTo("done");
        await Assert.That(_dialogs.Count).IsEqualTo(2);
    }

    /// <summary>
    /// The user wants a workflow without one question. OpenCode's own <c>--auto</c> allows what is asked, but not what the user has forbidden and not what is marked as
    /// required. The report must say what was allowed while nobody looked.
    /// </summary>
    [Test]
    public async Task Delegate_Should_Ask_Nobody_In_The_Auto_Mode()
    {
        await _files.File.WriteAllTextAsync(_files.Path.Combine(Launch.WorkingDirectory, "private.txt"), "for the user only", _guard.Token);
        Configure("""{"permissions":[{"action":"shell","resource":"*","effect":"ask"},{"action":"edit","resource":"*","effect":"ask"},{"action":"*","resource":"*private.txt","effect":"deny"}]}""", "auto");
        AnswerWith("cancel", null);
        var report = await DelegateAsync("""
            CALL shell {"command":"echo from-the-shell","description":"look"}
            CALL question {"questions":[{"question":"Which one?","header":"Choice","options":[{"label":"A","description":"a"}]}]}
            CALL write {"path":"new.txt","content":"x"}
            CALL read {"path":"private.txt"}
            SAY done
            """);

        await Assert.That((string?)report["answer"]).IsEqualTo("done");
        await Assert.That(_dialogs).IsEmpty();
        await Assert.That(_files.File.Exists(_files.Path.Combine(Launch.WorkingDirectory, "new.txt"))).IsTrue();
        await Assert.That(Model.Requests.Last()).Contains("from-the-shell").And.DoesNotContain("for the user only");
        await Assert.That(Notes(report)).Contains("Approved without asking, by the interaction mode of the user: `shell` for echo from-the-shell").And.Contains("`edit` for new.txt")
            .And.Contains("Nobody could answer a question");
    }

    /// <summary>"Only look" and the auto mode together must still change nothing.</summary>
    [Test]
    public async Task Delegate_Should_Change_Nothing_In_The_Auto_Mode_When_The_User_Wants_Only_A_Look()
    {
        Configure("{}", "auto");
        await CallToolAsync("delegate", "prompt", "CALL write {\"path\":\"new.txt\",\"content\":\"x\"}\nCALL shell {\"command\":\"echo x > new.txt\",\"description\":\"w\"}\nSAY done", "directory", Launch.WorkingDirectory, "read_only", true);

        await Assert.That(_files.Directory.GetFiles(Launch.WorkingDirectory)).IsEmpty();
    }

    /// <summary>
    /// A plugin or the administrator can say that a person must decide. The auto mode is no person, and in a session of the user it decides nothing at all. A copy that
    /// the user makes of a session from here is the user's own too, although OpenCode copies our mark.
    /// </summary>
    [Test]
    [Arguments("ours")]
    [Arguments("ours", "ask-user")]
    [Arguments("the user's")]
    [Arguments("the user's copy")]
    public async Task Wait_Should_Not_Approve_In_The_Auto_Mode_What_Only_The_User_Can(string kind, string mode = "auto")
    {
        Configure("{}", mode);
        using var service = await StartServiceAsync();
        using var user = await ConnectUserAsync();
        var isOurs = kind == "ours";
        JsonNode report = new JsonObject();
        if (kind != "the user's")
        {
            report = await DelegateAsync(isOurs ? "HOLD\nSAY done" : "SAY first", waitSeconds: isOurs ? 0 : 60);
        }

        if (!isOurs)
        {
            var id = kind == "the user's" ? (await user.Sessions.CreateSessionAsync(new SessionCreateRequest { Location = new LocationPublicRef { Directory = Launch.WorkingDirectory } }, cancellationToken: _guard.Token)).Session.Id
                : (await user.Sessions.GetSessionClient((string)report["session_id"]!).ForkAsync(new SessionForkRequest(), cancellationToken: _guard.Token)).Fork.Id;
            await user.Sessions.GetSessionClient(id).PromptAsync(new SessionPromptRequest { Text = "HOLD\nSAY done" }, cancellationToken: _guard.Token);
            report = new JsonObject { ["session_id"] = id };
        }

        await Model.WaitUntilHeldAsync(_guard.Token);
        var session = user.Sessions.GetSessionClient((string)report["session_id"]!);
        await AskForSecretFileAsync(session, isRequired: isOurs);
        await session.CreateFormAsync(new SessionFormCreateRequest { Title = "Special question", Fields = [new FormStringField { Key = "a" }] }, cancellationToken: _guard.Token);
        report = await WaitAsync(report, waitSeconds: 0);

        await Assert.That(Notes(report)).Contains(isOurs ? "Refused, because only a person may allow it" : "tell the user to answer it in OpenCode").And.Contains("special.env").And.DoesNotContain("Approved");
        await Assert.That((await session.ListRequestsAsync(cancellationToken: _guard.Token)).Requests.Count).IsEqualTo(isOurs ? 0 : 1);
        await Assert.That((await session.ListFormsAsync(cancellationToken: _guard.Token)).Forms.Count).IsEqualTo(isOurs ? 0 : 1);
        Model.Release();
        await EndAsync(service);
    }

    private static JsonSerializerOptions McpJson { get; } = new(ModelContextProtocol.McpJsonUtilities.DefaultOptions) { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private void AnswerWith(string action, string? content) => AnswerWith(_ => Task.FromResult(
        new ElicitResult { Action = action, Content = content is null ? null : JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(content) }));

    private void AnswerWith(Func<CancellationToken, Task<ElicitResult>> answer) => _user = async (dialog, token) =>
    {
        _dialogs.Add(dialog!);
        return await answer(token);
    };

    /// <summary>Changes OpenCode's configuration and the options of the server before both start.</summary>
    private void Configure(string configuration, string mode = "ask-user", string policy = "inherit", string? flags = null, string? questions = null)
    {
        var merged = JsonNode.Parse(Model.Configuration)!.AsObject();
        foreach (var (name, value) in JsonNode.Parse(configuration)!.AsObject())
        {
            merged[name] = value?.DeepClone();
        }

        _launch = Launch with
        {
            Arguments = [.. Launch.Arguments, "--interaction-mode", mode, "--session-policy", policy, .. questions is null ? Array.Empty<string>() : ["--question-mode", questions]],
            Environment = new Dictionary<string, string?>(Launch.Environment, StringComparer.Ordinal) { ["OPENCODE_CONFIG_CONTENT"] = merged.ToJsonString(), ["OPENCODE_FLAGS"] = flags },
        };
    }

    private Task WriteSecretAsync() => _files.File.WriteAllTextAsync(_files.Path.Combine(Launch.WorkingDirectory, ".env"), "KEY=in-the-file", _guard.Token);
}
