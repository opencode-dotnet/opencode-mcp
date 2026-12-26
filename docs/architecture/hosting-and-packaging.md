# Hosting and Packaging Architecture

Date: 2026-12-22

Canonical current rules for product identity, projects, the build toolchain, dependencies,
versioning, the Aspire development graph, Native AOT, NuGet packaging, installation and release
boundaries, and licensing. Transport modes and the protocol live in `server-and-transports.md`.
This document states the decided contract; which parts are implemented is operational state in
`../ROADMAP.md`.

## Identity

| Identity | Value |
|---|---|
| Repository | `opencode-dotnet/opencode-mcp` |
| Product project, assembly, and root namespace | `OpenCode.Mcp` |
| Installed command and native executable | `opencode-mcp` (`opencode-mcp.exe` on Windows) |
| Root NuGet package | `OpenCodeDotNet.Mcp` |
| Native NuGet implementation packages | `OpenCodeDotNet.Mcp.<RID>` |

The NuGet ID, the command, and the CLR names are deliberately distinct. No NuGet ID-prefix right
and no MCP Registry ownership is assumed: `io.github.opencode-dotnet/opencode-mcp` is an
unregistered listing candidate, not a registered identity.

## Projects

| Project | Role |
|---|---|
| `src/OpenCode.Mcp` | The MCP server executable; the only distributed product |
| `src/OpenCode.Mcp.ServiceDefaults` | The standard Aspire ServiceDefaults, a focused non-packable local library |
| `src/OpenCode.Mcp.AppHost` | The Aspire development orchestrator, non-packable |
| `tests/OpenCode.Mcp.Tests` | Product tests, starting from the production composition |
| `tests/OpenCode.Mcp.AppHost.Tests` | Closed-box AppHost integration tests |

Every project targets `net10.0` with C# `15.0` and analysis level `11.0`; `Directory.Build.props`
owns those values. The AppHost and test projects are not package artifacts. The AppHost sits
outside the test-exemption globs, and its reference to the product is orchestration metadata.
ServiceDefaults is not a business-model or shared-helper bucket.

