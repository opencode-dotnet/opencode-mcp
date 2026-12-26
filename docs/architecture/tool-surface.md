# Tool Surface

Date: 2026-12-26

The MCP tools that make this product complete (`../VISION.md`). This file owns the state of each tool.

| Tool | What it does | State | Proof |
|---|---|---|---|
| `delegate` | Sends work to a new or an existing OpenCode session and waits up to a limit; returns the result, or `running` with the session ID | Proven, over stdio and HTTP | [#90](https://github.com/opencode-dotnet/opencode-mcp/pull/90) |
| `wait` | Keeps waiting for a session, and asks the user the requests that are routed to them | Proven, over stdio and HTTP | [#90](https://github.com/opencode-dotnet/opencode-mcp/pull/90) |
| `result` | Reads a snapshot of the latest turn, without waiting or answering requests | Proven, over stdio and HTTP | [#91](https://github.com/opencode-dotnet/opencode-mcp/pull/91) |
| `cancel` | Interrupts the work of a session | Proven, over stdio and HTTP | [#94](https://github.com/opencode-dotnet/opencode-mcp/pull/94) |
| `requests` | Lists the pending permission requests and questions of a session and its child sessions, and who can answer each | Dropped on 2026-12-22 by the maintainer: `result` shows the open requests | |
| `reply` | Answers a request that is routed to the calling agent; registered only when the configuration can route one there | Proven, over stdio and HTTP | [#102](https://github.com/opencode-dotnet/opencode-mcp/pull/102) |
| `sessions` | Lists OpenCode sessions, by default the root sessions created through this server | Proven, over stdio and HTTP | [#101](https://github.com/opencode-dotnet/opencode-mcp/pull/101) |
| `catalog` | Lists the agents, commands and models for a directory | Proven, over stdio and HTTP | [#95](https://github.com/opencode-dotnet/opencode-mcp/pull/95) |

`bootstrap_ping` stays beside them as the connectivity probe (`server-and-transports.md`).

## Rules

- The state is `Proven`, `Partly` with what is missing, `Planned`, or `Dropped` with the date and the
  reason. A tool without a state is a defect.
- Adding, renaming or dropping a tool needs the maintainer's approval.
- The proof of a `Proven` tool is a link to the pull request that records the test which fails when the
  tool breaks, and a run from a real MCP client.
- The change that adds or breaks a tool updates its row.
