# OpenCode MCP

[![NuGet](https://img.shields.io/endpoint?url=https%3A%2F%2Fapi.localstackfor.net%2Fbadges%2Fpackages%2Fnuget%2FOpenCodeDotNet.Mcp%3Fprerelease%3Dtrue)](https://www.nuget.org/packages/OpenCodeDotNet.Mcp) [![GitHub Packages](https://img.shields.io/endpoint?url=https%3A%2F%2Fapi.localstackfor.net%2Fbadges%2Fpackages%2Fgithub%2Fopencode-dotnet%2FOpenCodeDotNet.Mcp%3Fprerelease%3Dtrue)](https://github.com/opencode-dotnet/opencode-mcp/pkgs/nuget/OpenCodeDotNet.Mcp) [![CI](https://github.com/opencode-dotnet/opencode-mcp/actions/workflows/ci.yml/badge.svg)](https://github.com/opencode-dotnet/opencode-mcp/actions/workflows/ci.yml) [![Linux Tests](https://img.shields.io/endpoint?url=https%3A%2F%2Fapi.localstackfor.net%2Fbadges%2Ftests%2Flinux%2Fopencode-dotnet%2Fopencode-mcp%2Fmaster)](https://api.localstackfor.net/redirect/test-results/linux/opencode-dotnet/opencode-mcp/master) [![Windows Tests](https://img.shields.io/endpoint?url=https%3A%2F%2Fapi.localstackfor.net%2Fbadges%2Ftests%2Fwindows%2Fopencode-dotnet%2Fopencode-mcp%2Fmaster)](https://api.localstackfor.net/redirect/test-results/windows/opencode-dotnet/opencode-mcp/master) [![macOS Tests](https://img.shields.io/endpoint?url=https%3A%2F%2Fapi.localstackfor.net%2Fbadges%2Ftests%2Fmacos%2Fopencode-dotnet%2Fopencode-mcp%2Fmaster)](https://api.localstackfor.net/redirect/test-results/macos/opencode-dotnet/opencode-mcp/master) [![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](https://github.com/opencode-dotnet/opencode-mcp/blob/master/LICENSE)

Give OpenCode a task from your coding agent and get the answer back in the same conversation.

> "Ask OpenCode to find out why the login test is flaky."

Your agent sends OpenCode the task, and OpenCode works on it with its own model, tools and permissions. When OpenCode needs your approval, Claude Code shows you the request.

**Unofficial preview.** Maintained by [OpenCode .NET](https://github.com/opencode-dotnet). This project is not affiliated with or endorsed by the OpenCode team.

> [!IMPORTANT]
> The published version `0.1.0-preview.3` can only check the connection. To give work to OpenCode today, [build the server from source](.github/CONTRIBUTING.md#run-from-source).

## Try it with Claude Code

You need Claude Code and [OpenCode](https://opencode.ai) on the same machine, and a model that works in OpenCode.

**1. Install the server** with the .NET 10 SDK:

```sh
dotnet tool install -g OpenCodeDotNet.Mcp --version <version>
```

No .NET? Use the [install script](docs/install.md#install-scripts).

**2. Connect Claude Code:**

```sh
claude mcp add --scope user opencode -- opencode-mcp --transport stdio
```

**3. Open Claude Code in a project that you trust.** OpenCode loads the plugins and MCP servers of the project, and its model can receive the contents of files. Then ask:

> Use OpenCode in read-only mode to find out how to run this project's tests. Give me the command and the file where you found it.

**You should see** Claude call `delegate` and give you OpenCode's answer: a command, and the file that names it. For a longer task, Claude uses `wait` to get the result.

**Go on from there:** "Ask OpenCode to add a test for that" continues the same session, and "Stop OpenCode" ends the work. Files that it has changed stay changed.

Nothing happens? [What to do when it does not work](docs/install.md#when-it-does-not-work).

## Before you give it real work

- **OpenCode follows your OpenCode permissions,** not those of your agent. What it may do without asking there, it does here too.
- **It gets the task, not your conversation.** Your agent decides what to write into the task.
- **Read-only mode** lets OpenCode read and search, and nothing else. You can also [set a limit for every task](docs/usage.md#a-limit-for-every-task).

## The tools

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

## Learn more

- [Install, upgrade and remove](docs/install.md), also without .NET and for other clients
- [Use it](docs/usage.md): permissions, several tasks at once, HTTP, an OpenCode on another machine
- [What works today and what comes next](docs/ROADMAP.md), and the [changelog](CHANGELOG.md)
- [Contribute, or report a problem](.github/CONTRIBUTING.md)

Its siblings: the [OpenCode SDK for .NET](https://github.com/opencode-dotnet/opencode-sdk-dotnet) controls OpenCode directly from C#, and [OpenCode Agents AI](https://github.com/opencode-dotnet/opencode-agents-ai) uses it through Microsoft Agent Framework.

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
