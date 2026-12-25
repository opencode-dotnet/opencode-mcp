using System.Security.Cryptography;

namespace OpenCode.Mcp.Delegation;

/// <summary>Makes IDs as OpenCode does. It sorts by them: the newest session and the oldest message come first.</summary>
internal static class OpenCodeId
{
    public static string CreateSession(DateTimeOffset now) => "ses_" + Create(~((now.ToUnixTimeMilliseconds() * 0x1000) + 1));

    public static string CreateMessage(DateTimeOffset now) => "msg_" + Create((now.ToUnixTimeMilliseconds() * 0x1000) + 1);

    private static string Create(long time) => $"{time & 0xFFFF_FFFF_FFFF:x12}" + RandomNumberGenerator.GetString("0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz", 14);
}
