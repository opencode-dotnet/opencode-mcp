# Tool Surface

Date: 2026-12-22

The MCP tools that make this product complete (`../VISION.md`). This file owns the state of each tool;
the roadmap only links here.

| Tool | What it does | State | Proof |
|---|---|---|---|
| `delegate` | Gives OpenCode a task in a new or an existing session and waits up to a limit | Planned | |
| `wait` | Waits longer for a session that still works | Planned | |
| `result` | Reads the latest answer of a session, without waiting | Planned | |
| `cancel` | Stops the work of a session | Planned | |
| `requests` | Lists the permission requests and questions that wait for an answer | Planned | |
| `reply` | Answers a request, only where the user lets the model answer | Planned | |
| `sessions` | Lists OpenCode sessions | Planned | |
| `catalog` | Lists the agents, models, commands and skills for a directory | Planned | |

`bootstrap_ping`, the connectivity probe, is supported beside them and is no part of the goal.

## Rules

- The state is `Proven`, `Partly` with what is missing, `Planned`, or `Dropped` with the date and the
  reason. Only the maintainer adds, renames or drops a tool. A tool without a state is a defect.
- `Proven` names its proof: the test that fails when the tool breaks, and the date of a run from a real
  MCP client against a real OpenCode server.
- The change that adds or breaks a tool updates its row.
