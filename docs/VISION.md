# Vision

Date: 2026-12-22

**Any agent that speaks MCP hands its work to OpenCode like a subagent and gets the result back.**

## Who it is for

People who work in an MCP client, such as a coding assistant or an editor, and want OpenCode to do a
part of the work: a short task with one answer, or a longer goal that OpenCode pursues on its own.

## What done means

The eight approved [product tools](architecture/tool-surface.md) are in the published package, and
each has been used from a real MCP client.

## What it is not

- Not a copy of the OpenCode API. A small set of tools names what an agent needs.
- Not a plugin for one client. No code is written for a particular MCP client.

## How it is used

- Every design, plan and brief starts with the bold sentence above, word for word, and names the
  tools it serves.
- A new capability that serves none of them starts only when the maintainer decides so.
- What a design, plan or brief leaves out or leaves for later is written in it.
- Only the maintainer changes this page.
