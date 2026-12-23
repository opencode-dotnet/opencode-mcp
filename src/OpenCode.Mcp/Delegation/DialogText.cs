using System.Globalization;
using System.Text.RegularExpressions;

namespace OpenCode.Mcp.Delegation;

/// <summary>
/// Prepares text that comes from OpenCode's model or from an MCP server for a dialog. It must not look like the words of this server, hide something, or push the
/// request out of sight.
/// </summary>
internal static partial class DialogText
{
    private const int MostParts = 8;

    /// <summary>Makes one line of the text. A line break and a character that nobody can see become visible, and a cut says how much is missing.</summary>
    public static string Show(string text, int longest = 600)
    {
        var line = Hidden().Replace(LineBreak().Replace(text, " \u23CE "), "\uFFFD");
        if (line.Length <= longest)
        {
            return line;
        }

        var end = char.IsHighSurrogate(line[longest - 1]) ? longest - 1 : longest;
        return string.Create(CultureInfo.InvariantCulture, $"{line[..end]} [CUT: {line.Length - end} more characters are not shown]");
    }

    /// <summary>Shows what an action is for. OpenCode names each part of a command by itself, so each one gets its own line, and all together are not longer than one text.</summary>
    public static string Show(string action, IReadOnlyList<string> resources)
    {
        if (resources.Count == 1)
        {
            return Show($"{action}: {resources[0]}");
        }

        var lines = resources.Take(MostParts).Select(resource => "\n- " + Show(resource, 600 / Math.Min(resources.Count, MostParts)));
        var rest = resources.Count > MostParts ? string.Create(CultureInfo.InvariantCulture, $"\n[CUT: {resources.Count - MostParts} more are not shown]") : "";
        return $"{Show(action, 60)}:{string.Concat(lines)}{rest}";
    }

    /// <summary>Says whether a dialog shows the text exactly as it is.</summary>
    public static bool IsShownInFull(string text, int longest) => text.Length <= longest && Show(text, longest) == text;

    [GeneratedRegex(@"\r\n|[\n\r\u0085\u2028\u2029]", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex LineBreak();

    [GeneratedRegex(@"[\p{Cc}\p{Cf}]", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Hidden();
}
