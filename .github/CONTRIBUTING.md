# Contributing to OpenCode MCP

Open an [issue](https://github.com/opencode-dotnet/opencode-mcp/issues) for a bug, question or idea.
Search existing issues and the [roadmap](../docs/ROADMAP.md) first. Agree on the approach before
starting work beyond a small fix; describe the use case before proposing an API.

## Run from source

You need Git, the .NET SDK that [`global.json`](../global.json) selects, and the .NET 10 runtime, on Windows, Linux or macOS. These commands build only the server and connect it to Claude Code:

```sh
git clone https://github.com/opencode-dotnet/opencode-mcp
cd opencode-mcp
dotnet build src/OpenCode.Mcp -c Release
claude mcp add --scope user opencode -- dotnet "$PWD/src/OpenCode.Mcp/bin/Release/net10.0/OpenCode.Mcp.dll" --transport stdio
```

Go on with [your first task](../README.md#-your-first-task) in the README. Keep the folder, because Claude Code starts the server from it. For another client, the command is `dotnet`, and the arguments are the same.

### A native executable

You can build the native server from source with the .NET SDK that the repository selects. On Windows, install
Visual Studio or its Build Tools with **Desktop development with C++** first. On Linux, install `clang` and the
development files of zlib. On macOS, install the Xcode command-line tools. From the repository root:

```text
dotnet publish src/OpenCode.Mcp/OpenCode.Mcp.csproj -c Release -r <rid> -o <folder>
```

`<rid>` is your own platform, for example `win-x64`, `linux-arm64` or `osx-arm64`; one operating system cannot build for
another. The folder then has the server, `OpenCode.Mcp` or `OpenCode.Mcp.exe`, and the license files. Keep them together.

Launch the server directly with `--transport stdio`, or with
`--transport http --urls http://127.0.0.1:0` for HTTP. For a local MCP client, set the command
to the absolute path of the server and the arguments to `--transport`, `stdio`. The server needs no .NET runtime. The
transports, protocol, token and HTTP restrictions are the same. A local build is not an official release.

### The Docker image

This takes some minutes. The commands of the [container guide](../docs/container.md) then use your own image:

```sh
docker build -t ghcr.io/opencode-dotnet/opencode-mcp -f packaging/container/Dockerfile .
```

## Develop

One start brings an OpenCode of its own, this server and the [MCP Inspector](https://github.com/modelcontextprotocol/inspector). A scripted model answers, so you need no account:

```text
npm ci --prefix tools/opencode --ignore-scripts
dotnet run --project src/OpenCode.Mcp.AppHost
```

1. Open the link to the dashboard that the start prints, and there the address of `inspector`. It has this server twice, over HTTP and over stdio. Press "Connect" at one of them.
2. Call `delegate` with the directory `.dev/project` of this repository, as an absolute path, and the prompt `SAY hello`. The model does what the prompt says: `CALL write {"path":"a.txt","content":"x"};;SAY done` writes a file.
   [`ScriptedModel`](../tests/OpenCode.Mcp.Tests/Delegation/Support/ScriptedModel.cs) names the other steps.
3. "Traces" in the dashboard shows what happened, down to the Git commands of OpenCode.
4. After a change in the code, choose "Rebuild" at `mcp`. "Restart" keeps the old code.

- **Your own OpenCode is not touched.** This one has its home in `.dev/`, which Git ignores, reads no configuration from the folders above it, and gets no key from your shell. The token and the password for the Inspector are there too, in plain text. Delete the folder to begin anew.
- **For another client,** the address is `http://127.0.0.1:5180/mcp`, and the dashboard shows the token at `mcp-http-token`. Both stay the same after a restart.
- **No certificate is made or trusted.** Everything runs over `http` on this machine. The first build loads about 170 MB of Aspire into `~/.aspire`, or into `ASPIRE_HOME`. With `ASPIRE_CLI_TELEMETRY_OPTOUT=true` its build step keeps no telemetry.
- **The Inspector needs Node.js** 22.23.4, 24.22.1 or 26.12.1, or a later one of these lines. Without it the rest still runs.
- **Only the server:** `dotnet run --project src/OpenCode.Mcp.AppHost -- --OpenCode false`.
- **One start at a time.** The ports are fixed, so a second one fails.

[Hosting and packaging](../docs/architecture/hosting-and-packaging.md#aspire-apphost-and-servicedefaults) has the details. Coding agents can use `dotnet tool run aspire start`, as in the
[quality gates](../docs/engineering/quality-gates.md#focused-apphost-checks). Keep dashboard stores and login URLs private.

### Build and check

Run every build and test command for the whole solution with an owned `ASPIRE_HOME`, for example the folder
`opencode-mcp-aspire-home` under your system temp folder, and keep it until the tests finish. Without it, the
build of the AppHost installs the Aspire bundle into the shared `.aspire` folder of your home.

```text
dotnet build OpenCode.Mcp.slnx --configuration Release
```

[`AGENTS.md`](../AGENTS.md) routes each kind of work to its canon, for people and coding agents, and
[`GLOSSARY.md`](../GLOSSARY.md) defines the terms. Prove every behavior change and keep affected documentation
current in the same change. The [testing style](../docs/engineering/testing-style.md) says when the proof stays as a
test, and defines test placement, real-process ownership and cleanup; the
[coding style](../docs/engineering/coding-style.md) defines implementation shape.

A native publish on Windows has [extra prerequisites](../docs/architecture/hosting-and-packaging.md) and is not part
of the local check. CI checks managed Release builds and all test modules on Windows, Linux and macOS; these checks
do not prove native or package support. [Quality gates](../docs/engineering/quality-gates.md#continuous-integration)
own the CI contract, and the roadmap records hosted verification and protection status.

### The protocol on standard input and output

Launch the built assembly directly, not through `dotnet run`, so build output cannot enter the
protocol stream:

```text
dotnet ./src/OpenCode.Mcp/bin/Release/net10.0/OpenCode.Mcp.dll --transport stdio
```

Configure a local MCP client's command as `dotnet` and its arguments as the absolute path to that
`OpenCode.Mcp.dll`, followed by `--transport` and `stdio`. Standard input and output belong to the
client; diagnostic logs go to standard error. Omitting `--transport` also selects stdio.
Standard output contains protocol messages only: no banner, log line, or prompt. When the client
closes standard input, the stdio session ends, the host shuts down, and the process exits with
code 0. No extra shutdown request is required.

A client of MCP revision `2026-07-28` discovers with `server/discover`; one of an older revision starts with
`initialize`. Then list the tools and call `bootstrap_ping` with no arguments. Its result is exactly `pong opencode-mcp <version>`, where
`<version>` is the product assembly's informational version without source metadata. This verifies
connectivity only; it does not contact OpenCode or a model provider.

### The address over HTTP

With `--urls http://127.0.0.1:0` the system chooses a free port. The line `Now listening on:` on standard error names
it. `/health` and `/alive` exist only with `--environment Development`, and need no token there.

## Submit a pull request

1. Work on a feature branch and keep the change focused on its issue.
2. Run the [local check](../docs/engineering/quality-gates.md#completion-gate) before opening the
   pull request, unless the change is limited to Markdown and `LICENSE`. The full gate runs in CI;
   run it locally only when requested or reproducing a CI failure.
3. Apply the [slop-review rubric](../docs/engineering/slop-review.md). Do not weaken tests, retry
   failures or hide warnings to get green checks. List any suppression changes explicitly.
4. Use [Conventional Commits](https://www.conventionalcommits.org/) and fill in the
   [pull request template](PULL_REQUEST_TEMPLATE.md). Neither commits nor pull request bodies carry
   AI-attribution trailers, co-author lines or session links.
5. Address review feedback and report the checks you actually ran, with SDK, OS and test counts.
   Managed, AppHost, native and package evidence are separate claims.

The [workflow policy](../docs/engineering/workflow.md#commits-and-ci) owns approval, the merge queue
and what completes delivery; the maintainer also checks
[Dependency Review](../docs/engineering/quality-gates.md#dependency-audit) before queue entry. The
roadmap records whether the workflow, queue and branch protection are active.

## Report a bug

Use the [bug report form](https://github.com/opencode-dotnet/opencode-mcp/issues/new?template=bug_report.yml).
Include a minimal reproduction, expected and actual behavior, source commit or product version,
launch route, transport, MCP client and protocol versions, and environment details. Redact secrets
and private content from configuration, errors and logs; never attach a profile, Aspire dashboard
store, token or certificate. Reporters do not need to run the contributor test suite.

## License

By submitting a contribution, you license it under the project's [MIT License](../LICENSE).
There is no separate CLA.
