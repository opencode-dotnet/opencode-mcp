# Engineering Quality Gates

Date: 2026-12-22

Canonical quality policy for product code, repository tooling, tests, analyzers, dependencies,
performance evidence, and completion claims.

## Assurance posture

The repository is defensive and fail-closed by default. Guard public preconditions and local
representability, assert internal invariants, and fail loudly rather than guess. Do not turn that
posture into a second validator for what the MCP C# SDK already validates at the protocol boundary;
product rules guard what the product decides, such as the transport selection and the HTTP endpoint
policy.

Assurance intensity follows blast radius:

1. The shipped MCP server — the executable in both transport modes, its standard ServiceDefaults
   and its native payloads — receives the strongest evidence: real processes, real protocol
   exchanges, owned cleanup and native execution on each supported platform.
2. Delivery artifacts are protected by installing and starting the packages and archives that are published, never by
   matching version labels alone.
3. The AppHost and repository tooling receive targeted evidence for their actual consumers and
   known lossy seams. Every additional mechanism must name a consumer or a concrete failure it
   prevents.

The testing posture is deliberately strict: observation-based gates, deterministic tests, fakes
only for published contracts, TUnit on Microsoft.Testing.Platform, real-process integration where
the process boundary is the product, and three-OS managed acceptance. A flaky test is fixed at its
root cause. It is never retried, given a wider bound, or quarantined.

Claims stay separate. MCP connectivity, package acquisition, native execution without an installed
.NET runtime, and later OpenCode .NET SDK behavior against an OpenCode server process are distinct
claims, and the evidence for one never stands in for another. No artifact or platform is claimed as
supported before its own gate has run on it.

## Analyzer policy

The analyzer wall is fail-closed and final. Build owns compiler, SDK CA, third-party analyzer,
source-generator, and build-enforceable IDE diagnostics; the warning-level style formatter owns
Roslyn rules classified `EnforceOnBuild.Never` plus deterministic import organization. Do not
relitigate or broadly weaken either side to make a change pass. Redundant rules are deliberate where
their coverage differs or supplies defense in depth. When a rule misfires on valid code, use a
narrowly scoped per-rule arbitration comment that names the winning rule or contract; never roll
back the policy globally. An arbitration is a suppression channel: it follows the suppression
policy in `slop-review.md`, so a new one needs the maintainer's approval.

- A rule that cannot fire here but still costs build time is switched off compilation-wide in the
  repository-root `.globalconfig`, with the same winner-naming reason and a removal trigger. A
  file-scoped `.editorconfig` severity hides the diagnostic, but the analyzer still runs: Roslyn
  skips an analyzer only when all its diagnostics are off for the whole compilation. The repository
  has no `.globalconfig` until such a rule is proven on this build graph with the pinned analyzer;
  an entry is never borrowed from another repository.
- `LangVersion=15.0` and `AnalysisLevel=11.0` are deliberate numeric pins. Never replace either
  with `latest`. Future language changes move the numeric pin intentionally.
- `GenerateDocumentationFile=true` is load-bearing because CLI builds do not report IDE0005
  consistently without it. Keep the adjacent guard comment in `Directory.Build.props`.
- Analyzer package currency is manual. Since SDK 9, the build does not warn reliably when the
  pinned NetAnalyzers package falls behind the .NET SDK; deliberate analyzer-package updates own
  that comparison explicitly.
- **No real time.** Code that ships takes its time from a `TimeProvider`: `BannedSymbols.Clock.txt` bans the direct ways.
  Tests do not wait for time or measure it: `tests/BannedSymbols.Waits.txt` bans `Task.Delay`, `Thread.Sleep` and
  `Stopwatch`. Each file says what it leaves out and why.
- Repository-wide analyzer packages inherit into every project, and global warning escalation has
  no `WarningsNotAsErrors` escape. A project `NoWarn` row is a suppression; it would apply equally
  to build and format, so build mechanically owns enabled warning/error diagnostics from every
  third-party analyzer.
