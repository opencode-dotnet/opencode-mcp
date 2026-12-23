using OpenCode.Sdk;
using OpenCode.Sdk.Models;

namespace OpenCode.Mcp.Delegation;

/// <summary>Settles the permission requests and questions that nobody can answer here, because each of them would hold its session for ever.</summary>
/// <param name="client">The client of the session's OpenCode.</param>
/// <param name="isOurs">False for a session that the user has started. The user answers there, so nothing is settled.</param>
/// <param name="settles">False only names them.</param>
/// <param name="notes">Gets a sentence for each settled one, for the calling model.</param>
internal sealed class OpenRequests(OpenCodeClient client, bool isOurs, bool settles, ICollection<string> notes)
{
    /// <summary>With a message OpenCode's model goes on. Without one its turn ends.</summary>
    private const string Refusal = "Nobody can answer permission requests here, so the request was rejected. Continue without this action.";
    private const string NoAnswer = "Nobody can answer questions here. Continue without an answer; make reasonable assumptions and state them.";
    private const string UserAnswers = "The session is the user's own, so tell the user to answer it in OpenCode.";

    /// <summary>Gets a sentence for each request that the last look has left open.</summary>
    public ICollection<string> Open { get; } = [];

    /// <summary>Settles what a session asks at the moment.</summary>
    public async Task SettleAsync(string sessionId, CancellationToken cancellationToken)
    {
        var session = client.Sessions.GetSessionClient(sessionId);
        var permissions = await session.ListRequestsAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        foreach (var request in permissions.Requests)
        {
            var action = $"`{request.Action}` for {string.Join(", ", request.Resources.Take(3))}";
            await SettleAsync(action, $"OpenCode asked for a permission that nobody can give here, and it was refused: {action}. The user can allow it in OpenCode's configuration.",
                $"OpenCode waits for a permission: {action}. {(isOurs ? "`wait` refuses it, because nobody can give it here." : UserAnswers)}",
                () => session.ReplyToPermissionAsync(request.Id, new SessionPermissionReplyRequest { Decision = PermissionReply.Reject, Message = Refusal }, cancellationToken: cancellationToken)).ConfigureAwait(false);
        }

        var forms = await session.ListFormsAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        foreach (var form in forms.Forms)
        {
            var search = form.Metadata?.TryGetValue("kind", out var kind) is true && kind.ValueEquals("websearch.provider");
            await SettleAsync(form.Title, search
                    ? "OpenCode asked whether it may search the web. Nobody can answer that here, so it went on without the search. The user can allow it in OpenCode's configuration: \"websearch\": { \"provider\": \"random\" }."
                    : $"OpenCode asked a question that nobody can answer here, and went on without an answer: {form.Title}",
                $"OpenCode waits for an answer: {form.Title}. {(isOurs ? "`wait` cancels the question, because nobody can answer it here." : UserAnswers)}",
                () => session.CancelFormAsync(form.Id, new SessionFormCancelRequest { Message = NoAnswer }, cancellationToken: cancellationToken)).ConfigureAwait(false);
        }
    }

    private async Task SettleAsync(string what, string settled, string open, Func<Task> settle)
    {
        if (!isOurs || !settles)
        {
            Open.Add(open);
            return;
        }

        try
        {
            await settle().ConfigureAwait(false);
            notes.Add(settled);
        }
        catch (OpenCodeApiException error) when (error.Error is PermissionNotFoundError or FormNotFoundError or FormAlreadySettledError)
        {
            // A refusal settles the other requests of the same step too, and another client of the user can be faster.
            notes.Add($"A request was settled before it was refused here, together with the one before it or by the user: {what}");
        }
    }
}
