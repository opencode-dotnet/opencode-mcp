# Install, update and remove

Date: 2026-12-27

One native program for Windows, macOS and Linux, on x64 and Arm64. It needs no runtime. All commands here install `0.1.0-preview.4`, the newest version.

1. **Install it** on [Windows](#windows) or on [macOS and Linux](#macos-and-linux), or take one of the [other ways](#other-ways).
2. **[Connect your client](#connect-your-client),** such as Claude Code or Codex.

You need [OpenCode](https://opencode.ai) on the same machine. Only [the container](container.md) brings its own.

## Windows

**Install,** in PowerShell:

```powershell
& ([scriptblock]::Create((irm 'https://github.com/opencode-dotnet/opencode-mcp/releases/download/v0.1.0-preview.4/install.ps1'))) -AddToPath
```

Then open a new terminal. Now `opencode-mcp` is there.

**Update:** close your agent, because Windows does not replace a program that runs. Then run the command of the new version. You find it here or on the [release page](https://github.com/opencode-dotnet/opencode-mcp/releases).

**Remove:**

```powershell
& ([scriptblock]::Create((irm 'https://github.com/opencode-dotnet/opencode-mcp/releases/download/v0.1.0-preview.4/install.ps1'))) -Uninstall
```

## macOS and Linux

**Install:**

```sh
curl -fsSL https://github.com/opencode-dotnet/opencode-mcp/releases/download/v0.1.0-preview.4/install.sh | sh -s -- --add-to-path
```

Then open a new terminal, and on Linux sign in again. Now `opencode-mcp` is there.

**Update:** run the command of the new version. You find it here or on the [release page](https://github.com/opencode-dotnet/opencode-mcp/releases).

**Remove:**

```sh
curl -fsSL https://github.com/opencode-dotnet/opencode-mcp/releases/download/v0.1.0-preview.4/install.sh | sh -s -- --uninstall
```

**On Alpine Linux** this command does not work yet. Take [the container](container.md) or [the .NET tool](#net-tool).

## What the command does

It downloads the program for your machine, compares it with the checksum of the release, and puts it into your own user folder, without administrator rights. It adds that folder to your `PATH`. It changes no setting of your agent and starts nothing in the background. Removing takes back all of it.

You want to read the script first, or to choose the folder? See [special wishes](#special-wishes).

## Connect your client

You need [OpenCode](https://opencode.ai) on the same machine, as `opencode` on your `PATH` and with a model that works there. The server is tested with OpenCode 2.6.7. With the container, take the command from [its guide](container.md#start-it) instead.

| Client | Command | Tried |
|---|---|---|
| Claude Code | `claude mcp add --scope user opencode -- opencode-mcp --transport stdio` | Yes |
| Codex | `codex mcp add opencode -- opencode-mcp --transport stdio` | Yes, version 0.179.0 with a real model |
| Another client | Command `opencode-mcp`, arguments `--transport` and `stdio` | No |

To disconnect it: `claude mcp remove --scope user opencode`, or `codex mcp remove opencode`.

**The program is not on your `PATH`?** Write its full path instead of `opencode-mcp`. After the install command that is `"$HOME/.local/bin/opencode-mcp"` on Linux and macOS, and `"$env:LOCALAPPDATA\Programs\opencode-mcp\current\opencode-mcp.exe"` in PowerShell.

**In PowerShell, write `'--'` with the quotes** when you add options of this server, such as `--session-policy`. Without them PowerShell can swallow the two dashes, and Claude Code then says `unknown option`.

## Other ways

- **[Container](container.md):** one image with this server, OpenCode and Git. You need Docker, and no OpenCode on your machine.
- **[Download](#download):** the same program as a file, for a folder of your choice.
- **[.NET tool](#net-tool),** also on demand with `dnx`.
- **[From source](../.github/CONTRIBUTING.md#run-from-source).**

Homebrew, npm and WinGet are [planned](ROADMAP.md#later).

<a id="native-archives-no-net-needed"></a>

### Download

Take the file for your machine:

| | x64 | Arm64 |
|---|---|---|
| Windows | [win-x64.zip](https://github.com/opencode-dotnet/opencode-mcp/releases/download/v0.1.0-preview.4/opencode-mcp-0.1.0-preview.4-win-x64.zip) | [win-arm64.zip](https://github.com/opencode-dotnet/opencode-mcp/releases/download/v0.1.0-preview.4/opencode-mcp-0.1.0-preview.4-win-arm64.zip) |
| Linux | [linux-x64.tar.gz](https://github.com/opencode-dotnet/opencode-mcp/releases/download/v0.1.0-preview.4/opencode-mcp-0.1.0-preview.4-linux-x64.tar.gz) | [linux-arm64.tar.gz](https://github.com/opencode-dotnet/opencode-mcp/releases/download/v0.1.0-preview.4/opencode-mcp-0.1.0-preview.4-linux-arm64.tar.gz) |
| macOS | [osx-x64.tar.gz](https://github.com/opencode-dotnet/opencode-mcp/releases/download/v0.1.0-preview.4/opencode-mcp-0.1.0-preview.4-osx-x64.tar.gz), for Intel | [osx-arm64.tar.gz](https://github.com/opencode-dotnet/opencode-mcp/releases/download/v0.1.0-preview.4/opencode-mcp-0.1.0-preview.4-osx-arm64.tar.gz), for Apple silicon |

1. **Download it,** and [SHA256SUMS](https://github.com/opencode-dotnet/opencode-mcp/releases/download/v0.1.0-preview.4/SHA256SUMS) into the same folder.
2. **Check it.** On Linux `sha256sum -c --ignore-missing SHA256SUMS`, on macOS `shasum -a 256 -c --ignore-missing SHA256SUMS`: both must say "OK". In PowerShell compare the output of `Get-FileHash opencode-mcp-0.1.0-preview.4-win-x64.zip` with the line in the file.
3. **Unpack it** into a folder of its own. The program in it is `opencode-mcp`, on Windows `opencode-mcp.exe`.
4. **Name its full path** when you [connect your client](#connect-your-client), or put the folder on your `PATH`.

To update, replace the folder. To remove it, delete the folder.

**The programs are not signed** with a publisher identity yet.
- **On macOS** a file from the browser gets a mark, and macOS can then refuse to start the program. After the check above, take the mark away: `xattr -d com.apple.quarantine ./opencode-mcp`. The install command and `curl` leave no such mark.
- **On Windows** SmartScreen can warn about a file from the browser.

### .NET tool

If you have the .NET 10 SDK anyway:

```sh
dotnet tool install -g OpenCodeDotNet.Mcp --version 0.1.0-preview.4
```

**Update** to the newest version, previews included:

```sh
dotnet tool update -g OpenCodeDotNet.Mcp --prerelease
```

**Remove:**

```sh
dotnet tool uninstall -g OpenCodeDotNet.Mcp
```

**Without an installation:** your client can start the server with `dnx`, which downloads it at the first start. For Claude Code:

```sh
claude mcp add --scope user opencode -- dotnet dnx -v minimal OpenCodeDotNet.Mcp@0.1.0-preview.4 --yes -- --transport stdio
```

In PowerShell write the first `--` with quotes, as `'--'`.

**GitHub Packages in place of NuGet.org.** It has the same packages, but GitHub asks for a login even for public ones. Copy [`github-packages.nuget.config`](../packaging/github-packages.nuget.config), add your GitHub user name and a personal access token (classic) with `read:packages` to its source `opencode-dotnet`, and add `--configfile <that file>` to `dotnet tool install`.

**On a machine without a native program,** for example with a 32-bit .NET on Windows, the same command takes `OpenCodeDotNet.Mcp.any` by itself. That one runs on the .NET 10 runtime.

## When it does not work

- **Claude Code does not list the server.** Run `/mcp`. If it cannot start `opencode-mcp`, the program is not on its `PATH`. Open a new terminal, and on Linux sign in again. If that does not help, [name the full path](#connect-your-client).
- **Your agent finds only `bootstrap_ping`.** The version is too old to give work to OpenCode. The [roadmap](ROADMAP.md) says which one can.
- **OpenCode does not answer, or has no model.** Try `opencode run "hello"` in the same project. It asks a model, so it can cost money. When that fails, repair OpenCode first.

## Special wishes

**Read the script before you run it.** Download it together with `SHA256SUMS` of the same release, read it, and compare its checksum. The checksum shows that the file is complete, not who wrote it.

```sh
curl -fsSLO https://github.com/opencode-dotnet/opencode-mcp/releases/download/v0.1.0-preview.4/install.sh
sh ./install.sh --add-to-path
```

```powershell
Invoke-WebRequest 'https://github.com/opencode-dotnet/opencode-mcp/releases/download/v0.1.0-preview.4/install.ps1' -OutFile install.ps1
Unblock-File ./install.ps1
& ./install.ps1 -AddToPath
```

`Unblock-File` is needed because Windows does not run an unsigned script from the internet. Do not change the execution policy of the whole machine for it.

**Leave the `PATH` alone.** Leave out `--add-to-path` or `-AddToPath`, and [name the full path](#connect-your-client) in your client.

**Choose the folders.** On Linux and macOS `--install-dir` is the folder for the command and `--data-dir` the one for the program. On Windows `-InstallDir` is the folder that gets the subfolder `current`. Give the same folders again when you update or remove.

| | Without a choice |
|---|---|
| Windows | `%LOCALAPPDATA%\Programs\opencode-mcp\current` |
| Linux and macOS | The command in `~/.local/bin`, the program in `~/.local/share/opencode-mcp`. With `XDG_BIN_HOME` and `XDG_DATA_HOME` set, there |

**Another version:** `--version` or `-Version`, with the number as it stands on the release page and without the `v`.

Every option of the scripts, and what they check, is in their [contract](architecture/hosting-and-packaging.md#install-scripts).
