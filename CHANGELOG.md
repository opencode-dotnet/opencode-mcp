# Changelog

## [Unreleased]

## [0.1.0-preview.5] - 2027-01-02

### Security

- **`--session-policy cautious` and `isolation` could be passed by a script of OpenCode's model.** It could change files and run commands without asking you under `cautious`, and change files in your own directory from a worktree. This concerns `0.1.0-preview.4`: we saw it with a build of our own, and have not tried the published version. `cautious` now blocks OpenCode's API for scripts and also asks before OpenCode opens a web page. A worktree now blocks that API too; it keeps work apart, and is no wall. `read_only` and `--session-policy read-only` are not affected.

### Added

- Your agent can choose OpenCode's model when you name none. `catalog` shows the price of each model, what it can read, and when it cannot use tools. The report names the model that worked.
- The install script works on Alpine Linux; before, it refused. The release has an archive for it too, for x64 and Arm64: `linux-musl-x64` and `linux-musl-arm64`.
- The install script for Linux and macOS downloads with `wget` when there is no `curl`, as on a plain Alpine.

### Fixed

- The server no longer starts with an option that it does not know, and ends with exit code 2 instead. Before, `--session-polcy read-only` started it without the limit, and nobody was told. If your client no longer starts the server, the message names the option: correct it, or remove it, because it never did anything.
- In the container, OpenCode no longer sees all text files of a project from Windows as changed. Before, a commit there could take the line endings of files along that nobody had touched.
- When OpenCode restarts in the container or at the address of `--opencode-url`, a call waits up to five seconds for it. Before, it failed at once and told the user to check the address and the password, although both were right.

## [0.1.0-preview.4] - 2026-12-27

The first preview that gives work to OpenCode. Until now the server could only check the connection.

### Changed

- **Local HTTP now needs a token.** With `--transport http` the server no longer starts until it has one. Add it at both ends; `<token>` is a random value that you choose:
  - for the server, an environment variable: `OPENCODE_MCP_HTTP_TOKEN=<token>`
  - for the client, a header: `Authorization: Bearer <token>`

  Without the variable the server says the same and exits with code 2. A request without the token gets HTTP 401. The Aspire AppHost makes a token by itself. Standard input and output work as before.
- The install scripts are smaller. An upgrade or a removal replaces or deletes the private folder of the installation as a whole, also a file that you changed or put there; before, they refused. A run that was stopped halfway needs only a second run, on every system.
- The install scripts change PATH as the last step. If that fails, the server stays installed and the script says so; before, the installation was undone.
- On Windows, the install script waits up to 10 seconds for a file in use, before 30. It needs that time also to refuse an upgrade or a removal while the server runs, and then says that the server is in use; before, it refused at once.
- Each native package has the license files of .NET and of every library that brings one, and `OpenCodeDotNet.Mcp.any` those of the libraries, in `licenses/`, one folder for each package. `THIRD-PARTY-NOTICES.md` still names all of them.
- The packages no longer name `System.IO.Hashing` or carry its license file. The server does not contain it.
- The MCP C# SDK is updated from 2.3.1 to 2.5.0. The server now brings the .NET 11 versions of the `Microsoft.Extensions` abstractions; it still runs on .NET 10.
- OpenTelemetry is updated from 1.17.0 to 1.22.0. If you configure telemetry, you can notice this:
  - `OTEL_EVENT_ATTRIBUTE_COUNT_LIMIT` and `OTEL_LINK_ATTRIBUTE_COUNT_LIMIT` fall back to `OTEL_ATTRIBUTE_COUNT_LIMIT` when they are not set, no longer to `OTEL_SPAN_ATTRIBUTE_COUNT_LIMIT`. `OTEL_ATTRIBUTE_VALUE_LENGTH_LIMIT` now also cuts byte arrays.
  - The exporter no longer logs its own HTTP requests at the information level.
  - A 5xx answer without an exception has `error.type` in traces and metrics.
  - `url.query` in a trace no longer starts with `?`.
  - The exporter no longer keeps cookies that your collector sets.
- `Microsoft.Extensions.Http.Resilience` and `Microsoft.Extensions.ServiceDiscovery` are updated from 10.10.0 to 11.1.0, and Polly from 8.4.2 to 8.7.0. With them comes one new library, `Microsoft.Extensions.Compliance.Redaction`.
- Aspire is updated from 13.6.5 to 17.0.2. It is a development and test dependency; the server and its packages do not contain it.
- Requests of the server to this machine no longer go through a proxy that you have configured, for example to a local telemetry collector.

### Added