The product uses `Microsoft.NET.Sdk.Web` with explicit `OutputType=Exe` and is the solution's only
packable project.
The Web SDK supplies `Microsoft.AspNetCore.App` implicitly. Its top-level entry point delegates to
the launcher; HTTP uses a slim web builder and stdio a generic builder
(`server-and-transports.md`). The [source-launch commands](../../.github/CONTRIBUTING.md#run-from-source)
run a managed development build that needs .NET and establishes no native, package, or installation
claim.

A folder, helper, or project is created only for a consumer: there is no shared test library,
benchmark project, generator, or additional distributed-application resource without one.
`Directory.Build.targets` and `.globalconfig` exist only for an actual late-bound invariant or a
validated compilation-wide arbitration (`../engineering/quality-gates.md`).

## .NET SDK

`global.json` selects the .NET SDK floor with `rollForward` `latestPatch`, prereleases disabled,
and Microsoft.Testing.Platform as the test runner. The floor is the newest servicing patch of a
.NET 11 feature band. The product still targets .NET 10: a Native AOT payload embeds the .NET 10 runtime patch
that the SDK knows, so a lower floor would ship without newer runtime security fixes. `latestPatch` keeps every host and CI
image in one feature band, because bands differ in tool-packaging output. A move to another feature
band, or to a newer .NET major, is an explicit change, not drift. SDK 11 brings only the .NET 11
runtime, so jobs that run .NET 10 code install the .NET 10 SDK beside it; `global.json` still selects SDK 11.

## Dependencies

- `Directory.Packages.props` is the one central package-management owner, with literal pinned
  versions; project references are versionless. Exact versions are read there, not from this
  document. A new package enters through `dotnet add package`.
- Only genuinely aligned release families share a version variable. There are no floating
  versions, no unused version variables, no transitive pinning, and no lock-file policy.
- Declare explicitly every package this repository's source uses directly; trust the transitive
  graph otherwise. The one exception is `YamlDotNet` in the AppHost: Aspire brings a version with an
  advisory and no Aspire release brings the fixed one, so a direct reference selects it until one
  does. A new shipped dependency is a maintainer decision recorded with its consumer; no
  package is added for a capability no scheduled work consumes.
- The MCP C# SDK is referenced only through the packages the source consumes
  (`ModelContextProtocol.Core`, `ModelContextProtocol`, `ModelContextProtocol.AspNetCore`).
- The OpenCode .NET SDK (`OpenCodeDotNet.Sdk`) is the only way to OpenCode. The product takes its newest published
  version. `tools/opencode/` pins the OpenCode program for the tests and the Docker image, in the version for which that SDK is made; both
  move together. `Microsoft.Extensions.AI.Abstractions` comes with the MCP C# SDK and gives the inputs of a tool their names.
- `Aspire.Hosting.AppHost`, `Aspire.Hosting.Dotnet`, `Aspire.Hosting.Testing`, and the Aspire CLI move together on one
  Aspire release.
- The ServiceDefaults packages (OpenTelemetry, `Microsoft.Extensions.Http.Resilience`,
  `Microsoft.Extensions.ServiceDiscovery`) take the newest stable versions, never older than those of the pinned Aspire
  release's ServiceDefaults template. They are a separate family from the common `Microsoft.Extensions` 10.0
  packages, which are not forced to match them. Hosting APIs the framework reference supplies need
  no central version.
- OpenCode-backed MCP tools consume the published OpenCode .NET SDK package, never a project
  reference to its source; it is added with its first consumer.
- Restore uses `nuget.config` with a cleared source list and nuget.org only, unless a concrete new
  source is approved. The [dependency audit](../engineering/quality-gates.md#dependency-audit) fails
  restore on an advisory.

## Versioning

Root `Directory.Build.props` is the single version owner (`VersionPrefix` and `VersionSuffix`).
The product, manifest, package, and archive versions are checked projections of it, not
independent release identities. A preview version authorizes no publication.

## Aspire AppHost and ServiceDefaults

The AppHost is a C# project-based Aspire AppHost that declares one HTTP product project resource, `mcp`,
through `AddDotnetProject` with the path of the project. Aspire builds it at each start. It starts the product with
`--transport http` on a dynamically allocated loopback endpoint named `http`, in the Development
environment, with a health check on `/health`. Its `http` endpoint is explicitly proxy-less, with
numeric target host `127.0.0.1` and `ASPNETCORE_URLS` bound to the allocated target port. The discovered
authority therefore reaches the product's Host and Origin checks directly, without proxy Host
rewriting or a test-only Host override. Forwarded-header injection is disabled; that annotation
governs publishing, not Origin validation. Aspire also adds the hidden, explicit-start
`mcp-rebuilder` infrastructure resource; the tests require it never to start.
The secret parameter `mcp-http-token` gives the server its token (`OPENCODE_MCP_HTTP_TOKEN`). Aspire makes a new value
for each run, unless `Parameters:mcp-http-token` is configured.
With `--OpenCode false` this is all, and the tests use that. Otherwise `DevelopmentEnvironment` adds an OpenCode of the version that the tests use, with its home in `.dev/`, the scripted model of the tests, and the MCP Inspector with
a fixed version. Then the token is kept in the home of the user and the server has the port 5180, so that a client can go on after a restart. No database, container or cloud service is started.

The AppHost uses the Aspire CLI bundle, which Aspire does not let anyone switch off, with
`AspireCliInvocationMode=DnxPinned`, so an SDK-mediated launch runs the CLI version paired with the
pinned Aspire release, never an unversioned or newer global `aspire` command. A direct lifecycle
command also goes through `dotnet tool run aspire`, pinned by the `Aspire.Cli` entry in the root
`dotnet-tools.json`, so `global.json` selects the .NET SDK. Repository tooling lives in that
manifest; no
duplicate `.config` manifest exists.

Run `dotnet tool restore` before using the local tool. `DnxPinned` pins the CLI, not an independently
selected bundle. Build-time bundle
discovery can select an existing newer bundle; if no bundle exists, the SDK can acquire the pinned
CLI through DNX and run its setup before any lifecycle command runs. Set an owned `ASPIRE_HOME`
before building and keep it through the tests: generated AppHost assembly metadata retains the
resolved DCP and dashboard paths. Record the bundle marker and the DCP binary's own version, which
is not the Aspire release number. Restore and DNX can populate the shared NuGet package and HTTP
caches. A CLI package can also extract a bundle beside its cached binary.

`ASPIRE_HOME` is not complete machine-state isolation. Hosting uses the real profile's
`.aspire/cli/bch` for its backchannel socket and `.aspire/dev-certs` for its developer-certificate
cache; socket discovery can prune matching stale entries. Hosting can inspect the CurrentUser
certificate store, and a CLI launch can generate an absent developer certificate or enter a
platform-specific trust flow. Never repoint `HOME`, `USERPROFILE`, or `DOTNET_CLI_HOME` to conceal
these effects, and never delete or rewrite the real `.aspire` directory. Tests isolate the product
child's home/config/cache/temp paths, not the hosting test process's profile.

The CLI's `--isolated` switch randomizes development ports; it does not isolate certificates,
profile state or caches. The `UserSecretsId` holds the token and the password of the development start. For an owned lifecycle check, place dashboard
data under the owned Aspire home with `ASPIRE_DASHBOARD_DATA_DIRECTORY`; CLI logs and session
metadata remain there too. The CLI can create an ignored repository-local `aspire.config.json`.
The dashboard's SQLite store and authentication-related state are sensitive and are never uploaded.

The AppHost testing builder invokes the actual AppHost entry point inside the test process. DCP
launches the product as a separate process. To give that process an empty owned working directory,
`OwnedAppHost` attaches an executable annotation for the built Release product selected from the
generated project metadata and the inherited target framework. It preserves the composition's
arguments, endpoints, environment and health registration; it replaces no services in the product.
The CLI lifecycle check separately exercises the normal project-launch path. The test dependency
graph deliberately contains Aspire's transitive `ModelContextProtocol` 1.4.1 beside directly
selected Core 2.5.0; no product reference or transitive pin changes that graph. The separate product
process keeps its own MCP dependency graph.

ServiceDefaults keeps the standard Aspire behaviour: OpenTelemetry logs with formatted messages and
scopes; ASP.NET Core, HTTP client, and runtime metrics; when `OTEL_EXPORTER_OTLP_ENDPOINT` is set, OTLP export and
application, ASP.NET Core, and HTTP client traces that exclude the health endpoints (Aspire sets it for its resources, and OpenCode makes traces only with it too); a `self`
liveness check; service discovery; and factory-created `HttpClient` instances with the standard
resilience handler and service discovery. `/health` and `/alive` are mapped in Development only.
One thing is added: when the host stops, it shuts the log provider down first. The container disposes the resilience
handler's pipeline before that provider, so the last logs over `http/protobuf` would be lost otherwise.
The adaptation changes names, namespaces, central package management, and real Native AOT
necessities, never the behaviour for brevity. Registration stays wiring; behaviour and external I/O
keep named, testable owners.

`OpenCode.Mcp.ServiceDefaults.ServiceDefaultsExtensions` owns `AddServiceDefaults`,
`ConfigureOpenTelemetry`, `AddDefaultHealthChecks`, and `MapDefaultEndpoints`. The non-packable
shared project inherits the root target framework, declares `IsAspireSharedProject=true`, and
references `Microsoft.AspNetCore.App`. The adapted template retains its named wiring methods and
active registrations, adds public null guards and XML documentation, and removes the inactive
discovery-scheme, gRPC and cloud-exporter hooks. Its derivation notice is in
`THIRD-PARTY-NOTICES.md`.

- The standard resilience handler applies to factory-created clients only. It does not inject a
  handler into the OpenCode .NET SDK's own transport, and it authorizes no blind retry of an unsafe
  OpenCode write.
- The stdio logging and endpoint rules (`server-and-transports.md`) are mode boundaries, not a
  reason to remove a standard default.
- AppHost tests disable the dashboard. The development dashboard can persist sensitive telemetry;
  its store, its tokens, and a user's `.aspire` directory are never collected as failure artifacts.
- AppHost health proves that the MCP server process started, not that an OpenCode server process
  or a model provider is available.

## Native AOT

`ToolPackageRuntimeIdentifiers` in the product project is the one list of platforms. `packages.yml` says on which
machine each one is built, and refuses to start when the two differ. `release.yml` has no list of its own.

- **Six platforms with a native package and an archive:** Windows, Linux with glibc, and macOS, on x64 and Arm64.
- **Alpine Linux on x64 and Arm64,** `linux-musl-x64` and `linux-musl-arm64`: a native package, built in Microsoft's Alpine
  image of the pinned SDK. There is no archive, so the install scripts do not support Alpine.
- **`any`:** `OpenCodeDotNet.Mcp.any` runs on the .NET runtime. The SDK chooses it on a machine for which the list has no
  native package, such as 32-bit ARM.

- Native AOT is scoped to the product: `PublishAot` and `InvariantGlobalization=true` are set in the
  product project for every RID, never on the AppHost, ServiceDefaults, or test projects.
- Trim and AOT warnings are fatal. `IlcTreatWarningsAsErrors` inherits the wall's
  `TreatWarningsAsErrors`; `ILLinkTreatWarningsAsErrors` does not govern an AOT publish. `SuppressionTests`
  finds every setting that would switch these warnings off. There is no
  assembly rooting, no copied dependency DLL, and no suppression except the SDK-owned `IL2121`
  exemption for redundant suppression warnings, which do not report unsafe code.
- Invariant globalization removes the ICU dependency that would otherwise stop a Linux payload from
  starting on a system without `libicu`; the product has no culture-sensitive behaviour. In this
  mode, constructing a named culture throws; this is rechecked when OpenCode-backed tools arrive.
- A native claim rests on executing the published executable on a compatible target, in both
  transport modes; a property, library metadata, a clean JIT build, a managed DLL, `dotnet run`, or
  the AppHost does not satisfy it. Cross-OS compilation is not supported, and a permitted
  cross-architecture compilation does not prove execution.

The product project adds the license and notice files that .NET, ASP.NET Core and the libraries bring to each
native publish, in `licenses/`, and leaves out debug symbols. So a plain `dotnet pack -r <RID>` makes a
complete package. The build fails when the .NET runtime brings no license file. The package for the .NET
runtime carries the files of the libraries only, because it does not contain .NET.

The same build compares `THIRD-PARTY-NOTICES.md` with the libraries of the package. It fails when a library has no entry
with its exact version, and when an entry names a library that the package does not contain.

### Native build and runtime independence

Each platform is built, installed and tested on a machine of its own kind, never under emulation.
[The publication pass](../engineering/quality-gates.md#publication-pass) says what `packages.yml` proves.

**The oldest Linux.** The glibc packages are built on GitHub's Ubuntu 22.04 machines, so the server runs from glibc 2.35 on.
When GitHub retires these machines, build in a container of Ubuntu 22.04. A build on a newer Ubuntu would drop the older
systems without a message.

**Without .NET.** On Linux the server also starts in a container that has no .NET. On Windows and macOS the proof is that no
library and no runtime configuration lies beside the server: a server that needs .NET has the same kind of file, but it cannot
run without them. This is no claim about a machine without the SDK.

**Debug symbols** stay out of the packages. A run that publishes keeps them for 90 days as `symbols-<RID>`.

### Windows prerequisites

A Native AOT publish on Windows links with the platform linker, so the machine needs the Visual
Studio Build Tools workload "Desktop development with C++" (MSVC and a Windows SDK). Without it the
publish fails with "Platform linker not found".

With the Visual Studio 2026 Build Tools, ILCompiler finds the linker through `VsDevCmd.bat`, which
calls `vswhere.exe` by its bare name from the Visual Studio Installer folder. A publish from a shell
that sets `NoDefaultCurrentDirectoryInExePath` and has no Installer folder on `PATH` fails with
"'vswhere.exe' is not recognized" inside the linker command and then MSB3073: put
`C:\Program Files (x86)\Microsoft Visual Studio\Installer` on that process's `PATH` rather than
clearing the variable. `win-arm64` needs the ARM64 tools of the same workload.

## NuGet MCP tool package

- The product packs as a .NET tool with the MCP server package type: `PackAsTool=true`,
  `PackageType=McpServer`, the SDK-added `DotnetTool` type, the command `opencode-mcp`, and
  `.mcp/server.json` at the package root.
- The packages carry authors, copyright, this product's project URL and tags, and the OpenCode
  .NET SDK repository's icon as `icon.png` at the package root.
  `Directory.Build.props` owns the values, and the product project owns its tags. `Company` and
  `Copyright` also stamp the assemblies; a package has no company field. The icon stays outside the publish output.
- The SDK generates one implementation package for each entry of `ToolPackageRuntimeIdentifiers`,
  `OpenCodeDotNet.Mcp.<RID>` of type `DotnetToolRidPackage`, at the same version. It owns the ID, the package type, the runner
  and the layout.
- The first job of `release.yml` compares both versions in `.mcp/server.json` with the project, and `packages.yml` requires the
  same file in every package. Nothing checks it against the published schema; packing never rewrites it.
- `.mcp/server.json` declares stdio acquisition through `dnx` with explicit
  `--transport stdio` package arguments. `dnx` receives `-v minimal` before `--`, both there and in
  the [manual verification recipe](../engineering/quality-gates.md#packages-by-hand): on macOS a cold
  acquisition at default verbosity writes a signature-verification notice to standard output before
  the server starts, which would corrupt the protocol stream. That line is never filtered out to
  pass a test.
- Native execution needs no installed .NET runtime; `dnx` acquisition still needs the .NET SDK.
  Direct native archives are the SDK-free route.
- The packed README is `packaging/README.md`, packed as `README.md`. It is the first page for somebody who comes from
  NuGet.org, so its links into the repository are absolute. No `McpName` property and no unverified repository URL is set.

### One build for every channel

- The archive holds the files of the installed native package, with the command renamed to `opencode-mcp`, and `LICENSE` and
  `THIRD-PARTY-NOTICES.md` beside it. Nothing is compiled a second time for it.
- The Docker image takes the server from the archive, and with it Git and the OpenCode program that `tools/opencode/` pins. So it moves
  to another OpenCode only with a release of ours. `edge` is built from `master` and compiles the server itself.
- One run builds, tests and publishes the same files; nothing is carried from one run to another. Equal version labels
  do not prove equal sources, so every package names its commit, and the run compares it. The commit to publish needs the
  maintainer's approval (`../engineering/workflow.md`).
- `packages.yml` proves the installation and the start of each package
  ([publication pass](../engineering/quality-gates.md#publication-pass)).
- `packaging/github-packages.nuget.config` maps this product's packages to GitHub Packages and every other
  package to nuget.org. GitHub requires authentication there even for public packages. The committed file has
  no credentials; the release run writes its own into a copy and deletes that.

## Installation and release boundaries

`release.yml` builds, tests and publishes the same files in one run; `packages.yml` is its building part, and each pull
request with code runs the same. The
[publication procedure](../engineering/workflow.md#publication-procedure) owns the order and the approvals, and the
[publication pass](../engineering/quality-gates.md#publication-pass) says what the run proves.

The product target includes PowerShell and shell installers, WinGet, Homebrew, suitable deb and rpm
packages, a Windows MSI, and a macOS pkg. Archive-only delivery does not close that target. Each
surface is a separate delivery increment after native and package proof, never a placeholder.

- Installers use version-pinned immutable assets, detect the OS and architecture, verify a trusted
  digest, replace atomically after staging, default to user scope for scripts, own their `PATH`
  changes, detect collisions, upgrade by version, and uninstall without touching unrelated
  commands, configuration, or data. System packages and some macOS installer scopes need documented
  privilege. No installer silently configures an MCP client or starts a daemon.
- Channel versions are projections of one release identity with deterministic, monotonic upgrade
  ordering. The MSI tool and its terms are approved before MSI authoring; the version conversion of each installer surface is fixed and tested before that surface is authored.
  The install scripts install the SemVer release version unchanged. Their version conversion is the identity; installer acceptance tests preserve the exact version, including prerelease and build metadata.
- Signing and notarization, registry namespaces and prefix authority, real download URLs,
  package-manager submissions, and maintained signed APT or DNF repositories are separately
  authorized release operations. A checksum does not authenticate a publisher; final hashes follow
  every byte-changing signing step. Native debug symbols do not enter a managed symbol package.

### Install scripts

The release includes POSIX-shell and Windows PowerShell installers, copied unchanged from the
checkout. Their embedded default versions are checked projections of the committed
product version. Explicit versions select immutable, version-pinned release assets; neither
installer resolves “latest.” Each script contains exactly one whole line that assigns its
version variable, without leading whitespace:

```sh
OPENCODE_MCP_RELEASE_VERSION='<version>'
```

```powershell
$OpenCodeMcpReleaseVersion = '<version>'
```

The first job of `release.yml` requires this version in both scripts. Nothing stamps or rewrites the source.

#### Options and defaults

| POSIX spelling | PowerShell spelling | Contract/default |
|---|---|---|
| `--version <version>` | `-Version <version>` | Embedded committed release-version projection. Exact SemVer 2.0.0 without leading `v`; no normalization or suffix removal. |
| `--install-dir <directory>` | `-InstallDir <directory>` | Unix `${XDG_BIN_HOME:-$HOME/.local/bin}` holds the command link; Windows `%LOCALAPPDATA%\Programs\opencode-mcp` holds the installation tree. |
| `--data-dir <directory>` | None | Unix `${XDG_DATA_HOME:-$HOME/.local/share}/opencode-mcp` holds the private payload and records. No Windows counterpart. |
| `--add-to-path` | `-AddToPath` | False. Explicit consent to persistent user-scope PATH modification. |
| `--uninstall` | `-Uninstall` | False. Remove the owned installation and owned PATH modification, without downloading. |
| `--asset-dir <directory>` | `-AssetDir <directory>` | Absent: version-pinned HTTPS release source. Test-only flat local source, still checksum-verified, without network fallback. |

No additional product options or aliases exist. Empty or relative `XDG_*` values count as unset.
Explicit relative directories resolve against the invocation's working directory; empty values
are refused. POSIX options are case-sensitive separate tokens, once only, with no `--name=value`
form. PowerShell retains ordinary named-parameter/switch binding and its native diagnostics.
Uninstall accepts only its switch and the installation-directory option, plus Unix `--data-dir`;
explicit version, asset source and PATH-addition options are refused with uninstall.
Invalid versions and unrepresentable paths are refused before mutation. PATH insertion refuses
directories containing the platform PATH separator or a line break; spaces and apostrophes work.

#### Layout and activation

| Platform | Command | Private layout |
|---|---|---|
| Unix | `<install-dir>/opencode-mcp`, a link to `<data-dir>/versions/<version>-<rid>/opencode-mcp` | `<data-dir>/`: `owner`, optional `path.record`, `versions/<version>-<rid>/`, and a staging folder during a run |
| Windows | `<install-dir>\current\opencode-mcp.exe`, the native executable, not a wrapper | `current\` holds the complete payload. `<install-dir>\.opencode-mcp\` holds `owner`, optional `path.record`, and the staging and previous folders during a run |

**What is ours.** The owner record names the folder and the link, and says whether the script created the install
folder. With that record, the data folder on Unix, and `current` and `.opencode-mcp` on Windows, belong to the
scripts as a whole: an upgrade or a removal replaces or deletes them without a comparison, so a file that somebody
changed or put there is lost. Everything else stays: a non-empty folder without the record, a command that is not
our link or not below our `current`, any other `opencode-mcp` that the shell finds, and other files in the install
folder. The first three are refused as a collision. Records are data, never sourced or evaluated.

**Install and upgrade.** The scripts download the checksum file and the archive from
`https://github.com/opencode-dotnet/opencode-mcp/releases/download/v<version>/`. The archive needs exactly one
checksum entry: a lowercase 64-character SHA-256, two spaces and its exact name. They compare the hash, unpack
beside the installed version, check that the server is there, and only then switch: Unix renames a new link over the
old one; Windows moves `current` away and the new folder in its place, and moves the old one back if that fails.
If anything fails before the switch, the old version stays. The payload carries its checksum entry in `.installed`,
so a second run with the same version and hash changes nothing. There is no “latest” and no rule against a
downgrade. The scripts never execute the downloaded command.

**A stopped run.** Every run removes what is left in our folders beside the installed version. A run that was killed
halfway therefore needs only a second run; the owner record is written first and removed last for this.

**A file in use.** On Windows, the script opens the installed server alone before it moves its folder. While the
server runs, that fails and the installed version stays; no process is stopped. Virus scanners also hold new files
for a moment. So the script repeats an operation on our files for up to 10 seconds while Windows says that a file is in
use or denies the access.

**PATH** changes only on request and as the last step. If it fails, the server is installed and the script says so.
The record is written before the entry, and an entry that is gone needs no removal.

- Unix adds the install folder in one delimited, quoted block: `sh` uses `~/.profile`; `bash` uses the first
  existing `~/.bash_profile`, `~/.bash_login`, `~/.profile`, else creates `~/.profile`; `zsh` uses
  `${ZDOTDIR:-$HOME}/.zprofile`. Other content and the permissions stay. `fish` gets its own file
  `${XDG_CONFIG_HOME:-$HOME/.config}/fish/conf.d/opencode-mcp.fish`; an existing one is refused. Other shells
  refuse `--add-to-path`, not the installation. A removal takes out only the exact recorded block; a changed or
  doubled block is refused.
- Windows adds `<install-dir>\current` once to the raw user `Path` and keeps its registry kind and the other
  entries. Open windows get `WM_SETTINGCHANGE`; the machine PATH and the calling process stay as they are. A
  removal takes out our recorded entry; two of them are refused.
- An entry for our folder that the user had already is not ours and stays. An upgrade keeps our entry without the
  option. The change is for new sessions.

**Checksums** prove integrity, not who published the file; the HTTPS release source, or the local folder, is trusted.
A script that runs through a pipe cannot check itself. All definitions come before one call on the last line, so half
a script does nothing. The scripts configure no MCP client, start no daemon and install no prerequisite.

**Requirements.** Unix: the ordinary tools, `tar`, `curl` for downloads, and `sha256sum` on Linux or `shasum` on
macOS. Windows: Windows PowerShell 5.1 or PowerShell 7; 5.1 enables TLS 1.2 for downloads when needed. A removal needs
neither network nor archive tools. The scripts choose among the six native platforms, also for a shell under Rosetta or
a process of another architecture on Windows. They refuse other systems, 32-bit shells, and a Linux without glibc.

#### Results and diagnostics

| Exit (file/process invocation) | Meaning |
|---|---|
| `0` | Installed, already installed, uninstalled, or no owned installation found |
| `2` | Refused before the installation changed: a wrong option, an unsupported machine, a collision, or a wrong checksum |
| `1` | A download, file, activation, PATH or cleanup operation failed |

PowerShell reports wrong parameters itself. Through `iex` or an invoked scriptblock, a failure is a terminating
error, not an `exit` that closes the caller. `-Verbose` shows the cause of a failure. All output has the prefix
`opencode-mcp: `:

| Text | When |
|---|---|
| `Version must be an exact SemVer 2.0.0 value without a leading v.` | Wrong version |
| `Unknown option: <option>.` | Unix |
| `Option requires a value: <option>.` | Missing value, or one with a line break |
| `Option may be specified only once: <option>.` | Unix |
| `Uninstall accepts only the installation directory.` | Another option with uninstall; Unix also permits its data directory |
| `Unsupported platform: <os>/<architecture>.` | |
| `A 64-bit operating system and shell process are required.` | |
| `Linux requires glibc. On Alpine Linux, use the NuGet package: dotnet tool install -g OpenCodeDotNet.Mcp --version <version>` | |
| `The installed server is in use. Close the program that runs it, then try again.` | Windows, after 10 seconds |
| `Required command is unavailable: <name>.` | |
| `Install collision: <absolute-path>.` | A foreign folder or command |
| `Installation directory differs from the ownership record: <absolute-path>.` | Unix: our data folder belongs to a link in another folder |
| `Invalid checksum entry: <archive>.` | Missing, doubled or malformed entry |
| `SHA-256 mismatch: <archive>.` | |
| `PATH ownership is ambiguous: <startup-file-or-user-Path>.` | A changed or doubled entry, or a startup file that the script must not change |
| `Unsupported shell for --add-to-path: <shell>.` | Unix |
| `Installation failed during <phase>.` | `download`, `staging`, `activation`, `path`, `uninstall` or `cleanup` |
| `The server is installed, but PATH could not be changed` | Followed on Unix by the startup file |
| `Cleanup failed; retained owned directory: <absolute-path>.` | The next run tries again |

A success reports `Installed <version> (<rid>): <command>`, `Already installed <version> (<rid>): <command>`,
`Uninstalled opencode-mcp: <install-dir>` or `No owned installation: <install-dir>`. An installation also reports
`PATH unchanged.` or `PATH updated for future login sessions.`

## Licensing

The repository uses the MIT license in `LICENSE`; `THIRD-PARTY-NOTICES.md` carries the notices of
derived content and of the libraries that go into the packages. [Native AOT](#native-aot) says how the build adds
the license files and compares the notices. Polly's BSD-3-Clause copyright, conditions and disclaimer remain in the notices.

The Docker image also carries OpenCode's program, unchanged, with OpenCode's MIT license in `/opt/opencode/LICENSE`. That program contains Bun and
many npm libraries. OpenCode brings no notices for them, neither in its npm packages nor in its own image, so ours has none either.
