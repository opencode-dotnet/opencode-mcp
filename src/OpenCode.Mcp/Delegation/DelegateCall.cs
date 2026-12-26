using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace OpenCode.Mcp.Delegation;

/// <summary>The inputs of <c>delegate</c> that say what to do. Two calls with the same ones are the same task. How long to wait is not among them.</summary>
internal sealed record DelegateCall(string Prompt, string? Directory, string? SessionId, string? Agent, string? Model, bool ReadOnly, string? Command, string? Isolation, string WhenBusy)
{
    /// <summary>Gets what stands for the call in the metadata of its session. The prompt itself does not belong there.</summary>
    public string Fingerprint => Convert.ToHexString(SHA256.HashData(MemoryMarshal.AsBytes(string.Join('\0', Prompt, Directory, SessionId, Agent, Model, ReadOnly ? "1" : "", Command, Isolation, WhenBusy).AsSpan())));
}
