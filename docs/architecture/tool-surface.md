# Tool Surface

Date: 2026-12-23

The MCP tools that make this product complete (`../VISION.md`). This file owns the state of each tool.

| Tool | What it does | State | Proof |
|---|---|---|---|
| `delegate` | Sends work to a new or an existing OpenCode session and waits up to a limit; returns the result, or `running` with the session ID | Partly: a new session with a prompt, over stdio | |
| `wait` | Keeps waiting for a session, and asks the user the requests that are routed to them | Partly: it waits, over stdio. It refuses the requests, because nobody can answer them yet, and says so | |
| `result` | Reads a snapshot of the latest turn, without waiting or answering requests | Partly: status, last answer, background jobs and open requests, over stdio | |
| `cancel` | Interrupts the work of a session | Partly: the turn, the subagents and the background jobs, over stdio. Queued prompts come with follow-ups | |
| `requests` | Lists the pending permission requests and questions of a session and its child sessions, and who can answer each | Planned | |
| `reply` | Answers a request that is routed to the calling agent; registered only when the configuration can route one there | Planned | |
| `sessions` | Lists OpenCode sessions, by default the root sessions created through this server | Planned | |
| `catalog` | Lists the agents, commands, skills and models for a directory | Planned | |

`bootstrap_ping` stays beside them as the connectivity probe (`server-and-transports.md`).

## Rules

- The state is `Proven`, `Partly` with what is missing, `Planned`, or `Dropped` with the date and the
  reason. A tool without a state is a defect.
- Adding, renaming or dropping a tool needs the maintainer's approval.
- The proof of a `Proven` tool is a link to the pull request that records the test which fails when the
  tool breaks, and a run from a real MCP client.
- The change that adds or breaks a tool updates its row.
