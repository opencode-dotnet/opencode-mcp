using System.Text.Json;
using System.Text.RegularExpressions;
using ModelContextProtocol;
using OpenCode.Sdk;
using OpenCode.Sdk.Models;

namespace OpenCode.Mcp.Delegation;

/// <summary>What the calling agent answers to a request of OpenCode.</summary>
/// <param name="RequestId">The request.</param>
/// <param name="Decision"><c>once</c>, <c>reject</c>, or null for answers.</param>
/// <param name="Answers">The answers to a question.</param>
/// <param name="Message">The reason, for OpenCode's model.</param>
internal sealed record AgentReply(string RequestId, string? Decision, IDictionary<string, JsonElement>? Answers, string? Message)
{
    /// <summary>Checks the answer against what is open, and sends it.</summary>
    /// <param name="client">The client of the session's OpenCode.</param>
    /// <param name="open">What waits for the calling agent in the session and its subagents.</param>
    /// <param name="root">The session.</param>
    /// <param name="hasPolicy">Whether the session has the user's own policy.</param>
    /// <param name="cancellationToken">The client has given up.</param>
    /// <returns>A sentence about what was sent.</returns>
    public async Task<string> SendAsync(OpenCodeClient client, IEnumerable<AgentRequest> open, SessionInfo root, bool hasPolicy, CancellationToken cancellationToken)
    {
        if (!TaskStart.IsOurs(root))
        {
            throw new McpException("[user_session] This session is the user's own. Tell the user to answer in OpenCode.");
        }

        var request = open.FirstOrDefault(item => item.RequestId == RequestId)
            ?? throw new McpException($"[request_not_found] No request with the ID '{RequestId}' is open for you in this session. Somebody can have answered it before. `result` shows what is open.");
        var isRejected = Decision == PermissionReply.Values.Reject;
        var session = client.Sessions.GetSessionClient(request.Permission?.SessionId ?? request.Form!.SessionId);
        try
        {
            if (request.Permission is { } permission)
            {
                if (Answers is not null || (Decision != PermissionReply.Values.Once && !isRejected))
                {
                    throw new McpException("[invalid_arguments] This is a permission request. Pass `decision`: `once` or `reject`.");
                }

                if (!isRejected && !hasPolicy)
                {
                    throw new McpException("[policy_not_applicable] The user has set a stricter policy for this server, and this session was started without it. Pass `reject`, or tell the user to answer in OpenCode.");
                }

                if (!isRejected && request.IsCut)
                {
                    throw new McpException("[request_not_shown] This request is not complete, so you cannot allow it. Pass `decision`: `reject`, or tell the user to answer in OpenCode.");
                }

                if (!isRejected && await IsForbiddenAsync(client, session, permission, cancellationToken).ConfigureAwait(false))
                {
                    throw new McpException("[forbidden_by_user] The rules of the subagent that asks forbid this action, or nobody can read them. Pass `decision`: `reject`, or tell the user to answer in OpenCode.");
                }

                var refusal = request.IsCut ? "The agent that gave you the task could not see all of this, so it is refused. Do not repeat it unchanged. If you can, make a large change in parts, or call the tool directly and not from a script. Otherwise continue without it."
                    : "The agent that gave you the task did not allow this action. Continue without it.";
                await session.ReplyToPermissionAsync(RequestId, new SessionPermissionReplyRequest
                {
                    Decision = Decision!,
                    Message = Message ?? (isRejected ? refusal : null),
                }, cancellationToken: cancellationToken).ConfigureAwait(false);
            }
            else if (isRejected && Answers is null)
            {
                await session.CancelFormAsync(RequestId, new SessionFormCancelRequest { Message = Message ?? "The agent that gave you the task did not answer. Continue where you can, and state your assumptions. Do not assume that something is allowed, and do not invent a secret." },
                    request.Options, cancellationToken).ConfigureAwait(false);
            }
            else if (Decision is null && Answers is not null)
            {
                await session.ReplyToFormAsync(RequestId, new SessionFormReplyRequest { Answer = FormDialog.ReadAnswer(request.Form!, Answers) }, request.Options, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                throw new McpException("[invalid_arguments] This is a question. Pass `answers`, or `decision`: `reject` to decline it.");
            }
        }
        catch (OpenCodeApiException error) when (error.Error is PermissionNotFoundError or FormNotFoundError or FormAlreadySettledError)
        {
            return $"This was no longer open, and your answer was not used: {request.Text}";
        }
        catch (OpenCodeApiException error) when (error.Error is FormInvalidAnswerError refused)
        {
            throw new McpException("[invalid_answer] OpenCode did not accept the answer: " + refused.Message, error);
        }

        // The names are enough, and the directory and all that follows stand in the request.
        return $"Sent `{Decision ?? "answers"}` for: {DialogText.Show(request.Text.Split("\nin ", 2)[0], 200)}";
    }

    /// <summary>Compares as OpenCode does: "*" and "?" are open, and "git *" also means "git".</summary>
    public static bool IsMatch(string pattern, string text, bool ignoresCase)
    {
        var expression = Regex.Escape(pattern.Replace('\\', '/')).Replace("\\*", ".*", StringComparison.Ordinal).Replace("\\?", ".", StringComparison.Ordinal);
        expression = expression.EndsWith("\\ .*", StringComparison.Ordinal) ? expression[..^4] + "( .*)?" : expression;
        return Regex.IsMatch(text.Replace('\\', '/'), $@"^{expression}\z", (ignoresCase ? RegexOptions.IgnoreCase : RegexOptions.None) | RegexOptions.Singleline | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    }

    /// <summary>Says whether an agent forbids a part of a request. OpenCode ignores the case on some systems, for actions and for paths each in its own way, so a denial in any way counts.</summary>
    public static bool IsForbidden(IReadOnlyList<PermissionRule> rules, string action, IReadOnlyList<string> resources)
    {
        bool[] ways = [false, true];
        return ways.Any(inAction => ways.Any(inResource => resources.Any(resource =>
            rules.LastOrDefault(rule => IsMatch(rule.Action, action, inAction) && IsMatch(rule.Resource, resource, inResource))?.Effect == PermissionEffect.Deny)));
    }

    /// <summary>OpenCode puts the rules of the task before those of the subagent's own agent, and so a denial there becomes a question. Only the user may say yes to it.</summary>
    public static async Task<bool> IsForbiddenAsync(OpenCodeClient client, SessionClient session, PermissionRequest request, CancellationToken cancellationToken)
    {
        var info = (await session.GetAsync(cancellationToken: cancellationToken).ConfigureAwait(false)).Session;
        var listed = await client.Agents.ListAgentsAsync(new AgentListRequest { Location = new LocationSelector { Directory = info.Location.Directory } }, cancellationToken: cancellationToken).ConfigureAwait(false);
        // Nobody knows what an agent forbids that is not in the list.
        return info.ParentId is not null && (listed.Agents.FirstOrDefault(item => item.Id == info.Agent) is not { } agent || IsForbidden(agent.Permissions, request.Action, request.Resources));
    }
}
