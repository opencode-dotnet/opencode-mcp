## Summary

What changed, and why?

Related issue:

## Transport and protocol impact

Describe client-visible changes, affected transports and MCP protocol compatibility, or state none.

## Verification

- SDK version:
- Operating system and architecture:
- Commands run, test counts and results:
- Managed / AppHost / native / package evidence (state what was not run):
- New tests (name each one and the defect that only it catches, or write "none" and how the change
  was proven; see [testing style](https://github.com/opencode-dotnet/opencode-mcp/blob/master/docs/engineering/testing-style.md#1-a-test-protects-the-product)):

- [ ] The [local check](https://github.com/opencode-dotnet/opencode-mcp/blob/master/docs/engineering/quality-gates.md#completion-gate) passed, or this change
      is limited to Markdown and `LICENSE`.
- [ ] No tests were skipped, weakened, retried or deleted to make checks pass.

## Dependencies and documentation

List dependency additions or version changes and their consumers, or state none.

List affected documentation and updates, or explain why no update is needed.

## Suppression inventory

List every added, moved or removed suppression: rule, file, channel and reason. State none if empty.

- [ ] Suppression changes follow the [suppression policy](https://github.com/opencode-dotnet/opencode-mcp/blob/master/docs/engineering/slop-review.md#suppression-policy)
      and have maintainer approval; no warning or audit protection was weakened.
- [ ] The change passes the [slop-review rubric](https://github.com/opencode-dotnet/opencode-mcp/blob/master/docs/engineering/slop-review.md#rubric).
- [ ] Commit messages use Conventional Commits; commits and this body have no AI-attribution
      trailers, co-author lines or session links.
- [ ] This contribution is licensed under the [MIT License](https://github.com/opencode-dotnet/opencode-mcp/blob/master/LICENSE).

## Reviewer focus

Call out correctness, cancellation/cleanup, security, compatibility or evidence that needs attention.