- `CA1502` attributes local functions declared in top-level statements to the compiler-generated
  `Main`, so a top-level `Program.cs` accumulates every mode's dispatch complexity onto one
  method. Split the dispatch into a named class instead of arbitrating the rule: the MCP server's
  `Program.cs` is entry-point wiring only and hands the run to `McpApplication`, and the AppHost's
  hands its graph to `AppHostComposition`.

## Dependency audit

Restore runs NuGet's default audit, which on `net10.0` covers transitive packages, and the
warnings-as-errors wall turns an advisory into a restore failure. There is no exception: no audit
suppression, no lowered audit level or mode, no `NoWarn` for an audit warning. The remedy for an
advisory is a prompt pin bump through the dependency refresh in `workflow.md`, never a suppression
or an audit override.

Build-time audit judges the advisories that exist when the build runs. The other half is the
`dependency-review` workflow on pull requests: it reads the pull request's dependency diff and fails
on a newly introduced package with an advisory of moderate severity or above, so a new package is
judged before it merges. It updates nothing. GitHub's dependency graph does not read
`Directory.Packages.props`, so the review sees a new package's name but not its centrally managed
version (it reports `>= 0`); the version-level advisory gate is the restore audit above.

## Completion gate

"Builds" and "works" are different claims. A pull request is ready for the merge queue when the CI
its own head triggers is green: the lint job and the three operating-system legs run every step of
the full gate below. A green queue run permits the merge; the change is complete when the CI its
merge commit triggers on `master` is green. Which changes skip those jobs, and what a merge
requires, are in `workflow.md`.

Every build and test command in the completion gate and local check runs with an owned
`ASPIRE_HOME` beneath the user's temp folder. Without it, the build of the AppHost installs the Aspire
bundle into the shared `%USERPROFILE%/.aspire` directory. Set it before the first build and keep
it until all tests finish because generated metadata retains its bundle paths. Set `ASPIRE_HOME`
to an owned directory named `opencode-mcp-aspire-home` under the system temp folder.

Before a pull request opens, run the local check from the repository root. It catches failures
before they cost a CI run. A current handoff may add scope-specific checks but cannot weaken it.
The local check builds with the analyzer wall on and runs every test module of the solution:

```text
dotnet tool restore
dotnet tool run slopwatch analyze --exclude ".scratchpad/**" --fail-on warning
npm ci --prefix tools/jscpd --ignore-scripts
npm run check --prefix tools/jscpd
npm ci --prefix tools/opencode --ignore-scripts
dotnet build OpenCode.Mcp.slnx --configuration Release
dotnet format whitespace OpenCode.Mcp.slnx --verify-no-changes --no-restore
dotnet format style OpenCode.Mcp.slnx --verify-no-changes --no-restore --severity warn
dotnet test --solution OpenCode.Mcp.slnx --configuration Release --no-build --report-trx --results-directory artifacts/test-results --minimum-expected-tests 1
```

Every compiler, analyzer, style and test step must succeed, and every test module must execute
tests; a module that runs none fails the gate. MSBuild task warnings are errors too
(`MSBuildTreatWarningsAsErrors` in the root props), so SourceLink's report of missing repository
metadata fails the build: that is a failing gate to report, never one to suppress.

Test options are written directly on the command, not after a `--` forwarding separator, so their
scope is unambiguous. A tree-node filter takes OR only inside one path segment:
`"/*/*/(ClassA|ClassB)/*"`, never `"/*/*/ClassA/*|/*/*/ClassB/*"`. A category-filtered solution run
can return the zero-test exit code 8 for a module with no matching tests, so a category run targets
the owning project with `--project` instead.

Slopwatch runs from the root tool manifest against the repository's own baseline in
`.slopwatch/baseline.json`, which holds no entries; `analyze` refuses to run without a baseline. It
excludes local scratch work because that is not repository-authored product surface. A failed,
skipped, weakened, or unrun gate must be reported honestly.

An agent gets Slopwatch's verdict also after each edit: from the hook in `.claude/settings.json` in Claude Code, and from
the plugin `.opencode/plugins/slopwatch-gate.ts` in OpenCode. Both hand the report to the model. It covers all
uncommitted changes, so a finding comes back until it is fixed. Neither blocks the edit or replaces the gate.

