using System.Diagnostics;
using System.IO.Abstractions;
using NSubstitute;
using Testably.Abstractions;
using TUnit.Assertions.Enums;
using TUnit.Assertions.Exceptions;

namespace OpenCode.Mcp.Tests.Support;

/// <summary>Checks owned pipes, isolation and bounded diagnostics without a replacement MCP peer.</summary>
[NotInParallel("processes")]
public sealed class OwnedMcpProcessTests
{
    private readonly RealFileSystem _files = new();

    [Test]
    [Arguments("lookup")]
    [Arguments("identity")]
    public async Task DisposeAsync_Should_Skip_An_Owned_Process_That_Exits_During_Its_Identity_Check(string window, CancellationToken token)
    {
        var launch = DiagnosticLaunch("set /p hold=", "read hold");
        using var child = CreateOwnedChild(launch);
        using var exited = new ManualResetEventSlim();
        child.EnableRaisingEvents = true;
        child.Exited += (_, _) => exited.Set(); // Raised once the killed child is reaped.
        var lookups = new List<int>();
        Task? childExit = null;
        var stdout = Task.CompletedTask;
        var stderr = Task.CompletedTask;
        Process? root = null;
        Task? rootExit = null;
        using var guard = CancellationTokenSource.CreateLinkedTokenSource(token);
        guard.CancelAfter(TimeSpan.FromSeconds(45)); // Bounds only the disposal wait; the completed disposal remains the oracle.
        var owner = new OwnedMcpProcess(_files) { FindProcess = ExitInsideTheIdentityCheck(child, exited, window, lookups, token) };
        var completed = false;
        try
        {
            foreach (var entry in owner.CreateEnvironment(launch))
            {
                child.StartInfo.Environment[entry.Key] = entry.Value;
            }
            child.Start();
            childExit = child.WaitForExitAsync(CancellationToken.None); // Independent evidence survives owner disposal.
            stdout = child.StandardOutput.ReadToEndAsync(token);
            stderr = child.StandardError.ReadToEndAsync(token);
            await owner.StartAsync(launch, token);
            root = Process.GetProcessById(owner.ProcessId);
            rootExit = root.WaitForExitAsync(CancellationToken.None); // The test owns its backstop independently.
            await Assert.That(owner.ObserveOwnedExecutables().Keys).Contains(child.Id);
            await Assert.That(child.HasExited).IsFalse();
            await owner.DisposeAsync().AsTask().WaitAsync(guard.Token);
            await Assert.That(lookups).IsEquivalentTo([child.Id], CollectionOrdering.Matching);
            await Assert.That(exited.IsSet).IsTrue(); // The exit happened inside the injected window.
            await Assert.That(child.HasExited).IsTrue();
            await Assert.That(root.HasExited).IsTrue();
            await Assert.That(_files.Directory.Exists(launch.OwnedRoot)).IsFalse();
            completed = true;
        }
        finally
        {
            try
            {
                if (root is not null && !root.HasExited)
                {
                    root.Kill(entireProcessTree: true);
                }
                if (childExit is not null && !child.HasExited)
                {
                    child.Kill();
                }
                await Task.WhenAll(childExit ?? Task.CompletedTask, stdout, stderr, rootExit ?? Task.CompletedTask)
                    .WaitAsync(TimeSpan.FromSeconds(15), CancellationToken.None); // Backstop cleanup must finish after caller cancellation.
            }
            finally
            {
                try
                {
                    await owner.DisposeAsync(); // Joins the owner's disposal on every path, after the independent backstop.
                }
                catch (Exception disposal) when (!completed)
                {
                    TestContext.Current?.Output.WriteLine("Owner disposal after an earlier failure: " + disposal.Message); // The earlier failure stays the reported one.
                }
                finally
                {
                    root?.Dispose();
                    if (_files.Directory.Exists(launch.OwnedRoot))
                    {
                        _files.Directory.Delete(launch.OwnedRoot, recursive: true);
                    }
                }
            }
        }
    }

    /// <summary>A lookup that kills and reaps the child inside the owner's identity check: before the lookup, or after it and before the start-time read.</summary>
    private static Func<int, Process> ExitInsideTheIdentityCheck(Process child, ManualResetEventSlim exited, string window, List<int> lookups, CancellationToken token) => id =>
    {
        lookups.Add(id);
        var found = window == "identity" ? Process.GetProcessById(id) : null;
        child.Kill();
        if (!exited.Wait(TimeSpan.FromSeconds(15), token))
        {
            throw new TimeoutException("The owned child did not exit after its kill."); // Outside the cleanup filter, so it is never taken for an owned exit.
        }
        return found ?? Process.GetProcessById(id);
    };