- **`delegate` gives a task to OpenCode and returns its answer,** `wait` goes on waiting for a longer one, `result` shows how far it is, and `cancel` stops it with its subagents and background jobs. The task counts as finished only when its subagents and background jobs have ended too. The server uses the background service of the user, or starts an OpenCode of its own, which ends with the server. All of it works over standard input and output and over local HTTP.
- `delegate` continues a session with `session_id`, takes an `agent` and a `model`, and starts a session that can only read with `read_only`. `catalog` lists the agents and models of a directory.
- `when_busy` says what happens to a follow-up while a turn is running: it waits for the end (`queue`, the default), joins the turn (`steer`), or stops it first (`restart`).
- `result`, `sessions` and `catalog` end with `[opencode_slow]` when OpenCode has not answered within 50 seconds.
- `sessions` finds OpenCode sessions by title or directory: those that `delegate` has started, or with `all` also your own. Archived sessions and subagents are left out.
- When the client stops waiting before `delegate` answers, the same call within ten minutes returns the session that was started, as long as this server runs. Only `wait_seconds` may differ. Over HTTP the first repeated call starts nothing and names that session, because another window can have the same task. There it also works after a restart of the server.
- Over HTTP the server keeps nothing between two requests. A waiting call goes on after a restart, or at another copy of the server with the same token and the same OpenCode.
- `delegate` runs your own OpenCode commands with `command`. With `goal` OpenCode goes on until it finds the goal met or pauses it. `catalog` lists the commands.
- `--public-url` or `OPENCODE_MCP_PUBLIC_URL` opens the HTTP server for clients on other machines, behind a program that ends the encryption. It takes only an `https://` address, and the token then needs at least 32 characters.
- **A Docker image with this server, OpenCode and Git in it,** for which one `docker run` is enough. An Aspire file starts it with the OpenCode logins of your machine. [The guide](docs/container.md) has the commands.
- `--opencode-url` or `OPENCODE_MCP_URL` names the OpenCode to use, for example in a container or on another machine. Its password goes into `OPENCODE_MCP_PASSWORD`.
- With `isolation: "worktree"` a task works in a Git worktree of its own, so that several tasks can work in one repository at the same time.
- The report has the changed files, the cost with the subagents, and the rest of a long answer. `result` goes back to earlier turns.
- You answer OpenCode's permission requests and questions in dialogs of your MCP client, also those of an MCP server that OpenCode uses. For a file, the dialog shows the beginning of the change. Where a client cannot show dialogs they are refused, OpenCode goes on without, and the report says what was refused. With `--interaction-mode auto` nobody is asked: what you have not forbidden is allowed once, and questions are cancelled.
- With `--interaction-mode orchestrator` your agent answers OpenCode's permission requests and questions, with the tool `reply`, which then waits for the next result, for at most `wait_seconds`. It can allow an action once, but never save an "Always". In sessions that you have started yourself you answer.
- With `--interaction-mode ask-user-or-orchestrator` you answer where your client shows dialogs, and your agent elsewhere. `--permission-mode` and `--question-mode` set the two kinds one by one.
- With `--session-policy cautious` OpenCode asks before it runs a shell command or changes a file, unless you have allowed that with "Always". You answer, or your agent in the mode `orchestrator`. With `read-only` every task can only read, search and ask. Your agent cannot loosen it.
- `OpenCodeDotNet.Mcp.any`, a package that runs on the .NET 10 runtime. The SDK selects it on a machine without a native package.
- Native packages for Alpine Linux, `OpenCodeDotNet.Mcp.linux-musl-x64` and `OpenCodeDotNet.Mcp.linux-musl-arm64`. The SDK selects them there. Before, it installed the package for other Linux systems, and the command did not start.
- The server also answers clients that start with the older MCP handshake, `initialize`, such as Zed. Before, it refused them. Over local HTTP they get no dialogs.

### Fixed

- With telemetry over `http/protobuf`, the last logs before the server stops arrive too. Before, they were lost.

### Security

- The Aspire AppHost now takes `YamlDotNet` 18.1.2 instead of the 18.1.0 that Aspire brings, which fixes [GHSA-r5w3-c3gf-w53h](https://github.com/advisories/GHSA-r5w3-c3gf-w53h) (high). It is a development and test dependency of the AppHost; the server and its packages do not contain it.

## [0.1.0-preview.3] - 2026-11-21

### Fixed

- Windows installation recovers uninstalls interrupted after moving aside the payload, part-way through deleting it, or after deleting it but before removing its records, and removes verified leftover staging, previous, temporary and rolled-back removing directories on the next run.
- Windows installation stops at extraction of a corrupt release archive with the staging failure diagnostic instead of printing raw extraction errors.
- Under Windows PowerShell 5.1, a file that the installer cannot read for its SHA-256 check stops the run at that read with the installer's failure diagnostic instead of printing raw read errors.
- A Windows PATH update that fails before changing the registry now reports only that failure, not a cleanup failure as well.
- Windows installation checks platform support and prerequisites before resolving installation and asset paths.
- Windows install rollback and cleanup get a fresh sharing-violation retry budget, and command access checks detect a command that starts during the check.

## [0.1.0-preview.2] - 2026-11-15

### Security

- The Aspire AppHost SDK, `Aspire.Hosting.Testing` and the Aspire CLI move from 13.6.4 to 13.6.5, which fixes [GHSA-f7vh-h5g3-7jrh](https://github.com/advisories/GHSA-f7vh-h5g3-7jrh) (CVE-2026-120006, high: `Aspire.Hosting` and `Aspire.Hosting.AppHost`) and [GHSA-4g86-54fm-h9h8](https://github.com/advisories/GHSA-4g86-54fm-h9h8) (CVE-2026-118740, critical: `Aspire.Dashboard.Sdk.*`). They are development and test dependencies of the AppHost; the server and its packages do not contain them.

### Added

- Install scripts for Windows (PowerShell) and for Linux and macOS (POSIX shell) that verify the release archive before installing, and uninstall only what they installed.
- Release assets: one native archive per runtime, both install scripts, and a `SHA256SUMS` file, all from the verified candidate build.
- A manual release workflow that promotes one verified candidate, unchanged, to GitHub Packages, NuGet.org and a GitHub Release, and a channel verification that installs the published bytes on every supported runtime.
- Local NuGet MCP tool packages for Windows, Linux and macOS on x64 and Arm64, built from verified native payloads.
- A complete local package feed with MCP metadata and payload-integrity inspection.
- Isolated local-feed acquisition through `dotnet dnx` and an owned tool-path installation, with packaged stdio and HTTP startup checks for every supported native RID.
