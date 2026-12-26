# Install, upgrade and remove

Date: 2026-12-25

The server runs on Windows, Linux and macOS, on x64 and Arm64.

Pick the channel that fits the machine. Replace `<version>` with the exact release version (without
a leading `v`); every command below pins it and never resolves "latest". The commands need a
published version: before a release exists, its packages, archives and script URLs do not.

## NuGet tool (needs the .NET 10 SDK)

Install the command once, then start it as `opencode-mcp`:

```sh
dotnet tool install -g OpenCodeDotNet.Mcp --version <version>
opencode-mcp --transport stdio
```

Or let an MCP client start it on demand through `dnx`, with nothing installed beforehand. `-v
minimal` keeps acquisition messages off the protocol stream:

```sh
dotnet dnx -v minimal OpenCodeDotNet.Mcp@<version> --yes -- --transport stdio
```

The package set is one root package, `OpenCodeDotNet.Mcp`, and one native package per runtime
(`OpenCodeDotNet.Mcp.<rid>`); the SDK selects the native package for the machine. The installed
command runs the native executable directly; it does not need the .NET runtime to run. On a machine
without a native package the SDK selects `OpenCodeDotNet.Mcp.any`, which runs on the .NET 10 runtime.
Alpine Linux has native packages too; the archives and the install scripts below do not support it.

To use GitHub Packages instead of NuGet.org, copy
[`packaging/github-packages.nuget.config`](../packaging/github-packages.nuget.config), which maps the
`OpenCodeDotNet.Mcp` packages to `https://nuget.pkg.github.com/opencode-dotnet/index.json`. Add
credentials for its `opencode-dotnet` source: your GitHub user name and a personal access token
(classic) with `read:packages`. GitHub Packages requires them even for public packages. Then add
`--configfile <that file>` to the `dotnet tool install` command, or to the `dotnet dnx` command
before `--yes` and the `--` separator.

## Native archives (no .NET needed)

Each release has one archive per runtime, `opencode-mcp-<version>-<rid>.zip` for Windows and
`.tar.gz` for Linux and macOS, and a `SHA256SUMS` file. Download the archive for the machine,
compare its SHA-256 with `SHA256SUMS`, extract it and run `opencode-mcp`. The install scripts below
do the same and also place the command.

Preview binaries are not signed with a publisher identity. The macOS command is ad hoc signed and
not notarized. On macOS, a browser download usually carries the quarantine attribute, and `tar` can
pass it to the extracted command. Gatekeeper then holds the command at its first launch and asks
for confirmation. After you verify the archive and extract it, check the command with
`xattr -l ./opencode-mcp`. If the output lists `com.apple.quarantine`, remove it before the first
launch: `xattr -d com.apple.quarantine ./opencode-mcp`. On Windows, SmartScreen can warn about a
downloaded archive.

## Install scripts

The scripts are assets of each release. These pinned commands install that release, with no
“latest” lookup:

```sh
curl -fsSL https://github.com/opencode-dotnet/opencode-mcp/releases/download/v<version>/install.sh | sh
curl -fsSL https://github.com/opencode-dotnet/opencode-mcp/releases/download/v<version>/install.sh |
    sh -s -- --add-to-path
```

```powershell
irm https://github.com/opencode-dotnet/opencode-mcp/releases/download/v<version>/install.ps1 | iex

& ([scriptblock]::Create(
    (irm 'https://github.com/opencode-dotnet/opencode-mcp/releases/download/v<version>/install.ps1')
)) -AddToPath
```

Download/read/run is recommended when you want to inspect or independently verify the script:
download `install.sh` or `install.ps1` and `SHA256SUMS` from the same pinned release, read the
script, and compare its SHA-256 with that file before running it. Checksums verify integrity, not
publisher authenticity; a script executing through a pipe cannot authenticate itself.

```sh
curl -fsSL 'https://github.com/opencode-dotnet/opencode-mcp/releases/download/v<version>/install.sh' -o install.sh
# Read install.sh and verify its SHA-256 before this step.
sh ./install.sh --version '<version>'
```

