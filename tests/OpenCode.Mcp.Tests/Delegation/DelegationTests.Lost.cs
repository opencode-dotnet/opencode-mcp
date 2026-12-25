using System.Text.Json.Nodes;
using ModelContextProtocol.Protocol;

namespace OpenCode.Mcp.Tests.Delegation;

public sealed partial class DelegationTests
{
    /// <summary>
    /// A client stops waiting, and the calling model repeats the call, often with another time to wait. The work must not be done twice. When the user wants the task once more, or has stopped it,
    /// it must be new.
    /// </summary>
    [Test]
    [Arguments("still works", "SAY done", 1)]
    [Arguments("has ended", "SAY done", 1)]
    [Arguments("was stopped", "SAY done", 2)]
    [Arguments("is another task", "SAY other", 2)]
    public async Task Delegate_Should_Go_On_When_A_Call_Was_Given_Up(string task, string prompt, int sessions)
    {
        await CallToolAsync("sessions");
        await GiveUpAsync(HeldAsync, "prompt", "HOLD\nSAY done", "directory", Launch.WorkingDirectory);
        var id = (string?)(await ReadAsync(await CallToolAsync("sessions")))["sessions"]![0]!["session_id"];
        Model.Release();
        if (task == "was stopped")
        {
            await CallToolAsync("cancel", "session_id", id);
        }
        else if (task == "has ended")
        {
            await CallToolAsync("wait", "session_id", id);
        }

        var report = await DelegateAsync("HOLD\n" + prompt, waitSeconds: 50);
        await Assert.That((string?)report["session_id"] == id).IsEqualTo(sessions == 1);
        await Assert.That(Notes(report).Contains("stopped waiting", StringComparison.Ordinal)).IsEqualTo(sessions == 1);
        await Assert.That((string?)report["answer"]).IsEqualTo(prompt[4..]);
        await Assert.That((await ReadAsync(await CallToolAsync("sessions")))["sessions"]!.AsArray().Count).IsEqualTo(sessions);

        var again = await DelegateAsync("HOLD\n" + prompt);
        await Assert.That((string?)again["session_id"]).IsNotEqualTo((string?)report["session_id"]).Because("the note says that this does the task anew");
    }

    /// <summary>A follow-up that was given up is in the session already, and a second one would do the work again.</summary>
    [Test]
    public async Task Delegate_Should_Not_Send_A_Follow_Up_Twice()
    {
        var id = (string?)(await DelegateAsync("SAY first"))["session_id"];
        await GiveUpAsync(HeldAsync, "prompt", "HOLD\nSAY second", "session_id", id);
        Model.Release();

        var report = await ReadAsync(await CallToolAsync("delegate", "prompt", "HOLD\nSAY second", "session_id", id));
        await Assert.That((string?)report["answer"]).IsEqualTo("second");
        await Assert.That(Model.Requests.Last().Split("SAY second").Length).IsEqualTo(2);
    }

    private Task HeldAsync() => Model.WaitUntilHeldAsync(_guard.Token);

    /// <summary>Calls <c>delegate</c> as a client that stops waiting while OpenCode works. The MCP C# client of version 2.3.1 loses its own message about that, so the test sends it. Over HTTP the client breaks the connection.</summary>
    private async Task GiveUpAsync(Func<Task> untilAsync, params string?[] inputs)
    {
        using var connection = CancellationTokenSource.CreateLinkedTokenSource(_guard.Token);
        var id = new RequestId("lost");
        var request = new JsonRpcRequest { Id = id, Method = RequestMethods.ToolsCall, Params = new JsonObject { ["name"] = "delegate", ["arguments"] = new JsonObject(inputs.Chunk(2).Select(static pair => KeyValuePair.Create(pair[0]!, (JsonNode?)pair[1]))) } };
        async Task CloseAsync()
        {
            await untilAsync();
            await (_overHttp ? connection.CancelAsync() : Client.SendNotificationAsync(NotificationMethods.CancelledNotification, new CancelledNotificationParams { RequestId = id }, cancellationToken: _guard.Token));
        }

        await Assert.That(async () => await Task.WhenAll(CloseAsync(), Client.SendRequestAsync(request, connection.Token))).Throws<OperationCanceledException>();
        // The server reads the two messages at the same time. A model needs longer than this for its next call.
        await CallToolAsync("sessions");
    }
}
