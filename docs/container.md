# Run it in a container

Date: 2026-12-25

One image has `opencode-mcp`, OpenCode and Git. Your agent works with it over HTTP, and OpenCode can change only the folders that you give it.

[The quickest way](#start-it) needs no account. When OpenCode on your machine has logins already, [the way with Aspire](#with-the-logins-of-your-machine) takes them along.

**The image is not published yet.** Until then build it from this repository, which takes some minutes, and the commands below use it: `docker build -t ghcr.io/opencode-dotnet/opencode-mcp -f packaging/container/Dockerfile .`

**The name of the image** is `ghcr.io/opencode-dotnet/opencode-mcp`, for x64 and Arm64:

| Tag | What you get |
|---|---|
| `latest` | The newest release, for now a preview |
| `0.2.0`, `0.2.0-opencode2.6.7` | Exactly this release, with the OpenCode that it was tested with. They never change |
| `edge` | The newest state of `master`. It can break |

## Start it

You need Docker and the folder with your projects, and no account. Put your folder into the first line. The rest makes a token, starts the container and connects Claude Code.

> [!WARNING]
> **Without a key or a login OpenCode takes a free model on the internet, and what it reads in your project goes there.** These models have limits, and they change. Before you use it on real work, [take your own model](#take-your-own-model). If you want an error instead of a free model, add `-e OPENCODE_DISABLE_FREE_MODELS=1` to `docker run`.

On Linux and macOS:

```sh
PROJECTS="$HOME/src"
export OPENCODE_MCP_HTTP_TOKEN=$(openssl rand -hex 32)
docker run -d --name opencode-mcp --restart unless-stopped -p 127.0.0.1:5099:8080 \
  -v "$PROJECTS:/projects" -e "OPENCODE_MCP_PROJECTS=$PROJECTS" -v opencode-mcp:/data \
  -e OPENCODE_MCP_HTTP_TOKEN ghcr.io/opencode-dotnet/opencode-mcp
claude mcp add --scope user --transport http opencode http://localhost:5099/mcp --header "Authorization: Bearer $OPENCODE_MCP_HTTP_TOKEN"
```

In PowerShell on Windows:

```powershell
$PROJECTS = "$HOME\src"
$env:OPENCODE_MCP_HTTP_TOKEN = [guid]::NewGuid().ToString('N')
docker run -d --name opencode-mcp --restart unless-stopped -p 127.0.0.1:5099:8080 `
  -v "${PROJECTS}:/projects" -e "OPENCODE_MCP_PROJECTS=$PROJECTS" -v opencode-mcp:/data `
  -e OPENCODE_MCP_HTTP_TOKEN ghcr.io/opencode-dotnet/opencode-mcp
claude mcp add --scope user --transport http opencode http://localhost:5099/mcp --header "Authorization: Bearer $env:OPENCODE_MCP_HTTP_TOKEN"
```

**Does it work?** After some seconds `docker ps` says `healthy`, and `claude mcp list` says that `opencode` is connected. If not, `docker logs opencode-mcp` says why.

**Then ask your agent as always,** for example "Use OpenCode in read-only mode to find out how to run this project's tests." It knows a project by its path on your machine. `OPENCODE_MCP_PROJECTS` tells it that this folder is `/projects` in the container.

**Before you give it real work:** your own OpenCode rules are not in the container. Without them OpenCode changes files in your folder and runs commands in the container without asking. To be asked, write `--session-policy cautious` behind the name of the image, or [bring your rules along](#give-opencode-what-it-needs).

## Take your own model

- **Sign in,** with an account or a key: `docker exec -it opencode-mcp opencode auth login`. It works at once and stays in the volume `opencode-mcp`, like your sessions.
- **Or start with a key.** Set the variable, for example `ANTHROPIC_API_KEY`, and add `-e ANTHROPIC_API_KEY` to `docker run`. The same works for other providers, such as `-e OPENAI_API_KEY`. From a file, for example a Docker secret: `-e OPENAI_API_KEY_FILE=/run/secrets/openai`. `OPENCODE_MCP_HTTP_TOKEN_FILE` takes the token in the same way, but then [a task can often read it](#what-to-know).
- **Or take the logins of your machine along,** see the next section.
- **Which model?** OpenCode takes the default of your provider. **But when a task has named a model, later tasks without one keep it, in all projects, also after you have signed in.** So a free model that was named once goes on reading your code. To be sure, name your model in `opencode.json`, see [below](#give-opencode-what-it-needs). `-e OPENCODE_DISABLE_FREE_MODELS=1` makes sure that no free model is used.

## With the logins of your machine

You need Docker, the .NET 10 SDK, and OpenCode with your logins. Save [`apphost.cs`](../packaging/container/apphost.cs) in an empty folder and start it there. It uses Aspire, which the SDK downloads. The first start takes some minutes and can ask you to trust a certificate for the dashboard:

```sh
dotnet run apphost.cs
```

1. **Open the dashboard** with the link that it prints. The first time it says that a parameter is missing: choose **Enter values**, write the folder with your projects, and let it save the answer.
2. **Connect Claude Code.** The token is in the dashboard under Parameters. It stays the same at each start:

   ```sh
   claude mcp add --scope user --transport http opencode http://localhost:5099/mcp --header "Authorization: Bearer <token>"
   ```

3. **Watch a task** in the dashboard. "Traces" shows each call of your agent with every request that the server makes to OpenCode, and "Structured logs" says how it ended. Your task, the content of your files and the token are not in there. When a call fails, its reason is, and that can name a folder. Aspire keeps this data on your machine, in `~/.aspire/dashboard`.

If you have the Aspire CLI, `aspire run` in this folder does the same.

What it does for you at each start:

- **It copies your logins into the container,** also new and changed ones. OpenCode itself exports and imports them. To copy only some, name the providers: `dotnet run apphost.cs -- --logins anthropic,openai`.
- **A new login becomes the active one there,** when it is the active one on your machine. A changed one does so only when its older copy was active there. Otherwise the choice in the container stays, also when you switch on your machine. To switch in the container: `docker exec -it opencode-mcp opencode auth switch`.
- **It never removes a login in the container.** The older copy of a changed one stays there too, but inactive.
- **It takes your name for commits** from Git.

Five things to know:

- **Your OpenCode rules do not come along,** only the logins. To be asked before a change, add `.WithArgs("--session-policy", "cautious")` to the container in `apphost.cs`.
- **A login that lives in another program does not come along.** OpenCode calls such a login "external", and its secret is not in OpenCode.
- **Logins of MCP servers do not come along.** They belong to the servers in your OpenCode configuration, and that stays on your machine.
- **A login that renews itself,** such as ChatGPT, then lives in two places. After some time one of them can ask for a new sign-in. To avoid that, leave it out and sign in once inside the container.
- **Ctrl+C stops the container.** Sessions and logins stay in the same volume that the command above uses. Use one way at a time, because both have the same name and port.

## Give OpenCode what it needs

- **Your OpenCode configuration,** with your permissions and your model: `-v "$HOME/.config/opencode/opencode.json:/etc/opencode/opencode.json:ro"`. Mount the file and never the whole folder. OpenCode keeps the password of its background service in that folder, and the container would change it.
- **Your name for commits:** `-e "GIT_USER_NAME=Your Name" -e GIT_USER_EMAIL=you@example.com`. Without them OpenCode cannot commit.
- **More tools for your projects,** in an image of your own:

```dockerfile
FROM ghcr.io/opencode-dotnet/opencode-mcp
RUN apt-get update && apt-get install -y nodejs npm
```

## What to know

- **The token opens a shell in the container.** Whoever has it can read and change your projects through OpenCode, and sees the tasks of everybody else with the token. It is a server for one person, or for a team that trusts each other.
- **A task can read the keys of your providers,** because OpenCode needs them.
- **A task cannot read the token when you pass it in the variable,** as in the commands above. From a file it often can: on Linux when the file belongs to the owner of your projects, with Docker Desktop on Windows always, and on macOS as a rule. The log then says so. On your own machine the token gives a task nothing that it does not have already. When other machines reach the server, use the variable, or on Linux a file that belongs to `root`, with `chmod 400`.
- **OpenCode works as the owner of your folder,** so new files belong to you. When it cannot write there, `docker logs opencode-mcp` says so. On Linux that happens when the folder did not exist, because Docker then makes it for `root`.
- **The container must start as root,** so leave out `--user` and, in Kubernetes, `runAsNonRoot`. It gives root up by itself, before OpenCode or a client can do anything.
- **A task with a worktree of its own** works in the volume. When OpenCode commits there, the commits are in your repository, without a branch. Your agent merges them by the number in the report.
- **It goes on after a restart.** Sessions, logins and running tasks stay. When OpenCode crashes, it starts again by itself. When your agent was waiting at that moment, its call can break. It then repeats the call and gets the session that works already.
- **OpenCode does not update itself here.** A new image brings a new one, see [Update](#update).
- **Limits** are up to you, for example `--memory 4g --pids-limit 1024`.
- **Other options of the server** go behind the name of the image, for example [`--session-policy cautious`](usage.md#a-limit-for-every-task).

## Update

Take the token out of the old container first, so that your client stays connected. Your sessions and logins are in the volume and stay:

```sh
export OPENCODE_MCP_HTTP_TOKEN=$(docker exec opencode-mcp printenv OPENCODE_MCP_HTTP_TOKEN)
docker rm -f opencode-mcp
docker pull ghcr.io/opencode-dotnet/opencode-mcp
```

```powershell
$env:OPENCODE_MCP_HTTP_TOKEN = docker exec opencode-mcp printenv OPENCODE_MCP_HTTP_TOKEN
docker rm -f opencode-mcp
docker pull ghcr.io/opencode-dotnet/opencode-mcp
```

Then start it with the same `docker run` as before. Leave out the line that makes a token.

## For other machines

Put a program in front that ends the encryption, such as Caddy or nginx, on the same machine, and let it send everything to `127.0.0.1:5099`. Then start the container with `-e OPENCODE_MCP_PUBLIC_URL=https://mcp.example.com`:

- The address must begin with `https://`, without a path. Clients use it with `/mcp` at the end.
- Requests for this host and from this origin are accepted then. Every other foreign name is refused.
- The log says that the server is open.
- Pass the token in the variable, because [a task can often read a file](#what-to-know).

**Never publish the port itself for other machines,** as `-p 8080:8080` or `--network host` does. Without encryption, anybody on the way can read the token.
