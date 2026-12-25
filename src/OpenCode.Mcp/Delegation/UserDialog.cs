using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using OpenCode.Mcp.Hosting;
using OpenCode.Sdk.Models;

namespace OpenCode.Mcp.Delegation;

/// <summary>Asks the user in a dialog of the MCP client. The MCP SDK holds the call meanwhile, and when the client gives up it is cancelled.</summary>
/// <param name="turn">The call that is running.</param>
/// <param name="directory">Where the session works, for the user.</param>
internal sealed class UserDialog(CallTurn turn, string directory)
{
    private const int LongestRule = 200;
    private const string Decision = "decision";
    private const string Message = "message";

    /// <summary>Gets how many dialogs this call has shown.</summary>
    public int Shown => turn.State.Shown;

    /// <summary>Gets how often the client had to come back for this call, over HTTP.</summary>
    public int Rounds => turn.State.Rounds;

    /// <summary>Gets whether the client has said that it can show dialogs.</summary>
    public bool CanAsk => turn.CanAsk;

    /// <summary>Gets the question that goes on with this request, or a new one.</summary>
    public OpenQuestion Resume(string id) => turn.State.Question is { } open && open.Id == id ? open : new OpenQuestion(id, null, []);

    /// <summary>Begins a new look at the requests.</summary>
    public Dictionary<string, string?> Look() => turn.Look();

    /// <summary>Says what a permission is for. The name of a file is little to decide on, so its change follows. A dialog is small, and a cut says how much is missing.</summary>
    public static string Describe(PermissionRequest request) => DialogText.Show(request.Action, request.Resources)
        + (request.Action == "edit" ? DialogText.Cut(AgentRequest.ShowChange(request)?.TrimEnd() ?? "\n[CUT: OpenCode does not show the change]", 600) : "");

    /// <summary>Asks for a permission. Returns null when the user has decided nothing.</summary>
    public async Task<SessionPermissionReplyRequest?> AskAsync(PermissionRequest request, CancellationToken cancellationToken)
    {
        var schema = new ElicitRequestParams.RequestSchema { Required = [Decision] };
        List<ElicitRequestParams.EnumSchemaOption> choices = [new() { Const = PermissionReply.Values.Once, Title = "Allow once" }];
        // It can be much wider than this one request, so the user must see all of it.
        var rule = string.Join(", ", request.Save?.Distinct(StringComparer.Ordinal) ?? []);
        if (rule.Length > 0 && DialogText.IsShownInFull(rule, LongestRule))
        {
            choices.Add(new() { Const = PermissionReply.Values.Always, Title = $"Always allow in this project: `{rule}`" });
        }

        choices.Add(new() { Const = PermissionReply.Values.Reject, Title = "Reject" });
        schema.Properties[Decision] = new ElicitRequestParams.TitledSingleSelectEnumSchema { Title = "Decision", OneOf = choices };
        schema.Properties[Message] = new ElicitRequestParams.StringSchema { Title = "Message for OpenCode", Description = "Optional. Why, or what to do instead." };
        var result = await ShowAsync(Resume(request.Id), $"OpenCode asks for a permission in {DialogText.Show(directory, 200)}\n\n{Describe(request)}", schema, cancellationToken).ConfigureAwait(false);
        var decision = result.IsAccepted && FormDialog.ReadText(result.Content, Decision) is { } chosen ? choices.Find(choice => choice.Const == chosen)?.Const : null;
        if (decision is null && result.Action != "decline")
        {
            return null;
        }

        var message = FormDialog.ReadText(result.Content, Message) is { Length: > 0 } given ? given : null;
        return new SessionPermissionReplyRequest
        {
            Decision = decision ?? PermissionReply.Values.Reject,
            // With a message OpenCode's model goes on. Without one its turn ends.
            Message = message ?? (decision is null or PermissionReply.Values.Reject ? "The user did not allow this action. Continue without it." : null),
        };
    }

    /// <summary>Asks a question. Returns the answer, an empty one when the user declines, or null when the user has decided nothing.</summary>
    /// <param name="form">The question.</param>
    /// <param name="schema">Its fields.</param>
    /// <param name="question">What was answered before.</param>
    /// <param name="cancellationToken">The client has given up.</param>
    public async Task<IReadOnlyDictionary<string, FormValue>?> AskAsync(FormInfo form, ElicitRequestParams.RequestSchema schema, OpenQuestion question, CancellationToken cancellationToken)
    {
        var name = FormDialog.ReadText(form.Metadata, "server");
        var title = name is null ? $"OpenCode asks a question in {DialogText.Show(directory, 200)}" : $"The MCP server `{DialogText.Show(name, 60)}` in OpenCode asks";
        var again = question.Reason is null ? "" : $"\n\nOpenCode did not accept the last answer: {DialogText.Show(question.Reason, 200)}";
        var result = await ShowAsync(question, $"{title}{again}\n\n{DialogText.Show(FormDialog.ReadText(form.Metadata, "message") ?? form.Title)}", schema, cancellationToken).ConfigureAwait(false);
        return result.Action switch
        {
            "accept" when FormDialog.ReadAnswer(form, result.Content) is { Count: > 0 } answer => answer,
            "decline" => FormDialog.ReadAnswer(form, content: null),
            _ => null,
        };
    }

    private async Task<ElicitResult> ShowAsync(OpenQuestion question, string message, ElicitRequestParams.RequestSchema schema, CancellationToken cancellationToken)
    {
        try
        {
            return await turn.AskAsync(question, new ElicitRequestParams { Message = message, RequestedSchema = schema }, cancellationToken).ConfigureAwait(false);
        }
        catch (McpException)
        {
            // A client that fails to show the dialog has not asked the user.
            return new ElicitResult { Action = "cancel" };
        }
    }
}
