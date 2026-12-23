using ModelContextProtocol;
using OpenCode.Sdk;
using OpenCode.Sdk.Models;

namespace OpenCode.Mcp.Delegation;

/// <summary>What OpenCode did after one prompt.</summary>
/// <param name="PromptId">The prompt.</param>
/// <param name="Messages">What came after it, the newest first.</param>
/// <param name="HasEarlier">Whether there is a prompt before this one.</param>
internal sealed record SessionTurn(string? PromptId, IReadOnlyList<ISessionMessageInfo> Messages, bool HasEarlier)
{
    /// <summary>Reads the last turn, or the one before the prompt that the cursor names.</summary>
    public static async Task<SessionTurn> ReadAsync(SessionClient session, string? cursor, CancellationToken cancellationToken)
    {
        var isFound = cursor is null;
        var prompts = new List<string>();
        var messages = new List<ISessionMessageInfo>();
        // The newest message comes first.
        await foreach (var message in session.EnumerateMessagesAsync(new SessionMessageListRequest { Limit = 50 }, cancellationToken: cancellationToken).ConfigureAwait(false))
        {
            if (!isFound)
            {
                isFound = message.Id == cursor;
            }
            else if (message is SessionMessageUser prompt)
            {
                prompts.Add(prompt.Id);
                if (prompts.Count == 2)
                {
                    break;
                }
            }
            else if (prompts.Count == 0)
            {
                messages.Add(message);
            }
        }

        return isFound ? new SessionTurn(prompts.FirstOrDefault(), messages, HasEarlier: prompts.Count == 2)
            : throw new McpException("[invalid_arguments] `cursor` is not from this session. Use the `next_cursor` of an earlier `result`.");
    }
}
