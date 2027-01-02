# Server and Transports Architecture

Date: 2026-12-22

Canonical current rules for transport-mode selection, host composition, the MCP protocol
revision, local HTTP exposure, and the MCP tool surface. Projects, Aspire, Native AOT, and
packaging live in `hosting-and-packaging.md`. This document states the decided contract; which
parts are implemented is operational state in `../ROADMAP.md`, and for each product tool in
`tool-surface.md`.

## Mode selection

One executable, `opencode-mcp`, runs in exactly one transport mode, and it selects that mode from
its command-line arguments before it composes any host.

- `--transport stdio` runs the MCP server over standard input and output. It is the default: with
  no selector the server runs in stdio mode, so a package launch never opens an HTTP listener by
  accident.
- `--transport http` runs the MCP server as a local Streamable HTTP endpoint. The AppHost selects
  this mode (`hosting-and-packaging.md`). It needs a token in `OPENCODE_MCP_HTTP_TOKEN`. Stdio does not read that
  variable.

The selector is the token `--transport` followed by exactly one value, `stdio` or `http`, both
matched ordinally. The selector refuses an unknown value (including a different casing such as
`HTTP`), a missing value, a repeated selector even when the values agree, and the
`--transport=<value>` spelling, rather than forwarding an invalid mode into generic-host
configuration. Every other argument passes to the host unchanged, as a read-only snapshot with the
transport pair removed.

A refused selection, and HTTP without a usable token, fail before any listener starts or any protocol input is read: the
process writes one line that says what to change to standard error, writes nothing to standard output, and exits with
code 2. That line names the variable and never repeats its value. Both are stateless policies (`TransportSelector`,
`HttpAuthorizationPolicy`), static classes that are not registered in the container (`../engineering/coding-style.md`).

## Host composition

Both modes use the same production composition: one wiring owner, `McpApp.Configure`, configures logging,
the standard ServiceDefaults, the server identity, the MCP server, and its tools for either mode.
Overrides apply after the production registrations, so a test exercises the actual root and
replaces only a real seam. A test-only delegate or in-memory server is no substitute for the
production registration, endpoint, and executable.

Both hosts use `AppContext.BaseDirectory` as their content root, never the launch directory, so an
MCP client's project `appsettings.json` cannot configure our listeners or redirect telemetry. The
product ships no `appsettings.json`; configuration comes only from environment variables and
command-line arguments. As an argument the host takes `--urls`, `--environment`, every name with `:`, such as `--Logging:LogLevel:Default`,
and every name with `_` in capitals, such as `--OTEL_EXPORTER_OTLP_ENDPOINT`. Any other name is refused, because a mistyped limit would start the server without it.

The entry point hands `Console.Error` to `McpApp.CreateApplication`, which constructs the launcher
directly from `McpHostFactory` (carrying the optional host override), the error writer and the reader of environment
variables. There is no launcher container. `McpApplication.RunAsync` checks the selector and the token before it calls
`IMcpHostFactory.Create`; its catch covers only these two checks, not factory creation or host execution.
Those failures propagate. The generic-host `RunAsync` extension owns shutdown and host disposal,
awaiting asynchronous disposal where supported; the launcher returns zero after it completes.

- **Proxy.** `Program.cs` sets `LocalBypassProxy` as .NET's default proxy before any client exists: requests to this machine
  go direct, all others to the user's proxy. OpenCode's program does the same through `NO_PROXY`; the SDK leaves it to the program.
- **Logging.** The composition clears the default logging providers, adds the console provider with
  every level written to standard error, and only then adds the standard ServiceDefaults, so the
  clearing does not remove the OpenTelemetry provider. Neither mode writes a banner or a console
  exporter's output to standard output.
- **Identity.** The singleton `ProductIdentity` supplies the name `opencode-mcp` and the product
  assembly's informational version to the MCP server, with only an optional `+` source suffix
  removed and the prerelease portion preserved; a missing informational version fails explicitly.
- **Stdio mode** uses the generic host. It has no Kestrel listener and no web server registration.
  `McpHostFactory.Create` uses `Host.CreateApplicationBuilder` with the remaining arguments and
  calls the shared composition without applying HTTP endpoint policy.
  The MCP client owns standard input and output; standard output carries MCP protocol messages only
  (no banner, log line, or prompt). When the stdio session ends at end of input, the MCP C# SDK's
  hosted service stops the host and the process exits with code 0; there is no home-grown shutdown
  handshake.