The clone check runs the jscpd version pinned in `tools/jscpd/` over the C# files in `src/`
and `tests/`; it needs Node.js with npm. `jscpd.json` holds the settings: copies of at
least 50 tokens count, and using directives and argument guards do not. `baseline.json` lists the known
copies. A copy that is not in it fails the check, which names both places. A pull request that adds an entry gives the
reason. Nobody writes the list new only to make the check green.

The full gate is what CI runs. It runs locally only when a handoff asks for it or a CI failure
needs reproducing. Any local test run, check or gate, runs on an otherwise idle machine: the
real-process tests have hang guards, and a concurrent build, package install or second gate on the
same machine can turn them red without any change to the code. A red result is recorded before any
rerun.

A change limited to Markdown and `LICENSE` needs no local check.

A fresh clone or worktree runs `dotnet tool restore` once before its first local check, which
makes the repository's local tools, Slopwatch among them, available.

The build is the semantic analyzer wall: compiler diagnostics, build-enforceable IDE rules, SDK CA
rules, third-party analyzers, and source-generator diagnostics run there for every compilation. The
local check builds with the wall on. CI runs it once, in the lint job's Linux build; the three OS
legs build with `RunAnalyzers=false`. Every OS compiles the same LF-normalized sources for the same
single target framework, so a second analysis per OS would find nothing new and only cost build
time.
The whitespace pass separately retains UTF-8, LF, final-newline, trailing-whitespace, and
syntax-whitespace enforcement. The warning-level style pass retains deterministic import
organization and every configured Roslyn style error, including rules classified
`EnforceOnBuild.Never`, without rerunning the SDK CA and third-party analyzer set. It deliberately
uses no diagnostic allow-list so future warning/error style rules remain covered automatically.

### Packages by hand

