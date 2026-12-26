using TUnit.Core.Interfaces;

namespace OpenCode.Mcp.Tests.Delegation.Support;

/// <summary>On four processors, as GitHub's machines have, one to four tests at a time took 909, 503, 387 and 346 seconds on Windows. A fourth brings little and leaves no room.</summary>
public sealed record ThreeAtOnce : IParallelLimit
{
    public int Limit => 3;
}
