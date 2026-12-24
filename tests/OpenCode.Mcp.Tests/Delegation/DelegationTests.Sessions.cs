using System.Text.Json;
using System.Text.Json.Nodes;
using OpenCode.Sdk;
using OpenCode.Sdk.Models;

namespace OpenCode.Mcp.Tests.Delegation;

public sealed partial class DelegationTests
{
    /// <summary>
    /// The user says "continue what OpenCode did yesterday", and the calling model has only a word or a directory. A session of the user must not look like one of ours, and "none" must say why.
    /// </summary>
    [Test]
    [Arguments(null, null, false, "Old shop|Cart|Login test", null)]
    [Arguments("LOGIN", null, false, "Login test", null)]
    [Arguments("login", null, true, "Login test (fork #1)|Login page|Login test", null)]
    [Arguments(null, "shop", false, "Cart|Login test", null)]
    [Arguments("page", null, false, "", "1 of the user's own match")]
    [Arguments("test login", null, false, "", "a single word finds more")]
    public async Task Sessions_Should_Find_What_The_User_Means(string? query, string? directory, bool all, string titles, string? note)
    {
        using var service = await StartServiceAsync();
        using var user = await ConnectUserAsync();
        var shop = _files.Path.Combine(Launch.WorkingDirectory, "shop");
        var login = await AddSessionAsync(user, "Login test", shop);
        await CallToolAsync("delegate", "prompt", "SAY done", "session_id", login);
        await AddSessionAsync(user, "Cart", _files.Path.Combine(shop, "cart"));
        await AddSessionAsync(user, "Old shop", shop + "-old");
        await AddSessionAsync(user, "Login page", shop, isOurs: false);
        await user.Sessions.GetSessionClient(login).ForkAsync(new SessionForkRequest(), cancellationToken: _guard.Token);
        await AddSessionAsync(user, "Login of a subagent", shop, parentId: login);
        await user.Sessions.GetSessionClient(await AddSessionAsync(user, "Login in the archive", shop)).UpdateAsync(new SessionUpdateRequest { Archived = true }, cancellationToken: _guard.Token);

        // The calling model writes a path in its own way.
        var list = await ReadAsync(await CallToolAsync("sessions", "query", query, "directory", directory is null ? null : shop.Replace('\\', '/') + "/", "all", all));

        await Assert.That(Titles(list)).IsEqualTo(titles);
        await Assert.That(list["sessions"]!.AsArray().Count(static item => (bool)item!["ours"]!)).IsEqualTo(all ? 1 : list["sessions"]!.AsArray().Count);
        await Assert.That(note is null ? list["notes"] is null : Notes(list).Contains(note, StringComparison.Ordinal)).IsTrue();
        await EndAsync(service);
    }

    /// <summary>OpenCode's cursor knows nothing of our inputs, so the second page could belong to another list.</summary>
    [Test]
    public async Task Sessions_Should_Go_On_With_The_Same_Inputs()
    {
        using var service = await StartServiceAsync();
        using var user = await ConnectUserAsync();
        await AddSessionAsync(user, "older", Launch.WorkingDirectory, isOurs: false);
        await AddSessionAsync(user, "ours", Launch.WorkingDirectory);
        await AddSessionAsync(user, "elsewhere", Launch.OwnedRoot, isOurs: false);
        for (var i = 0; i < 50; i++)
        {
            await AddSessionAsync(user, "other", Launch.WorkingDirectory, isOurs: false);
        }

        var first = await ReadAsync(await CallToolAsync("sessions", "directory", Launch.WorkingDirectory, "all", true));
        var second = await ReadAsync(await CallToolAsync("sessions", "cursor", (string?)first["next_cursor"]));
        await Assert.That(Titles(second)).IsEqualTo("ours|older");
        await Assert.That(second["next_cursor"]).IsNull();
        await Assert.That(Titles(await ReadAsync(await CallToolAsync("sessions")))).IsEqualTo("ours").Because("the user's own must not hide it");

        await Assert.That(Text(await CallToolAsync("sessions", "cursor", (string?)first["next_cursor"], "all", true))).Contains("Pass nothing else");
        await Assert.That(Text(await CallToolAsync("sessions", "cursor", "ses_1"))).Contains("Leave it out");
        await EndAsync(service);
    }

    /// <summary>The turn has ended, but a background job works, or a subagent that the user has asked something. The list must say the same as <c>wait</c>.</summary>
    [Test]
    public async Task Sessions_Should_Call_A_Task_Running_While_Something_Works_For_It()
    {
        using var service = await StartServiceAsync();
        using var user = await ConnectUserAsync();
        var report = await ReadUntilAsync(await DelegateAsync("CALL shell {\"command\":\"node -e \\\"setTimeout(()=>0,60000)\\\"\",\"description\":\"build\",\"background\":true}\nSAY started", waitSeconds: 0), "answer");
        await Assert.That(Text(await CallToolAsync("sessions"))).Contains("\"running\"");
        await CallToolAsync("cancel", "session_id", (string?)report["session_id"]);
        await Assert.That(Text(await CallToolAsync("sessions"))).Contains("\"idle\"");

        var subagent = await AddSessionAsync(user, "part", Launch.WorkingDirectory, parentId: (string?)report["session_id"]);
        await user.Sessions.GetSessionClient(subagent).PromptAsync(new SessionPromptRequest { Text = "HOLD\nSAY part" }, cancellationToken: _guard.Token);
        await Model.WaitUntilHeldAsync(_guard.Token);
        await Assert.That(Text(await CallToolAsync("sessions"))).Contains("\"running\"");
        Model.Release();
        await EndAsync(service);
    }

    private static string Titles(JsonNode list) => string.Join('|', list["sessions"]!.AsArray().Select(static item => (string?)item!["title"]));

    private async Task<string> AddSessionAsync(OpenCodeClient user, string title, string directory, bool isOurs = true, string? parentId = null)
    {
        _files.Directory.CreateDirectory(directory);
        var created = await user.Sessions.CreateSessionAsync(new SessionCreateRequest
        {
            Title = title,
            ParentId = parentId,
            Location = new LocationPublicRef { Directory = directory },
            Metadata = new(new Dictionary<string, JsonElement>(StringComparer.Ordinal) { [isOurs ? "opencode_mcp" : "other"] = JsonElement.Parse("{}") }),
        }, cancellationToken: _guard.Token);
        return created.Session.Id;
    }
}
