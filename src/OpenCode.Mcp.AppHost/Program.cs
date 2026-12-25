using OpenCode.Mcp.AppHost;
using OpenCode.Mcp.Tests.Delegation.Support;

var builder = DistributedApplication.CreateBuilder(args);
var isWhole = builder.Configuration["OpenCode"] != "false";
var server = AppHostComposition.Configure(builder, keepsToken: isWhole);
// The application lifetime owns cancellation for the development entry point.
var model = await ScriptedModel.StartAsync(CancellationToken.None).ConfigureAwait(false);
await using (model.ConfigureAwait(false))
{
    if (isWhole)
    {
        model.Release();
        DevelopmentEnvironment.Add(builder, server, model.Configuration);
    }

    var app = builder.Build();
    await using (app.ConfigureAwait(false))
    {
        await app.RunAsync(CancellationToken.None).ConfigureAwait(false);
    }
}
