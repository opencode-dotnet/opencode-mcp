using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using OpenCode.Mcp.Tests.Delegation.Support;
using Testably.Abstractions;

namespace OpenCode.Mcp.Tests.Hosting;

/// <summary>
/// Uses the Docker image as its user does, with a prepared model in this process. OPENCODE_MCP_TEST_IMAGE names the image. It needs Docker and a built image, so it runs only when it is named:
/// <c>dotnet test --project tests/OpenCode.Mcp.Tests/OpenCode.Mcp.Tests.csproj -c Release --treenode-filter "/*/*/ImageTests/*"</c>.
/// </summary>
[Explicit]
[NotInParallel]
public sealed class ImageTests : IDisposable
{
    private const string Key = "invented-key-of-a-provider";
    private readonly string _name = $"opencode-mcp-test-{Guid.NewGuid():N}";
    private readonly string _token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    private readonly CancellationTokenSource _guard = new(TimeSpan.FromMinutes(3));
    private readonly HttpClient _http = new();
    private readonly RealFileSystem _files = new();
    private ScriptedModel? _model;

    private static string Image => Environment.GetEnvironmentVariable("OPENCODE_MCP_TEST_IMAGE") ?? throw new InvalidOperationException("OPENCODE_MCP_TEST_IMAGE must name the image.");

    [After(Test)]
    public async Task EndAsync()
    {
        // A test that ran out of its time must be cleaned up too.
        using var end = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        await RunDockerAsync(["rm", "--force", "--volumes", _name], "", mustWork: false, end.Token);
        await RunDockerAsync(["volume", "rm", "--force", _name + "-projects", _name + "-data"], "", mustWork: true, end.Token);
        await (_model?.DisposeAsync() ?? ValueTask.CompletedTask);
    }

    public void Dispose()
    {
        _http.Dispose();
        _guard.Dispose();
    }

    /// <summary>On x64 the image has the program that also runs on an older processor, as OpenCode's own image does.</summary>
    [Test]
    public async Task Container_Should_Become_Healthy_And_Ask_For_The_Token()
    {
        await StartAsync();
        await WaitForAsync(async () => await ReadHealthAsync() == "healthy");
        using var answer = await _http.PostAsync(await FindAddressAsync(), content: null, _guard.Token);
        await Assert.That(answer.StatusCode).IsEqualTo(HttpStatusCode.Unauthorized);
        await Assert.That(await RunInsideAsync("cat /opt/opencode/package.json")).Contains(RuntimeInformation.OSArchitecture == Architecture.X64 ? "cli-linux-x64-baseline\"" : "cli-linux-arm64\"");
    }

    /// <summary>The projects belong to somebody whose number nobody expects. A task can read what its user can read, and our token is not among it.</summary>
    [Test]
    public async Task Delegate_Should_Work_As_The_Owner_Of_The_Projects_And_Not_Find_The_Token()
    {
        await StartAsync();
        await DelegateAsync("{ id -u; env; cat /run/token /proc/[0-9]*/environ /proc/[0-9]*/cmdline; } > seen.txt 2>/dev/null", "git commit --allow-empty -m first");
        var seen = await RunInsideAsync("cat /projects/shop/seen.txt");
        await Assert.That(seen).StartsWith("1234\n").And.Contains(Key).And.DoesNotContain(_token);
        await Assert.That(await DockerAsync("logs", _name)).DoesNotContain("A task can read the token");
        await Assert.That(await RunInsideAsync("stat -c %u /projects/shop/seen.txt; git -C /projects/shop log -1 --format=%an")).IsEqualTo("1234\nSome Body\n");
        // Our server is another user.
        await Assert.That(await RunInsideAsync("setpriv --reuid 65532 --regid 65532 --clear-groups sh -c 'ls /data || touch /projects/shop/new || echo refused' 2>/dev/null")).IsEqualTo("refused\n");
    }

