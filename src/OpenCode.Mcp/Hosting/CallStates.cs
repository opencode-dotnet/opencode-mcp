using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using OpenCode.Mcp.Delegation;

namespace OpenCode.Mcp.Hosting;

/// <summary>Signs what the client carries, and refuses what is not from here, is too old, or belongs to another call.</summary>
/// <param name="key">Comes from what all copies of the server have: the token and the password of OpenCode.</param>
/// <param name="time">Says what is too old.</param>
internal sealed class CallStates(byte[] key, TimeProvider time)
{
    /// <summary>A client comes back at once. A user can think about a dialog for a while.</summary>
    private static readonly TimeSpan LongestAbsence = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan LongestDialog = TimeSpan.FromHours(1);

    /// <summary>Gets how long one request can take. Many clients give up after 60 seconds.</summary>
    public TimeSpan LongestRequest { get; init; } = TimeSpan.FromSeconds(50);

    /// <summary>Writes a state for the client.</summary>
    public string Write(CallState state)
    {
        var text = JsonSerializer.SerializeToUtf8Bytes(state with { Expires = time.GetUtcNow() + (state.Question is null ? LongestAbsence : LongestDialog) }, DelegationJson.Default.CallState);
        return Base64Url.EncodeToString(text) + "." + Base64Url.EncodeToString(HMACSHA256.HashData(key, text));
    }

    /// <summary>Reads the state of a request, or returns null for a new call.</summary>
    /// <exception cref="McpException">The state is not valid here.</exception>
    public CallState? Read(CallToolRequestParams request)
    {
        if (request.RequestState is not { } given)
        {
            return null;
        }

        var parts = given.Split('.');
        if (parts.Length == 2 && Base64Url.IsValid(parts[0]) && Base64Url.IsValid(parts[1]) && Base64Url.DecodeFromChars(parts[0]) is var text
            && CryptographicOperations.FixedTimeEquals(HMACSHA256.HashData(key, text), Base64Url.DecodeFromChars(parts[1]))
            && JsonSerializer.Deserialize(text, DelegationJson.Default.CallState) is { } state && state.Expires > time.GetUtcNow() && state.Call == Name(request))
        {
            return state;
        }

        throw new McpException("[call_expired] This call cannot go on: it is too old, or its state is not from this server. `sessions` finds the task, and `wait` waits for it.");
    }

    /// <summary>Names a call by its tool and its inputs, whatever their order. The lengths keep two different calls apart.</summary>
    public static string Name(CallToolRequestParams request) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
        string.Join('\n', (request.Arguments ?? new Dictionary<string, JsonElement>(StringComparer.Ordinal)).OrderBy(static pair => pair.Key, StringComparer.Ordinal).SelectMany(static pair => new[] { pair.Key, pair.Value.GetRawText() }).Prepend(request.Name).Select(static part => $"{part.Length}:{part}")))));
}
