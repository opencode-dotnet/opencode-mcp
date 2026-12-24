using System.Text.RegularExpressions;
using Testably.Abstractions;

namespace OpenCode.Mcp.Tests.Repository;

/// <summary>Counts every place that silences a rule, so that none appears without a change of this list.</summary>
public sealed partial class SuppressionTests
{
    private static readonly string[] Extensions =
        [".cs", ".csproj", ".props", ".targets", ".rsp", ".yml", ".editorconfig", ".globalconfig", ".DotSettings"];

    private static readonly string[] Folders = ["src", "tests", "tools", ".github", "packaging"];

    private static readonly string[] Approved =
    [
        ".editorconfig [*.cs] suggestion | CA1008 CA1040 CA1308 CA1812 CA1819 IDE0032 IDE0290 MA0006 MA0180 MA0182 MA0186 MA0188 MA0189 MA0190 MA0191 MA0192 MA0193 MA0194 MA0196 MA0198 MA0199 MA0200 MA0203 RCS1140 RCS1141 S125 S2094 S2479 S4457 VSTHRD200 category-roslynator",
        ".editorconfig [*.cs] none | CA1031 CA1515 CA1848 MA0018 MA0038 MA0041 MA0181 MA0187 MA0197 S1118 S3925 S6602",
        ".editorconfig [*.{g.cs,generated.cs,designer.cs}] generated_code | true",
        ".editorconfig [tests/**/*.cs] none | CA1707 CA1716 CA2007 CS1591 MA0004 MA0042 VSTHRD111",
        ".github/workflows/ci.yml RunAnalyzers | false", // The Lint job runs them on the same sources.
        "src/OpenCode.Mcp/Delegation/DelegationTools.cs pragma warning disable | MEAI001 // Microsoft marks the attribute as experimental. It gives an input the approved name, which our C# naming rules do not allow.",
        "src/OpenCode.Mcp/Delegation/SessionCancellation.cs pragma warning disable | OPENCODE001 // The SDK marks the cancellation of a background job as experimental, and nothing else stops one.",
        "src/OpenCode.Mcp/Delegation/SessionSearch.cs pragma warning disable | OPENCODE001 // The SDK marks the list of background jobs as experimental, and nothing else has them.",
        "src/OpenCode.Mcp/Delegation/SessionWork.cs pragma warning disable | OPENCODE001 // The SDK marks the list of background jobs as experimental, and nothing else has them.",
    ];

    /// <summary>
    /// The repository silences exactly the approved rules, in the approved files. A rule that moves, disappears or is new
    /// changes the list above in the same pull request, which needs the maintainer's approval.
    /// </summary>
    [Test]
    public async Task Repository_Should_Silence_Only_The_Approved_Rules()
    {
        var files = new RealFileSystem();
        var root = AppContext.BaseDirectory;
        while (!files.File.Exists(files.Path.Combine(root, "OpenCode.Mcp.slnx")))
        {
            root = files.Path.GetDirectoryName(files.Path.TrimEndingDirectorySeparator(root))
                ?? throw new InvalidOperationException("Cannot locate OpenCode.Mcp.slnx above the test executable.");
        }

        var paths = Folders.SelectMany(folder => files.Directory.EnumerateFiles(files.Path.Combine(root, folder), "*", SearchOption.AllDirectories))
            .Concat(files.Directory.EnumerateFiles(root))
            .Where(path => Extensions.Contains(files.Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
            .Select(path => files.Path.GetRelativePath(root, path).Replace('\\', '/'))
            .Where(static path => !BuildOutput().IsMatch(path))
            .Order(StringComparer.Ordinal);

        var found = new List<string>();
        foreach (var path in paths)
        {
            var text = await files.File.ReadAllTextAsync(files.Path.Combine(root, path), TestContext.Current!.Execution.CancellationToken);
            var section = "";
            var entries = new List<(string Channel, string Rule)>();
            foreach (var groups in Channel().Matches(text).Select(static match => match.Groups))
            {
                if (groups["section"].Success)
                {
                    section = groups["section"].Value + " ";
                    continue;
                }
                var place = path.EndsWith("config", StringComparison.Ordinal) ? section : "";
                entries.Add((place + groups["channel"].Value, groups["rule"].Value.Trim()));
            }
            found.AddRange(entries.GroupBy(static entry => entry.Channel, static entry => entry.Rule, StringComparer.Ordinal)
                .Select(group => $"{path} {group.Key} | {string.Join(' ', group.Order(StringComparer.Ordinal))}"));
        }

        await Assert.That(found.Except(Approved, StringComparer.Ordinal)).IsEmpty();
        await Assert.That(Approved.Except(found, StringComparer.Ordinal)).IsEmpty();
    }

    // The character classes keep the pattern from finding itself.
    [GeneratedRegex(
        """
        ^[ \t]*(?<section>\[[^\r\n]+\])\s*$
        | ^[ \t]*dotnet_(?:analyzer_)?diagnostic\.(?<rule>[\w.-]*?)\.?severity\s*=\s*(?<channel>none|silent|suggestion)
        | ^[ \t]*(?<channel>generated_code)\s*=\s*(?<rule>true)
        | \#(?<channel>pragma\ warning\ disable|nullable\ disable)(?<rule>[^\r\n]*)
        | (?<channel>[S]uppressMessage|[U]nconditionalSuppressMessage|[S]lopwatchSuppress)(?:Attribute)?\((?<rule>[^\r\n]*)
        | (?<channel>[s]lopwatch-ignore)(?<rule>[^\r\n]*)
        | <(?<channel>NoWarn|WarningsNotAsErrors|NuGetAuditSuppress|Suppress(?:Trim|Aot)AnalysisWarnings)\b(?<rule>[^\r\n]*)
        | [-/]p(?:roperty)?:(?<channel>NoWarn|WarningsNotAsErrors)(?<rule>[^\r\n]*)
        | (?:^|\s)[-/](?<channel>noWarn|warnAsMessage|warnNotAsError)(?<rule>:[^\r\n]*)
        | \b(?<channel>(?:CodeAnalysis|MSBuild|Ilc)?TreatWarningsAsErrors|RunAnalyzers\w*|RunCodeAnalysis|EnableNETAnalyzers|EnforceCodeStyleInBuild|NuGetAudit|Nullable)
            (?:[^<>\r\n]*>|\s*[=:])\s*["']?(?<rule>false|disable)
        """,
        RegexOptions.Multiline | RegexOptions.IgnorePatternWhitespace | RegexOptions.ExplicitCapture | RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 5000)]
    private static partial Regex Channel();

    [GeneratedRegex(@"(^|/)(bin|obj|node_modules)/", RegexOptions.ExplicitCapture, matchTimeoutMilliseconds: 1000)]
    private static partial Regex BuildOutput();
}
