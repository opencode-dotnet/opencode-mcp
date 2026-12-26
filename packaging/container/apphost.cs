#:package Aspire.Hosting.AppHost@17.0.2
#:package YamlDotNet@18.1.2
#:property UserSecretsId=opencode-mcp-container

// Starts opencode-mcp and OpenCode in a container, with the logins of this machine: dotnet run apphost.cs
// To copy only some of the logins, name their providers: dotnet run apphost.cs -- --logins anthropic,openai
using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using Aspire.Hosting.ApplicationModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

const string Name = "opencode-mcp";
// Aspire keeps the token and the folder for each environment, and the first start is in another one than the next.
Environment.SetEnvironmentVariable("DOTNET_ENVIRONMENT", "Development");
var builder = DistributedApplication.CreateBuilder(args);
var only = builder.Configuration["logins"]?.Split(',', StringSplitOptions.TrimEntries);
var projects = builder.AddParameter("projects").WithDescription("The folder with your projects. OpenCode can change everything in it.");
var token = builder.AddParameter("token", new GenerateParameterDefault { MinLength = 32, Special = false }, secret: true, persist: true);

builder.AddContainer(Name, "ghcr.io/opencode-dotnet/opencode-mcp")
    .WithContainerName(Name)
    .WithHttpEndpoint(port: 5099, targetPort: 8080)
    .WithVolume(Name, "/data")
    .WithEnvironment("OPENCODE_MCP_PROJECTS", projects)
    .WithEnvironment("OPENCODE_MCP_HTTP_TOKEN", token)
    .WithEnvironment("GIT_USER_NAME", await GitAsync("user.name"))
    .WithEnvironment("GIT_USER_EMAIL", await GitAsync("user.email"))
    .WithEnvironment("OPENCODE_MCP_ASPIRE", "1")
    .WithHttpHealthCheck("/mcp", 401)
    .WithOtlpExporter()
    // The folder is known only when the user has answered.
    .OnBeforeResourceStarted(async (container, _, stop) =>
        container.Annotations.Add(new ContainerMountAnnotation(Path.GetFullPath((await projects.Resource.GetValueAsync(stop))!), "/projects", ContainerMountType.BindMount, isReadOnly: false)))
    .OnResourceReady(async (container, ready, stop) =>
    {
        var log = ready.Services.GetRequiredService<ResourceLoggerService>().GetLogger(container);
        try
        {
            try
            {
                await CopyLoginsAsync(log, stop);
            }
            finally
            {
                // The container waits for this before it looks which logins it has.
                await RunAsync(["docker", "exec", Name, "touch", "/run/logins"], "", stop);
            }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            log.LogError("The logins were not copied: {Reason} You can sign in there: docker exec -it opencode-mcp opencode auth login", error.Message);
        }
    });

builder.Build().Run();

// OpenCode exports and imports. It skips a login that it knows, also when the login has changed, so a changed one gets a new ID.
// Nothing is ever removed, because OpenCode also ends a removed login at some providers.
async Task CopyLoginsAsync(ILogger log, CancellationToken stop)
{
    var here = await ExportAsync(OperatingSystem.IsWindows() ? ["cmd", "/c", "opencode"] : ["opencode"], stop);
    if (here.Length == 0)
    {
        log.LogInformation("OpenCode has no logins on this machine. Sign in in the container: docker exec -it opencode-mcp opencode auth login");
        return;
    }

    foreach (var name in only?.Where(name => here.All(login => Text(login, "integrationID") != name)) ?? [])
    {
        log.LogWarning("OpenCode on this machine has no login of the provider {Provider}.", name);
    }

    var there = await ExportAsync(["docker", "exec", Name, "opencode"], stop);
    // The secret of an external login is not in OpenCode, and the login of an MCP server belongs to the configuration of this machine. Neither would work in the container.
    var useful = here.Where(login => Text(login["value"]!, "type") != "external" && !Text(login, "integrationID").StartsWith("mcp_", StringComparison.Ordinal)).ToArray();
    var (copied, failed) = (0, 0);
    foreach (var login in useful.Where(login => only is null || only.Contains(Text(login, "integrationID"))))
    {
        var known = there.Where(other => Text(other, "integrationID") == Text(login, "integrationID") && Text(other, "label") == Text(login, "label"));
        // A login that renews itself can be newer in the container. A 0 means that the provider has named no end, so it says nothing.
        if (known.Any(other => JsonNode.DeepEquals(other["value"], login["value"]) || ((long?)other["value"]!["expires"] is > 0 and var end && end >= (long?)login["value"]!["expires"])))
        {
            continue;
        }

        try
        {
            if (there.Any(other => Text(other, "id") == Text(login, "id")))
            {
                login["id"] = $"cred_{Guid.NewGuid():N}";
            }

            await RunAsync(["docker", "exec", "-i", Name, "opencode", "auth", "import"], $"[{login.ToJsonString()}]", stop);
            // The user can have chosen another login in the container. A changed one takes only the place of its own older copy.
            if ((bool)login["active"]! && (!known.Any() || known.Any(other => (bool)other["active"]!)))
            {
                await RunAsync(["docker", "exec", Name, "opencode", "auth", "switch", Text(login, "integrationID"), Text(login, "id")], "", stop, explainsOnOutput: true);
            }

            log.LogInformation("Copied the login {Label} of {Provider}.", Text(login, "label"), Text(login, "integrationID"));
            copied++;
        }
        // One login that fails, for example of a provider that a plugin brings, must not stop the others.
        catch (InvalidOperationException error)
        {
            log.LogWarning("The login {Label} of {Provider} does not work in the container: {Reason}", Text(login, "label"), Text(login, "integrationID"), error.Message);
            failed++;
        }
    }

    log.LogInformation("New logins in the container: {Copied}. Failed: {Failed}. Left out, because they belong to MCP servers or other programs: {LeftOut}.", copied, failed, here.Length - useful.Length);
}

static async Task<string> GitAsync(string name) => (await RunAsync(["git", "config", "--global", "--default", "", "--get", name], "", CancellationToken.None)).Trim();

static string Text(JsonNode login, string name) => (string)login[name]!;

static async Task<JsonNode[]> ExportAsync(string[] openCode, CancellationToken stop) =>
    [.. JsonNode.Parse(await RunAsync([.. openCode, "auth", "export"], "", stop))!.AsArray().Select(login => login!)];

// Only a command without a secret may set "explainsOnOutput": the output of `auth export` is the logins, and a message goes into the log.
static async Task<string> RunAsync(string[] command, string input, CancellationToken stop, bool explainsOnOutput = false)
{
    // Windows would read and write the names of the logins in the code page of the console.
    var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
    using var process = Process.Start(new ProcessStartInfo(command[0], command[1..])
    {
        RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
        StandardInputEncoding = utf8, StandardOutputEncoding = utf8, StandardErrorEncoding = utf8,
    })!;
    await process.StandardInput.WriteAsync(input);
    process.StandardInput.Close();
    var errors = process.StandardError.ReadToEndAsync(stop);
    var output = await process.StandardOutput.ReadToEndAsync(stop);
    await process.WaitForExitAsync(stop);
    return process.ExitCode == 0 ? output : throw new InvalidOperationException($"'{string.Join(' ', command)}' failed: {((explainsOnOutput ? output : "") + await errors).ReplaceLineEndings(" ").Trim()}");
}
