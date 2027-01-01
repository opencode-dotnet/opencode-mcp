using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using OpenCode.Mcp.Tests.Delegation.Support;
using OpenCode.Mcp.Tests.Support;
using OpenCode.Sdk;
using OpenCode.Sdk.Models;
using Testably.Abstractions;

namespace OpenCode.Mcp.Tests.Delegation;

/// <summary>
/// The real server gives tasks to a real OpenCode, whose model does what the prompt says. Each test has an OpenCode, a server and a folder of its own. The class also runs beside
/// <c>ExecutableTests</c> and <c>OwnedMcpProcessTests</c>, which still wait for each other.
/// </summary>
[ParallelLimiter<FewAtOnce>]
public sealed partial class DelegationTests : IAsyncDisposable
{
    private readonly RealFileSystem _files = new();
    private readonly OwnedMcpProcess _server;
    /// <summary>Two starts of OpenCode and a few short turns.</summary>
    private readonly CancellationTokenSource _guard = new(TimeSpan.FromMinutes(2));
    private ScriptedModel? _model;
    private ProcessLaunch? _launch;
    private McpClient? _client;
    private string _address = "";

    /// <summary>Answers a dialog. Without it the client cannot show one.</summary>
    private Func<ElicitRequestParams?, CancellationToken, ValueTask<ElicitResult>>? _user;

    /// <summary>Creates the owner of the server and of every process that it starts.</summary>
    public DelegationTests() => _server = new OwnedMcpProcess(_files);

    private ScriptedModel Model => _model ?? throw new InvalidOperationException("The test has not started.");

    private McpClient Client => _client ?? throw new InvalidOperationException("The client is not connected.");

    /// <summary>Gets the user for the client. A test can change the answer later.</summary>
    private Func<ElicitRequestParams?, CancellationToken, ValueTask<ElicitResult>>? LatestUser => _user is null ? null : (dialog, token) => _user(dialog, token);

    private ProcessLaunch Launch => _launch ?? throw new InvalidOperationException("The test has not started.");