```powershell
Invoke-WebRequest 'https://github.com/opencode-dotnet/opencode-mcp/releases/download/v<version>/install.ps1' -OutFile install.ps1
# Read install.ps1 and verify its SHA-256 before this step.
Unblock-File ./install.ps1
& ./install.ps1 -Version '<version>'
```

`irm | iex` executes script text without the execution-policy check. A downloaded unsigned
`install.ps1` needs `Unblock-File` (or `-ExecutionPolicy Bypass` for that one PowerShell process)
to run; do not change the machine-wide execution policy.

Unix defaults to a command link in `${XDG_BIN_HOME:-~/.local/bin}` and payload/records in
`${XDG_DATA_HOME:-~/.local/share}/opencode-mcp`. Windows defaults to
`%LOCALAPPDATA%\Programs\opencode-mcp\current` for the complete payload and command.
No PATH change occurs without `--add-to-path` / `-AddToPath`. The scripts verify the complete native
archive before extraction, need no .NET runtime, configure no MCP client and start no daemon.

To upgrade, rerun a downloaded script with the new explicit version and the same directories.
To uninstall, use those same directories (omit directory options if you used the defaults):

```sh
sh ./install.sh --version '<version>' --install-dir '<install-dir>' --data-dir '<data-dir>'
sh ./install.sh --uninstall --install-dir '<install-dir>' --data-dir '<data-dir>'
```

```powershell
& ./install.ps1 -Version '<version>' -InstallDir '<install-dir>'
& ./install.ps1 -Uninstall -InstallDir '<install-dir>'
```

On Windows, `-InstallDir` is the parent of `current`, not `current` itself. Upgrades preserve an
owned PATH entry without repeating `-AddToPath`; PATH changes apply to future sessions, not the
current terminal. Uninstall removes our own folder as a whole, also a file that you changed or put there,
and our PATH entry. On Linux and macOS it refuses when you changed that entry. See the
[install-script contract](architecture/hosting-and-packaging.md#install-scripts)
for supported hosts, prerequisites, options, layout and diagnostics.

## Connect your client

You need [OpenCode](https://opencode.ai) on the same machine, as `opencode` on your `PATH` and with a model that works there. The server is tested with OpenCode 2.6.7.

**The commands need `opencode-mcp` on your `PATH`.** The install script puts it there only with `--add-to-path` or `-AddToPath`. That counts from the next terminal on, and on Linux when you have signed in again. Without the option, write the full path of the program instead of `opencode-mcp`: `"$HOME/.local/bin/opencode-mcp"` on Linux and macOS, `"$env:LOCALAPPDATA\Programs\opencode-mcp\current\opencode-mcp.exe"` in PowerShell.

| Client | Command | Tried |
|---|---|---|
| Claude Code | `claude mcp add --scope user opencode -- opencode-mcp --transport stdio` | Yes |
| Codex | `codex mcp add opencode -- opencode-mcp --transport stdio` | Yes, version 0.179.0 with a real model. Its permission dialogs are not tried yet |
| Another client | Command `opencode-mcp`, arguments `--transport` and `stdio` | No |

**In PowerShell, write `'--'` with the quotes** when you add options of this server, such as `--session-policy`. Without them PowerShell can swallow the two dashes, and Claude Code then says `unknown option`.

## When it does not work

- **Claude Code does not list the server.** Run `/mcp`. If it cannot start `opencode-mcp`, the program is not on its `PATH`. Open a new terminal, and on Linux sign in again. After the install script without `--add-to-path` or `-AddToPath` that does not help: [name the full path](#connect-your-client).
- **Your agent finds only `bootstrap_ping`.** The version is too old to give work to OpenCode. The [roadmap](ROADMAP.md) says which one can.
- **OpenCode does not answer, or has no model.** Try `opencode run "hello"` in the same project. It asks a model, so it can cost money. When that fails, repair OpenCode first.
