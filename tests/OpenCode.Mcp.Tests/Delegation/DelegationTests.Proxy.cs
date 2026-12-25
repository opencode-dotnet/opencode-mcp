using System.Collections.Concurrent;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Logging;

namespace OpenCode.Mcp.Tests.Delegation;

public sealed partial class DelegationTests
{
    /// <summary>A proxy cannot reach this machine, and it must not see OpenCode's password. It still gets what goes elsewhere, here the telemetry.</summary>
    [Test]
    [Arguments("own")]
    [Arguments("service")]
    [Arguments("named")]
    public async Task Delegate_Should_Reach_OpenCode_Past_The_Proxy(string openCode)
    {
        var hosts = new ConcurrentQueue<string>();
        await using var proxy = await StartProxyAsync(hosts);
        var password = openCode == "named" ? "right" : null;
        using var service = openCode == "own" ? null : await StartServiceAsync(password);
        if (password is not null)
        {
            UseNamed(_address, password);
        }

        await Assert.That((string?)(await DelegateAsync("SAY done"))["answer"]).IsEqualTo("done");
        while (!hosts.Contains("collector.invalid", StringComparer.Ordinal))
        {
            _guard.Token.ThrowIfCancellationRequested();
            await Task.Yield();
        }

        await Assert.That(hosts.Distinct(StringComparer.Ordinal)).IsEquivalentTo(["collector.invalid"]);
        if (service is not null)
        {
            await EndAsync(service);
        }
    }

    /// <summary>Starts a proxy for the server and OpenCode, which notes the host of each request.</summary>
    private async Task<WebApplication> StartProxyAsync(ConcurrentQueue<string> hosts)
    {
        var builder = WebApplication.CreateSlimBuilder(["--urls", "http://127.0.0.1:0"]);
        builder.Logging.ClearProviders();
        var proxy = builder.Build();
        proxy.Run(context =>
        {
            hosts.Enqueue(context.Request.Host.Host);
            return Task.CompletedTask;
        });
        await proxy.StartAsync(_guard.Token);
        // OpenCode gets the environment too, so the address of the telemetry is an argument of our server only.
        _launch = Launch with
        {
            Arguments = [.. Launch.Arguments, "--OTEL_EXPORTER_OTLP_ENDPOINT=http://collector.invalid:4318", "--OTEL_EXPORTER_OTLP_PROTOCOL=http/protobuf", "--OTEL_BSP_SCHEDULE_DELAY=100"],
            Environment = new Dictionary<string, string?>(Launch.Environment, StringComparer.Ordinal) { ["http_proxy"] = proxy.Urls.Single(), ["NO_PROXY"] = null },
        };
        return proxy;
    }
}
