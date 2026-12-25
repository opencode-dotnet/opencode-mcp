# OpenCode MCP

Give OpenCode a task from your coding agent and get the answer back in the same conversation.

> "Ask OpenCode to find out why the login test is flaky."

Your agent sends OpenCode the task, and OpenCode works on it with its own model, tools and permissions. When OpenCode
needs your approval, Claude Code shows you the request.

Unofficial preview. This project is not affiliated with or endorsed by the OpenCode team.

## Try it with Claude Code

You need Claude Code and [OpenCode](https://opencode.ai) on the same machine, a model that works in OpenCode, and the
.NET 10 SDK.

1. Install the server, with the version of this page:

       dotnet tool install -g OpenCodeDotNet.Mcp --version <version>

2. Connect Claude Code:

       claude mcp add --scope user opencode -- opencode-mcp --transport stdio

3. Open Claude Code in a project that you trust. OpenCode loads the plugins and MCP servers of the project, and its
   model can receive the contents of files. Then ask:

   > Use OpenCode in read-only mode to find out how to run this project's tests. Give me the command and the file
   > where you found it.

You should see Claude call `delegate` and give you OpenCode's answer: a command, and the file that names it. For a
longer task, Claude uses `wait` to get the result.

## More

- [Install without .NET, for other clients, upgrade and remove](https://github.com/opencode-dotnet/opencode-mcp/blob/master/docs/install.md)
- [Permissions, several tasks at once, HTTP](https://github.com/opencode-dotnet/opencode-mcp/blob/master/docs/usage.md)
- [Changes](https://github.com/opencode-dotnet/opencode-mcp/blob/master/CHANGELOG.md)

The installed command is a native program and does not need the .NET runtime.
