# Roadmap

Date: 2026-12-25

Operational state: what exists today, what is queued next, what is still open, and what is known to
be incomplete. This file is a summary and shrinks as work lands. `../AGENTS.md` routes to the
current architecture and engineering canon; decision records live in `adr/`. Work items are tracked
as GitHub Issues in this repository, with their state on the [project board](https://github.com/orgs/opencode-dotnet/projects/1)
of the family. No date is promised for any item.

## Status

**Preview. `0.1.0-preview.4` is published to NuGet.org, GitHub Packages and GitHub Releases, and as a Docker image.**

You can install the server on eight platforms and give work to OpenCode, over stdio and over HTTP. An agent gives OpenCode a task with `delegate`, in a new or an existing session, also read-only, in a Git worktree of its own, with a chosen agent and model from `catalog`, or as one
of your OpenCode commands. `wait` returns when the task and its background jobs have ended, `result` shows how far it is, `cancel` stops it, and `sessions` finds it again. You decide who answers
OpenCode's permission requests and questions: you in a dialog, your agent with `reply`, or nobody. You can also limit every task, or name an OpenCode that runs in a container or on another machine.

**Tried** with Claude Code 2.1.353, OpenCode 2.6.7 and a real model inside OpenCode, over stdio and over HTTP. **Codex:** WHAT THE TRIES SHOW.

## Goal

**Any agent that speaks MCP hands its work to OpenCode like a subagent and gets the result back.**

## Next, in order

1. **What people meet in this preview.** Its faults and gaps come before new features.

## Open

- **HTTP for other machines.** It works from a container behind a program that ends the encryption. Nobody has used it that way yet except us.

## Later

- **npm** - a package with the native executables, for people who have Node.js and not .NET. After the first preview
  with tools.
- **Notifications** - the server tells the client that work is finished, when the MCP C# SDK supports MCP events.
- **Installers** - WinGet, Homebrew, deb and rpm packages, a Windows MSI and a macOS pkg. Each needs its own plan.
- **Signing** - code signing and macOS notarization.

## Known Gaps

- **Preview binaries are not signed.** On macOS, Gatekeeper can hold a command extracted from a
  browser download until its quarantine attribute is removed. Windows SmartScreen can warn. The
  [installation guide](install.md) says how to continue after you verify the download.