- **HTTP mode** uses the slim web host (`WebApplication.CreateSlimBuilder`), which keeps the host
  compatible with Native AOT. It maps the stateless Streamable HTTP transport at `/mcp`; a response
  carries no session identifier.
- **Lifetime.** The generic host's lifetime owns Ctrl+C and SIGTERM for the server run in both
  modes; mode selection runs before any host exists.

## Local HTTP exposure

The HTTP mode is for the machine on which it runs. Other machines should reach it only through a program in front that ends the encryption, when the user has named the public address.

- **Loopback only.** The endpoint policy (`HttpEndpointPolicy`, a stateless static class) resolves
  the listening URL before Kestrel starts. The default is `http://127.0.0.1:0`, a dynamic loopback
  port. Numeric IPv4/IPv6 loopbacks retain their ports, and `localhost` is normalized to
  `127.0.0.1`. Semicolon-separated URL entries are validated in order; explicit blanks are refused.
  A wildcard or non-loopback host, HTTPS, user information, a non-root path, query, fragment, or
  malformed URL is refused. A `Kestrel:Endpoints` section with a value or descendants is refused
  before URL resolution, even when its endpoints are loopback. The boundary is enforced at startup;
  the factory configures Kestrel endpoint configuration with `reloadOnChange: false`.
  **In a container** `http://0.0.0.0:<port>` is accepted too, because a server that listens only on the loopback address of its container cannot be reached from outside. The token must be long there: other containers on the same network, and with Docker's `--network host` every machine that reaches this one, can try to guess it. The server cannot see for whom the port is published, and it does not encrypt. So the guide publishes it for the own machine only. `DOTNET_RUNNING_IN_CONTAINER`, which every .NET image sets, says that it is one.
  OpenCode then has other paths than the client. `OPENCODE_MCP_PROJECTS` names the folder of the user's machine that is `/projects` there, and the server tells the calling agent to translate.
- **Public address** (`PublicAddressPolicy`). `--public-url` or `OPENCODE_MCP_PUBLIC_URL` names it, only with `https://` and without a path. Its host and its origin are accepted beside the local ones, and a line on standard error says that the server is open and what its token allows. With it, and always in a container, the token needs at least 32 characters.
- **Host filtering.** Requests are accepted only for the hosts `localhost`, `127.0.0.1`, and
  `[::1]`, and for that of the public address. The slim host's Host-filtering startup filter applies that allow-list, with
  `AllowEmptyHosts=false`; an untrusted or absent Host receives HTTP 400.
- **Origin-header validation.** The MCP transport specification requires a Streamable HTTP server
  to validate the `Origin` header; host filtering and the absence of a permissive CORS policy do
  not do that. A request with an untrusted `Origin` and an otherwise valid loopback `Host` is
  rejected by product middleware in `McpHostFactory`, before the MCP handler reads the body. Neither
  the MCP C# SDK's handler nor ASP.NET Core Host filtering supplies this Origin check. The pure
  `HttpEndpointPolicy.IsAllowedOrigin` decision accepts missing Origin for non-browser clients.
  A present Origin must be an absolute HTTP/HTTPS origin with exactly `localhost`, `127.0.0.1`, or
  `[::1]` as host, at any valid port, or exactly the public address; a local one need not share the listener's port or scheme. Empty, opaque
  `null`, list-valued, wildcard, remote, deceptive-suffix, malformed, credential-bearing, and
  non-origin URI values are refused with an empty HTTP 403. The check covers every request,
  including MCP path variants and the Development health endpoints.
  Accepting an Origin or its absence is not authentication.
- **Token.** After the Host and Origin checks, every request needs the header `Authorization: Bearer <token>` with the
  value of `OPENCODE_MCP_HTTP_TOKEN`, on every path and with every method. Without it the answer is an empty HTTP 401
  with `WWW-Authenticate: Bearer`, and with a wrong token `Bearer error="invalid_token"`, before the MCP handler reads
  the body. The server keeps only the SHA-256 digest of the token, compares in constant time, and never logs or traces
  the value. The only exceptions are the exact paths `/health` and `/alive` in Development.
  This is not the authorization of the MCP specification, which is OAuth with an authorization server and optional;
  the server does not claim it (`../adr/0001-local-http-authentication.md`).