    [Test]
    public async Task StartAsync_Should_Retain_Complete_Redacted_Acquisition_Diagnostics(CancellationToken token)
    {
        var launch = DiagnosticLaunch(">&2 echo first& >&2 echo NuGet TOKEN=synthetic& >&2 echo last", "printf '%s\n' first 'NuGet TOKEN=synthetic' last >&2");
        await using var owner = new OwnedMcpProcess(_files);
        await owner.StartAsync(launch, token);
        await owner.WaitForExitAsync(token);
        await Assert.That(owner.StandardError).IsEquivalentTo(["first", "NuGet TOKEN=***", "last"], CollectionOrdering.Matching);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task DisposeAsync_Should_Await_Every_Process_With_An_Executable_Inside_The_Root(bool rootExited, CancellationToken token)
    {
        var launch = DiagnosticLaunch(rootExited ? "exit /b 0" : "set /p hold=", rootExited ? "exit 0" : "read hold");
        using var child = CreateOwnedChild(launch);
        var directory = ForwardDirectory();
        directory.When(value => value.Delete(launch.OwnedRoot, recursive: true)).Do(_ =>
        {
            // Keep a live image available for the independent HasExited oracle, rather than a Windows delete error.
            if (child.HasExited)
            {
                _files.Directory.Delete(launch.OwnedRoot, recursive: true);
            }
        });
        var observedFiles = DecorateDirectory(directory);
        await using var owner = new OwnedMcpProcess(observedFiles);
        foreach (var entry in owner.CreateEnvironment(launch))
        {
            child.StartInfo.Environment[entry.Key] = entry.Value;
        }
        child.Start();
        var childExit = child.WaitForExitAsync(CancellationToken.None); // Independent evidence survives owner disposal.
        var stdout = child.StandardOutput.ReadToEndAsync(token);
        var stderr = child.StandardError.ReadToEndAsync(token);
        try
        {
            await owner.StartAsync(launch, token);
            using var root = rootExited ? null : Process.GetProcessById(owner.ProcessId);
            if (rootExited)
            {
                await owner.WaitForExitAsync(token);
            }
            await Assert.That(child.HasExited).IsFalse();
            await owner.DisposeAsync();
            await Assert.That(owner.ExitCompleted).IsTrue();
            if (root is not null)
            {
                await Assert.That(root.HasExited).IsTrue();
            }
            await Assert.That(child.HasExited).IsTrue(); // Before the backstop wait: root-only cleanup cannot pass.
            await Assert.That(_files.Directory.Exists(launch.OwnedRoot)).IsFalse();
        }
        finally
        {
            if (!child.HasExited)
            {
                child.Kill();
            }
            await Task.WhenAll(childExit, stdout, stderr).WaitAsync(TimeSpan.FromSeconds(15), CancellationToken.None);
            if (_files.Directory.Exists(launch.OwnedRoot))
            {
                _files.Directory.Delete(launch.OwnedRoot, recursive: true);
            }
        }
    }

    [Test]
    public async Task StartAsync_Should_Pass_The_Shim_Command_Tail_Verbatim(CancellationToken token)
    {
        var launch = DiagnosticLaunch("exit /b 0", "exit 0");
        var directory = _files.Path.Combine(launch.OwnedRoot, "space & ampersand");
        _files.Directory.CreateDirectory(directory);
        var shim = _files.Path.Combine(directory, OperatingSystem.IsWindows() ? "probe.cmd" : "probe");
        if (OperatingSystem.IsWindows())
        {
            await _files.File.WriteAllTextAsync(shim, "@echo %1 %2\r\n@exit /b 0\r\n", token);
            launch = launch with { Arguments = [], VerbatimCommandLine = "/d /e:on /v:off /s /c \"\"" + shim + "\" --transport stdio\"" };
        }
        else
        {
            await _files.File.WriteAllTextAsync(shim, "#!/bin/sh\nprintf '%s %s\\n' \"$1\" \"$2\"\n", token);
            _files.File.SetUnixFileMode(shim, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            launch = launch with { FileName = shim, Arguments = ["--transport", "stdio"] };
        }
        await using var owner = new OwnedMcpProcess(_files);
        await owner.StartAsync(launch, token);
        await owner.CloseInputAsync();
        using var guard = CancellationTokenSource.CreateLinkedTokenSource(token);
        guard.CancelAfter(TimeSpan.FromSeconds(45)); // Interpreter exit and pipe completion.
        await Assert.That(await owner.WaitForExitAsync(guard.Token)).IsEqualTo(0);
        await Assert.That(owner.Transcript.ServerLines).IsEquivalentTo(["--transport stdio"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task StartAsync_Should_Refuse_An_Unowned_Root_Without_Touching_A_Sibling_Working_Directory()
    {
        var launch = DiagnosticLaunch("exit /b 0", "exit 0");
        var unowned = _files.Path.Combine(_files.Path.GetTempPath(), "unowned-" + Guid.NewGuid().ToString("N"));
        _files.Directory.CreateDirectory(unowned);
        var sentinel = _files.Path.Combine(launch.WorkingDirectory, "sentinel.txt");
        await _files.File.WriteAllTextAsync(sentinel, "unrelated");
        try
        {
            await using var owner = new OwnedMcpProcess(_files);
            var context = await Assert.That(TestContext.Current).IsNotNull();
            await Assert.That(() => owner.StartAsync(launch with { OwnedRoot = unowned }, context.Execution.CancellationToken))
                .ThrowsExactly<ArgumentException>()
                .WithMessage("The launch requires an opencode-mcp- temp child root containing its working directory. (Parameter 'launch')", StringComparison.Ordinal);
            await Assert.That(_files.File.Exists(sentinel)).IsTrue();
            await Assert.That(await _files.File.ReadAllTextAsync(sentinel, context.Execution.CancellationToken)).IsEqualTo("unrelated");
        }
        finally
        {
            if (_files.Directory.Exists(launch.OwnedRoot))
            {
                _files.Directory.Delete(launch.OwnedRoot, recursive: true);
            }
            if (_files.Directory.Exists(unowned))
            {
                _files.Directory.Delete(unowned, recursive: true);
            }
        }
    }

    [Test]
    public async Task StartAsync_Should_Scrub_Ambient_Inputs_And_Apply_Explicit_Inputs_Before_Isolation()
    {
        var launch = Launch() with
        {
            Environment = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
            {
                ["OPENCODE_TEST_INPUT"] = "explicit",
                ["DOTNET_ENVIRONMENT"] = "Development",
            },
        };
        var parent = new ProcessStartInfo().Environment;
        await using var owner = new OwnedMcpProcess(_files);
        using var guard = new CancellationTokenSource(TimeSpan.FromSeconds(45)); // Child exit after input closes.
        await owner.StartAsync(launch, guard.Token);
        var environment = owner.ChildEnvironment;
        string[] necessities = ["PATH", "SystemRoot", "WINDIR", "ComSpec", "PATHEXT", "DOTNET_ROOT", "DOTNET_ROOT_X64", "DOTNET_ROOT_ARM64",
            "DOTNET_HOST_PATH", "LANG", "LANGUAGE", "LC_ALL", "LC_CTYPE"];
        string[] isolated = ["HOME", "USERPROFILE", "DOTNET_CLI_HOME", "APPDATA", "LOCALAPPDATA", "XDG_CONFIG_HOME", "OPENCODE_CONFIG_DIR",
            "XDG_CACHE_HOME", "XDG_DATA_HOME", "XDG_STATE_HOME", "TEMP", "TMP", "TMPDIR", "XDG_RUNTIME_DIR"];
        var expected = necessities.Where(parent.ContainsKey).Concat(isolated).Concat(["NO_PROXY", "OPENCODE_TEST_INPUT", "DOTNET_ENVIRONMENT",
            "DOTNET_ADD_GLOBAL_TOOLS_TO_PATH"]);
        await Assert.That(environment.Keys.Order(StringComparer.OrdinalIgnoreCase))
            .IsEquivalentTo(expected.Order(StringComparer.OrdinalIgnoreCase), CollectionOrdering.Matching);
        await Assert.That(environment["OPENCODE_TEST_INPUT"]).IsEqualTo("explicit");
        await Assert.That(environment["DOTNET_ENVIRONMENT"]).IsEqualTo("Development");
        await Assert.That(environment["NO_PROXY"]).IsEqualTo("localhost,127.0.0.1,::1");
        await Assert.That(environment["DOTNET_ADD_GLOBAL_TOOLS_TO_PATH"]).IsEqualTo("false");
        foreach (var name in isolated)
        {
            await Assert.That(environment[name]).StartsWith(launch.OwnedRoot + _files.Path.DirectorySeparatorChar);
            await Assert.That(_files.Directory.Exists(environment[name])).IsTrue();
        }
        await Assert.That(new ProcessStartInfo().Environment.Keys.Order(StringComparer.Ordinal))
            .IsEquivalentTo(parent.Keys.Order(StringComparer.Ordinal), CollectionOrdering.Matching);
        await owner.CloseInputAsync();
        await Assert.That(await owner.WaitForExitAsync(guard.Token)).IsEqualTo(0);
    }

    [Test]
    [Arguments("HOME")]
    [Arguments("dotnet_cli_home")]
    [Arguments("XDG_CONFIG_HOME")]
    [Arguments("TEMP")]
    [Arguments("OPENCODE_CONFIG_DIR")]
    public async Task StartAsync_Should_Refuse_An_Explicit_Isolation_Path_And_Remove_The_Root(string name)
    {
        var launch = Launch() with { Environment = new Dictionary<string, string?>(StringComparer.Ordinal) { [name] = "not-owned" } };
        await using var owner = new OwnedMcpProcess(_files);
        var context = await Assert.That(TestContext.Current).IsNotNull();
        await Assert.That(() => owner.StartAsync(launch, context.Execution.CancellationToken)).ThrowsExactly<ArgumentException>()
            .WithMessage("Explicit environment input cannot replace an isolation path: " + name + " (Parameter 'explicitInputs')", StringComparison.Ordinal);
        await Assert.That(_files.Directory.Exists(launch.OwnedRoot)).IsFalse();
    }

    [Test]
    public async Task DisposeAsync_Should_Finish_Owned_Readers_And_Preserve_Siblings_When_An_Assertion_Fails()
    {
        var launch = Launch();
        var sibling = launch.OwnedRoot + "-sibling";
        _files.Directory.CreateDirectory(sibling);
        var sentinel = _files.Path.Combine(sibling, "sentinel.txt");
        await _files.File.WriteAllTextAsync(sentinel, "unrelated");
        try
        {
            await using var owner = new OwnedMcpProcess(_files);
            using var guard = new CancellationTokenSource(TimeSpan.FromSeconds(45)); // Real discovery before the assertion failure.
            await Assert.That(async () =>
            {
                await using (owner)
                {
                    await owner.StartAsync(launch, guard.Token);
                    var client = await owner.ConnectStdioAsync(guard.Token);
                    await Assert.That(client.NegotiatedProtocolVersion).IsEqualTo("intentional assertion failure");
                }
            }).ThrowsExactly<AssertionException>();
            await Assert.That(owner.DiagnosticsCompleted).IsTrue();
            await Assert.That(owner.ExitCompleted).IsTrue();
            await Assert.That(_files.Directory.Exists(launch.OwnedRoot)).IsFalse();
            await Assert.That(await _files.File.ReadAllTextAsync(sentinel, guard.Token)).IsEqualTo("unrelated");
            await owner.DisposeAsync();
        }
        finally
        {
            _files.Directory.Delete(sibling, recursive: true);
        }
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task WaitForExitAsync_Should_Drain_Large_Stdout_Concurrently_With_Exit_And_Http_Discovery(bool http)
    {
        var line = new string('x', 80);
        var launch = DiagnosticLaunch(
            ">&2 echo info: Microsoft.Hosting.Lifetime[0]& >&2 echo       Now listening on: http://127.0.0.1:12345& (for /L %i in (1,1,2000) do @echo " + line + ")",
            "printf '%s\\n' 'info: Microsoft.Hosting.Lifetime[0]' '      Now listening on: http://127.0.0.1:12345' >&2; " +
            "i=0; while [ \"$i\" -lt 2000 ]; do printf '%s\\n' '" + line + "'; i=$((i+1)); done");
        await using var owner = new OwnedMcpProcess(_files);
        using var guard = new CancellationTokenSource(TimeSpan.FromSeconds(45)); // Concurrent pipe drain and short child exit.
        await owner.StartAsync(launch, guard.Token);
        if (http)
        {
            await Assert.That((await owner.WaitForHttpEndpointAsync(guard.Token)).AbsoluteUri).IsEqualTo("http://127.0.0.1:12345/");
            await Assert.That(owner.OutputDrainStarted).IsTrue();
        }
        var exit = owner.WaitForExitAsync(guard.Token);
        await Assert.That(owner.OutputDrainStarted).IsTrue();
        await Assert.That(await exit).IsEqualTo(0);
        await Assert.That(owner.Transcript.ServerByteCount).IsEqualTo(2000 * (line.Length + (OperatingSystem.IsWindows() ? 2 : 1)));
        await Assert.That(owner.Transcript.ServerLines).IsEquivalentTo(Enumerable.Repeat(line, 2000), CollectionOrdering.Matching);
    }

    [Test]
    [Arguments("Password: hunter2", "Password:*** ***", "hunter2")]
    [Arguments("ApiKey: abc123", "ApiKey:*** ***", "abc123")]
    [Arguments("Token = xyz", "Token =*** ***", "xyz")]
    public async Task StartAsync_Should_Redact_The_Next_Token_When_A_Sensitive_Separator_Ends_A_Token(string input, string expected, string secret)
    {
        var launch = DiagnosticLaunch(
            ">&2 echo fail: " + input,
            "printf '%s\\n' 'fail: " + input + "' >&2");
        await using var owner = new OwnedMcpProcess(_files);
        using var guard = new CancellationTokenSource(TimeSpan.FromSeconds(45)); // Short child exit and diagnostic drain.
        await owner.StartAsync(launch, guard.Token);
        await Assert.That(await owner.WaitForExitAsync(guard.Token)).IsEqualTo(0);
        await Assert.That(owner.StandardError).IsEquivalentTo(["fail: " + expected], CollectionOrdering.Matching);
        await Assert.That(string.Join(' ', owner.StandardError)).DoesNotContain(secret);
    }

    [Test]
    public async Task StartAsync_Should_Preserve_Prepared_Files_Until_Completed_Cleanup()
    {
        var launch = Launch();
        var prepared = _files.Path.Combine(launch.WorkingDirectory, "prepared.txt");
        await using var owner = new OwnedMcpProcess(_files);
        using var guard = new CancellationTokenSource(TimeSpan.FromSeconds(45)); // EOF exit before removing the prepared launch root.
        await _files.File.WriteAllTextAsync(prepared, "prepared", guard.Token);
        await owner.StartAsync(launch, guard.Token);
        await Assert.That(await _files.File.ReadAllTextAsync(prepared, guard.Token)).IsEqualTo("prepared");
        await owner.CloseInputAsync();
        await Assert.That(await owner.WaitForExitAsync(guard.Token)).IsEqualTo(0);
        await owner.DisposeAsync();
        await Assert.That(_files.File.Exists(prepared)).IsFalse();
    }

    private ProcessLaunch Launch() => new ProductExecutable(_files).Resolve(new Dictionary<string, string?>(StringComparer.Ordinal));

    private Process CreateOwnedChild(ProcessLaunch launch)
    {
        var source = OperatingSystem.IsWindows() ? launch.FileName : "/bin/cat";
        // A multi-call binary (uutils coreutils, BusyBox) picks its utility from argv[0], so the copy keeps the utility's name.
        var path = _files.Path.Combine(launch.OwnedRoot, OperatingSystem.IsWindows() ? "owned-child.exe" : _files.Path.GetFileName(source));
        _files.File.Copy(source, path);
        if (!OperatingSystem.IsWindows())
        {
            _files.File.SetUnixFileMode(path, _files.File.GetUnixFileMode(source));
        }
        var child = new Process
        {
            StartInfo = new ProcessStartInfo(path)
            {
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                Arguments = OperatingSystem.IsWindows() ? "/d /e:on /v:off /c set /p hold=" : "",
            },
        };
        child.StartInfo.Environment.Clear();
        return child;
    }

    private IDirectory ForwardDirectory()
    {
        var directory = Substitute.For<IDirectory>();
        directory.CreateDirectory(Arg.Any<string>()).Returns(call => _files.Directory.CreateDirectory(call.Arg<string>()));
        directory.Exists(Arg.Any<string>()).Returns(call => _files.Directory.Exists(call.Arg<string>()));
        directory.ResolveLinkTarget(Arg.Any<string>(), returnFinalTarget: true)
            .Returns(call => _files.Directory.ResolveLinkTarget(call.Arg<string>(), returnFinalTarget: true));
        directory.EnumerateFiles(Arg.Any<string>(), Arg.Any<string>(), SearchOption.AllDirectories)
            .Returns(call => _files.Directory.EnumerateFiles(call.ArgAt<string>(0), call.ArgAt<string>(1), SearchOption.AllDirectories));
        return directory;
    }

    private IFileSystem DecorateDirectory(IDirectory directory)
    {
        var decorated = Substitute.For<IFileSystem>();
        decorated.Path.Returns(_files.Path);
        decorated.File.Returns(_files.File);
        decorated.Directory.Returns(directory);
        return decorated;
    }

    private ProcessLaunch DiagnosticLaunch(string windowsCommand, string unixCommand) => Launch() with
    {
        FileName = OperatingSystem.IsWindows() ? _files.Path.Combine(Environment.SystemDirectory, "cmd.exe") : "/bin/sh",
        Arguments = OperatingSystem.IsWindows() ? ["/d", "/q", "/c", windowsCommand] : ["-c", unixCommand],
    };
}