    /// <summary>OpenCode comes back once after a crash, and sessions and logins are there after the next start. A login comes from another machine, as OpenCode exports it.</summary>
    [Test]
    public async Task Container_Should_Go_On_After_A_Crash_And_A_Restart()
    {
        await StartAsync();
        await RunDockerAsync(["exec", "--interactive", _name, "opencode", "auth", "import"], """[{"id":"cred_test","integrationID":"groq","label":"Test","active":true,"value":{"type":"key","key":"invented"}}]""", mustWork: true, _guard.Token);
        var crashed = await FindOpenCodeAsync();
        await RunInsideAsync($"kill -9 {crashed}");
        await WaitForAsync(async () => await FindOpenCodeAsync() is { Length: > 0 } now && now != crashed && await ReadHealthAsync() == "healthy");
        await DelegateAsync();
        await Assert.That((await FindOpenCodeAsync()).Split(' ')).Count().IsEqualTo(1);

        await DockerAsync("stop", _name);
        await Assert.That((await DockerAsync("inspect", "--format", "{{.State.ExitCode}}", _name)).Trim()).IsNotEqualTo("137").Because("Docker had to kill it after ten seconds");
        await DockerAsync("start", _name);
        await WaitForListeningAsync();
        await using var client = await ConnectAsync();
        var sessions = JsonNode.Parse(await CallAsync(client, "sessions", [with(StringComparer.Ordinal)]))!["sessions"]!.AsArray();
        await Assert.That(sessions.Count).IsEqualTo(1);
        await Assert.That(await DockerAsync("exec", _name, "opencode", "auth", "list")).Contains("groq", StringComparison.OrdinalIgnoreCase);
    }

    [Test]
    public async Task Container_Should_Be_Unhealthy_When_OpenCode_Cannot_Come_Back()
    {
        await StartAsync();
        await WaitForAsync(async () => await ReadHealthAsync() == "healthy");
        await RunInsideAsync($"mv /opt/opencode /opt/gone && kill -9 {await FindOpenCodeAsync()}");
        await WaitForAsync(async () => await ReadHealthAsync() == "unhealthy");
    }

    [Test]
    public async Task Container_Should_Say_Why_It_Does_Not_Start()
    {
        // Everybody can read this file, and there is no token in it.
        await Assert.That(await RunDockerAsync(["run", "--rm", "--volume", "/projects", "--env", "OPENCODE_MCP_HTTP_TOKEN_FILE=/dev/null", Image], "", mustWork: false, _guard.Token)).Contains("HTTP needs a token")
            .And.Contains("A task can read the token of this server, because the user of OpenCode can read /dev/null")
            .And.Contains("OpenCode cannot write into /projects: it belongs to user 0, and OpenCode works as user 1000");
        await Assert.That(await RunDockerAsync(["run", "--rm", "--user", "1000", Image], "", mustWork: false, _guard.Token)).Contains("must start as root");
        await Assert.That(await RunDockerAsync(["run", "--rm", "--env", "OPENCODE_MCP_HTTP_TOKEN_FILE=/run/nothing", Image], "", mustWork: false, _guard.Token)).Contains("/run/nothing: No such file");
    }

    /// <summary>Git on Windows writes the files of a project with Windows line endings and does not count them as a change. Two files have such line endings on purpose.</summary>
    [Test]
    public async Task Git_Should_Commit_Only_The_Change_In_A_Project_From_Windows()
    {
        const string script = """
            set -e; cd /tmp; export GIT_AUTHOR_NAME=a GIT_AUTHOR_EMAIL=a@example.invalid GIT_COMMITTER_NAME=a GIT_COMMITTER_EMAIL=a@example.invalid
            git init -q from; cd from; printf 'one\ntwo\n' | tee changed.txt > untouched.txt; printf 'one\r\ntwo\r\n' | tee stored.txt > named.bat; echo '*.bat eol=crlf' > .gitattributes
            git -c core.autocrlf=false add .; git commit -qm first; cd ..; git -c core.autocrlf=true clone -q from shop; cd shop; touch ./*
            git status --short; printf 'three\r\n' >> changed.txt; git commit -qam second 2>/dev/null; git show --format= --numstat
            git show HEAD:stored.txt | grep -c "$(printf '\r')"; grep -c "$(printf '\r')" named.bat
            """;
        await Assert.That(await DockerAsync("run", "--rm", "--entrypoint", "sh", Image, "-c", script)).IsEqualTo("1\t0\tchanged.txt\n2\n2\n");
    }

