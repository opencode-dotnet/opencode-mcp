# Tool Surface

Date: 2026-12-23

The MCP tools that make this product complete (`../VISION.md`). This file owns the state of each tool.

| Tool | What it does | State | Proof |
|---|---|---|---|
| `delegate` | Sends work to a new or an existing OpenCode session and waits up to a limit; returns the result, or `running` with the session ID | Partly: everything except commands, worktrees and the choice what happens in a busy session, over stdio | |
| `wait` | Keeps waiting for a session, and asks the user the requests that are routed to them | Partly: it waits, over stdio. It refuses the requests, because nobody can answer them yet, and says so | |
| `result` | Reads a snapshot of the latest turn, without waiting or answering requests | Partly: everything except goals, over stdio | |
| `cancel` | Interrupts the work of a session | Partly: the turn, the subagents, the background jobs and our queued prompts, over stdio | |
| `requests` | Lists the pending permission requests and questions of a session and its child sessions, and who can answer each | Dropped on 2026-12-22 by the maintainer: `result` shows the open requests | |
| `reply` | Answers a request that is routed to the calling agent; registered only when the configuration can route one there | Planned | |
| `sessions` | Lists OpenCode sessions, by default the root sessions created through this server | Planned | |
| `catalog` | Lists the agents, commands and models for a directory | Partly: agents and models, over stdio. Commands come with `command` | |

`bootstrap_ping` stays beside them as the connectivity probe (`server-and-transports.md`).

## Approved and not built yet

The approved design is the list, and only the maintainer takes a row out. The maintainer ordered all of it on 2026-12-23. The steps come in this order.

| Step | Tool | What is missing |
|---|---|---|
| **1. The user answers** | `delegate`, `wait` | Dialogs for permission requests and questions, those of an MCP server too |
| | All | The server's `instructions` |
| **2. Who may decide** | All | The user's own policy for all sessions, `cautious` or `read-only` |
| | `reply` | The whole tool, the choice who answers, the status `input_required` and the open requests with their IDs |
| **3. Finding a session** | `sessions` | The whole tool |
| **4. Several tasks, and long goals** | `delegate` | `isolation`, with a note about a second task in the same directory; `when_busy`; `command`; the same session again after a client gave up on the call |
| | `result`, `catalog` | The state of a goal; the commands |
| **5. Around it** | All | The URL and password of another OpenCode, the tools over HTTP, progress messages |
| | `delegate`, `wait` | The dialogs over HTTP. That server keeps nothing between two calls, so they need a protected state |
| | All | No result above 24,000 bytes, and 50 seconds as the limit for a call that only reads |

## Rules

- The state is `Proven`, `Partly` with what is missing, `Planned`, or `Dropped` with the date and the
  reason. A tool without a state is a defect.
- Adding, renaming or dropping a tool needs the maintainer's approval.
- The proof of a `Proven` tool is a link to the pull request that records the test which fails when the
  tool breaks, and a run from a real MCP client.
- The change that adds or breaks a tool updates its row.