- **No CORS.** The server registers no CORS policy and sends no permissive CORS header.
- **Health endpoints.** `/health` and `/alive` come from the standard ServiceDefaults and exist only
  in the Development environment; outside it they are absent.

## Protocol

The MCP server is built for MCP revision `2026-07-28`, through the MCP C# SDK.

- A client uses modern discovery (`server/discover`), `tools/list`, and `tools/call`. This revision
  has no `initialize` handshake. An ordinary response carries `resultType` `complete`.
- **Older clients on stdio.** The MCP C# SDK also answers a client that starts with `initialize`, in the revisions
  `2024-11-05` to `2025-11-25`. The product has no code for it, and such a client gets only what the SDK gives it. This
  stays as long as it takes no feature away from `2026-07-28` and needs no code; the day it does, it goes. A connection
  with the older handshake never counts as proof of the modern protocol.
- **Older clients on HTTP** get the same without a session, because the server keeps none. So they count as clients without dialogs, get no state, and their request lasts as long as the call. If this ever needs a change for `2026-07-28`, it goes.
- Discovery is optional in the specification. This product's test contract requires it, and
  requires discovery to report the server identity, version, and capabilities.
- Out of scope: legacy SSE, stateful compatibility sessions, the Apps and Tasks extensions,
  sampling, roots, subscriptions, and OAuth.
- Protocol JSON uses the MCP C# SDK's generated serialization metadata. A product type that crosses
  the protocol later brings its own source-generated metadata through the effective serializer
  options; there is no reflection fallback.

## MCP tools

- Each tool type is registered by its type through `WithTools<T>()`, never by assembly scanning.
  Generic registration roots the type's members for trimming; it does not make the tool
  reflection-free.
- A tool type is a sealed instance class, even when it touches no state: the MCP C# SDK constructs
  tool types through dependency injection per invocation, and later tools take collaborators.
  `BootstrapTools.Ping` returns `pong` with the server name and version. It is an instance method
  because the MCP C# SDK constructs tools through DI and the tool takes `ProductIdentity`.
- Every tool carries a meaningful description and accurate annotations (read-only, idempotent,
  destructive, open-world).

### Connectivity probe

`bootstrap_ping` (`BootstrapTools.Ping`) is the connectivity probe: it takes no input and returns
the text `pong` followed by the server name and version (`pong {name} {version}`). It is read-only,
idempotent, non-destructive, and closed-world, reads no secret,
and does no outside-world work. It is a supported diagnostic that stays when OpenCode-backed tools
arrive, not scaffolding. It proves connectivity between an MCP client and the MCP server only: it
does not call the OpenCode .NET SDK, an OpenCode server process, or a model provider, and it is not
a health check of any of them.

### OpenCode-backed tools

An MCP tool that operates on OpenCode consumes the published OpenCode .NET SDK package, never that
SDK's source or internals. The code is in `src/OpenCode.Mcp/Delegation/`. Both transports offer the same tools.

- **One connection for all calls** (`OpenCodeConnection`). The first call finds the background service of the user, or starts
  an OpenCode of its own, within 25 seconds. A found one is never stopped; an own one ends with this server. An own one is replaced only
  when its process has ended, because other tasks can work in it. After a failed request the server tries once more. When OpenCode
  has ended, it connects again and goes on; the background service gets five seconds to come back
  before an own OpenCode starts, which would not see the turns of the service. An OpenCode that this server
  starts does not get `OPENCODE_MCP_HTTP_TOKEN`, because its model could read the token and call this server.
- **An OpenCode that the user has named** (`OpenCodeAddressPolicy`). `--opencode-url` wins over `OPENCODE_MCP_URL`, and the password comes only from `OPENCODE_MCP_PASSWORD`, so that it stands in no list of processes. A wrong value stops the start with exit code 2 and is never repeated.
  `http` works only for this machine, decided by the letters of the address and not by a lookup. Only that OpenCode is used. When it answers 503 because it is not ready yet, or is away after it has worked, it gets the same
  five seconds to come back. Then the call fails, and the next one tries it again. The error names the address and the password only when nobody answers or OpenCode refuses them.
