using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace OpenCode.Mcp.Delegation;

/// <summary>
/// Prepares text that comes from OpenCode's model or from an MCP server for a dialog. It must not look like the words of this server, hide something, or push the
/// request out of sight.
/// </summary>
internal static partial class DialogText
{
    private const int MostParts = 8;

    /// <summary>A longer text for the calling agent is cut, and so the agent has not seen all of it.</summary>
    public const int LongestForAgent = 4000;

    /// <summary>Makes one line of the text. A line break and a character that nobody can see become visible, and a cut says how much is missing.</summary>
    public static string Show(string text, int longest = 600)
    {
        return Cut(string.Concat(LineBreak().Replace(text, " \u23CE ").EnumerateRunes().Select(static rune => IsHidden(rune) ? Rune.ReplacementChar : rune)), longest);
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

    /// <summary>Shows an action to the calling agent, which reads a result and no window, and cannot look into OpenCode.</summary>
    public static string ShowForAgent(string action, IReadOnlyList<string> resources) =>
        Cut($"{Show(action, int.MaxValue)}:{string.Concat(resources.Select(resource => (resources.Count == 1 ? " " : "\n- ") + Show(resource, int.MaxValue)))}", LongestForAgent);

    /// <summary>Says whether a dialog shows the text exactly as it is.</summary>
    public static bool IsShownInFull(string text, int longest) => text.Length <= longest && Show(text, longest) == text;

    private static string Cut(string line, int longest)
    {
        if (line.Length <= longest)
        {
            return line;
        }

        var end = char.IsHighSurrogate(line[longest - 1]) ? longest - 1 : longest;
        return string.Create(CultureInfo.InvariantCulture, $"{line[..end]} [CUT: {line.Length - end} more characters are not shown]");
    }

    [GeneratedRegex(@"\r\n|[\n\r\u0085\u2028\u2029]", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex LineBreak();

    /// <summary>
    /// Says whether nobody can see a character. Letters can be empty too, and variation selectors can carry a hidden text. Only U+FE0F stays, because it stands after many emoji.
    /// </summary>
    private static bool IsHidden(Rune rune) => rune.Value is 0x034F or 0x115F or 0x1160 or 0x17B4 or 0x17B5 or 0x2800 or 0x3164 or 0xFFA0 or (>= 0xFE00 and < 0xFE0F) or (>= 0xE0100 and <= 0xE01EF)
        || Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.OtherNotAssigned or UnicodeCategory.PrivateUse;
}
