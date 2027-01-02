# Use it

Date: 2027-01-02

Say what OpenCode should do: "Let OpenCode find out why the login test is flaky." Your agent calls `delegate` and gets the
answer. A longer task returns `running` after a minute, and the agent goes on with `wait`.

**Which OpenCode does the work?** The background service of your own OpenCode, with your models, logins and permissions. When none runs, this server starts one that ends with it.

## Who gives permission

- **OpenCode works with your OpenCode permissions, not with those of your agent.** Where OpenCode would ask you, your agent's client shows a
  dialog: allow it once, always, or not. Nothing is allowed without your answer. A client that cannot show dialogs, `claude -p` and
  `codex exec` refuse, and the report names it. In a session that you have started yourself they refuse nothing; you answer there.
- **"Only look, change nothing"** makes a session in which OpenCode can read, list and search files and ask you questions, and nothing else: no edits, no shell, no
  subagents. Two limits: it can read secrets in the project, and
  OpenCode starts the plugins and MCP servers of the project as always.
- **A file that you have forbidden OpenCode to read is not secret yet.** The tool `read` refuses it, also in a session that only looks. But the search, `grep`, shows the lines of such a file,
  because OpenCode checks only the text that it searches for. A shell command can read it too. Forbid `grep` and `shell` as well, or keep the file out of the project.

## Go on, change or stop

- **Go on in the same session.** "Ask OpenCode to add a test for that" continues where the last task ended, also with another agent or model.
  `catalog` lists the ones that work in your project.
- **"Let OpenCode do it with a cheaper model."** When you name a model, OpenCode works with exactly that one. Otherwise your agent can choose one, because `catalog` shows it the prices. It takes a free model only when you allow it, because some of them keep what they read. The report names the model that worked.
  **A chosen model can stay.** Without a default of its own, OpenCode takes the model of the last session, in all projects and also for what you start yourself. To keep yours, set it in your OpenCode configuration, for example `"model": "anthropic/claude-sonnet-5-6"` in `opencode.json`.
- **"Continue what OpenCode did yesterday on the login test."** `sessions` finds a session by its title or its directory. Your own sessions show only when your agent asks for all.
- **"Tell OpenCode to use the other library", while a turn is running.** Your agent can add that to the turn, or stop the turn and send it then. Otherwise it waits until the turn has ended.
- **Say "stop", and your agent calls `cancel`.** It stops the task with its subagents and background jobs. Files that OpenCode has
  changed stay changed. A task in an OpenCode that this server started also ends when your agent closes the server.
- **Your client gave up on a call?** When your agent repeats it within ten minutes with the same inputs (only `wait_seconds` may differ), it gets the session that was started, and the task does not run twice. `opencode-mcp` must still be running. After `cancel` the task starts anew.

## Several tasks at once

- **"Let OpenCode do these three things at the same time."** In different projects that works without anything else. For several tasks in the **same** project, each one can get a Git worktree of its own. It starts at your last commit, without your uncommitted changes. The report says where the work is and how to merge it. **A worktree keeps the tasks apart, and is no wall.** A shell command that names the full path of your directory can still change files there, and so can another session that the task reaches. What you have
  forbidden holds there too: a worktree is refused when OpenCode has other agents, permissions, policies, plugins or switched-off MCP servers there. Commit them, or put them into OpenCode's own configuration.
  Three things do not show, and there the worktree can have the older ones: a changed plugin outside of `.opencode/plugin`, a changed file that a plugin loads, and an MCP server that you have defined in another way.

## Your own commands and goals

- **"Run my `/release` command in OpenCode with version 1.4."** A command can run shell parts without asking, with the text of your agent in them. So your agent can use it only where OpenCode may run every shell command. Elsewhere look at the command first, and run it yourself in OpenCode.
- **"Let OpenCode keep working until all tests pass."** That is OpenCode's `goal`. It can work for hours, also where OpenCode asks before a shell command. OpenCode checks the result itself and goes on, or pauses when it is stuck or needs you. The report says `active`, `paused` or `complete`, and why. "Stop" pauses it.

