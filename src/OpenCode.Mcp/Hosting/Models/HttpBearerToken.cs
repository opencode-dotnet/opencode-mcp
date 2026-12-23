using System.Security.Cryptography;
using System.Text;

namespace OpenCode.Mcp.Hosting.Models;

/// <summary>Stores the digest used to check a local HTTP credential.</summary>
public sealed class HttpBearerToken
{
    private readonly byte[] _digest;

    internal HttpBearerToken(ReadOnlySpan<char> value) => _digest = Digest(value);

    internal bool Matches(ReadOnlySpan<char> value) => CryptographicOperations.FixedTimeEquals(_digest, Digest(value));

    /// <inheritdoc />
    public override string ToString() => nameof(HttpBearerToken);

    private static byte[] Digest(ReadOnlySpan<char> value)
    {
        var bytes = new byte[Encoding.UTF8.GetByteCount(value)];
        Encoding.UTF8.GetBytes(value, bytes);
        return SHA256.HashData(bytes);
    }
}
