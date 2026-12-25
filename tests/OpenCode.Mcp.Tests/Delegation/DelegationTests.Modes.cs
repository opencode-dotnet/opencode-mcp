using System.Text.Json;
using ModelContextProtocol.Protocol;
using OpenCode.Sdk.Models;

namespace OpenCode.Mcp.Tests.Delegation;

public sealed partial class DelegationTests
{
    /// <summary>The user decides for each kind who answers. A dialog that the user closes is a no, and then the calling agent must not be asked instead.</summary>
    [Test]
    [Arguments("ask-user-or-orchestrator", "ask-user-or-orchestrator", "accept", "user: permission, user: question")]
    [Arguments("ask-user-or-orchestrator", "ask-user-or-orchestrator", "cancel", "user: permission, user: question")]
    [Arguments("ask-user-or-orchestrator", "ask-user-or-orchestrator", null, "agent: permission, agent: question")]
    [Arguments("ask-user", "orchestrator", "accept", "user: permission, agent: question")]
    [Arguments("orchestrator", "ask-user", "accept", "agent: permission, user: question")]
    [Arguments("auto", "orchestrator", "accept", "agent: question")]
    [Arguments("orchestrator", "ask-user", "accept", "agent: permission, user: question", true)]
    [Arguments("ask-user-or-orchestrator", "ask-user-or-orchestrator", null, "agent: permission, agent: question", true)]
    public async Task Delegate_Should_Ask_Who_The_User_Has_Named(string permissions, string questions, string? action, string expected, bool overHttp = false)
    {
        if (overHttp)
        {
            UseHttp();
        }

        await WriteSecretAsync();
        Configure("{}", permissions, questions: questions);
        var asked = new List<string>();
        if (action is not null)
        {
            AnswerWith(_ =>
            {
                asked.Add(_dialogs[^1].Message.Contains("permission", StringComparison.Ordinal) ? "user: permission" : "user: question");
                return Task.FromResult(new ElicitResult { Action = action, Content = new Dictionary<string, JsonElement>(StringComparer.Ordinal) { ["decision"] = JsonElement.Parse("\"once\""), ["q0"] = JsonElement.Parse("\"A\"") } });
            });
        }

        var report = await DelegateAsync("""
            CALL read {"path":".env"}
            CALL question {"questions":[{"question":"Which one?","header":"Choice","options":[{"label":"A","description":"a"}]}]}
            SAY done
            """);
        while ((string?)report["status"] == "input_required")
        {
            var kind = (string)report["requests"]![0]!["kind"]!;
            asked.Add("agent: " + kind);
            report = await ReadAsync(await ReplyAsync(report, kind == "permission" ? """{"decision":"once"}""" : """{"answers":{"q0":"A"}}"""));
        }

        await Assert.That(string.Join(", ", asked)).IsEqualTo(expected);
        await Assert.That((string?)report["answer"]).IsEqualTo("done");
        await Assert.That(Model.Requests.Last().Contains("in-the-file", StringComparison.Ordinal)).IsEqualTo(action != "cancel");
    }

    /// <summary>The calling agent must not be faster than the user. But a question that is too long for a dialog would be lost, so it goes to the agent although the client can show dialogs.</summary>
    [Test]
    public async Task Reply_Should_Leave_To_The_User_What_A_Dialog_Can_Show()
    {
        Configure("{}", "ask-user-or-orchestrator");
        AnswerWith("accept", """{"decision":"once"}""");
        using var service = await StartServiceAsync();
        using var user = await ConnectUserAsync();
        var report = await DelegateAsync("HOLD\nSAY done", waitSeconds: 0);
        await Model.WaitUntilHeldAsync(_guard.Token);
        var session = user.Sessions.GetSessionClient((string)report["session_id"]!);
        var request = (await session.CreatePermissionAsync(new SessionPermissionCreateRequest { Action = "read", Resources = ["first.env"] }, cancellationToken: _guard.Token)).Permission.Id;
        await Assert.That(Text(await CallToolAsync("reply", "session_id", (string?)report["session_id"], "request_id", request, "decision", "once"))).Contains("[request_not_for_you]").And.Contains("`wait` asks the user");

        foreach (var count in new[] { 31, 300 })
        {
            var options = Enumerable.Range(1, count).Select(static number => new FormOption { Value = new string('v', number), Label = "one" }).ToArray();
            await session.CreateFormAsync(new SessionFormCreateRequest { Title = "Many", Fields = [new FormStringField { Key = "one", Options = options }] }, cancellationToken: _guard.Token);
        }

        report = await WaitAsync(report, waitSeconds: 0);
        await Assert.That(_dialogs).HasSingleItem();
        await Assert.That(Notes(report)).Contains("Nobody could answer a question").Because("300 long choices do not fit into a result");
        await Assert.That(Text(await ReplyAsync(report, """{"answers":{"one":"vvv"}}""", waitSeconds: 0))).Contains("Sent `answers`");
        Model.Release();
        await EndAsync(service);
    }
}
