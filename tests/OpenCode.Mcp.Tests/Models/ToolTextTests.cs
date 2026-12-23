using System.Globalization;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Testably.Abstractions;

namespace OpenCode.Mcp.Tests.Models;

/// <summary>
/// Shows whether models understand the tools' texts. Nothing here runs unless a filter names it, so never in CI.
/// </summary>
[Explicit]
public sealed class ToolTextTests
{
    private const int MaxOutputTokens = 4_000;
    private const string System = "You are a coding agent. You work in the directory C:/repos/shop on Windows.";
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };
    /// <summary>US dollars for a million input and output tokens.</summary>
    private static readonly Dictionary<string, (double Input, double Output)> Prices = new(StringComparer.Ordinal)
    {
        ["claude-haiku-5-5"] = (0.10, 0.50),
        ["claude-sonnet-5-6"] = (2.00, 10.00),
        ["claude-opus-5-6"] = (4.00, 20.00),
        ["gpt-6-luna"] = (0.10, 0.50),
        ["gpt-6.3-astra"] = (8.00, 40.00),
    };
    private readonly RealFileSystem _files = new();

    /// <summary>Without a model and without a key: each check accepts its right answer, and each part of it can fail.</summary>
    [Test]
    public async Task FindMistakes_Should_Accept_The_Right_Answer_And_Refuse_Each_Wrong_One()
    {
        var all = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in await ReadCasesAsync())
        {
            var tools = await ReadToolsAsync(item);
            await Assert.That(item.FindMistakes(ModelCase.ToContent(item.Right))).IsEmpty().Because(item.Name + ": the right answer");
            var found = new HashSet<string>(StringComparer.Ordinal);
            foreach (var wrong in item.Wrong.Select(static wrong => wrong?.AsArray() ?? []))
            {
                var mistakes = item.FindMistakes(ModelCase.ToContent(wrong));
                await Assert.That(mistakes).IsNotEmpty().Because(item.Name + ": " + wrong.ToJsonString());
                found.UnionWith(mistakes.Select(static mistake => mistake.Split(':')[0]));
            }

            await Assert.That(item.Expect.Parts.Except(found, StringComparer.Ordinal)).IsEmpty()
                .Because(item.Name + ": no wrong answer for this part");
            all.UnionWith(found);
            foreach (var call in item.Calls)
            {
                var tool = tools.SingleOrDefault(tool => (string?)tool?["name"] == (string?)call["call"]);
                var known = tool?["input_schema"]?["properties"]?.AsObject().Select(static input => input.Key) ?? [];
                var used = call["input"]?.AsObject().Select(static input => input.Key) ?? ["input"];
                await Assert.That(used.Except(known, StringComparer.Ordinal)).IsEmpty()
                    .Because($"{item.Name}: {call["call"]} does not have these inputs");
            }
        }

        await Assert.That(all).Contains("session");
    }

    /// <summary>
    /// Costs money. Asks the model in OPENCODE_MCP_TEST_MODEL for the next step of each case.
    /// Every answer goes into a report beside the test program.
    /// </summary>
    [Test]
    public async Task Model_Should_Take_The_Right_Next_Step(CancellationToken token)
    {
        var model = ReadVariable("OPENCODE_MCP_TEST_MODEL");
        var (inputPrice, outputPrice) = Prices[model];
        var samples = int.Parse(Environment.GetEnvironmentVariable("OPENCODE_MCP_TEST_SAMPLES") ?? "3", CultureInfo.InvariantCulture);
        var all = await ReadCasesAsync();
        var names = Environment.GetEnvironmentVariable("OPENCODE_MCP_TEST_CASES")?.Split(',') ?? [.. all.Select(static item => item.Name)];
        var cases = names.Select(name => all.Single(item => item.Name == name)).ToArray();
        using var http = new HttpClient
        {
            BaseAddress = new Uri(IsOpenAi(model) ? "https://api.openai.com" : "https://api.anthropic.com"),
            Timeout = TimeSpan.FromMinutes(5),
        };
        http.DefaultRequestHeaders.Add(IsOpenAi(model) ? "Authorization" : "x-api-key",
            IsOpenAi(model) ? "Bearer " + ReadVariable("OPENAI_API_KEY") : ReadVariable("ANTHROPIC_API_KEY"));
        http.DefaultRequestHeaders.Add("anthropic-version", "2026-10-21");
        var table = new StringBuilder("| Case | Right | Mistakes |\n|---|---|---|\n");
        var (answers, failures, cost) = (new StringBuilder(), new List<string>(), 0.0);
        try
        {
            foreach (var item in cases)
            {
                var mistakes = new List<string>();
                var (right, answered) = (0, 0);
                for (var sample = 0; sample < samples; sample++)
                {
                    var answer = await AskAsync(http, model, item, token);
                    cost += ReadTokens(answer, "input_tokens") * inputPrice / 1_000_000;
                    cost += ReadTokens(answer, "output_tokens") * outputPrice / 1_000_000;
                    answers.Append(item.Name).Append(": ").AppendLine(answer.ToJsonString());
                    if ((string?)answer["stop_reason"] is not ("end_turn" or "tool_use") || (string?)answer["model"] != model)
                    {
                        // An overloaded service or a cut answer says nothing about the texts.
                        mistakes.Add("NO ANSWER: " + answer.ToJsonString());
                        continue;
                    }

                    var found = item.FindMistakes(answer["content"]?.AsArray() ?? []);
                    answered++;
                    right += found.Count == 0 ? 1 : 0;
                    mistakes.AddRange(found);
                }

                var name = item.Watch ? item.Name + " (only watched)" : item.Name;
                table.Append(CultureInfo.InvariantCulture, $"| {name} | {right} of {answered} | {string.Join("<br>", mistakes)} |\n");
                failures.AddRange(item.Watch ? [] : mistakes.Select(mistake => item.Name + ": " + mistake));
            }
        }
        finally
        {
            table.Append(CultureInfo.InvariantCulture, $"\nCost: ${cost:0.000}\n");
            var report = _files.Path.Combine(AppContext.BaseDirectory, $"tool-texts-{model}.md");
            await _files.File.WriteAllTextAsync(report, $"# {model}\n\n{table}\n## Answers\n\n{answers}", CancellationToken.None);
        }

        await Assert.That(failures).IsEmpty();
    }

    private static async Task<JsonNode> AskAsync(HttpClient http, string model, ModelCase item, CancellationToken token)
    {
        var request = new JsonObject
        {
            ["model"] = model,
            ["max_tokens"] = MaxOutputTokens,
            ["output_config"] = new JsonObject { ["effort"] = "medium" },
            ["system"] = System,
            ["tools"] = await ReadToolsAsync(item),
            ["messages"] = item.ToMessages(),
        };
        using var response = IsOpenAi(model)
            ? await http.PostAsJsonAsync("/v1/responses", OpenAiForm.ToRequest(request), token)
            : await http.PostAsJsonAsync("/v1/messages", request, token);
        var answer = await response.Content.ReadFromJsonAsync<JsonNode>(token)
            ?? throw new InvalidOperationException("The API sent an empty answer.");
        return IsOpenAi(model) ? OpenAiForm.ToAnswer(answer) : answer;
    }

    private static bool IsOpenAi(string model) => model.StartsWith("gpt-", StringComparison.Ordinal);

    private static string ReadVariable(string name) => Environment.GetEnvironmentVariable(name)
        ?? throw new InvalidOperationException($"Set {name}. This test costs money.");

    private static int ReadTokens(JsonNode answer, string kind) => (int?)answer["usage"]?[kind] ?? 0;

    /// <summary>
    /// Reads the approved list, in the form of a `tools/list` result. When the server has the tools, its own list takes this place.
    /// </summary>
    private static async Task<JsonArray> ReadToolsAsync(ModelCase item)
    {
        var listed = (await ReadAsync<JsonNode>("tools.json"))["tools"]!.AsArray().Where(tool => item.Reply || (string?)tool!["name"] != "reply");
        var own = item.OwnTools ? (await ReadAsync<JsonNode>("own-tools.json"))["tools"]!.AsArray() : [];
        return [.. listed.Concat(own).Select(static tool => new JsonObject
        {
            ["name"] = tool!["name"]!.DeepClone(),
            ["description"] = tool["description"]!.DeepClone(),
            ["input_schema"] = tool["inputSchema"]!.DeepClone(),
        })];
    }

    private static async Task<ModelCase[]> ReadCasesAsync() => await ReadAsync<ModelCase[]>("cases.json");

    private static async Task<T> ReadAsync<T>(string name)
    {
        await using var stream = typeof(ToolTextTests).Assembly.GetManifestResourceStream("Fixtures.Models." + name)
            ?? throw new InvalidOperationException("The fixture is missing: " + name);
        return await JsonSerializer.DeserializeAsync<T>(stream, Json) ?? throw new InvalidOperationException("The fixture is empty: " + name);
    }
}
