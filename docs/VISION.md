# Vision

Date: 2026-12-22

**Any agent that speaks MCP hands its work to OpenCode like a subagent and gets the result back.**

## Who it is for

People who work in an MCP client, such as a coding assistant or an editor, and want OpenCode to do a
part of the work: a small task with one answer, or a goal that OpenCode pursues on its own for hours.

## What done means

Every tool of the [tool surface](architecture/tool-surface.md) is in the published package and has
been used from a real MCP client against a real OpenCode server.

## What it is not

- Not a copy of the OpenCode API. A small set of tools names what an agent needs.
- Not a plugin for one client. No code is written for a particular MCP client.
- Not a second harness. OpenCode does the work with its own agents, tools, models and permissions.
- Not its packaging. Channels and installers carry the product; they are not the product.

## How it is used

- Every design, plan and brief for delegated work starts with the bold sentence above, word for word,
  and names the tools it serves.
- Work that serves no tool starts only when the maintainer decides so.
- A missing tool is said out loud, before anything beside it grows.
- Only the maintainer changes this page.
