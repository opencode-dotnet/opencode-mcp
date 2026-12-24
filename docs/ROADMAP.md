# Roadmap

Date: 2026-12-23

Operational state: what exists today, what is queued next, what is still open, and what is known to
be incomplete. This file is a summary and shrinks as work lands. `../AGENTS.md` routes to the
current architecture and engineering canon; decision records live in `adr/`. Work items are tracked
as GitHub Issues in this repository, with their state on the [project board](https://github.com/orgs/opencode-dotnet/projects/1)
of the family. No date is promised for any item.

## Status

**Preview. `0.1.0-preview.3` is published to NuGet.org, GitHub Packages and GitHub Releases.**

You can install the server on six platforms, start it over stdio or HTTP, and check the connection with
`bootstrap_ping`. It cannot give work to OpenCode yet.

**On `master`, not published:** over stdio, an agent gives OpenCode a task in a new or an existing session with `delegate`, also read-only or with a chosen agent and model from `catalog`, waits with `wait` until
the task and its background jobs have ended, looks at it with `result`, stops it with `cancel`, and finds it again with `sessions`. The user answers permission requests and questions in
dialogs, lets the agent answer with `reply`, sets that nobody is asked, or limits every task. Tried with Claude Code 2.1.347 and OpenCode 2.6.7. Not tried yet: Codex, and `--interaction-mode auto` with a real model inside OpenCode. Both come before the first package with these tools.

## Goal

**Any agent that speaks MCP hands its work to OpenCode like a subagent and gets the result back.**

## Next, in order

1. **The tools for OpenCode.** They use the published OpenCode .NET SDK.
   - `delegate` gives OpenCode a task, in a new or an existing session. It can work in a Git worktree of its own, or
     read only.
   - `wait` returns when the work is finished, background jobs included.
   - `result` shows the answer, the changed files and the open questions.
   - `cancel` stops a session with its subagents and jobs.
   - `reply` answers a permission request or a question, if you allow the agent to do that.
   - `sessions` and `catalog` list sessions, agents and models.
2. **The first preview with these tools.** Before it, real models try the tool descriptions.

## Later

- **npm** - a package with the native executables, for people who have Node.js and not .NET. After the first preview
  with tools.
- **Notifications** - the server tells the client that work is finished, when the MCP C# SDK supports MCP events.
- **Installers** - WinGet, Homebrew, deb and rpm packages, a Windows MSI and a macOS pkg. Each needs its own plan.
- **Signing** - code signing and macOS notarization.

## Known Gaps

- **Preview binaries are not signed.** On macOS, Gatekeeper can hold a command extracted from a
  browser download until its quarantine attribute is removed. Windows SmartScreen can warn. The
  README says how to continue after you verify the download.
