using System.Security.Cryptography;
using System.Text;

namespace OpenCode.Mcp.Hosting.Models;

/// <summary>Stores the digest used to check a local HTTP credential.</summary>
public sealed class HttpBearerToken
{
    private readonly byte[] _digest;

    internal HttpBearerToken(ReadOnlySpan<char> value) => _digest = Digest(value);

    /// <summary>Creates the key for what a client carries between two requests. Every server with the same token and the same OpenCode has the same one.</summary>
    /// <param name="password">The password of OpenCode. The client knows the token, but not this. With a state it could guess it, so each try must be slow.</param>
    internal byte[] CreateStateKey(string? password)
    {
        var salt = HMACSHA256.HashData(_digest, "opencode-mcp request state 1"u8);
        return password is null ? salt : Rfc2898DeriveBytes.Pbkdf2(password, salt, 600_000, HashAlgorithmName.SHA256, salt.Length);
    }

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
