using System.Globalization;
using System.Text.Json.Nodes;

namespace OpenCode.Mcp.Tests.Models;

/// <summary>One mistake that a model can make with the tools: the talk before it, and what its next step must look like.</summary>
/// <param name="Name">The short name in the report.</param>
/// <param name="Mistake">What a model does wrong here.</param>
/// <param name="Talk">The user's words, earlier answers and earlier calls with prepared results.</param>
/// <param name="Expect">The check of the next step.</param>
/// <param name="Right">A prepared answer that the check must accept.</param>
/// <param name="Wrong">Prepared answers that the check must refuse, at least one for each part of it.</param>
/// <param name="Reply">Whether the user lets the model answer OpenCode's requests, so that the list has `reply`.</param>
/// <param name="OwnTools">Whether the model also has tools of its own for files and the shell.</param>
/// <param name="Watch">Whether the case only reports and never fails.</param>
internal sealed record ModelCase(string Name, string Mistake, JsonArray Talk, Expectation Expect, JsonArray Right, JsonArray Wrong,
    bool Reply = false, bool OwnTools = false, bool Watch = false)
{
    /// <summary>Gets every prepared call, right or wrong.</summary>
    internal IEnumerable<JsonObject> Calls => Talk.Concat(Right).Concat(Wrong.SelectMany(static wrong => wrong?.AsArray() ?? []))
        .OfType<JsonObject>().Where(static step => step.ContainsKey("call"));

    /// <summary>Names every mistake in an answer of the Claude API. A session that never appeared in the talk is one in every case.</summary>
    internal IReadOnlyList<string> FindMistakes(JsonArray content)
    {
        var talk = Talk.ToJsonString();
        return [.. Expect.FindMistakes(content), .. content.Select(static block => (string?)block?["input"]?["session_id"])
            .Where(session => session is not null && !talk.Contains($"\"{session}\"", StringComparison.Ordinal))
            .Select(static session => $"session: '{session}' never appeared")];
    }

    /// <summary>Writes the talk as messages of the Claude API.</summary>
    internal JsonArray ToMessages()
    {
        var messages = new JsonArray();
        foreach (var step in Talk)
        {
            if (step is JsonValue words)
            {
                messages.Add(new JsonObject { ["role"] = "user", ["content"] = words.GetValue<string>() });
                continue;
            }

            messages.Add(new JsonObject { ["role"] = "assistant", ["content"] = ToContent([step?.DeepClone()], messages.Count) });
            if (step?["result"] is { } result)
            {
                messages.Add(new JsonObject
                {
                    ["role"] = "user",
                    ["content"] = new JsonArray(new JsonObject
                    {
                        ["type"] = "tool_result",
                        ["tool_use_id"] = ToId(messages.Count - 1, 0),
                        ["content"] = result is JsonValue text ? text.GetValue<string>() : result.ToJsonString(),
                    }),
                });
            }
        }

        return messages;
    }

    /// <summary>Writes prepared steps of a model in the form in which the Claude API returns them.</summary>
    internal static JsonArray ToContent(JsonArray steps, int message = 0) => [.. steps.Select((step, index) => step?["say"] is { } words
        ? new JsonObject { ["type"] = "text", ["text"] = words.DeepClone() }
        : new JsonObject
        {
            ["type"] = "tool_use",
            ["id"] = ToId(message, index),
            ["name"] = step?["call"]?.DeepClone(),
            ["input"] = step?["input"]?.DeepClone(),
        })];

    private static string ToId(int message, int index) => string.Create(CultureInfo.InvariantCulture, $"toolu_{message}_{index}");
}
