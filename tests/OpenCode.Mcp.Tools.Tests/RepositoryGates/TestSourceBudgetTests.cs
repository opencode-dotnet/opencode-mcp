using Testably.Abstractions;

namespace OpenCode.Mcp.Tools.Tests.RepositoryGates;

public sealed class TestSourceBudgetTests
{
    private const int InfrastructureCeiling = 8_400;
    private const int InfrastructureSlack = 500;
    private const int FileCeiling = 800;

    /// <summary>Files already over the limit, each capped at its size.</summary>
    private static readonly Dictionary<string, int> OversizedFiles = new(StringComparer.Ordinal)
    {
        ["tests/OpenCode.Mcp.Tests/Support/OwnedMcpProcessTests.cs"] = 941,
    };

    [Test]
    public async Task TestInfrastructure_Should_Stay_Within_Its_Line_Budget(CancellationToken token)
    {
        var lines = (await ReadLineCountsAsync(token)).Where(static file => file.Key.Contains("/Support/", StringComparison.Ordinal)).Sum(static file => file.Value);

        await Assert.That(lines).IsLessThanOrEqualTo(InfrastructureCeiling)
            .Because("test infrastructure grew: delete what no product test needs, or raise the ceiling and give the reason in the pull request");
        await Assert.That(lines).IsGreaterThan(InfrastructureCeiling - InfrastructureSlack)
            .Because("test infrastructure shrank: lower the ceiling so it cannot grow back");
    }

    [Test]
    public async Task TestFiles_Should_Stay_Within_The_Line_Limit(CancellationToken token)
    {
        var oversized = (await ReadLineCountsAsync(token)).Where(static file => file.Value > OversizedFiles.GetValueOrDefault(file.Key, FileCeiling));

        await Assert.That(oversized).IsEmpty().Because("a test file is too long: delete what protects nothing, or split it by subject");
    }

    private static async Task<Dictionary<string, int>> ReadLineCountsAsync(CancellationToken token)
    {
        var files = new RealFileSystem();
        var tests = files.DirectoryInfo.New(AppContext.BaseDirectory);
        while (tests.Name is not "tests")
        {
            tests = tests.Parent ?? throw new InvalidOperationException("The test executable is not under the repository's tests folder.");
        }

        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var path in files.Directory.EnumerateFiles(tests.FullName, "*.cs", SearchOption.AllDirectories))
        {
            var relative = "tests/" + files.Path.GetRelativePath(tests.FullName, path).Replace('\\', '/');
            if (!relative.Split('/').Any(static folder => folder is "bin" or "obj"))
            {
                counts.Add(relative, (await files.File.ReadAllLinesAsync(path, token)).Length);
            }
        }

        return counts;
    }
}