## What the report says, and what it cannot see

- **The report names the changed files and the cost.** OpenCode records changes only in a Git repository; elsewhere the report says so.
- **A second OpenCode with the same data does not show here.** Work that you start in it can look `idle` from your agent.
- **A single call can last long in Claude Code.** One of 20 minutes came back (`claude -p`, version 2.1.347).
  Codex ends a call after 300 seconds. OpenCode works on. When we tried it, Codex found the task again and waited for it. With `tool_timeout_sec = 3600` for this server in Codex's `config.toml`, a call of six minutes came back in one piece.

## A limit for every task

Add `--session-policy cautious` or `--session-policy read-only` to the command that starts `opencode-mcp`, in PowerShell [behind `'--'` with the quotes](install.md#connect-your-client). Your agent can make a single task stricter, but never looser.

- **`cautious`:** OpenCode asks before it runs a shell command, changes a file or opens a web page, also where your OpenCode configuration allows it. You answer, or your agent with `--interaction-mode orchestrator`. What you have forbidden stays forbidden, and what you have allowed with "Always" is not asked again.
  The dialog shows what "Always" covers, for example `echo *`. It does not start together with `--interaction-mode auto`. OpenCode's own tools for automations and worktrees and its API for scripts are blocked, because they ask nobody. When a page that you have allowed leads on to another address, OpenCode does not ask again.
- **`read-only`:** every task only looks.
- **With either one, your agent can only continue sessions that `delegate` has started with the same or a stricter policy.** It can still wait for the others and read their results.
- **`cautious` is a question before the usual ways, and no wall.** It helps against a mistake, not against a model that looks for a way around it. For a task that must not change anything, use `read-only`. To keep OpenCode away from the rest of your machine, [run it in a container](container.md) with a copy of the project.
- **`cautious` adds no question for the tools of your own MCP servers in OpenCode.** Their own rules hold. One that you allow can write a file or run something without asking.
- **Under `cautious`, a subagent whose own rules forbid changes or web pages can still ask you for them.** Say no to keep it that way.
- **Write a rule about a file in your project with a relative path.** Inside `/home/you/shop`, OpenCode compares `private/*` with the file, and never `/home/you/shop/private/*`.

## Your agent answers for you

With `--interaction-mode orchestrator` your agent answers OpenCode's permission requests and questions for you, with the tool `reply`. You see no dialog. Use it for a run without a person, such as `claude -p` or `codex exec`, when your agent may decide.

- **It can allow an action once, or refuse it.** It cannot save an "Always". What you have forbidden stays forbidden.
- **It can allow only what it has seen in full.** It sees each command, the change of each file, and what another tool gets. When that is longer than 12,000 characters, or OpenCode does not show all of it, for example for most calls from a script, it can only refuse. What follows from an allowed action it cannot see, for example where a web page redirects to.
- **It never gets** what only a person may allow. It does not get a question that seems to ask for a secret either, but that goes by words such as "password" and can miss one. OpenCode goes on without them, and the report says so.
- **Together with `--session-policy cautious`,** your agent is asked before every shell command, every change of a file and every web page, and not you. What you have saved with "Always" is not asked again. With OpenCode 2.7.0 it can only refuse web pages, because it does not see the whole request. Use `--interaction-mode ask-user` when a task needs them.
- **In sessions that you have started yourself** it answers nothing. You answer there.
- **"Ask me where my client can show it, otherwise my agent"** is `--interaction-mode ask-user-or-orchestrator`. A dialog that you close is a no, and your agent is not asked then. `claude -p` closes each dialog by itself, so use `orchestrator` there.
- **Permissions and questions can have different modes.** `--permission-mode` and `--question-mode` take the same values and win over `--interaction-mode`. With `--question-mode orchestrator`, for example, you decide what OpenCode may do, and your agent answers what it wants to know.

## A workflow without questions

Two programs ask you, so you need both halves. In PowerShell write `'--'` with the quotes:

```sh
claude mcp add --scope user opencode -- opencode-mcp --transport stdio --interaction-mode auto
claude --dangerously-skip-permissions
```

- **`--interaction-mode auto` is for OpenCode.** This server then allows once whatever OpenCode asks for, as `opencode run --auto` does. OpenCode's questions are
  cancelled, and it goes on with its own assumptions. The report names everything that was allowed.
- **`--dangerously-skip-permissions` is for Claude Code's own tools.** It allows nothing in OpenCode: without the first half the dialogs still come.
- **Then nobody looks.** What still holds: what your OpenCode configuration denies, what a plugin or administrator marks as required, a session
  that only looks, and `cancel`. In sessions that you have started yourself nothing is allowed. Your agent cannot switch the mode on with a tool.

## One server for several windows

Over [HTTP](#http-on-this-machine) one `opencode-mcp` serves all your windows and agents on this machine, with the same tools. What differs:

- **`sessions` shows the tasks of all of them.** The options that you start the server with hold for all of them too.
- **A `wait` returns `running` after about seven minutes at the latest,** and your agent calls it again.
- **When your client gives up on a call and your agent repeats it,** nothing starts. The server cannot know whether another window has the same task, so it names the session of the first call. Your agent then waits for that session, or calls `delegate` once more to start a new one.
- **You can restart the server while tasks run, or run several copies behind one address.** A waiting call goes on. All copies need the same `OPENCODE_MCP_HTTP_TOKEN` and the same OpenCode, for example with `--opencode-url`. Two things can go wrong:
  - When a new task is still being set up, for example its worktree, a repeated call at another copy can start it a second time. A follow-up in an existing session can also be sent twice.
  - A task that starts one of your OpenCode commands is lost when its copy stops while the command still runs its shell parts. Your agent gets an error, and nothing is sent again.

## HTTP on this machine

HTTP needs a token, because other accounts on the same machine can reach a loopback address too. Choose a random value
and set it in the shell that starts the server:

```sh
export OPENCODE_MCP_HTTP_TOKEN="$(openssl rand -hex 32)"
```

```powershell
$env:OPENCODE_MCP_HTTP_TOKEN = [guid]::NewGuid().ToString('N')
```

Then start the server, and let the client send the header `Authorization: Bearer <token>` with the same value:

```text
opencode-mcp --transport http --urls http://127.0.0.1:5099
```

Your client uses this address with `/mcp` at the end. The endpoint is
stateless and has the same tools as stdio. A client from before MCP `2026-07-28` works too, but it gets no dialogs: what you would be asked is refused, unless your agent answers with `--interaction-mode orchestrator`. Its requests last as long as the call. Ctrl+C stops the server.

A request without the right token gets HTTP 401. The server does not log the token. It listens only on this machine and has no
CORS policy. Host and Origin checks apply to every request; a missing Origin is allowed. For other machines, use [the container](container.md#for-other-machines);
`--public-url` names the address there. See [local HTTP exposure](architecture/server-and-transports.md#local-http-exposure)
for accepted listening addresses and headers, defaults, and refusal responses.

An invalid transport selector, or HTTP without a usable token, writes one line that says what to change to standard
error and exits with code 2 before creating a host. Selector values are case-sensitive; write `--transport http` as two
arguments, not `--transport=http`. Other startup failures are not refusals of this kind.

## An OpenCode in a container or on another machine

`opencode-mcp` finds the OpenCode of this machine by itself. To use another one, start it with `--opencode-url https://box.example:4096`, or set `OPENCODE_MCP_URL`. Put the password of that OpenCode into the environment variable `OPENCODE_MCP_PASSWORD`, never into the command.

- **Only this OpenCode is used.** When it does not answer, the task fails and no other one gets it.
- **`http://` works only for this machine,** for example for a container with a published port. On the way to another machine anybody could read the password, so use HTTPS or an SSH tunnel.
- **Your agent then works with the directories of that machine.** It must name them as they are there.
