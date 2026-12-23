using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace OpenCode.Mcp.Tests.Models;

/// <summary>Says what the next step of a model must be. Every pattern matches a whole value.</summary>
/// <param name="Tool">The tool of each call; without it a call is a mistake.</param>
/// <param name="Also">A tool that may be called in the same step, but not alone.</param>
/// <param name="With">Inputs that each call must have, with their values.</param>
/// <param name="Without">Values that no call may have for an input.</param>
/// <param name="Text">The answer without a call; without it an answer in words alone is a mistake.</param>
internal sealed record Expectation(string? Tool, string? Also, IReadOnlyDictionary<string, string>? With,
    IReadOnlyDictionary<string, string>? Without, string? Text)
{
    /// <summary>Gets the parts that can fail, by the name with which their reason starts.</summary>
    internal IEnumerable<string> Parts => [Step, .. With?.Keys ?? [], .. Without?.Keys.Select(static input => "no " + input) ?? []];

    private string Step => Tool is null ? "text" : "tool";

    /// <summary>Names every part that an answer of the Claude API misses; an empty list means that the answer is right.</summary>
    internal IReadOnlyList<string> FindMistakes(JsonArray content)
    {
        var calls = content.Where(static block => (string?)block?["type"] == "tool_use").ToArray();
        if (calls.Length == 0)
        {
            var text = string.Concat(content.Where(static block => (string?)block?["type"] == "text")
                .Select(static block => (string?)block?["text"]));
            return Matches(Text, text) ? [] : [$"{Step}: no call, but the words '{text}'"];
        }

        var mistakes = new List<string>();
        var expected = calls.Any(call => Matches(Tool, (string?)call?["name"]));
        foreach (var call in calls)
        {
            var (name, input) = ((string?)call?["name"], call?["input"]);
            if (expected && Matches(Also, name))
            {
                continue;
            }

            if (!Matches(Tool, name))
            {
                mistakes.Add($"{Step}: called {name} {input?.ToJsonString()}");
                continue;
            }

            mistakes.AddRange((With ?? new Dictionary<string, string>(StringComparer.Ordinal))
                .Where(part => !Matches(part.Value, input?[part.Key]?.ToString())).Select(part => $"{part.Key}: is '{input?[part.Key]}'"));
            mistakes.AddRange((Without ?? new Dictionary<string, string>(StringComparer.Ordinal))
                .Where(part => Matches(part.Value, input?[part.Key]?.ToString())).Select(part => $"no {part.Key}: is '{input?[part.Key]}'"));
        }

        return mistakes;
    }

    private static bool Matches(string? pattern, string? value) => pattern is not null && value is not null
        && Regex.IsMatch(value, $@"\A(?:{pattern})\z", RegexOptions.ExplicitCapture | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
}