- **A call over HTTP goes on in another request** (`CallTurn`, `CallStates`). Many clients end a request after 60 seconds. So the server answers after 50 seconds, or when a tool shows a dialog, with `InputRequiredResult`, and the client comes back by itself. The
  server keeps nothing in between: `requestState` says where the call stands, and OpenCode holds the work and the open requests. So any server with the same token and the same OpenCode can go on, also after a restart. A server that stops sends its clients away at once.
  - The state is signed (HMAC-SHA256). The key comes from `OPENCODE_MCP_HTTP_TOKEN` and `OPENCODE_MCP_PASSWORD`, so all copies have it. The client knows only the first, and a slow derivation (PBKDF2) keeps it from guessing the second; without a password of OpenCode it could sign a state itself, but it is also the one that shows the dialogs. It works only for the same tool with the same inputs, for two minutes, or for an hour with an open dialog. Everything else gets `[call_expired]` before OpenCode is asked. It holds nothing that this client does not get anyway.
  - It says which request of OpenCode a dialog was about. The server reads that request again and offers only what OpenCode offers. Without an answer the same dialog comes again.
  - The IDs of the session and the prompt are chosen before the first of them is sent. Whoever repeats a start looks first whether the prompt has arrived. As long as the first server can still be at it, for at most three more requests, nobody starts again. A server that stops finishes a start first, as long as its host waits: 30 seconds by default, and 10 with `docker stop`. One that is killed while OpenCode makes a worktree leaves that behind, unused.
  - OpenCode has no ID for a command and stops it when the connection breaks. So the request that starts one lasts as long as its shell parts, and nobody repeats it.
  - Clients end a call after the tenth time, so after the seventh dialog or the eighth request a tool returns `running`.
- **A repeated task over HTTP** (`LostCalls`). Over stdio each client has its own server, so the same call after one that was given up gets its session. Over HTTP nothing says which client calls. The first such call fails with `[repeated_call]` and names the
  session, and the next one is a new task. This memory belongs to one server. So each session also carries the name of its server and a fingerprint of the inputs in our mark, and after a restart or at
  another copy the first repeat within ten minutes finds it there. Four cases are left, and there the work can be done twice: the first server is still making the session; the call was a follow-up in an existing session;
  it was a command that works in a subagent, because OpenCode does not touch the session itself until that reports; or more than 50 other sessions have worked since.
- **When the work has ended** (`SessionWork`). A turn can end while its subagents and background jobs still work, so the state is read, in
  this order: the jobs of the session and its descendants until their report is in an inbox, except persistent shells; the inboxes; the active
  sessions, each followed up through its parents. **Only two looks in a row that find nothing are an end,** because a turn can start a job and
  end between two reads of one look. A message in an inbox that starts no turn counts for two seconds.
- **When to look again** (`SessionEvents`). A `delegate` or `wait` listens to OpenCode's events until it returns, and all of them share one stream. An event decides nothing. It only says that something about the task has changed: a turn has ended, OpenCode asks, a
  subagent or a background job. Then the server looks as described above. When the connection breaks it looks at once, and otherwise after a growing pause of at most thirty seconds, because an event can get lost. **So an event that OpenCode renames makes `wait` slow and not
  wrong,** and `Wait_Should_Look_When_OpenCode_Announces_A_Change` fails then. `cancel` looks every half second and does not listen.
