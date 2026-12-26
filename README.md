# OpenCode MCP

[![NuGet](https://img.shields.io/endpoint?url=https%3A%2F%2Fapi.localstackfor.net%2Fbadges%2Fpackages%2Fnuget%2FOpenCodeDotNet.Mcp%3Fprerelease%3Dtrue)](https://www.nuget.org/packages/OpenCodeDotNet.Mcp) [![GitHub Packages](https://img.shields.io/endpoint?url=https%3A%2F%2Fapi.localstackfor.net%2Fbadges%2Fpackages%2Fgithub%2Fopencode-dotnet%2FOpenCodeDotNet.Mcp%3Fprerelease%3Dtrue)](https://github.com/opencode-dotnet/opencode-mcp/pkgs/nuget/OpenCodeDotNet.Mcp) [![CI](https://github.com/opencode-dotnet/opencode-mcp/actions/workflows/ci.yml/badge.svg)](https://github.com/opencode-dotnet/opencode-mcp/actions/workflows/ci.yml) [![Linux Tests](https://img.shields.io/endpoint?url=https%3A%2F%2Fapi.localstackfor.net%2Fbadges%2Ftests%2Flinux%2Fopencode-dotnet%2Fopencode-mcp%2Fmaster)](https://api.localstackfor.net/redirect/test-results/linux/opencode-dotnet/opencode-mcp/master) [![Windows Tests](https://img.shields.io/endpoint?url=https%3A%2F%2Fapi.localstackfor.net%2Fbadges%2Ftests%2Fwindows%2Fopencode-dotnet%2Fopencode-mcp%2Fmaster)](https://api.localstackfor.net/redirect/test-results/windows/opencode-dotnet/opencode-mcp/master) [![macOS Tests](https://img.shields.io/endpoint?url=https%3A%2F%2Fapi.localstackfor.net%2Fbadges%2Ftests%2Fmacos%2Fopencode-dotnet%2Fopencode-mcp%2Fmaster)](https://api.localstackfor.net/redirect/test-results/macos/opencode-dotnet/opencode-mcp/master) [![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](https://github.com/opencode-dotnet/opencode-mcp/blob/master/LICENSE)

Give OpenCode a task from your coding agent and get the answer back in the same conversation.

> "Ask OpenCode to find out why the login test is flaky."

Your agent sends OpenCode the task, and OpenCode works on it with its own model, tools and permissions. When OpenCode needs your approval, Claude Code shows you the request.

`opencode-mcp` is an MCP server for [OpenCode](https://github.com/anomalyco/opencode). An MCP client, such as a coding assistant or an editor, connects to it over the Model Context Protocol, by standard input and output or by HTTP. It is a thin adapter over the [OpenCode SDK for .NET](https://github.com/opencode-dotnet/opencode-sdk-dotnet), built to ship as a native program that needs no installed .NET.

> **Unofficial.** This project is not affiliated with or endorsed by the [OpenCode](https://opencode.ai) team.

[Install](docs/install.md) · [Use it](docs/usage.md) · [Roadmap](docs/ROADMAP.md) · [Changelog](CHANGELOG.md) · [NuGet](https://www.nuget.org/packages/OpenCodeDotNet.Mcp)

## 📦 Installation

> [!IMPORTANT]
> The published version `0.1.0-preview.3` can only check the connection. To give work to OpenCode today, build the server from source.

You need [OpenCode](https://opencode.ai) on the same machine, as `opencode` on your `PATH` and with a model that works there. The server is tested with OpenCode 2.6.7.

**Build it and connect Claude Code.** This needs Git, the .NET SDK 11.0.101 or a later patch of it, and the .NET 10 runtime:

```sh
git clone https://github.com/opencode-dotnet/opencode-mcp
cd opencode-mcp
dotnet build src/OpenCode.Mcp -c Release
claude mcp add --scope user opencode -- dotnet "$PWD/src/OpenCode.Mcp/bin/Release/net10.0/OpenCode.Mcp.dll" --transport stdio
```

Keep the folder, because Claude Code starts the server from it. The commands are the same in PowerShell.

### Every way to install it

| Way | You need | Today |
|---|---|---|
| **From source,** as above | .NET SDK | **All tools** |
| [.NET tool](docs/install.md#nuget-tool-needs-the-net-10-sdk) | .NET 10 SDK | `0.1.0-preview.3`, connection check only |
| [On demand with `dnx`](docs/install.md#nuget-tool-needs-the-net-10-sdk), nothing installed beforehand | .NET 10 SDK | `0.1.0-preview.3`, connection check only |
| [Install script](docs/install.md#install-scripts) for Windows, Linux and macOS | nothing | `0.1.0-preview.3`, connection check only |
| [Native archive](docs/install.md#native-archives-no-net-needed) to download | nothing | `0.1.0-preview.3`, connection check only |

- **One verified build for all of them.** NuGet.org, GitHub Packages and GitHub Releases carry the same native programs, for Windows, Linux and macOS on x64 and Arm64.
- **Preview programs are not signed** with a publisher identity. macOS and Windows can warn about a download; the [guide](docs/install.md#native-archives-no-net-needed) says how to check it.
- **What the published preview can prove:** that your client reaches the server. `bootstrap_ping` answers `pong opencode-mcp 0.1.0-preview.3`. It has no other tool, and answers only clients that speak MCP revision `2026-07-28`. The rest of this page is about the server from source.

## 🚀 Your first task

**Open Claude Code in a project that you trust.** OpenCode loads the plugins and MCP servers of the project, and its model can receive the contents of files. Then ask:

> Use OpenCode in read-only mode to find out how to run this project's tests. Give me the command and the file where you found it.

**You should see** Claude call `delegate` and give you OpenCode's answer: a command, and the file that names it. For a longer task, Claude uses `wait` to get the result.

**Go on in the same session:**

> Ask OpenCode what these tests do not cover.

**Let it change something.** The first session can only look, so this one is new:

> Let OpenCode add a test for that, in a new session that may change files.

Say "stop", and Claude ends the work. Files that OpenCode has changed stay changed.

Nothing happens? [What to do when it does not work](docs/install.md#when-it-does-not-work).

## 🧰 What you can do

| Say to your agent | What happens |
|---|---|
| "Let OpenCode find out why the login test is flaky." | [A task in a new session](docs/usage.md), with your OpenCode's models, logins and permissions |
| "Ask OpenCode to add a test for that." | [The same session goes on](docs/usage.md#go-on-change-or-stop), also with another agent or model |
| "Tell OpenCode to use the other library." | [It joins the running turn](docs/usage.md#go-on-change-or-stop), or stops the turn and goes on from there |
| "Let OpenCode do these three things at the same time." | [Several tasks at once](docs/usage.md#several-tasks-at-once), in one project each in a Git worktree of its own |
| "Let OpenCode keep working until all tests pass." | [A goal](docs/usage.md#your-own-commands-and-goals): it can work for hours, checks the result itself, and pauses when it is stuck |
| "Run my `/release` command in OpenCode." | [Your own OpenCode commands](docs/usage.md#your-own-commands-and-goals) |
| "Continue what OpenCode did yesterday on the login test." | [It finds the session](docs/usage.md#go-on-change-or-stop) by its title or directory |

**The report** names the status, the answer, the [changed files and the cost](docs/usage.md#what-the-report-says-and-what-it-cannot-see).

### Try it without a model

One start brings an OpenCode of its own, this server and the [MCP Inspector](https://github.com/modelcontextprotocol/inspector). A scripted model answers, so you need no account, and your own OpenCode is not touched. In the folder that you have cloned:

```sh
npm ci --prefix tools/opencode --ignore-scripts
dotnet run --project src/OpenCode.Mcp.AppHost
```

[Four steps](.github/CONTRIBUTING.md#develop) lead from there to the first answer, and to a trace of what happened.

## 🔌 Clients and connections

| Client | Tried |
|---|---|
| Claude Code | Yes, version 2.1.353 with a real model |
| Codex: `codex mcp add opencode -- <the same command>` | Not yet |
| Another MCP client: the same command and arguments | No |

- **Standard input and output** is the default. Your client starts the server and ends it.
- **[HTTP](docs/usage.md#http-on-this-machine)** needs a token, and [one server then serves all your windows and agents](docs/usage.md#one-server-for-several-windows). By default it listens only on this machine.
- **An OpenCode elsewhere,** [in a container or on another machine](docs/usage.md#an-opencode-in-a-container-or-on-another-machine): name it with `--opencode-url`. No other one is used then.
- **Older clients work too.** The server speaks MCP revision `2026-07-28` and also answers the older handshake.

### The tools

| Tool | What it does for your agent |
|---|---|
| `delegate` | Gives OpenCode a task, in a new session or an existing one |
| `wait` | Waits for a task that takes longer |
| `result` | Looks at a task without waiting |
| `cancel` | Stops a task, with everything that works for it |
| `sessions` | Finds earlier sessions |
| `catalog` | Lists the agents, commands and models that OpenCode has in a project |
| `reply` | Answers OpenCode for you. It is there only [when you have allowed that](docs/usage.md#your-agent-answers-for-you) |

`bootstrap_ping` checks the connection between your client and this server, and nothing behind it.

## 🔒 Before you use it for real

- **OpenCode follows your OpenCode permissions,** not those of your agent. What it may do without asking there, it does here too.
- **Where OpenCode would ask you, your client shows a dialog:** allow it once, always, or not. A client that cannot show dialogs, and `claude -p`, refuse, and the report names what was refused. [Who gives permission](docs/usage.md#who-gives-permission).
- **It gets the task, not your conversation.** Your agent decides what to write into the task. The task and the files that OpenCode reads go to the provider of its model, and that model can cost money.
- **In read-only mode OpenCode can read, list and search files and ask you questions.** It cannot change files, run shell commands or start subagents. It can read secrets in the project, and a file that you have forbidden it to read [can still show in a search](docs/usage.md#who-gives-permission).

**You can set rules for every task,** in the command that starts the server. Your agent cannot loosen them:

| Option | What it means |
|---|---|
| `--session-policy cautious` | OpenCode [asks before every shell command and change of a file](docs/usage.md#a-limit-for-every-task), except where you have said "Always" |
| `--session-policy read-only` | Every task only looks |
| `--interaction-mode orchestrator` | [Your agent answers](docs/usage.md#your-agent-answers-for-you) OpenCode's requests and questions, once each. For runs without a person |
| `--interaction-mode auto` | [Nobody is asked](docs/usage.md#a-workflow-without-questions). What you have not forbidden is allowed |

## 📚 Documentation

| Guide | What it covers |
|---|---|
| [Install, upgrade and remove](docs/install.md) | .NET tool, `dnx`, GitHub Packages, archives, install scripts, checksums, other clients, what to do when it does not work |
| [Use it](docs/usage.md) | Permissions, read-only, sessions, worktrees, goals, reports, limits, automatic answers, HTTP, an OpenCode elsewhere |
| [Run it in a container](docs/container.md) | One image with this server, OpenCode and Git, for your own machine or for a server |
| [Contributing](.github/CONTRIBUTING.md) | Run from source, a native program of your own, the Inspector, the protocol on standard input and output |
| [Roadmap](docs/ROADMAP.md) and [changelog](CHANGELOG.md) | What works today, what comes next, what has changed |

## 🧭 Versions and limits

- **This is a preview.** Names and options can still change; the [changelog](CHANGELOG.md) says what did.
- **A second OpenCode with the same data does not show here.** Work that you start in it can look `idle` from your agent.
- **Changed files are named only in a Git repository.** Elsewhere the report says that it cannot know them.
- **A worktree starts at your last commit,** without your uncommitted changes.

## ✅ Build, test and package status

| Category | Platform | Status |
|----------|----------|--------|
| Build | Windows, Linux, macOS | [![CI](https://github.com/opencode-dotnet/opencode-mcp/actions/workflows/ci.yml/badge.svg)](https://github.com/opencode-dotnet/opencode-mcp/actions/workflows/ci.yml) |
| Tests | Linux | [![Linux Tests](https://img.shields.io/endpoint?url=https%3A%2F%2Fapi.localstackfor.net%2Fbadges%2Ftests%2Flinux%2Fopencode-dotnet%2Fopencode-mcp%2Fmaster)](https://api.localstackfor.net/redirect/test-results/linux/opencode-dotnet/opencode-mcp/master) |
| Tests | Windows | [![Windows Tests](https://img.shields.io/endpoint?url=https%3A%2F%2Fapi.localstackfor.net%2Fbadges%2Ftests%2Fwindows%2Fopencode-dotnet%2Fopencode-mcp%2Fmaster)](https://api.localstackfor.net/redirect/test-results/windows/opencode-dotnet/opencode-mcp/master) |
| Tests | macOS | [![macOS Tests](https://img.shields.io/endpoint?url=https%3A%2F%2Fapi.localstackfor.net%2Fbadges%2Ftests%2Fmacos%2Fopencode-dotnet%2Fopencode-mcp%2Fmaster)](https://api.localstackfor.net/redirect/test-results/macos/opencode-dotnet/opencode-mcp/master) |

| Package | NuGet.org | GitHub Packages |
|---------|-----------|-----------------|
| `OpenCodeDotNet.Mcp` | [![NuGet](https://img.shields.io/endpoint?url=https%3A%2F%2Fapi.localstackfor.net%2Fbadges%2Fpackages%2Fnuget%2FOpenCodeDotNet.Mcp%3Fprerelease%3Dtrue)](https://www.nuget.org/packages/OpenCodeDotNet.Mcp) | [![GitHub Packages](https://img.shields.io/endpoint?url=https%3A%2F%2Fapi.localstackfor.net%2Fbadges%2Fpackages%2Fgithub%2Fopencode-dotnet%2FOpenCodeDotNet.Mcp%3Fprerelease%3Dtrue)](https://github.com/opencode-dotnet/opencode-mcp/pkgs/nuget/OpenCodeDotNet.Mcp) |

The tests start the server and a real OpenCode, with a scripted model.

## 🤝 Help and contributing

- **Questions, bugs and ideas:** open an [issue](https://github.com/opencode-dotnet/opencode-mcp/issues). For a bug there is a [form](https://github.com/opencode-dotnet/opencode-mcp/issues/new?template=bug_report.yml).
- **Vulnerabilities:** privately, with ["Report a vulnerability"](https://github.com/opencode-dotnet/opencode-mcp/security/advisories/new) in the Security tab. Never in a public issue.
- **Pull requests:** the [contributing guide](.github/CONTRIBUTING.md) shows how to build, try and check a change.

## Other OpenCode .NET projects

- [OpenCode SDK for .NET](https://github.com/opencode-dotnet/opencode-sdk-dotnet): control OpenCode directly from C#.
- [OpenCode for Microsoft Agent Framework](https://github.com/opencode-dotnet/opencode-agents-ai): use OpenCode as an agent in your .NET workflows.

## License

Licensed under MIT, see [LICENSE](LICENSE) for the full text. Content derived from the OpenCode .NET
SDK repository carries its own notice in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