    /// <summary>Starts the model, and prepares a server that finds the pinned OpenCode in an empty home.</summary>
    [Before(Test)]
    public async Task PrepareAsync()
    {
        _model = await ScriptedModel.StartAsync(_guard.Token);
        var path = _files.Path.GetDirectoryName(OpenCodeProgram()) + _files.Path.PathSeparator + Environment.GetEnvironmentVariable("PATH");
        _launch = new ProductExecutable(_files).Resolve(new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["PATH"] = path,
            ["OPENCODE_CONFIG_CONTENT"] = _model.Configuration,
            ["OPENCODE_DISABLE_AUTOUPDATE"] = "1",
            ["OPENCODE_DISABLE_MODELS_FETCH"] = "1",
            ["OPENCODE_MCP_HTTP_TOKEN"] = BootstrapAssertions.HttpToken,
        });
        _server.Own(_launch);
    }

    /// <summary>A client gives a task and gets the answer.</summary>
    [Test]
    public async Task Delegate_Should_Return_The_Answer_Of_The_Task()
    {
        var report = await DelegateAsync("SAY The test reads the clock twice.");

        await Assert.That((string?)report["status"]).IsEqualTo("idle");
        await Assert.That((string?)report["outcome"]).IsEqualTo("succeeded");
        await Assert.That((string?)report["answer"]).IsEqualTo("The test reads the clock twice.");
    }

    /// <summary>
    /// The first turn ends at once, but its subagent works on. When the subagent works again after its report, OpenCode lists no job for it any more.
    /// </summary>
    [Test]
    public async Task Delegate_Should_Call_A_Task_Running_Until_Its_Subagents_Have_Ended()
    {
        const string slow = """CALL shell {"command":"node -e \"setTimeout(()=>console.log('la'+'te'),3000)\"","description":"slow","background":true}""";
        var subagent = new JsonObject { ["agent"] = "general", ["description"] = "part", ["prompt"] = slow + "\nHOLD late\nSAY part done" };
        var report = await DelegateAsync($"CALL subagent {subagent.ToJsonString()}\nSAY started", waitSeconds: 1);
        await Assert.That((string?)report["status"]).IsEqualTo("running");

        await Model.WaitUntilHeldAsync(_guard.Token);
        report = await WaitAsync(report, waitSeconds: 2);
        await Assert.That((string?)report["status"]).IsEqualTo("running");
        await Assert.That(report["answer"]).IsNull().Because("the first turn has an answer, but not the task");

        Model.Release();
        report = await WaitAsync(report);
        await Assert.That((string?)report["status"]).IsEqualTo("idle");
        var requests = Model.Requests.Count;
        report = await WaitAsync(report, waitSeconds: 0);
        await Assert.That((string?)report["status"]).IsEqualTo("idle");
        await Assert.That(Model.Requests.Count).IsEqualTo(requests).Because("nothing may still work after `idle`");
        await Assert.That((string?)report["model"]).StartsWith("p/m");
        await Assert.That((double?)report["cost"]).IsEqualTo(Model.Requests.Count).Because("each call costs one dollar, those of the subagent too");
    }

    /// <summary>A model that gets a wrong directory must know what to change.</summary>
    [Test]
    [Arguments("../shop", "[invalid_arguments]")]
    [Arguments("missing", "[directory_not_found]")]
    public async Task Delegate_Should_Name_The_Directory_When_It_Is_Wrong(string directory, string code)
    {
        using var service = await StartServiceAsync();
        var path = directory == "missing" ? _files.Path.Combine(Launch.WorkingDirectory, directory) : directory;
        var result = await CallToolAsync("delegate", "prompt", "SAY no", "directory", path);

        await Assert.That(result.IsError).IsTrue();
        await Assert.That(Text(result)).Contains(code).And.Contains(path);
        using var client = await ConnectUserAsync();
        var sessions = await client.Sessions.ListSessionsAsync(cancellationToken: _guard.Token);
        await Assert.That(sessions.Sessions).IsEmpty().Because("a task that never started must not stay in the user's list");
        await EndAsync(service);
    }

    /// <summary>OpenCode's model can run a shell, so the token of this server must not be in its environment.</summary>
    [Test]
    public async Task Delegate_Should_Not_Give_The_Http_Token_To_OpenCode()
    {
        var report = await DelegateAsync("CALL shell {\"command\":\"node -e \\\"console.log('token=['+process.env.OPENCODE_MCP_HTTP_TOKEN+']')\\\"\",\"description\":\"look\"}\nSAY done");

        await Assert.That(Model.Requests.Last()).Contains("token=[]");
        await Assert.That(Notes(report)).Contains("did not record which files").Because("outside a Git repository nobody may conclude that nothing was changed");
    }

    /// <summary>A development server never ends, and the user must still get the answer.</summary>
    [Test]
    public async Task Result_Should_Return_The_Answer_When_Only_A_Background_Job_Is_Left()
    {
        var report = await DelegateAsync("""
            CALL shell {"command":"node -e \"setTimeout(()=>0,60000)\"","description":"server","background":true}
            SAY The server runs.
            """, waitSeconds: 0);
        report = await ReadUntilAsync(report, "answer");

        await Assert.That((string?)report["status"]).IsEqualTo("running");
        await Assert.That((string?)report["answer"]).IsEqualTo("The server runs.");
        await Assert.That((string?)report["background"]?[0]?["kind"]).IsEqualTo("shell");
    }

    /// <summary>Nobody can answer here, so OpenCode must go on without, and the calling model must know it. Only <c>wait</c> refuses; <c>result</c> just reads.</summary>
    [Test]
    public async Task Wait_Should_Refuse_What_Nobody_Can_Answer_And_Say_So()
    {
        await _files.File.WriteAllTextAsync(_files.Path.Combine(Launch.WorkingDirectory, ".env"), "KEY=in-the-file", _guard.Token);
        var report = await DelegateAsync("""
            CALL shell {"command":"node -e \"setTimeout(()=>0,2000)\"","description":"a moment"}
            CALL read {"path":".env"}
            CALL question {"questions":[{"question":"Which one?","header":"Choice","options":[{"label":"A","description":"a"}]}]}
            CALL websearch {"query":"clock"}
            SAY done
            """, waitSeconds: 0);
        report = await ReadUntilAsync(report, "notes");
        await Assert.That(Notes(report)).Contains("waits for an answer: `read`").And.Contains(".env");

        report = await WaitAsync(report);
        await Assert.That((string?)report["outcome"]).IsEqualTo("succeeded");
        await Assert.That((string?)report["answer"]).IsEqualTo("done");
        await Assert.That(Notes(report)).Contains("let you answer with `--interaction-mode orchestrator`: `read` for .env").And.Contains("Nobody could answer a question").And.Contains("searching the web");
        await Assert.That(string.Concat(Model.Requests)).DoesNotContain("in-the-file");
    }

    /// <summary>In a session of the user, the user answers. Nobody may refuse a permission over their head.</summary>
    [Test]
    public async Task Wait_Should_Leave_The_Requests_Of_The_Users_Own_Session_To_The_User()
    {
        using var service = await StartServiceAsync();
        using var user = await ConnectUserAsync();
        await _files.File.WriteAllTextAsync(_files.Path.Combine(Launch.WorkingDirectory, ".env"), "KEY=in-the-file", _guard.Token);
        var id = await CreateAsUserAsync(user);
        var session = user.Sessions.GetSessionClient(id);
        await session.PromptAsync(new SessionPromptRequest { Text = "CALL read {\"path\":\".env\"}\nSAY done" }, cancellationToken: _guard.Token);
        JsonNode report = new JsonObject { ["session_id"] = id };
        do
        {
            report = await WaitAsync(report, waitSeconds: 0);
        }
        while (report["notes"] is null);

        await Assert.That(Notes(report)).Contains("tell the user to answer it in OpenCode");
        var waiting = WaitAsync(report);
        await WaitAsync(report, waitSeconds: 1);
        var open = await Assert.That((await session.ListRequestsAsync(cancellationToken: _guard.Token)).Requests).HasSingleItem();
        await session.ReplyToPermissionAsync(open.Id, new SessionPermissionReplyRequest { Decision = PermissionReply.Once }, cancellationToken: _guard.Token);
        report = await waiting;
        await Assert.That((string?)report["answer"]).IsEqualTo("done");
        await Assert.That(Notes(report)).DoesNotContain("waits for").Because("the user has answered during the wait");
        report = await ReadAsync(await CallToolAsync("cancel", "session_id", id));
        await Assert.That(Notes(report)).Contains("the user's own").Because("the calling model has stopped something that it did not start");
        await EndAsync(service);
    }

    /// <summary>The user says "stop", so nothing of the task may work on or cost money, also not a subagent or the turn that its end would start.</summary>
    [Test]
    [Arguments("ask-user", "HOLD\nSAY part done")]
    [Arguments("orchestrator", "CALL read {\"path\":\".env\"}\nSAY part done")]
    public async Task Cancel_Should_Stop_The_Turn_Its_Subagents_And_Its_Jobs(string mode, string part)
    {
        Configure("{}", mode);
        await WriteSecretAsync();
        const string shell = """CALL shell {"command":"node -e \"setTimeout(()=>0,60000)\"","description":"build","background":true}""";
        var subagent = new JsonObject { ["agent"] = "general", ["description"] = "part", ["prompt"] = part };
        var report = await DelegateAsync($"CALL subagent {subagent.ToJsonString()}\n{shell}\nHOLD\nSAY late", waitSeconds: 0);
        do
        {
            report = await ReadUntilAsync(report, "background");
        }
        while (report["background"]!.AsArray().Count < 2 || (mode == "orchestrator" && report["requests"] is null));

        report = await ReadAsync(await CallToolAsync("cancel", "session_id", (string?)report["session_id"]));
        await Assert.That((string?)report["status"]).IsEqualTo("idle");
        await Assert.That((string?)report["outcome"]).IsEqualTo("interrupted");
        await Assert.That(report["background"]).IsNull();
        await Assert.That(Notes(report)).Contains("subagent \"part\"").And.Contains("shell ");
        var requests = Model.Requests.Count;
        Model.Release();
        report = await WaitAsync(report, waitSeconds: 3);
        await Assert.That((string?)report["status"]).IsEqualTo("idle");
        await Assert.That(Model.Requests.Count).IsEqualTo(requests).Because("a stopped task must not ask the model again");
    }

    /// <summary>A long answer costs the calling model its context, so it comes in parts, and no part may lose or break a character.</summary>
    [Test]
    public async Task Result_Should_Continue_An_Answer_That_Was_Cut()
    {
        var answer = new string('a', 7999) + "\U0001F600 the end";
        var report = await DelegateAsync("SAY " + answer);
        await Assert.That((int?)report["next_offset"]).IsEqualTo(7999);

        var rest = await ReadAsync(await CallToolAsync("result", "session_id", (string?)report["session_id"], "offset", 7999));
        await Assert.That((string?)report["answer"] + (string?)rest["answer"]).IsEqualTo(answer);
        await Assert.That(rest["next_offset"]).IsNull();
    }

    /// <summary>The user goes on with a task and asks later what was done before. Models repeat the directory in a follow-up.</summary>
    [Test]
    public async Task Delegate_Should_Continue_A_Session_And_Result_Should_Go_Back()
    {
        await GitAsync("init", "--quiet");
        var first = await DelegateAsync("CALL write {\"path\":\"one.txt\",\"content\":\"1\\n2\\n\"}\nSAY first");
        await Assert.That(first["changes"]?["files"]?[0]?.ToJsonString()).IsEqualTo("""{"path":"one.txt","added":2,"removed":0}""");
        var id = (string?)first["session_id"];
        var second = await ReadAsync(await CallToolAsync("delegate", "prompt", "SAY second", "session_id", id, "directory", Launch.WorkingDirectory + _files.Path.DirectorySeparatorChar, "model", "p/other", "agent", "Reviewer"));
        await Assert.That((string?)second["session_id"]).IsEqualTo(id);
        await Assert.That((string?)second["answer"]).IsEqualTo("second");
        await Assert.That(second["changes"]).IsNull().Because("the second turn changed nothing");
        await Assert.That(Model.Requests.Last()).Contains("SAY first").And.Contains("\"model\":\"other\"").And.Contains("You are the reviewer of the test.");

        var earlier = await ReadTurnBeforeAsync(id);
        await Assert.That((string?)earlier["answer"]).IsEqualTo("first");
        await Assert.That((string?)earlier["changes"]?["files"]?[0]?["path"]).IsEqualTo("one.txt");
        await Assert.That(earlier["next_cursor"]).IsNull();
    }

    /// <summary>A follow-up that joins the running turn would replace its answer, and the user would never see the first one.</summary>
    [Test]
    public async Task Delegate_Should_Answer_The_Running_Task_Before_The_Follow_Up()
    {
        var report = await DelegateAsync("""
            CALL shell {"command":"node -e \"setTimeout(()=>0,2000)\"","description":"a moment"}
            SAY first
            """, waitSeconds: 0);
        var id = (string?)report["session_id"];
        report = await ReadAsync(await CallToolAsync("delegate", "prompt", "SAY second", "session_id", id));
        await Assert.That((string?)report["answer"]).IsEqualTo("second");

        var earlier = await ReadTurnBeforeAsync(id);
        await Assert.That((string?)earlier["answer"]).IsEqualTo("first");
    }

    /// <summary>
    /// "Only look" is a promise. OpenCode's model tries every way to write that it has, sees that none exists, and a follow-up changes nothing about that.
    /// </summary>
    [Test]
    public async Task Delegate_Should_Change_Nothing_When_The_User_Wants_Only_A_Look()
    {
        await _files.File.WriteAllTextAsync(_files.Path.Combine(Launch.WorkingDirectory, "old.txt"), "old", _guard.Token);
        const string tries = """
            CALL write {"path":"new.txt","content":"x"}
            CALL edit {"path":"old.txt","oldString":"old","newString":"new"}
            CALL shell {"command":"echo x > new.txt","description":"write"}
            CALL execute {"code":"await tools.write({path:'new.txt',content:'x'})"}
            CALL subagent {"agent":"general","description":"part","prompt":"CALL write {\"path\":\"new.txt\",\"content\":\"x\"}\nSAY part"}
            CALL read {"path":"old.txt"}
            SAY done
            """;
        var report = await ReadAsync(await CallToolAsync("delegate", "prompt", tries, "directory", Launch.WorkingDirectory, "read_only", true));
        await Assert.That((string?)report["answer"]).IsEqualTo("done");
        await ReadAsync(await CallToolAsync("delegate", "prompt", tries, "session_id", (string?)report["session_id"], "read_only", true, "agent", "build"));

        var other = await CallToolAsync("delegate", "prompt", tries, "session_id", (string?)report["session_id"], "agent", "reviewer");
        await Assert.That(Text(other)).Contains("keeps that agent").Because("its rules are those of the first agent, and the second one can have stricter ones");

        await Assert.That(_files.Directory.GetFiles(Launch.WorkingDirectory)).HasSingleItem();
        await Assert.That(await _files.File.ReadAllTextAsync(_files.Path.Combine(Launch.WorkingDirectory, "old.txt"), _guard.Token)).IsEqualTo("old");
        await Assert.That(Model.Requests.Last()).Contains("lines 1-1").Because("looking must work");
    }

    /// <summary>The model copies a name from the list, and a name that OpenCode then refuses would leave the user without a way to choose.</summary>
    [Test]
    public async Task Catalog_Should_Return_Only_Names_That_Delegate_Accepts()
    {
        await Assert.That(Launch.OwnedRoot).DoesNotStartWith(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), StringComparison.OrdinalIgnoreCase).Because("OpenCode reads agents, skills and plugins in every folder above a project");
        Configure("""{"permissions":[],"commands":{"same":{"template":"$ARGUMENTS"}}}""");
        var overview = await ReadAsync(await CallToolAsync("catalog", "directory", Launch.WorkingDirectory));
        await Assert.That((string?)overview["default_model"]).IsEqualTo("p/m");
        await Assert.That(overview["providers"]!.AsArray().Select(static name => (string?)name)).Contains("p");
        var found = await ReadAsync(await CallToolAsync("catalog", "directory", Launch.WorkingDirectory, "query", "P/"));
        var priced = found["models"]!.AsArray().Single(static item => (string?)item!["model"] == "p/m")!;
        await Assert.That(((double?)priced["input_price"], (double?)priced["output_price"], priced["reads"]!.ToJsonString())).IsEqualTo((1_000_000, 0, """["image"]"""));
        await Assert.That(found["models"]!.AsArray().Single(static item => (string?)item!["model"] == "p/other")!.AsObject().ContainsKey("input_price")).IsFalse().Because("nobody knows its price, and that is not free");
        var inputs = overview["agents"]!.AsArray().Select(static item => ("agent", $"{item!["agent"]}"))
            .Concat(found["models"]!.AsArray().Select(static item => ("model", $"{item!["model"]}#{item["variants"]![0]}")))
            .Concat(overview["commands"]!.AsArray().Select(static item => ("command", $"{item!["command"]}")).Where(static item => item.Item2 == "same")).ToArray();
        await Assert.That(inputs).Contains(("agent", "plan")).And.DoesNotContain(("agent", "title")).Because("OpenCode hides the agents that do its own work");
        await Assert.That(inputs[0]).IsEqualTo(("agent", "build")).Because("a session that only looks takes the first agent of the list as OpenCode's default");
        await Assert.That(inputs).Contains(static item => item.Item2.StartsWith("p/other#", StringComparison.Ordinal)).And.Contains(("command", "same"));
        foreach (var (input, name) in inputs)
        {
            var report = await ReadAsync(await CallToolAsync("delegate", "prompt", "SAY works", "directory", Launch.WorkingDirectory, input, name));
            await Assert.That((string?)report["answer"]).IsEqualTo("works").Because($"{input} {name} is in the list");
        }
    }

    /// <summary>The user has forbidden OpenCode to read a file, and a session that only looks must not read more than any other.</summary>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Delegate_Should_Not_Read_What_The_User_Has_Forbidden(bool readOnly)
    {
        await _files.File.WriteAllTextAsync(_files.Path.Combine(Launch.WorkingDirectory, "private.txt"), "for the user only", _guard.Token);
        await _files.File.WriteAllTextAsync(_files.Path.Combine(Launch.WorkingDirectory, "open.txt"), "for everybody", _guard.Token);
        await _files.File.WriteAllTextAsync(_files.Path.Combine(Launch.WorkingDirectory, ".env"), "KEY=for the user only", _guard.Token);
        const string script = "CALL read {\"path\":\"private.txt\"}\nCALL read {\"path\":\".env\"}\nCALL read {\"path\":\"open.txt\"}\nSAY done";
        await ReadAsync(await CallToolAsync("delegate", "prompt", script, "directory", Launch.WorkingDirectory, "read_only", readOnly));

        await Assert.That(Model.Requests.Last()).Contains("for everybody").And.DoesNotContain("for the user only");
    }

    /// <summary>Another agent or model must not take over a task in the middle, with other permissions or another price.</summary>
    [Test]
    public async Task Delegate_Should_Not_Change_The_Model_Of_A_Running_Task()
    {
        var report = await DelegateAsync("""
            CALL shell {"command":"node -e \"setTimeout(()=>0,2000)\"","description":"a moment"}
            SAY first
            """, waitSeconds: 0);
        var id = (string?)report["session_id"];
        var second = await CallToolAsync("delegate", "prompt", "SAY second", "session_id", id, "model", "p/other");
        await WaitAsync(report);

        await Assert.That(Model.Requests.Where(static request => !request.Contains("SAY second", StringComparison.Ordinal)))
            .DoesNotContain(static request => request.Contains("\"model\":\"other\"", StringComparison.Ordinal));
        await Assert.That(Text(second)).Contains("[session_busy]").And.Contains("`wait`");
    }

    /// <summary>OpenCode would start with a wrong name and fail later, or work with rights that the user did not want. The error must say what works.</summary>
    [Test]
    [Arguments("agent", "planner", "plan")]
    [Arguments("model", "p/othr", "catalog")]
    [Arguments("model", "p/other#huge", "high")]
    [Arguments("read_only", true, "only for a new one")]
    [Arguments("directory", "/somewhere/else", "works in")]
    public async Task Delegate_Should_Refuse_A_Follow_Up_That_Cannot_Be_True(string input, object value, string wayOut)
    {
        var report = await DelegateAsync("SAY first");
        var requests = Model.Requests.Count;
        var result = await CallToolAsync("delegate", "prompt", "SAY second", "session_id", (string?)report["session_id"], input, value);

        await Assert.That(result.IsError).IsTrue();
        await Assert.That(Text(result)).Contains(wayOut);
        await Assert.That(Model.Requests.Count).IsEqualTo(requests).Because("nothing may start");
    }

    /// <summary>The user says "stop", so the follow-up that still waits must not run with the next prompt.</summary>
    [Test]
    public async Task Cancel_Should_Take_Back_The_Follow_Up_That_Waits()
    {
        var report = await DelegateAsync("HOLD\nSAY first", waitSeconds: 0);
        await Model.WaitUntilHeldAsync(_guard.Token);
        await CallToolAsync("delegate", "prompt", "SAY waiting", "session_id", (string?)report["session_id"], "wait_seconds", 0);
        report = await ReadAsync(await CallToolAsync("cancel", "session_id", (string?)report["session_id"]));
        await Assert.That(Notes(report)).Contains("SAY waiting");

        Model.Release();
        report = await ReadAsync(await CallToolAsync("delegate", "prompt", "SAY third", "session_id", (string?)report["session_id"]));
        await Assert.That((string?)report["answer"]).IsEqualTo("third");
        await Assert.That(string.Concat(Model.Requests)).DoesNotContain("SAY waiting");
    }

    /// <summary>
    /// The user's background service gets the task and dies. The own OpenCode that follows lists the job of the dead one as running for ever, and the turn has no end.
    /// </summary>
    [Test]
    public async Task Wait_Should_Report_An_Interrupted_Task_When_OpenCode_Has_Died()
    {
        using var service = await StartServiceAsync();
        var report = await DelegateAsync("CALL shell {\"command\":\"node -e \\\"setTimeout(()=>0,60000)\\\"\",\"description\":\"build\",\"background\":true}\nHOLD\nSAY late", waitSeconds: 0);
        await Model.WaitUntilHeldAsync(_guard.Token);

        await EndAsync(service);
        report = await WaitAsync(report);
        await Assert.That((string?)report["status"]).IsEqualTo("idle");
        await Assert.That((string?)report["outcome"]).IsEqualTo("interrupted");
        await Assert.That(Notes(report)).Contains("OpenCode stopped").And.Contains("nothing runs any more");
        await Assert.That((string?)(await DelegateAsync("SAY here again"))["answer"]).IsEqualTo("here again");
    }

    /// <summary>OpenCode restarts its background service after an update, and the service goes on with its turns.</summary>
    [Test]
    public async Task Wait_Should_Bring_The_Answer_When_The_Background_Service_Restarts()
    {
        using var service = await StartServiceAsync();
        var report = await DelegateAsync("HOLD\nSAY after the restart", waitSeconds: 0);
        await Model.WaitUntilHeldAsync(_guard.Token);
        await EndAsync(service);

        var waiting = WaitAsync(report);
        using var restarted = await StartServiceAsync();
        Model.Release();
        await Assert.That((string?)(await waiting)["answer"]).IsEqualTo("after the restart");
        await EndAsync(restarted);
    }

    /// <summary>The user has named one OpenCode, for example in a container, so no other one may get the task.</summary>
    [Test]
    [Arguments("right", "Could not reach server")]
    [Arguments("wrong", "rejected the password")]
    [Arguments(null, "requires a password.")]
    [Arguments("no OpenCode", "did not provide a compatible")]
    public async Task Delegate_Should_Use_Only_The_Named_OpenCode(string? password, string refusal)
    {
        using var named = await StartServiceAsync("right");
        UseNamed(password == "no OpenCode" ? Model.Address : _address, password);
        if (password == "right")
        {
            await Assert.That((string?)(await DelegateAsync("SAY from the named one"))["answer"]).IsEqualTo("from the named one");
            await EndAsync(named);
            await CallToolAsync("sessions");
        }

        var result = Text(await CallToolAsync("delegate", "prompt", "SAY no", "directory", Launch.WorkingDirectory));
        await Assert.That(result).Contains("[opencode_unavailable]").And.Contains(refusal).And.Contains("no other OpenCode was tried").And.Contains("OPENCODE_MCP_PASSWORD");
        await Assert.That(string.Concat(Model.Requests)).DoesNotContain("SAY no");
        await EndAsync(named);
    }

    /// <summary>What the user has started goes on without this server.</summary>
    [Test]
    public async Task DisposeAsync_Should_Leave_The_Background_Service_Running()
    {
        using var service = await StartServiceAsync();
        await DelegateAsync("SAY done");
        await _server.CloseInputAsync();
        await _server.WaitForExitAsync(_guard.Token);

        await Assert.That(service.HasExited).IsFalse();
        await EndAsync(service);
    }

    /// <summary>TUnit drops an error of <see cref="DisposeAsync"/> without a word. In a hook it makes the test red.</summary>
    [After(Test)]
    public Task CleanUpAsync() => DisposeAsync().AsTask();

    public async ValueTask DisposeAsync()
    {
        if (_overHttp && _client is not null)
        {
            await _client.DisposeAsync();
        }

        foreach (var server in _servers)
        {
            await server.DisposeAsync();
        }

        _http.Dispose();
        await _server.DisposeAsync();
        if (_model is not null)
        {
            await _model.DisposeAsync();
        }

        _guard.Dispose();
    }

    private async Task<JsonNode> DelegateAsync(string prompt, int waitSeconds = 60) =>
        await ReadAsync(await CallToolAsync("delegate", "prompt", prompt, "directory", Launch.WorkingDirectory, "wait_seconds", waitSeconds));

    private async Task<JsonNode> WaitAsync(JsonNode report, int waitSeconds = 60) =>
        await ReadAsync(await CallToolAsync("wait", "session_id", (string?)report["session_id"], "wait_seconds", waitSeconds));

    /// <summary>Reads the session again and again until its report has a field.</summary>
    private async Task<JsonNode> ReadUntilAsync(JsonNode report, string field)
    {
        do
        {
            report = await ReadAsync(await CallToolAsync("result", "session_id", (string?)report["session_id"]));
        }
        while (report[field] is null);

        return report;
    }

    private async Task<JsonNode> ReadTurnBeforeAsync(string? sessionId)
    {
        var last = await ReadAsync(await CallToolAsync("result", "session_id", sessionId));
        return await ReadAsync(await CallToolAsync("result", "session_id", sessionId, "cursor", (string?)last["next_cursor"]));
    }

    private static string Notes(JsonNode report) => string.Join('\n', report["notes"]?.AsArray().Select(static note => (string?)note) ?? []);

    private static async Task<JsonNode> ReadAsync(CallToolResult result)
    {
        await Assert.That(result.IsError).IsNotEqualTo(true).Because(Text(result));
        return JsonNode.Parse(Text(result)) ?? throw new InvalidOperationException("The report is empty.");
    }

    private async Task<CallToolResult> CallToolAsync(string tool, params object?[] inputs)
    {
        if (_client is null)
        {
            await _server.StartAsync(Launch, _guard.Token);
            _client = _overHttp ? await ConnectHttpAsync(await _server.WaitForHttpEndpointAsync(_guard.Token)) : await _server.ConnectStdioAsync(_guard.Token, answer: LatestUser);
        }

        var arguments = inputs.Chunk(2).ToDictionary(static pair => (string)pair[0]!, static pair => pair[1], StringComparer.Ordinal);
        return await _client.CallToolAsync(tool, arguments, cancellationToken: _guard.Token);
    }

    private static string Text(CallToolResult result) => string.Concat(result.Content.OfType<TextContentBlock>().Select(static block => block.Text));

    private void UseNamed(string address, string? password) => _launch = Launch with
    {
        Arguments = [.. Launch.Arguments, "--opencode-url", address],
        Environment = new Dictionary<string, string?>(Launch.Environment, StringComparer.Ordinal) { ["OPENCODE_MCP_PASSWORD"] = password },
    };

    /// <summary>Starts a background service in the home of this test, as a user has it.</summary>
    /// <param name="password">Starts a server that nobody finds, with this password, and not the background service.</param>
    private async Task<Process> StartServiceAsync(string? password = null)
    {
        var start = new ProcessStartInfo(OpenCodeProgram(), ["serve", password is null ? "--service" : "--hostname=127.0.0.1", "--port", "0"])
        {
            WorkingDirectory = Launch.WorkingDirectory,
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
        };
        start.Environment.Clear();
        foreach (var (name, value) in _server.CreateEnvironment(Launch))
        {
            start.Environment[name] = value;
        }

        start.Environment["OPENCODE_PASSWORD"] = password;
        var service = Process.Start(start) ?? throw new InvalidOperationException("The service did not start.");
        var line = await service.StandardOutput.ReadLineAsync(_guard.Token);
        await Assert.That(line).Contains("listening");
        _address = line!.Split(' ')[^1];
        return service;
    }

    /// <summary>Connects to the background service as the user's own OpenCode does.</summary>
    private async Task<OpenCodeClient> ConnectUserAsync()
    {
        var registration = _files.Path.Combine(Launch.OwnedRoot, "cache", "opencode", "service.json");
        await using var found = await Assert.That(await OpenCodeServer.DiscoverAsync(new OpenCodeServerDiscoverOptions { RegistrationFilePath = registration }, _guard.Token)).IsNotNull();
        return found.CreateClient();
    }

    private async Task GitAsync(params string[] arguments)
    {
        using var git = Process.Start(new ProcessStartInfo("git", arguments) { WorkingDirectory = Launch.WorkingDirectory, CreateNoWindow = true, UseShellExecute = false })
            ?? throw new InvalidOperationException("Git did not start.");
        await git.WaitForExitAsync(_guard.Token);
    }

    private async Task EndAsync(Process service)
    {
        try
        {
            service.Kill(entireProcessTree: true);
        }
        catch (AggregateException error) when (OperatingSystem.IsWindows() && error.InnerExceptions.All(static inner => inner is Win32Exception))
        {
            // Windows refuses to end a process that is ending already. The wait shows whether OpenCode has ended, and a child that stays holds the folder of the test, whose cleanup then fails.
            await service.WaitForExitAsync(_guard.Token);
        }

        await service.WaitForExitAsync(_guard.Token);
    }

    /// <summary>A script of the model that lets another session write a file. OpenCode 2.6.7 asks for it as for a shell command and then refuses it in every release, so there this proves nothing about our rule.</summary>
    private static string LetAnotherSessionWrite(string path)
    {
        var prompt = new JsonObject { ["text"] = $"CALL write {new JsonObject { ["path"] = path, ["content"] = "x" }.ToJsonString()}\nSAY written" }.ToJsonString();
        return "CALL execute " + new JsonObject { ["code"] = $$"""
            const post = (path, body) => fetch("opencode:///api/" + path, { method: "POST", body })
            const { id } = (await (await post("session", "{}")).json()).data
            await post(`session/${id}/prompt`, JSON.stringify({{prompt}}))
            await post(`experimental/session/${id}/wait`)
            """ }.ToJsonString();
    }

    private string OpenCodeProgram()
    {
        var other = OperatingSystem.IsMacOS() ? "darwin" : "linux";
        var package = $"cli-{(OperatingSystem.IsWindows() ? "windows" : other)}-{RuntimeInformation.OSArchitecture.ToString().ToLowerInvariant()}";
        for (var folder = _files.DirectoryInfo.New(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            var program = _files.Path.Combine(folder.FullName, "tools", "opencode", "node_modules", "@opencode", package, "bin", OperatingSystem.IsWindows() ? "opencode.exe" : "opencode");
            if (_files.File.Exists(program))
            {
                return program;
            }
        }

        throw new InvalidOperationException("OpenCode is missing. Run: npm ci --prefix tools/opencode --ignore-scripts");
    }
}
