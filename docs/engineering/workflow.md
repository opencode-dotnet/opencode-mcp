# Repository Workflow

Date: 2026-12-22

Canonical working agreements for research, implementation, temporary work, verification, and Git
history.

## Collaboration

`AGENTS.md` (Universal Rules) owns how to work with the maintainer: direct challenge, questions,
ambiguity, reading before writing, and contradictions with canon.

## Claims about OpenCode

This rule covers every new claim that OpenCode cannot do something, in any words and in any text: a
design, a plan, an issue, a pull request, a review, a message. It does not cover the limits of .NET, of a
target framework or of this server.

What one part of OpenCode does not offer, another part often does. Check all of these places:

1. the HTTP API, with its WebSockets and experimental routes;
2. the configuration: files at every level, environment variables and feature flags;
3. the plugin API: hooks, transforms, Plugin RPC, events and everything else in the plugin's context;
4. MCP servers, including one that the client itself hosts;
5. OpenCode's own clients and built-in plugins: how they meet the same need;
6. a real OpenCode server: try it. If the other places gave nothing to try, say so.

Read OpenCode's source at the release that the OpenCode .NET SDK is built against. `spec/SNAPSHOT.md` in the
`opencode-sdk-dotnet` repository names it.

Where the claim is first made, write the result of each place. Later text links to that record instead of
repeating it. Until every place is checked, write only where you looked, for example "not found in the
HTTP API", and rest no decision on it.

## Repository artifacts and temporary work

All repository-authored artifacts are written in English.

Everything temporary - prototypes, scratch scripts, probes, and working notes - lives under the
fully gitignored root `.scratchpad/` directory. Nothing permanent references it. Keep its minimal
`Directory.Build.props` stub as an empty project that disables central package management, so
scratch projects do not inherit the repository's strict build infrastructure. Validated outcomes
move into code or canonical documentation.

## Verification

Verification requirements live in `quality-gates.md`, including the local check a change needs before
its pull request and the full gate CI runs on it. Run the local check, confirm the CI result before
claiming completion, and state honestly what was not run.

## Findings

A finding that the change at hand does not fix gets a record before the work moves on. A product,
test, or documentation finding becomes an issue in this repository. A finding about process alone
is recorded outside this repository. A declined finding gets one line in the pull request, and only
when a later reader would find the same thing again. Scratch notes, session messages, and review reports are
evidence, not records.

## Dependency refresh

Package versions live in `Directory.Packages.props`, the .NET SDK in `global.json`, the Aspire
CLI in `dotnet-tools.json`, jscpd in `tools/jscpd/package.json`, and .NET
tools in `dotnet-tools.json`. The base images of the Docker image are in `packaging/container/Dockerfile`: the .NET SDK
moves with `global.json`, and Debian is pinned by its digest and moves with the product dependencies, and so do the two packages at the top of `packaging/container/apphost.cs`. A serious hole in Debian means a patch release.
The Aspire CLI pin in `dotnet-tools.json` and the Aspire packages in `Directory.Packages.props` move together in the product-dependencies commit.
A refresh takes the latest stable versions; a prerelease arrives only with the work that needs it.
It lands as one pull request with one commit per class, in this order, so a class can be reverted
alone, and the pull request passes the full gate:

1. **.NET SDK band and servicing** - the newest servicing patch of the selected feature band in
   `global.json`, with `Microsoft.CodeAnalysis.NetAnalyzers` and `Microsoft.SourceLink.GitHub`,
   which follow that patch. A move to another feature band is an explicit change under
   `../architecture/hosting-and-packaging.md`, not a refresh. A Native AOT payload embeds the
   runtime patch of the SDK that built it, so the CHANGELOG names the security fixes a raised patch
   carries into the shipped product.
2. **Product dependencies** - the MCP C# SDK; the `Aspire.Hosting` packages and
   the Aspire CLI, which move together; and the OpenTelemetry, resilience, and service-discovery
   packages of the standard ServiceDefaults, at the newest stable versions and never older than those of the Aspire
   release's own ServiceDefaults template. The CHANGELOG names every raised product dependency and the security
   fixes it carries. A pin bump does not move the MCP protocol revision; that is a change of
   `../architecture/server-and-transports.md`.
3. **Analyzers** - the analyzer packages and Slopwatch. Every new diagnostic or Slopwatch finding
   is decided per rule under the analyzer policy in `quality-gates.md`, never by a blanket
   suppression. The NetAnalyzers diagnostics that class 1 brings are decided the
   same way.
4. **Test stack** - last, so a test-host regression is the last commit: TUnit with the
   Microsoft.Testing.Platform hang-dump extension on the platform line TUnit brings, Testably, and
   NSubstitute with its analyzer.

