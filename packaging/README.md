# OpenCode MCP

Give OpenCode a task from your coding agent and get the answer back in the same conversation.

> "Ask OpenCode to find out why the login test is flaky."

Your agent sends OpenCode the task, and OpenCode works on it with its own model, tools and permissions. When OpenCode
needs your approval, Claude Code shows you the request.

Unofficial preview. This project is not affiliated with or endorsed by the OpenCode team.

## Try it with Claude Code

You need Claude Code and [OpenCode](https://opencode.ai) on the same machine, a model that works in OpenCode, and the
.NET 10 SDK.

1. Install the server:

       dotnet tool install -g OpenCodeDotNet.Mcp --version 0.1.0-preview.4

2. Connect Claude Code:

       claude mcp add --scope user opencode -- opencode-mcp --transport stdio

3. Open Claude Code in a project that you trust. OpenCode loads the plugins and MCP servers of the project, and its
   model can receive the contents of files. Then ask:

   > Use OpenCode in read-only mode to find out how to run this project's tests. Give me the command and the file
   > where you found it.

You should see Claude call `delegate` and give you OpenCode's answer: a command, and the file that names it. For a
longer task, Claude uses `wait` to get the result.

## What you can do

| Say to your agent | What happens |
|---|---|
| "Let OpenCode find out why the login test is flaky." | [A task in a new session](https://github.com/opencode-dotnet/opencode-mcp/blob/master/docs/usage.md), with your OpenCode's models, logins and permissions |
| "Ask OpenCode to add a test for that." | [The same session goes on](https://github.com/opencode-dotnet/opencode-mcp/blob/master/docs/usage.md#go-on-change-or-stop), also with another agent or model |
| "Tell OpenCode to use the other library." | [It joins the running turn](https://github.com/opencode-dotnet/opencode-mcp/blob/master/docs/usage.md#go-on-change-or-stop), or stops the turn and goes on from there |
| "Let OpenCode do these three things at the same time." | [Several tasks at once](https://github.com/opencode-dotnet/opencode-mcp/blob/master/docs/usage.md#several-tasks-at-once), in one project each in a Git worktree of its own |
| "Let OpenCode keep working until all tests pass." | [A goal](https://github.com/opencode-dotnet/opencode-mcp/blob/master/docs/usage.md#your-own-commands-and-goals): it can work for hours, checks the result itself, and pauses when it is stuck |
| "Run my `/release` command in OpenCode." | [Your own OpenCode commands](https://github.com/opencode-dotnet/opencode-mcp/blob/master/docs/usage.md#your-own-commands-and-goals) |
| "Continue what OpenCode did yesterday on the login test." | [It finds the session](https://github.com/opencode-dotnet/opencode-mcp/blob/master/docs/usage.md#go-on-change-or-stop) by its title or directory |

## Before you use it for real

- **OpenCode follows your OpenCode permissions,** not those of your agent. What it may do without asking there, it does here too.
- **Where OpenCode would ask you, your client shows a dialog:** allow it once, always, or not. A client that cannot show dialogs, and `claude -p`, refuse, and the report names what was refused. [Who gives permission](https://github.com/opencode-dotnet/opencode-mcp/blob/master/docs/usage.md#who-gives-permission).
- **It gets the task, not your conversation.** Your agent decides what to write into the task. The task and the files that OpenCode reads go to the provider of its model, and that model can cost money.
- **In read-only mode OpenCode can read, list and search files and ask you questions.** It cannot change files, run shell commands or start subagents. It can read secrets in the project, and a file that you have forbidden it to read [can still show in a search](https://github.com/opencode-dotnet/opencode-mcp/blob/master/docs/usage.md#who-gives-permission).

You can also [set rules for every task](https://github.com/opencode-dotnet/opencode-mcp/blob/master/docs/usage.md#a-limit-for-every-task).

## More

- [Codex and other clients, update, remove, and one command each for Windows, macOS and Linux](https://github.com/opencode-dotnet/opencode-mcp/blob/master/docs/install.md)
- [Permissions, several tasks at once, HTTP](https://github.com/opencode-dotnet/opencode-mcp/blob/master/docs/usage.md)
- [Changes](https://github.com/opencode-dotnet/opencode-mcp/blob/master/CHANGELOG.md)

The installed command is one native program. It needs no runtime.