The local check says nothing about a native or a packaged server. CI proves both for each pull request with code
([publication pass](#publication-pass)). A native compile loads every core, so it never runs beside the local check, whose
process tests have hang guards.

To build the package for your own machine, and to install or start it:

```text
dotnet pack src/OpenCode.Mcp/OpenCode.Mcp.csproj -c Release -r <RID> -o <folder>
dotnet pack src/OpenCode.Mcp/OpenCode.Mcp.csproj -c Release -o <folder>
dotnet tool install OpenCodeDotNet.Mcp --version <version> --tool-path <tool-path> --configfile <config> --framework net10.0 -v minimal
dotnet dnx -v minimal OpenCodeDotNet.Mcp@<version> --configfile <config> --yes -- --transport stdio
```

The first command makes the package for the machine, the second the root package. The
[Windows prerequisites](../architecture/hosting-and-packaging.md#windows-prerequisites) are in the architecture canon.
`<tool-path>` is a directory that the caller owns. `<config>` is a NuGet configuration that names only `<folder>`;
`dnx` looks for the package of the machine only where it found the root. `--framework net10.0` is there because without
it, on Windows Arm64 and macOS Arm64, the SDK asks for the x64 apphost pack, which that folder cannot supply. Set
`DOTNET_ADD_GLOBAL_TOOLS_TO_PATH=false` for the installation, so that it leaves the user's PATH alone.

### Installer pass

`tests/install/install-test.ps1` tests both install scripts as a user runs them, with the archives of one
release. It runs on all six platforms in `packages.yml`, on Windows in PowerShell 7 and in Windows PowerShell
5.1. Its cases: install, install again, a wrong checksum, upgrade, PATH on request, a foreign command, uninstall, a
damaged archive, the script through a pipe, a script that was cut off, an unsupported machine or option, a PATH entry
for our folder that the user had already, the rests of a run that was stopped halfway, and on Linux and macOS a PATH
that cannot be changed.

**It changes the PATH of its user, on Windows in the real registry. So it runs only on a GitHub-hosted runner,
and refuses to start anywhere else before it writes anything.** There is no switch to override that. It compares
the PATH before and after, on Windows as the unexpanded value and its type, also when a case failed. A
difference fails the run. It never prints the value and never repairs it. Only case 12
writes the PATH itself: it puts the entry of the user there and takes exactly that one out again.

The test looks only at what a user can see, so it holds for any version of the scripts. A new behaviour of a
script gets a case. When it writes the PATH of the user, or deletes or replaces files, a defect planted for
that case has to fail it.

Pinned ShellCheck and PSScriptAnalyzer check both scripts in the lint job of CI. The
[install-script contract](../architecture/hosting-and-packaging.md#install-scripts) owns options, layout,
messages and version identity.

### Publication pass

`packages.yml` builds and proves the packages and the archives. CI calls it for each pull request with code, and `release.yml`
for a publication, so a pull request proves what a release proves:

- **On each of the six platforms:** the native package installs from a local folder, `ExecutableTests` pass on
  the installed server, and `dotnet dnx` starts it. The Linux ones are built on Ubuntu 22.04, the oldest Linux that
  they support, and also start in a plain Ubuntu 22.04 container without .NET. On all six, no library lies beside the
  server, so it is really native.
- **On Alpine Linux, x64 and Arm64:** the same for the two musl packages, installed with `dotnet tool install -g` in
  Microsoft's image with SDK 10.
- **Once:** the package for the .NET runtime installs by its own name, and `ExecutableTests` pass on it. It also starts
  when the SDK chooses it. The packages are exactly those that the project file lists, have the version, carry
  `server.json`, and name the commit of the run. Every package and archive with libraries in it has their
  license texts. `THIRD-PARTY-NOTICES.md` names exactly the libraries of each package, or the pack fails.
- **On Linux, x64 and Arm64:** `ImageTests` uses the Docker image with the same server as its user does, with
  a prepared model: a task, a login, a crash, a restart, and who can read the token.
- **On each of the six platforms, from the final files:** the install script installs the archive, `ExecutableTests` pass
  on the installed command, the removal leaves nothing, and the installer pass succeeds.

`release.yml` adds after that:

- **After the push to GitHub Packages:** the package installs from there on all six platforms, and `ExecutableTests`
  pass again. NuGet.org comes only then.
- **After the GitHub release:** `image.yml` publishes the Docker image with the same server, for x64 and Arm64. The test of the image
  runs before the push and again on the published image, and only then `latest` moves.
- **After the GitHub release, on Linux and Windows:** the commands of the README install and start the server: the
  script, the global tool and `dotnet dnx` from NuGet.org.

A dry run of `release.yml` stops before the first push. The [publication procedure](workflow.md#publication-procedure)
owns the order and the approvals.

### Focused executable checks

Focused managed-process verification uses the actual Release product, not `dotnet run` or the
AppHost:

```text
dotnet test --project tests/OpenCode.Mcp.Tests/OpenCode.Mcp.Tests.csproj -c Release --treenode-filter "/*/*/(WireTranscriptTests|ProductExecutableTests|RecordingDuplexStreamTests|OwnedMcpProcessTests)/*" --minimum-expected-tests 1
dotnet test --project tests/OpenCode.Mcp.Tests/OpenCode.Mcp.Tests.csproj -c Release --treenode-filter "/*/*/ExecutableTests/*" --minimum-expected-tests 1
dotnet test --project tests/OpenCode.Mcp.Tests/OpenCode.Mcp.Tests.csproj -c Release --treenode-filter "/*/*/(McpAppTests|HttpTransportTests)/*" --minimum-expected-tests 1
```

`OPENCODE_MCP_TEST_EXECUTABLE` selects an existing non-DLL executable directly for the executable
class; an invalid explicit path fails instead of falling back. With
`OPENCODE_MCP_TEST_EXPECT_NATIVE=true` it must also be a file for this operating system and processor. That does not prove
Native AOT; `packages.yml` does. Both variables are removed from the server's environment. Without them, the
tests resolve the built Release DLL from the test executable's location. Focused runs do not replace
the local check.

### Tests with real models

`ToolTextTests` shows whether models understand the texts of the tools: a talk with prepared tool results, and a check of the
model's next step. The cases are in `tests/OpenCode.Mcp.Tests/Models/Fixtures/cases.json`. Until the server has the tools,
`tools.json` beside it holds their approved texts. No OpenCode and no shell run. The tests start only when a filter names
them, so never in CI. Run them before the first release of a tool and for each change of a text.

The first command needs no model and no key. It shows that each check accepts its right answer and that each part of it can
fail. The second one costs money: it asks one model three times for each case, with at most 4,000 output tokens each. It
needs `OPENCODE_MCP_TEST_MODEL` with `ANTHROPIC_API_KEY`, or with `OPENAI_API_KEY` for a GPT model, and it writes
`tool-texts-<model>.md` beside the test program.
`OPENCODE_MCP_TEST_CASES` chooses cases by name, with commas between them, and `OPENCODE_MCP_TEST_SAMPLES` another number of
answers for each. Three answers do not tell "often" from "sometimes": ask a case with a mistake ten times before a text changes.

```text
dotnet test --project tests/OpenCode.Mcp.Tests/OpenCode.Mcp.Tests.csproj -c Release --treenode-filter "/*/*/ToolTextTests/FindMistakes*" --minimum-expected-tests 1
dotnet test --project tests/OpenCode.Mcp.Tests/OpenCode.Mcp.Tests.csproj -c Release --treenode-filter "/*/*/ToolTextTests/Model*" --minimum-expected-tests 1
```

### Focused AppHost checks

Set an owned `ASPIRE_HOME` before building or testing the AppHost, not only before the CLI check.
Keep it until all consumers of the generated bundle paths finish. Bundle acquisition, real-profile
backchannel/certificate effects and the limits of `--isolated` are defined in
`../architecture/hosting-and-packaging.md`. No global Aspire installation is needed.

```text
dotnet test --project tests/OpenCode.Mcp.AppHost.Tests/OpenCode.Mcp.AppHost.Tests.csproj -c Release --treenode-filter "/*/*/(AppHostTests|OwnedAppHostTests)/*" --minimum-expected-tests 1
```

Record the resolved package graph, SDK, generated `Projects.*` metadata, bundle marker and DCP
version. The test builder runs the entry point in-process; its product runs closed-box under DCP.
The focused tests do not replace the local check, native proof or package proof.

The local Aspire tool also needs a real lifecycle check on an otherwise idle host. First confirm no
existing run targets this exact AppHost path: `start` can stop an existing instance, and
`stop --apphost` is path-scoped, not session-ID-scoped. Under the same owned Aspire home, set
`ASPIRE_DASHBOARD_DATA_DIRECTORY` beneath it, then run:

```text
dotnet tool run aspire start --apphost src/OpenCode.Mcp.AppHost/OpenCode.Mcp.AppHost.csproj --isolated --format Json --non-interactive
dotnet tool run aspire wait mcp --apphost src/OpenCode.Mcp.AppHost/OpenCode.Mcp.AppHost.csproj --status healthy --timeout 120 --non-interactive
dotnet tool run aspire describe mcp --apphost src/OpenCode.Mcp.AppHost/OpenCode.Mcp.AppHost.csproj --format Json --non-interactive
```

Bound the foreground CLI processes, drain stdout/stderr concurrently, and parse launch and
resource JSON in memory without retaining dashboard login URLs. Retain the started process handles
and the discovered endpoint. Always stop the exact owned run in `finally`, inspect the exit code,
await retained exits, and require a refused fresh connection:

```text
dotnet tool run aspire stop --apphost src/OpenCode.Mcp.AppHost/OpenCode.Mcp.AppHost.csproj --non-interactive
```

Never use `--force` or stop another session. Record the actual bundle and outside-repository writes;
do not collect profile directories, certificate material or dashboard databases as artifacts.

## Continuous integration

This is the decided CI contract; `../ROADMAP.md` records whether it is in place.

- **Triggers.** Pull requests and merge-queue entries (`merge_group`) always start the workflow,
  with no path filter, so the required check reports on every change. Pushes to the default branch
  ignore Markdown and `LICENSE`. A commit never carries `[skip ci]`.
- **Changes job.** A `changes` job classifies the diff. A change limited to Markdown
  skips the lint, build/test and packages jobs inside the run instead of skipping the run, which would leave
  the required check missing. Pull requests compare their synthetic merge ref with its first
  parent; merge groups compare with their declared base, including preceding queue entries.
  Git supplies NUL-separated paths with rename detection disabled, so a source-to-Markdown rename
  still selects code. Only an ordinal `.md` suffix is exempt, and not for `THIRD-PARTY-NOTICES.md` and
  `packaging/README.md`: they go into the packages, so a change of them can break the pack.
- **Lint job.** One Linux job restores the local tools, runs Slopwatch, the clone check, the
  Release build with the analyzer wall, both format passes, and the linters of the shell scripts.
- **Packages job.** A pull request with code runs [`packages.yml`](#publication-pass). The merge queue and `master` do not:
  the release builds everything again. It gets no permission but `contents: read`; that is why it is a file of its own and not
  a call of `release.yml`.
- **Aspire home input.** Lint and build/test supply an owned `ASPIRE_HOME` under each job's temporary
  directory before building or testing the solution, and retain it through that job's tests. Dashboard
  data stays beneath that home. The AppHost's normal build acquires its paired CLI bundle
  through `DnxPinned`; no global Aspire, Docker, native compiler or certificate-trust preparation
  is required for this HTTP-only, container-free graph. Build output is never shared between OSes.
- **Build/test legs.** Windows, Linux and macOS legs (`windows-2025`, `ubuntu-24.04`, `macos-15`)
  build in Release with `-p:RunAnalyzers=false` and run every test project under the session timeout
  and hang dump below, with `fail-fast: false`. Each sets `TUNIT_DISABLE_ARTIFACT_UPLOAD: true` on
  every test step so TUnit does not upload with the ambient runtime token. These managed legs
  establish no native coverage for any RID.
  Three `windows-2025` machines share the tests, because GitHub loses more of them the longer they test. Part 1 has everything
  except `DelegationTests`, parts 2 and 3 share that class by the names of its tests, and part 3 has every name that part 2 does not
  take. So a new test always has a part. Each part should test for about four minutes at most.
- **`CI result`.** One fail-closed job named `CI result` runs with `if: always()`, needs every
  other job, and is the one required check. A skipped matrix leg reports under its unexpanded
  name, so the legs cannot be required one by one. The verdict table below governs job results.
- **Merge queue.** Everything lands on the default branch through the merge queue, which requires
  the `CI result` check (`workflow.md`).
- **Least privilege and bounds.** The workflow has `contents: read`; the `Test results` jobs add
  `checks: write` for the test reports.
  CI cancels a superseded pull request run. Each default-branch push has a per-commit concurrency
  group so a newer commit cannot cancel its pending or running workflow. Every job has a bounded
  timeout. Jobs that use the SDK set it up from `global.json` and log the resolved version.
  Steps run in `pwsh` and check every command's exit code. Job bounds are 5 minutes for
  classification, 30 for lint, 20 for each build/test leg, 10 for the test results of a system and 5 for the aggregate check.
- **Artifacts.** Each build/test leg uploads `artifacts/test-results/**` with `if: always()`, an
  artifact name of its own and seven-day retention. This directory holds the test platform's TRX
  files, TUnit HTML and JSON reports and, on a hang, hang-dump files; all are uploaded. No redaction
  or size-processing step is needed: the uploaded files hold no secret, the workflow sets
  `TUNIT_DISABLE_ARTIFACT_UPLOAD` on every test step to prevent automatic upload without disabling
  report generation, and runs on ephemeral hosted runners. The owned `ASPIRE_HOME`, real profile
  and dashboard data are never beneath this path or uploaded. Test listings stay in the job log.
  Upload failures remain blocking and never turn a failed test green.
- **Test report and badge.** One `Test results` job for each system waits for all legs, refuses when a part is missing, and publishes the TRX files of the system as a check run; a report
  failure fails the job, except on a fork pull request. On a master push only, the job then posts the
  passed, failed and skipped counts of the system to BadgeSmith, signed with the `TESTDATASECRET` secret. The two
  badge steps are the only steps with an unconditional `continue-on-error`; the report tolerates a
  failure only on a fork pull request. A badge never fails or passes CI.
- **Actions.** First-party actions are referenced by major version tag (`actions/checkout@v7`,
  `actions/setup-dotnet@v6`, `actions/upload-artifact@v7`); a major tag is not an immutable SHA pin.
  The test reporter is pinned by commit SHA, and the BadgeSmith action is checked out at the commit
  the live BadgeSmith deployment runs.
- **Dependency review.** The `dependency-review` workflow (Dependency audit, above) runs on every
  pull request with `contents: read`, using `actions/dependency-review-action@v5` without PR comments.
  `CI result` does not cover Dependency Review; the maintainer checks it before queue entry.

The matrix's exact test command is this one. A Windows part adds its `--treenode-filter`, and parts 2 and 3 name the project and not the solution:

```text
dotnet test --solution OpenCode.Mcp.slnx --configuration Release --no-build --report-trx --results-directory artifacts/test-results --minimum-expected-tests 1 --timeout 13m --hangdump --hangdump-timeout 8m --hangdump-type Mini
```

After a failed test step, if the build succeeded and the run was not cancelled, a bounded diagnostic
step runs `dotnet test --solution OpenCode.Mcp.slnx --configuration Release --no-build --list-tests`.
This lists tests without executing them again. Both steps disable TUnit artifact upload.

`CI result` first requires `Changes` to succeed. The check accepts only the passing combinations below.

| Event | Changes result | Code output | Lint result | Build/test result | Packages result | Verdict |
|---|---|---|---|---|---|---|
| `pull_request` | `success` | `true` | `success` | `success` | `success` | Pass |
| Any other | `success` | `true` | `success` | `success` | `skipped` | Pass |
| Any | `success` | `false` | `skipped` | `skipped` | `skipped` | Pass |
| Any other combination | | | | | | Fail |

Review workflow syntax before submission and require hosted parse validation; a local build does
not parse workflow YAML.

A prerequisite that is missing or coverage that is unavailable is a visible blocker, never a silent
skip and never a green support claim.

### Session timeout and hang dump

Every CI test step runs under a 13-minute session timeout and a hang dump:
`--timeout 13m --hangdump --hangdump-timeout 8m --hangdump-type Mini`. The session timeout makes a
hung module fail inside its step instead of at the job timeout. That timeout runs inside the test
host, and a hang that stops the host's own timer stops it too. So each test step also carries
`timeout-minutes: 16`, which the runner enforces from outside the host: a hung step fails within 16
minutes, before the merge queue's check timeout drops the pull request.

A test host with no activity for 8 minutes is taken as hung. Microsoft.Testing.Platform's hang-dump
extension, whose controller is a process of its own, then lists the tests still running, writes a
mini dump of the host into the step's results directory, which the job uploads, and ends the host.
Every test project references the extension: `--hangdump` exits with code 5 in a module without it.
An expired session exits with code 7 and keeps the TRX of the rows that finished, but it doesn't
name the rows still in flight. When a test step fails, the job also writes that step's test listing
to the job log, and the rows in flight are among those listed but not recorded.

## Owned processes

A gate that starts a process owns it. Every process a test, fixture or script starts is ended and
awaited with `Process.WaitForExitAsync`, its readers are joined, and its owned roots are removed
afterwards. The `Process` instance is retained until disposal; the owner ends only processes it
started. A stdio MCP server proves a clean exit by ending
after end of input, an HTTP MCP server by its endpoint refusing connections after stop, and an
AppHost run by the recorded product processes having exited. A missing prerequisite fails fast and
names the missing requirement. `testing-style.md` §6 owns the authoring rules.

## Performance

Performance is a standing concern weighted by artifact. The MCP server's request paths avoid
needless allocation and redundant parsing, copying, buffering, and enumeration. Do not speculate:
a performance claim carries exact before/after evidence measured in one environment, and a
performance change is not disguised as a refactor (`workflow.md`). A benchmark project arrives only
with a performance claim that needs one.

`AllocationTests` records how many bytes four calls allocate: a `wait` that looks at OpenCode once, `delegate`, `result`,
and `reply` to a long change. More than five percent beside the number is red, in both directions, so a saving is recorded
too. When an update of a library or of .NET moves a number, the pull request records the new one and says what it was.