    private async Task StartAsync()
    {
        _model = await ScriptedModel.StartAsync(_guard.Token, "0.0.0.0");
        await DockerAsync("run", "--rm", "--volume", _name + "-projects:/projects", "--entrypoint", "sh", Image, "-c", "git init -q shop && chown -R 1234:1234 /projects");
        await DockerAsync("create", "--name", _name, "--health-interval", "1s", "--add-host", "model:host-gateway", "--publish", "127.0.0.1:0:8080", "--volume", _name + "-projects:/projects", "--volume", _name + "-data:/data",
            "--env", "OPENCODE_MCP_HTTP_TOKEN_FILE=/run/token", "--env", "OPENROUTER_API_KEY_FILE=/run/key", "--env", "GIT_USER_NAME=Some Body", "--env", "GIT_USER_EMAIL=some@example.invalid", Image);
        await CopyAsync("/run/token", _token, UnixFileMode.UserRead);
        await CopyAsync("/run/key", Key, UnixFileMode.UserRead);
        await CopyAsync("/etc/opencode/opencode.json", _model.Configuration.Replace("0.0.0.0", "model", StringComparison.Ordinal), UnixFileMode.UserRead | UnixFileMode.OtherRead);
        await DockerAsync("start", _name);
        await WaitForListeningAsync();
    }

    /// <summary>Brings a file into the container before it starts. Without a folder of this machine in it, the test also works with Docker Desktop.</summary>
    private async Task CopyAsync(string path, string text, UnixFileMode mode)
    {
        var folder = _files.Directory.CreateTempSubdirectory("opencode-mcp-image-");
        try
        {
            var file = _files.Path.Combine(folder.FullName, "file");
            await _files.File.WriteAllTextAsync(file, text + "\n", _guard.Token);
            if (!OperatingSystem.IsWindows())
            {
                _files.File.SetUnixFileMode(file, mode);
            }

            await DockerAsync("cp", file, $"{_name}:{path}");
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    /// <summary>Gives OpenCode a task that runs these commands.</summary>
    private async Task DelegateAsync(params string[] commands)
    {
        var steps = commands.Select(static command => "CALL shell " + new JsonObject { ["command"] = command, ["description"] = "test" }.ToJsonString());
        await using var client = await ConnectAsync();
        await Assert.That(await CallAsync(client, "delegate", new(StringComparer.Ordinal) { ["prompt"] = string.Join('\n', [.. steps, "SAY done"]), ["directory"] = "/projects/shop" })).Contains("\"answer\":\"done\"");
    }

    private async Task<string> CallAsync(McpClient client, string tool, Dictionary<string, object?> inputs)
    {
        var result = await client.CallToolAsync(tool, inputs, cancellationToken: _guard.Token);
        var text = result.Content.OfType<TextContentBlock>().Single().Text;
        await Assert.That(result.IsError).IsNotEqualTo(true).Because(text);
        return text;
    }

    private async Task<McpClient> ConnectAsync()
    {
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        await using var transport = new HttpClientTransport(new HttpClientTransportOptions { Endpoint = await FindAddressAsync(), TransportMode = HttpTransportMode.StreamableHttp }, _http);
        return await McpClient.CreateAsync(transport, cancellationToken: _guard.Token);
    }

    private async Task<Uri> FindAddressAsync() => new($"http://{(await DockerAsync("port", _name, "8080")).Trim()}/mcp");

    private Task WaitForListeningAsync() => WaitForAsync(async () =>
    {
        try
        {
            using var answer = await _http.GetAsync(await FindAddressAsync(), _guard.Token);
            return true;
        }
        catch (HttpRequestException)
        {
            return false;
        }
    });

    private async Task<string> ReadHealthAsync() => (await DockerAsync("inspect", "--format", "{{.State.Health.Status}}", _name)).Trim();

    private async Task<string> FindOpenCodeAsync() =>
        (await RunInsideAsync("grep -lz '^/opt/opencode/bin/opencode' /proc/[0-9]*/cmdline | tr -dc '0-9\\n' | xargs")).Trim();

    private Task<string> RunInsideAsync(string script) => DockerAsync("exec", _name, "sh", "-c", script);

    private async Task WaitForAsync(Func<Task<bool>> isThere)
    {
        while (!await isThere())
        {
            _guard.Token.ThrowIfCancellationRequested();
        }
    }

    private Task<string> DockerAsync(params string[] arguments) => RunDockerAsync(arguments, "", mustWork: true, _guard.Token);

    private static async Task<string> RunDockerAsync(string[] arguments, string input, bool mustWork, CancellationToken token)
    {
        using var docker = Process.Start(new ProcessStartInfo("docker", arguments) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true })!;
        await docker.StandardInput.WriteAsync(input);
        docker.StandardInput.Close();
        var errors = docker.StandardError.ReadToEndAsync(token);
        var output = await docker.StandardOutput.ReadToEndAsync(token) + await errors;
        await docker.WaitForExitAsync(token);
        await Assert.That(docker.ExitCode is 0 || !mustWork).IsTrue().Because($"docker {string.Join(' ', arguments)}: {output}");
        return output;
    }
}
