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

/// <summary>The real server gives tasks to a real OpenCode, whose model does what the prompt says.</summary>
[NotInParallel("processes")]
public sealed class DelegationTests : IAsyncDisposable
{
    private readonly RealFileSystem _files = new();
    private readonly OwnedMcpProcess _server;
    /// <summary>Two starts of OpenCode and a few short turns.</summary>
    private readonly CancellationTokenSource _guard = new(TimeSpan.FromMinutes(2));
    private ScriptedModel? _model;
    private ProcessLaunch? _launch;
    private McpClient? _client;

    /// <summary>Creates the owner of the server and of every process that it starts.</summary>
    public DelegationTests() => _server = new OwnedMcpProcess(_files);

    private ScriptedModel Model => _model ?? throw new InvalidOperationException("The test has not started.");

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
        await DelegateAsync("CALL shell {\"command\":\"node -e \\\"console.log('token=['+process.env.OPENCODE_MCP_HTTP_TOKEN+']')\\\"\",\"description\":\"look\"}\nSAY done");

        await Assert.That(Model.Requests.Last()).Contains("token=[]");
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
        await Assert.That(Notes(report)).Contains("waits for a permission").And.Contains(".env");

        report = await WaitAsync(report);
        await Assert.That((string?)report["outcome"]).IsEqualTo("succeeded");
        await Assert.That((string?)report["answer"]).IsEqualTo("done");
        await Assert.That(Notes(report)).Contains("`read` for .env").And.Contains("asked a question").And.Contains("search the web");
        await Assert.That(string.Concat(Model.Requests)).DoesNotContain("in-the-file");
    }

    /// <summary>In a session of the user, the user answers. Nobody may refuse a permission over their head.</summary>
    [Test]
    public async Task Wait_Should_Leave_The_Requests_Of_The_Users_Own_Session_To_The_User()
    {
        using var service = await StartServiceAsync();
        using var user = await ConnectUserAsync();
        await _files.File.WriteAllTextAsync(_files.Path.Combine(Launch.WorkingDirectory, ".env"), "KEY=in-the-file", _guard.Token);
        var created = await user.Sessions.CreateSessionAsync(new SessionCreateRequest { Location = new LocationPublicRef { Directory = Launch.WorkingDirectory } }, cancellationToken: _guard.Token);
        var session = user.Sessions.GetSessionClient(created.Session.Id);
        await session.PromptAsync(new SessionPromptRequest { Text = "CALL read {\"path\":\".env\"}\nSAY done" }, cancellationToken: _guard.Token);
        JsonNode report = new JsonObject { ["session_id"] = created.Session.Id };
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
        await Assert.That(report["notes"]).IsNull().Because("the user has answered during the wait");
        report = await ReadAsync(await CallToolAsync("cancel", "session_id", created.Session.Id));
        await Assert.That(Notes(report)).Contains("the user's own").Because("the calling model has stopped something that it did not start");
        await EndAsync(service);
    }

    /// <summary>The user says "stop", so nothing of the task may work on or cost money, also not a subagent or the turn that its end would start.</summary>
    [Test]
    public async Task Cancel_Should_Stop_The_Turn_Its_Subagents_And_Its_Jobs()
    {
        const string shell = """CALL shell {"command":"node -e \"setTimeout(()=>0,60000)\"","description":"build","background":true}""";
        var subagent = new JsonObject { ["agent"] = "general", ["description"] = "part", ["prompt"] = "HOLD\nSAY part done" };
        var report = await DelegateAsync($"CALL subagent {subagent.ToJsonString()}\n{shell}\nHOLD\nSAY late", waitSeconds: 0);
        do
        {
            report = await ReadUntilAsync(report, "background");
        }
        while (report["background"]!.AsArray().Count < 2);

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

    /// <summary>A long answer costs the calling model its context, and half a character would break the text.</summary>
    [Test]
    public async Task Delegate_Should_Cut_A_Long_Answer_And_Say_So()
    {
        var report = await DelegateAsync("SAY " + new string('a', 7999) + "\U0001F600 the end");

        await Assert.That((string?)report["answer"]).IsEqualTo(new string('a', 7999));
        await Assert.That(Notes(report)).Contains("8009 characters");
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

    public async ValueTask DisposeAsync()
    {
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
            _client = await _server.ConnectStdioAsync(_guard.Token);
        }

        var arguments = inputs.Chunk(2).ToDictionary(static pair => (string)pair[0]!, static pair => pair[1], StringComparer.Ordinal);
        return await _client.CallToolAsync(tool, arguments, cancellationToken: _guard.Token);
    }

    private static string Text(CallToolResult result) => string.Concat(result.Content.OfType<TextContentBlock>().Select(static block => block.Text));

    /// <summary>Starts a background service in the home of this test, as a user has it.</summary>
    private async Task<Process> StartServiceAsync()
    {
        var start = new ProcessStartInfo(OpenCodeProgram(), ["serve", "--service", "--port", "0"])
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

        var service = Process.Start(start) ?? throw new InvalidOperationException("The service did not start.");
        var line = await service.StandardOutput.ReadLineAsync(_guard.Token);
        await Assert.That(line).Contains("listening");
        return service;
    }

    /// <summary>Connects to the background service as the user's own OpenCode does.</summary>
    private async Task<OpenCodeClient> ConnectUserAsync()
    {
        var registration = _files.Path.Combine(Launch.OwnedRoot, "cache", "opencode", "service.json");
        await using var found = await Assert.That(await OpenCodeServer.DiscoverAsync(new OpenCodeServerDiscoverOptions { RegistrationFilePath = registration }, _guard.Token)).IsNotNull();
        return found.CreateClient();
    }

    private async Task EndAsync(Process service)
    {
        service.Kill(entireProcessTree: true);
        await service.WaitForExitAsync(_guard.Token);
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