- **Dead jobs.** After a crash OpenCode lists its old jobs as running for ever
  ([#56313](https://github.com/anomalyco/opencode/issues/56313), [#56804](https://github.com/anomalyco/opencode/issues/56804); look at
  both with each new OpenCode version). A shell that runs is in the list of shells, and a subagent that runs is active. A
  job without that sign for 15 seconds does not count, and `notes` names it. Code mode, images and videos give no sign,
  so they always count.
- **Who answers OpenCode** (`OpenRequests`, `UserDialog`). The user sets `--interaction-mode ask-user`, the default, `orchestrator`, `ask-user-or-orchestrator` or `auto`. `--permission-mode` and `--question-mode` take the same values and win for their kind. None is
  ever an input of a tool. A wrong value ends the start like a wrong transport. `result` and `cancel` answer nothing.
  - **`ask-user`:** `delegate` and `wait` ask in a dialog of the MCP client (`ElicitAsync`), one after the other. The call waits as long as the dialog is open, also longer than
    `wait_seconds`. Only "accept" together with an offered decision allows something. A closed dialog, or a client without dialogs, refuses with a message in a session that `delegate`
    has started. In a session of the user, also a copy that the user has made of one of ours, it sends nothing, because `claude -p` closes each dialog by itself. When the client gives up on the call, nothing is sent, and
    the next `wait` asks again.
  - **`ask-user-or-orchestrator`:** as `ask-user` where the client says that it can show dialogs, and as `orchestrator` elsewhere. A dialog that is closed or fails is a no, as in OpenCode's own editor connection, and the
    calling agent is not asked then. It also gets a question of the task that is too long for a dialog. OpenCode's
    editor connection cancels such a question; we differ, because the calling agent can still answer it and the question would be lost. A question with hidden fields, or with fields that depend on others, is cancelled in every mode.
  - **`auto`:** as OpenCode's own `run --auto`, in sessions that `delegate` has started: `once` for each request, a refusal for one that is marked as `required`. `notes` names each.
    One difference: OpenCode ends its run at a question that is not from its question tool. Here the question is cancelled with a message and the task goes on, because the calling
    agent can do something with a finished task and the note.
  - **`orchestrator`:** `delegate` and `wait` return `input_required` with `requests`, and `reply` (`AgentReply`) looks at the session again, sends one answer, and then waits as `wait` does. When the connection breaks, the answer is not sent again, and the result shows a request that is still open. The tool is in the list only in this mode. The fields of a question are the
    schema that a dialog would show. A permission request shows OpenCode's names, and below them the change of a file or the inputs of the
    tool call that asks (`AgentRequest`), at most 12,000 characters. **`once` is refused when the agent has not seen the whole request.** What a command or a page does afterwards is not part of it, as for a person at a dialog. A script is such a case, because OpenCode shortens
    the inputs of its calls.
    A result has as many requests as fit into 24,000 characters. What is `required`, a question that no dialog can show, and all in a session of the user's own never go to the agent. `once` needs a session with the user's policy, and for a subagent also the rules
    of its own agent, because OpenCode puts the rules of the session after them.
  - **Text from OpenCode's model in a dialog** (`DialogText`) is one line for each part, below our own words. Line breaks and characters that nobody can see become visible, and a cut says how much
    is missing. "Always" is offered only when the dialog can show in full what OpenCode would save.
  - **A question** that has too many fields, a field that depends on another, or one that is worded like a secret is cancelled with a note.
  - **A question of an MCP server that OpenCode uses** belongs to a directory in OpenCode and not to a session. It is shown only while a session of the task is calling a tool of that server. A
    script tells its open calls; one in the background does not, so it counts for every server, except with `orchestrator` (only behind OpenCode's switch `full_codemode`, which is off). When other work calls the same server
    in the same directory at that moment, nothing tells the two apart.
- **A session that can only read** (`TaskStart`). Its permission rules deny everything and then allow `read`, `glob`, `grep` and `question`. OpenCode enforces
  them: the rules of the session come after those of the agent, the last match wins, and a denied tool is not offered to its model. So there is no
  shell, no code tool and no subagent. The rules of the agent also hold what the user has forbidden. So what they say about these four actions is said again
  after the "deny", and before each follow-up when it has changed. Such a session keeps its agent. Rules hold for the agent, not for plugins and MCP servers, which start with the directory.
  A denied `read` of a file does not cover `grep`: OpenCode checks there only the text that it searches for, so its lines can still show.
- **The user's own policy** (`--session-policy`, `TaskStart`). `read-only` gives each new session the rules above. `cautious` asks for `shell`, `edit` and `webfetch`, says the denials of the agent again, and denies the tools
  that let something else work or write files without a question (`opencode_session_prompt`, `opencode_worktree_create`, `automation_create`, `automation_update`, `automation_resume`, `opencode_api`). It does not start together with `auto`. A follow-up needs a session that `delegate` has started with the policy
  or stricter; we never change the rules of the user's own. A subagent gets the rules of the session after those of its own agent, so under `cautious` a denial of its agent becomes a question.
- **A follow-up** is queued behind a running turn, because a prompt that joins the turn would share one answer with it. `when_busy` changes that: `steer` joins the turn, and `restart`
  interrupts it and sends the prompt as OpenCode's `steer`, so that it runs before the prompts that wait. Another agent or model is refused with `steer`, and with `restart` only when a prompt waits. A name of an agent or a model is
  compared with OpenCode's lists first, because OpenCode takes an unknown one and only the turn fails. They change only while the session is idle: OpenCode would use them for the
  running turn at once. A directory that is
  loading lists only a part, so the server waits until its plugins are active, at most five seconds.
- **A worktree of its own** (`TaskWorktree`). OpenCode makes it from the last commit, and the task works in the same folder of it. Our mark keeps the directory that the caller has named: a follow-up may repeat it, and `sessions` finds it.
  A worktree has only what is committed, so we compare what can forbid something in both places, at the start and before each follow-up: the agents with their rules, the policies, the plugins, the MCP servers that are switched off, and changed
  files in `.opencode/plugin`. When something differs, it is refused. **We never carry over what is missing,** because nobody could say that it is complete.
  **The user's own directory is closed for the session, as far as OpenCode looks.** Closed are its file tools, a shell command whose working directory is there or that goes there with `cd`, moving the session there, and new sessions, which could begin there, also through the API that OpenCode gives to scripts (`opencode_api`).
  **Three ways stay open:** a shell command that only names the full path, for example `echo x > /home/you/shop/a.txt`, because OpenCode does not look at such arguments, a message to another session that works there (`opencode_session_prompt`, or an automation that sends it a prompt, `automation_create`),
  for which the model needs its ID, and another session that a script of the model reaches without our rules. We do not forbid the shell, because the task needs it. OpenCode's agents may work anywhere, and a prompt that named the project's path led a real model back into it. The rules of the session only deny, because they stand behind those of each subagent. `auto`, like `reply`, does not say yes to
  what the subagent's own agent forbids. When the project has a start script, `cautious` refuses, because OpenCode runs it without asking. We remove a worktree only when its session never started.
- **The user's commands** (`TaskStart`). OpenCode runs the shell parts of a command at once and without asking, with the text of the caller in them. So the rules of the session and its agent must allow the shell for everything, and no policy of the configuration may deny something about it.
  A denial that only a plugin of the user makes at the moment of asking does not show from outside. OpenCode's own `goal` needs none of that: it has no shell parts, and its turns ask as always. We know it by its description. OpenCode's API does
  not tell which agent or model a command brings along, so `notes` says it afterwards, except for a command that works in a subagent. A command never waits behind a running turn: it needs an idle session or `restart`. After `restart` a program that
  ignores the stop has up to three seconds in OpenCode, and the next command or prompt can meet it. `cancel` does not wait for it either and can say `idle` before.
- **A goal** (`SessionWork`). OpenCode's own plugin keeps it, and each look reads it. While it is `active` the session counts as `running`, also when nothing works. `cancel` pauses it, also between two turns.
- **A lost answer** (`LostCalls`). When the client gives up on `delegate`, the server remembers the inputs and the session for ten minutes, in memory. The same call again waits for that session and sends nothing. `wait_seconds` does not count as
  an input. Then the call is forgotten, so that the next one is new, and `cancel` forgets it too. The start itself does not end when the client gives up, and the same call then waits for it.
- **The list of sessions** (`SessionSearch`). OpenCode cannot filter by our mark, and it compares a directory letter by letter. So the server reads up to ten pages, compares both itself, and says when older sessions are left.
  A page ends with a page of OpenCode, and `next_cursor` carries OpenCode's cursor together with `all` and `directory`. `running` also counts subagents and background jobs, in one look for the whole list.
- **Changed files** come from OpenCode's snapshots, which exist only in a Git repository. Without them `notes` says that nothing was recorded.
- **How a task is stopped** (`SessionCancellation`). OpenCode's interrupt stops only the session's own turn. So `cancel` interrupts it and then
  looks every half second: it cancels the background jobs without a notice and interrupts each session of the tree that still works. OpenCode wakes
  the parent of a stopped subagent once more, so one model call can start before the next look ends it. Two looks in a row that find nothing are the end. After ten seconds
  the report says `running`. A persistent shell goes on; `background` names it.
- **A cancelled call does not stop OpenCode,** and neither does the end of a wait. The report says `running`.
- **Errors** are tool results that start with a code in brackets and say what to do next.