An advisory's remedy is a prompt pin bump through this procedure
([dependency audit](quality-gates.md#dependency-audit)).

### When the OpenCode .NET SDK moves

This applies once a product tool consumes the SDK. A new SDK version brings two sets of changes: the
SDK's own, and those of the OpenCode release it is built against. The pull request that raises the
SDK does all of this:

1. **The SDK.** Read its CHANGELOG from the old version to the new one. Adapt to changed API and
   behaviour, and replace a workaround here that the new version makes unnecessary.
2. **OpenCode.** `spec/SNAPSHOT.md` in the SDK repository names the OpenCode release at each SDK tag.
   Between the old and the new release, read what changed in the operations behind each tool of
   `../architecture/tool-surface.md`.
3. **Decide each tool.** It is confirmed or adapted in the same pull request; its description, its
   schema and its row in the table stay true. "Not checked" is not a result.

## Publication procedure

One run of `release.yml` builds, tests and publishes the same files. Without `publish` it is a dry run:
it stops after the tests.

1. The version change updates `Directory.Build.props`, both places in `server.json` and the version line of
   each install script in one pull request. The run refuses a version that these do not name. The same pull request
   writes the version into the install lines of `README.md` and `packaging/README.md`, so that a reader can copy it. For the first package with the
   tools it also deletes the note there that the published version can only check the connection, and "not published yet" about the image in
   `docs/container.md` and the changelog.
2. A dry run passes on the commit that will be released.
3. The maintainer gives his word for exactly this version, this commit and these release notes. Nobody has to approve
   anything on GitHub after that.
4. The run starts on `master` with `publish` and the notes. It pushes to GitHub Packages, installs from there on
   all six platforms, pushes to NuGet.org, and creates the GitHub release, and publishes the Docker image. Each step starts only when the one
   before succeeded.

On both feeds the platform packages go first and the root package last, because an installation fails while the
root names a package that is not there yet. All packages have the same version.

- A package that is new on GitHub Packages is private. The maintainer makes it public there; that cannot be undone.
- The run refuses a version whose tag or package exists.
- **The Docker image** goes out under the version first. `latest` moves only after the published image did a task on both processors.
  To go back, run `image.yml` by hand with an earlier version: it moves the name and builds nothing. The maintainer gives his word for that too.
- Before the server is registered in the MCP registry for the first time, validate `server.json` with the registry's own
  tool. Our checks look only at its two versions.
- After a failure the rest is not published, and what was pushed stays. The maintainer decides: the failed job of the
  same run goes on, because its files are the same bytes, or a new version replaces what was pushed. A second attempt
  skips packages that are there already; a first attempt fails on them. "Re-run all jobs" is refused, because it
  would build other files. Nothing is pushed under the same version from another run.
- The lane never publishes, creates a release or changes the visibility of a package without that word.
- The `release` environment has no reviewers. It limits publishing to `master`: GitHub gives it to no other branch, and the
  Trusted Publishing policy of NuGet.org names it. For GitHub Packages and GitHub
  Releases the protection is the rule above: a branch copy of a workflow can request `packages: write` or
  `contents: write` with `GITHUB_TOKEN`.

## Documentation sessions

Research and decision sessions end with a documentation pass. Current canon or ADR updates when a
decision changes, and operational state in the roadmap, land here as one coherent commit when
the maintainer asks for it. The chronological research log (question -> finding -> decision) and
topic evidence are kept outside this repository, and canon cites them by date and title
(`documentation.md`).

Documentation maintenance follows `documentation.md`, especially its lossless-relocation and
single-owner rules.

## Commits and CI

Whether the CI workflow, the merge queue, and the protection of `master` are in place yet is
operational state in `../ROADMAP.md`; the rules below are the contract they implement.

- Commit only when the maintainer asks for it or inside the agreed development loop where
  committing is part of the flow. A request to commit is that approval: commit without asking again.
- The development loop: commits and pushes on feature branches need no per-commit approval. A
  merge to `master` needs the maintainer's approval. A merge authorizes no publication, except the Docker image `edge`. Every
  merge with code publishes it once the maintainer has switched that on with the repository variable `PUBLISH_EDGE`.
- Use Conventional Commits: `feat`, `fix`, `perf`, `docs`, `test`, `refactor`, `build`, `ci`, or
  `chore`. Commits and pull request descriptions carry no AI-attribution trailers or footers
  (session links, co-author lines, "generated with" notes), even when a tool adds them by default.
- `perf` is distinct from `refactor` because performance work requires before/after measurement
  evidence.
- A pull request opens once its change is reviewed and, where `quality-gates.md` asks for the
  local check, has passed it, so the CI the pull request triggers runs on finished work.
- Everything lands on `master` through the merge queue, release changes included. `master`
  requires the queue and the `CI result` check, for administrators too.
- A pull request joins the queue on the maintainer's approval, once the `CI result` check of its
  own head is green. The queue tests it again on top of current `master` and the entries ahead of
  it.
  The queue merges only on a green queue result. After the merge, the work is done when the CI
  the merge commit triggers on `master` is green. A merge of only Markdown or `LICENSE` triggers
  none, and its queue result stands.
- CI runs on every pull request and queue entry. A change that touches only Markdown outside the packages
  passes without the build and test jobs. Never put `[skip ci]` in a pull request's commits: the
  required check would not report, and the pull request could not join the queue.
