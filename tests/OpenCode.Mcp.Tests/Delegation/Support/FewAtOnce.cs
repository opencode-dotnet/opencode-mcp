using TUnit.Core.Interfaces;

namespace OpenCode.Mcp.Tests.Delegation.Support;

/// <summary>On Windows with four processors, as many as GitHub's machines have, one to four tests at a time took 909, 503, 387 and 346 seconds. GitHub's macOS machines have three, and two of eleven were lost with three tests at a time.</summary>
public sealed record FewAtOnce : IParallelLimit
{
    public int Limit => OperatingSystem.IsMacOS() ? 2 : 3;
}
