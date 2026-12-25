# OpenCode MCP

[![NuGet](https://img.shields.io/endpoint?url=https%3A%2F%2Fapi.localstackfor.net%2Fbadges%2Fpackages%2Fnuget%2FOpenCodeDotNet.Mcp%3Fprerelease%3Dtrue)](https://www.nuget.org/packages/OpenCodeDotNet.Mcp) [![GitHub Packages](https://img.shields.io/endpoint?url=https%3A%2F%2Fapi.localstackfor.net%2Fbadges%2Fpackages%2Fgithub%2Fopencode-dotnet%2FOpenCodeDotNet.Mcp%3Fprerelease%3Dtrue)](https://github.com/opencode-dotnet/opencode-mcp/pkgs/nuget/OpenCodeDotNet.Mcp) [![CI](https://github.com/opencode-dotnet/opencode-mcp/actions/workflows/ci.yml/badge.svg)](https://github.com/opencode-dotnet/opencode-mcp/actions/workflows/ci.yml) [![Linux Tests](https://img.shields.io/endpoint?url=https%3A%2F%2Fapi.localstackfor.net%2Fbadges%2Ftests%2Flinux%2Fopencode-dotnet%2Fopencode-mcp%2Fmaster)](https://api.localstackfor.net/redirect/test-results/linux/opencode-dotnet/opencode-mcp/master) [![Windows Tests](https://img.shields.io/endpoint?url=https%3A%2F%2Fapi.localstackfor.net%2Fbadges%2Ftests%2Fwindows%2Fopencode-dotnet%2Fopencode-mcp%2Fmaster)](https://api.localstackfor.net/redirect/test-results/windows/opencode-dotnet/opencode-mcp/master) [![macOS Tests](https://img.shields.io/endpoint?url=https%3A%2F%2Fapi.localstackfor.net%2Fbadges%2Ftests%2Fmacos%2Fopencode-dotnet%2Fopencode-mcp%2Fmaster)](https://api.localstackfor.net/redirect/test-results/macos/opencode-dotnet/opencode-mcp/master)

> **Unofficial.** This project is not affiliated with or endorsed by the
> [opencode](https://opencode.ai) team.

`opencode-mcp` is an MCP server for [OpenCode](https://github.com/anomalyco/opencode). An MCP
client, such as a coding assistant or an editor, connects to it over the Model Context Protocol
and uses its MCP tools. It is a thin adapter over the OpenCode .NET SDK, built to ship as a native
executable that needs no installed .NET runtime.

The server's contract is to:

- run over standard input and output by default, or on request as a loopback-only Streamable HTTP
  endpoint that needs a token;
- speak MCP revision `2026-07-28`, and also answer clients that start with the
  older handshake;
- give a task to OpenCode with `delegate` and bring its answer back, with `wait` for longer ones and `result` for a
  look in between. It uses the OpenCode background service of the user, or starts an
  OpenCode of its own. The user answers OpenCode's permission requests and questions in dialogs, or sets that nobody is asked;
- offer `bootstrap_ping`, a connectivity probe that returns
  `pong opencode-mcp <version>` and checks only the connection between the MCP client and this server,
  not OpenCode or a model provider; more tools are [planned](docs/architecture/tool-surface.md);
- ship as a NuGet MCP tool package and as native executables for Windows, Linux, and macOS on x64
  and Arm64.

Each release is published through three channels from one verified build: NuGet MCP tool packages
on NuGet.org and on GitHub Packages, and native archives with install scripts on GitHub Releases.
All three carry the same native payloads; NuGet.org adds its repository signature to the packages.
See the [roadmap](docs/ROADMAP.md) for current availability.

## Install

Pick the channel that fits the machine. Replace `<version>` with the exact release version (without
a leading `v`); every command below pins it and never resolves "latest". The commands need a
published version: before a release exists, its packages, archives and script URLs do not.

### NuGet tool (needs the .NET 10 SDK)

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
[`packaging/github-packages.nuget.config`](packaging/github-packages.nuget.config), which maps the
`OpenCodeDotNet.Mcp` packages to `https://nuget.pkg.github.com/opencode-dotnet/index.json`. Add
credentials for its `opencode-dotnet` source: your GitHub user name and a personal access token
(classic) with `read:packages`. GitHub Packages requires them even for public packages. Then add
`--configfile <that file>` to the `dotnet tool install` command, or to the `dotnet dnx` command
before `--yes` and the `--` separator.

### Native archives (no .NET needed)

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
[install-script contract](docs/architecture/hosting-and-packaging.md#install-scripts)
for supported hosts, prerequisites, options, layout and diagnostics.

## Use it from your agent

You need [OpenCode](https://opencode.ai) on the same machine, as `opencode` on your `PATH` and with a model that works there. The
server is tested with OpenCode 2.6.7. The [roadmap](docs/ROADMAP.md) says which version has these tools.

```sh
claude mcp add --scope user opencode -- opencode-mcp --transport stdio
codex mcp add opencode -- opencode-mcp --transport stdio
```

Then say what OpenCode should do: "Let OpenCode find out why the login test is flaky." Your agent calls `delegate` and gets the
answer. A longer task returns `running` after a minute, and the agent goes on with `wait`.

- **OpenCode works with your OpenCode permissions, not with those of your agent.** Where OpenCode would ask you, your agent's client shows a
  dialog: allow it once, always, or not. Nothing is allowed without your answer. A client that cannot show dialogs, and
  `claude -p`, refuse, and the report names it. In a session that you have started yourself they refuse nothing; you answer there.
- **Go on in the same session.** "Ask OpenCode to add a test for that" continues where the last task ended, also with another agent or model.
  `catalog` lists the ones that work in your project.
- **"Tell OpenCode to use the other library", while a turn is running.** Your agent can add that to the turn, or stop the turn and send it then. Otherwise it waits until the turn has ended.
- **Your client gave up on a call?** When your agent repeats it within ten minutes with the same inputs (only `wait_seconds` may differ), it gets the session that was started, and the task does not run twice. `opencode-mcp` must still be running. After `cancel` the task starts anew.
- **"Let OpenCode do these three things at the same time."** In different projects that works without anything else. For several tasks in the **same** project, each one can get a Git worktree of its own. It starts at your last commit, without your uncommitted changes. The report says where the work is and how to merge it. A shell command that names the full path of your directory can still change files there. What you have
  forbidden holds there too: a worktree is refused when OpenCode has other agents, permissions, policies, plugins or switched-off MCP servers there. Commit them, or put them into OpenCode's own configuration.
  Three things do not show, and there the worktree can have the older ones: a changed plugin outside of `.opencode/plugin`, a changed file that a plugin loads, and an MCP server that you have defined in another way.
- **"Run my `/release` command in OpenCode with version 1.4."** A command can run shell parts without asking, with the text of your agent in them. So your agent can use it only where OpenCode may run every shell command. Elsewhere look at the command first, and run it yourself in OpenCode.
- **"Let OpenCode keep working until all tests pass."** That is OpenCode's `goal`. It can work for hours, also where OpenCode asks before a shell command. OpenCode checks the result itself and goes on, or pauses when it is stuck or needs you. The report says `active`, `paused` or `complete`, and why. "Stop" pauses it.
- **"Continue what OpenCode did yesterday on the login test."** `sessions` finds a session by its title or its directory. Your own sessions show only when your agent asks for all.
- **"Only look, change nothing"** makes a session in which OpenCode can read and search and nothing else: no edits, no shell, no
  subagents. What you have forbidden OpenCode to read stays forbidden. Two limits: it can read other secrets in the project, and
  OpenCode starts the plugins and MCP servers of the project as always.
- **The report names the changed files and the cost.** OpenCode records changes only in a Git repository; elsewhere the report says so.
- **Say "stop", and your agent calls `cancel`.** It stops the task with its subagents and background jobs. Files that OpenCode has
  changed stay changed. A task in an OpenCode that this server started also ends when your agent closes the server.
- **A second OpenCode with the same data does not show here.** Work that you start in it can look `idle` from your agent.
- **A single call can last long in Claude Code.** One of 20 minutes came back (`claude -p`, version 2.1.347). For Codex we have not
  measured it.

### One server for several windows

Over [HTTP](#local-streamable-http) one `opencode-mcp` serves all your windows and agents on this machine, with the same tools. What differs:

- **`sessions` shows the tasks of all of them.** The options that you start the server with hold for all of them too.
- **A `wait` returns `running` after about seven minutes at the latest,** and your agent calls it again.
- **When your client gives up on a call and your agent repeats it,** nothing starts. The server cannot know whether another window has the same task, so it names the session of the first call. Your agent then waits for that session, or calls `delegate` once more to start a new one.
- **You can restart the server while tasks run, or run several copies behind one address.** A waiting call goes on. All copies need the same `OPENCODE_MCP_HTTP_TOKEN` and the same OpenCode, for example with `--opencode-url`. Two things can go wrong:
  - When your client gives up on `delegate` and the repeated call reaches another copy, the task runs twice.
  - A task that starts one of your OpenCode commands is lost when its copy stops while the command still runs its shell parts. Your agent gets an error, and nothing is sent again.

### A limit for every task

Add `--session-policy cautious` or `--session-policy read-only` to the command that starts `opencode-mcp`. Your agent can make a single task stricter, but never looser.

- **`cautious`:** OpenCode asks before it runs a shell command or changes a file, also where your OpenCode configuration allows it. You answer, or your agent with `--interaction-mode orchestrator`. What you have forbidden stays forbidden, and what you have allowed with "Always" is not asked again.
  The dialog shows what "Always" covers, for example `echo *`. It does not start together with `--interaction-mode auto`, and OpenCode's own tools for automations and worktrees are blocked, because they ask nobody.
- **`read-only`:** every task only looks.
- **With either one, your agent can only continue sessions that `delegate` has started with the same or a stricter policy.** It can still wait for the others and read their results.
- **`cautious` adds no question for the tools of your own MCP servers in OpenCode.** Their own rules hold. One that you allow can write a file or run something without asking.
- **Under `cautious`, a subagent whose own rules forbid changes can still ask you for one.** Say no to keep it that way.
- **Write a rule about a file in your project with a relative path.** Inside `/home/you/shop`, OpenCode compares `private/*` with the file, and never `/home/you/shop/private/*`.

### Your agent answers for you

With `--interaction-mode orchestrator` your agent answers OpenCode's permission requests and questions for you, with the tool `reply`. You see no dialog. Use it for a run without a person, such as `claude -p`, when your agent may decide.

- **It can allow an action once, or refuse it.** It cannot save an "Always". What you have forbidden stays forbidden.
- **It can allow only what it has seen in full.** It sees each command, the change of each file, and what another tool gets. When that is longer than 12,000 characters, or OpenCode does not show all of it, for example for most calls from a script, it can only refuse. What follows from an allowed action it cannot see, for example where a web page redirects to.
- **It never gets** what only a person may allow. It does not get a question that seems to ask for a secret either, but that goes by words such as "password" and can miss one. OpenCode goes on without them, and the report says so.
- **Together with `--session-policy cautious`,** your agent is asked before a shell command or a change of a file, and not you. What you have saved with "Always" is not asked again.
- **In sessions that you have started yourself** it answers nothing. You answer there.
- **"Ask me where my client can show it, otherwise my agent"** is `--interaction-mode ask-user-or-orchestrator`. A dialog that you close is a no, and your agent is not asked then. `claude -p` closes each dialog by itself, so use `orchestrator` there.
- **Permissions and questions can have different modes.** `--permission-mode` and `--question-mode` take the same values and win over `--interaction-mode`. With `--question-mode orchestrator`, for example, you decide what OpenCode may do, and your agent answers what it wants to know.

### An OpenCode in a container or on another machine

`opencode-mcp` finds the OpenCode of this machine by itself. To use another one, start it with `--opencode-url https://box.example:4096`, or set `OPENCODE_MCP_URL`. Put the password of that OpenCode into the environment variable `OPENCODE_MCP_PASSWORD`, never into the command.

- **Only this OpenCode is used.** When it does not answer, the task fails and no other one gets it.
- **`http://` works only for this machine,** for example for a container with a published port. On the way to another machine anybody could read the password, so use HTTPS or an SSH tunnel.
- **Your agent then works with the directories of that machine.** It must name them as they are there.

### A workflow without questions

Two programs ask you, so you need both halves:

```sh
claude mcp add --scope user opencode -- opencode-mcp --transport stdio --interaction-mode auto
claude --dangerously-skip-permissions
```

- **`--interaction-mode auto` is for OpenCode.** This server then allows once whatever OpenCode asks for, as `opencode run --auto` does. OpenCode's questions are
  cancelled, and it goes on with its own assumptions. The report names everything that was allowed.
- **`--dangerously-skip-permissions` is for Claude Code's own tools.** It allows nothing in OpenCode: without the first half the dialogs still come.
- **Then nobody looks.** What still holds: what your OpenCode configuration denies, what a plugin or administrator marks as required, a session
  that only looks, and `cancel`. In sessions that you have started yourself nothing is allowed. Your agent cannot switch the mode on with a tool.

## Run from source

From the repository root, build Release. Run every build and test command with an owned
`ASPIRE_HOME` under your temp folder, and keep it until the tests finish: without it, the
build of the AppHost installs the Aspire bundle into the shared `%USERPROFILE%/.aspire` directory.
Set `ASPIRE_HOME` to an owned directory named `opencode-mcp-aspire-home` under your system temp
folder before the first build.

```text
dotnet build OpenCode.Mcp.slnx --configuration Release
```

### Standard input and output

Launch the built assembly directly, not through `dotnet run`, so build output cannot enter the
protocol stream:

```text
dotnet ./src/OpenCode.Mcp/bin/Release/net10.0/OpenCode.Mcp.dll --transport stdio
```

Configure a local MCP client's command as `dotnet` and its arguments as the absolute path to that
`OpenCode.Mcp.dll`, followed by `--transport` and `stdio`. Standard input and output belong to the
client; diagnostic logs go to standard error. Omitting `--transport` also selects stdio.
Standard output contains protocol messages only: no banner, log line, or prompt. When the client
closes standard input, the stdio session ends, the host shuts down, and the process exits with
code 0. No extra shutdown request is required.

A client of MCP revision `2026-07-28` discovers with `server/discover`; one of an older revision starts with
`initialize`. Then list the tools and call `bootstrap_ping` with no arguments. Its result is exactly `pong opencode-mcp <version>`, where
`<version>` is the product assembly's informational version without source metadata. This verifies
connectivity only; it does not contact OpenCode or a model provider.

### Local Streamable HTTP

HTTP needs a token, because other accounts on the same machine can reach a loopback address too. Choose a random value
and set it in the shell that starts the server:

```sh
export OPENCODE_MCP_HTTP_TOKEN="$(openssl rand -hex 32)"
```

```powershell
$env:OPENCODE_MCP_HTTP_TOKEN = [guid]::NewGuid().ToString('N')
```

Then start the server, and let the client send the header `Authorization: Bearer <token>` with the same value:

```text
dotnet ./src/OpenCode.Mcp/bin/Release/net10.0/OpenCode.Mcp.dll --transport http --urls http://127.0.0.1:0 --environment Development
```

Port `0` requests an available port. Read the actual address from the `Now listening on:` lifetime
log on standard error and append `/mcp` for the client's Streamable HTTP endpoint. The endpoint is
stateless and has the same tools as stdio. A client from before MCP `2026-07-28` works too, but it gets no dialogs: what you would be asked is refused, unless your agent answers with `--interaction-mode orchestrator`. Its requests last as long as the call. `/health` and `/alive` exist only in
Development and need no token there. Ctrl+C stops the host.

A request without the right token gets HTTP 401. The server does not log the token. HTTP is loopback-only and has no
CORS policy. Host and Origin checks apply to every request; a missing Origin is allowed. Do not expose the endpoint
through a public proxy or tunnel. See [local HTTP exposure](docs/architecture/server-and-transports.md#local-http-exposure)
for accepted listening addresses and headers, defaults, and refusal responses.

An invalid transport selector, or HTTP without a usable token, writes one line that says what to change to standard
error and exits with code 2 before creating a host. Selector values are case-sensitive; write `--transport http` as two
arguments, not `--transport=http`. Other startup failures are not refusals of this kind.

## Build and run a local native executable

You can build the native server from source with the .NET SDK that the repository selects. On Windows, install
Visual Studio or its Build Tools with **Desktop development with C++** first. On Linux, install `clang` and the
development files of zlib. On macOS, install the Xcode command-line tools. From the repository root:

```text
dotnet publish src/OpenCode.Mcp/OpenCode.Mcp.csproj -c Release -r <rid> -o <folder>
```

`<rid>` is your own platform, for example `win-x64`, `linux-arm64` or `osx-arm64`; one operating system cannot build for
another. The folder then has the server, `OpenCode.Mcp` or `OpenCode.Mcp.exe`, and the license files. Keep them together.

Launch the server directly with `--transport stdio`, or with
`--transport http --urls http://127.0.0.1:0 --environment Development` for HTTP. For a local MCP client, set the command
to the absolute path of the server and the arguments to `--transport`, `stdio`. The server needs no .NET runtime. The
transports, protocol, token and HTTP restrictions are the same as above. A local build is not an official release.

## Developing

Building the repository needs the .NET SDK version that [`global.json`](global.json) selects.

One start brings an OpenCode of its own, this server and the [MCP Inspector](https://github.com/modelcontextprotocol/inspector). A scripted model answers, so you need no account:

```text
npm ci --prefix tools/opencode --ignore-scripts
dotnet run --project src/OpenCode.Mcp.AppHost
```

1. Open the link to the dashboard that the start prints, and there the address of `inspector`. It has this server twice, over HTTP and over stdio. Press "Connect" at one of them.
2. Call `delegate` with the directory `.dev/project` of this repository, as an absolute path, and the prompt `SAY hello`. The model does what the prompt says: `CALL write {"path":"a.txt","content":"x"};;SAY done` writes a file.
   [`ScriptedModel`](tests/OpenCode.Mcp.Tests/Delegation/Support/ScriptedModel.cs) names the other steps.
3. "Traces" in the dashboard shows what happened, down to the Git commands of OpenCode.
4. After a change in the code, choose "Rebuild" at `mcp`. "Restart" keeps the old code.

- **Your own OpenCode is not touched.** This one has its home in `.dev/`, which Git ignores, reads no configuration from the folders above it, and gets no key from your shell. The token and the password for the Inspector are there too, in plain text. Delete the folder to begin anew.
- **For another client,** the address is `http://127.0.0.1:5180/mcp`, and the dashboard shows the token at `mcp-http-token`. Both stay the same after a restart.
- **No certificate is made or trusted.** Everything runs over `http` on this machine. The first build loads about 170 MB of Aspire into `~/.aspire`, or into `ASPIRE_HOME`. With `ASPIRE_CLI_TELEMETRY_OPTOUT=true` its build step keeps no telemetry.
- **The Inspector needs Node.js** 22.23.4, 24.22.1 or 26.12.1, or a later one of these lines. Without it the rest still runs.
- **Only the server:** `dotnet run --project src/OpenCode.Mcp.AppHost -- --OpenCode false`.
- **One start at a time.** The ports are fixed, so a second one fails.

[Hosting and packaging](docs/architecture/hosting-and-packaging.md#aspire-apphost-and-servicedefaults) has the details. Coding agents can use `dotnet tool run aspire start`, as in the
[quality gates](docs/engineering/quality-gates.md#focused-apphost-checks). Keep dashboard stores and login URLs private.

Before a pull request opens, run the local check that
[`docs/engineering/quality-gates.md`](docs/engineering/quality-gates.md) describes; it has the
exact commands. A Native AOT publish on Windows has extra machine prerequisites, listed in
[`docs/architecture/hosting-and-packaging.md`](docs/architecture/hosting-and-packaging.md).

Contributors and coding agents start at [`AGENTS.md`](AGENTS.md), which routes each kind of work to
its canon; [`GLOSSARY.md`](GLOSSARY.md) defines the terms this repository uses.

See [Contributing](.github/CONTRIBUTING.md) for issues, review and pull requests. CI must
check managed Release builds and all test modules on Windows, Linux and macOS; these checks do
not prove native or package support. [Quality gates](docs/engineering/quality-gates.md#continuous-integration)
own the CI contract, and the roadmap records hosted verification and protection status.

## Status

| Category | Platform | Status |
|----------|----------|--------|
| Build | Windows, Linux, macOS | [![CI](https://github.com/opencode-dotnet/opencode-mcp/actions/workflows/ci.yml/badge.svg)](https://github.com/opencode-dotnet/opencode-mcp/actions/workflows/ci.yml) |
| Tests | Linux | [![Linux Tests](https://img.shields.io/endpoint?url=https%3A%2F%2Fapi.localstackfor.net%2Fbadges%2Ftests%2Flinux%2Fopencode-dotnet%2Fopencode-mcp%2Fmaster)](https://api.localstackfor.net/redirect/test-results/linux/opencode-dotnet/opencode-mcp/master) |
| Tests | Windows | [![Windows Tests](https://img.shields.io/endpoint?url=https%3A%2F%2Fapi.localstackfor.net%2Fbadges%2Ftests%2Fwindows%2Fopencode-dotnet%2Fopencode-mcp%2Fmaster)](https://api.localstackfor.net/redirect/test-results/windows/opencode-dotnet/opencode-mcp/master) |
| Tests | macOS | [![macOS Tests](https://img.shields.io/endpoint?url=https%3A%2F%2Fapi.localstackfor.net%2Fbadges%2Ftests%2Fmacos%2Fopencode-dotnet%2Fopencode-mcp%2Fmaster)](https://api.localstackfor.net/redirect/test-results/macos/opencode-dotnet/opencode-mcp/master) |

| Package | NuGet.org | GitHub Packages |
|---------|-----------|-----------------|
| `OpenCodeDotNet.Mcp` | [![NuGet](https://img.shields.io/endpoint?url=https%3A%2F%2Fapi.localstackfor.net%2Fbadges%2Fpackages%2Fnuget%2FOpenCodeDotNet.Mcp%3Fprerelease%3Dtrue)](https://www.nuget.org/packages/OpenCodeDotNet.Mcp) | [![GitHub Packages](https://img.shields.io/endpoint?url=https%3A%2F%2Fapi.localstackfor.net%2Fbadges%2Fpackages%2Fgithub%2Fopencode-dotnet%2FOpenCodeDotNet.Mcp%3Fprerelease%3Dtrue)](https://github.com/opencode-dotnet/opencode-mcp/pkgs/nuget/OpenCodeDotNet.Mcp) |

## License

Licensed under MIT, see [LICENSE](LICENSE) for the full text. Content derived from the OpenCode .NET
SDK repository carries its own notice in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
