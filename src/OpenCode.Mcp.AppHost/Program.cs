using OpenCode.Mcp.AppHost;
using OpenCode.Mcp.Tests.Delegation.Support;

var builder = DistributedApplication.CreateBuilder(args);
var isWhole = builder.Configuration["OpenCode"] != "false";
var server = AppHostComposition.Configure(builder, keepsToken: isWhole);
// The application lifetime owns cancellation for the development entry point.
if (!isWhole)
{
    await RunAsync().ConfigureAwait(false);
    return;
}

var model = await ScriptedModel.StartAsync(CancellationToken.None).ConfigureAwait(false);
await using (model.ConfigureAwait(false))
{
    model.Release();
    await DevelopmentEnvironment.AddAsync(builder, server, model.Configuration).ConfigureAwait(false);
    await RunAsync().ConfigureAwait(false);
}

async Task RunAsync()
{
    var app = builder.Build();
    await using (app.ConfigureAwait(false))
    {
        await app.RunAsync(CancellationToken.None).ConfigureAwait(false);
    }
}
