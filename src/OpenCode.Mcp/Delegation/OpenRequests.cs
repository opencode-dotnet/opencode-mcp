using System.Text.Json;
using ModelContextProtocol;
using OpenCode.Mcp.Hosting.Models;
using OpenCode.Sdk;
using OpenCode.Sdk.Models;

namespace OpenCode.Mcp.Delegation;

/// <summary>Brings OpenCode's permission requests and questions to an end, because each of them would hold its session for ever. Without the user nothing is allowed, except in the mode that the user has set for it.</summary>
/// <param name="client">The client of the session's OpenCode.</param>
/// <param name="isOurs">False for a session that the user has started. There only the user's own answer counts.</param>
/// <param name="interaction">Who answers.</param>
/// <param name="dialog">Asks the user, or null in a test.</param>
/// <param name="isLooking">Whether the call only looks and asks nobody.</param>
/// <param name="notes">Gets a sentence for each settled one, for the calling model.</param>
internal sealed class OpenRequests(OpenCodeClient client, bool isOurs, Interaction interaction, UserDialog? dialog, bool isLooking, ICollection<string> notes)
{
    /// <summary>With a message OpenCode's model goes on. Without one its turn ends.</summary>
    private const string Refusal = "Nobody has allowed this action, so the request was rejected. Continue without it.";
    private const string NoAnswer = "Nobody has answered. Continue without an answer; make reasonable assumptions and state them.";

    /// <summary>What was asked in this call already, with a sentence for what stays open.</summary>
    private readonly Dictionary<string, string?> _handled = dialog?.Look() ?? [with(StringComparer.Ordinal)];

    /// <summary>Gets a sentence for each request that the last look has left open.</summary>
    public ICollection<string> Open { get; } = [];

    /// <summary>Gets what waits for the calling agent.</summary>
    public List<AgentRequest> ForAgent { get; } = [];

    /// <summary>Gets whether the calling agent answers questions.</summary>
    public bool IsForAgent => isOurs && Resolve(interaction.Questions) == InteractionMode.Orchestrator;

    /// <summary>Gets whether the next dialog must come in another call. MCP clients end a call that needs something for the eleventh time, and the last question can be asked three times.</summary>
    public bool NeedsNewCall => dialog is { Shown: >= 7 } or { Rounds: >= 8 };

    /// <summary>Returns a request that waits for the calling agent.</summary>
    public AgentRequest Find(string id) => ForAgent.Find(item => item.RequestId == id) ?? throw new McpException(_handled.GetValueOrDefault(id) is { } open ? "[request_not_for_you] " + open
        : $"[request_not_found] No request with the ID '{id}' is open for you in this session. Somebody can have answered it before. `result` shows what is open.");

    private InteractionMode Resolve(InteractionMode mode)
    {
        if (mode != InteractionMode.AskUserOrOrchestrator)
        {
            return mode;
        }

        return dialog?.CanAsk is true ? InteractionMode.AskUser : InteractionMode.Orchestrator;
    }

    /// <summary>Says what becomes of a request that this call leaves open.</summary>
    private string DescribeOpen(InteractionMode mode) => (isOurs, Resolve(mode)) switch
    {
        (true, InteractionMode.AskUser) => "`wait` asks the user, or refuses where this client cannot show dialogs.",
        (true, _) => "`wait` settles it by the interaction mode of the user.",
        (false, not InteractionMode.AskUser) => "The session is the user's own, so tell the user to answer it in OpenCode.",
        _ => "The session is the user's own, so tell the user to answer it in OpenCode, or in the dialog of `wait`.",
    };

    /// <summary>Settles what a session asks at the moment.</summary>
    public async Task SettleAsync(string sessionId, CancellationToken cancellationToken)
    {
        var session = client.Sessions.GetSessionClient(sessionId);
        // The list is read again after each answer, because a dialog takes its time, and a refusal settles the other requests of the same step too.
        IReadOnlyList<PermissionRequest> before = [];
        while (!NeedsNewCall)
        {
            var requests = (await session.ListRequestsAsync(cancellationToken: cancellationToken).ConfigureAwait(false)).Requests;
            foreach (var gone in before.Where(item => requests.All(left => left.Id != item.Id) && _handled.TryAdd(item.Id, null)))
            {
                notes.Add($"Settled together with the request before it, without asking: {Describe(gone)}");
            }

            before = requests;
            if (TakeNew(requests, static item => item.Id) is not { } request)
            {
                break;
            }

            await HandleAsync(request.Id, Describe(request), interaction.Permissions, () => SettleAsync(session, request, cancellationToken)).ConfigureAwait(false);
        }

        while (!NeedsNewCall && (await session.ListFormsAsync(cancellationToken: cancellationToken).ConfigureAwait(false)).Forms is var forms && TakeNew(forms, static item => item.Id) is { } form)
        {
            await HandleAsync(form.Id, FormDialog.GetName(form), interaction.Questions, () => SettleAsync(session, form, options: null, cancellationToken)).ConfigureAwait(false);
        }
    }

    /// <summary>Settles the questions of the MCP servers that work for the task. OpenCode ties them to a directory and not to a session.</summary>
    /// <param name="directory">The directory.</param>
    /// <param name="isOfTask">Whether the task uses the server of this name at the moment.</param>
    /// <param name="cancellationToken">The client has given up.</param>
    public async Task SettleServersAsync(string directory, Func<string, Task<bool>> isOfTask, CancellationToken cancellationToken)
    {
        var location = new LocationSelector { Directory = directory };
        var forms = (await client.Forms.ListFormsAsync(new FormListRequest { Location = location }, cancellationToken: cancellationToken).ConfigureAwait(false)).Forms;
        foreach (var form in forms.Where(static form => form.SessionId == "global"))
        {
            if (FormDialog.ReadText(form.Metadata, "server") is { } server && await isOfTask(server).ConfigureAwait(false))
            {
                if (!NeedsNewCall && _handled.TryAdd(form.Id, null))
                {
                    await HandleAsync(form.Id, FormDialog.GetName(form), interaction.Questions,
                        () => SettleAsync(client.Sessions.GetSessionClient(form.SessionId), form, new OpenCodeRequestOptions { Location = location }, cancellationToken)).ConfigureAwait(false);
                }

                if (_handled.GetValueOrDefault(form.Id) is { } open && !Open.Contains(open))
                {
                    Open.Add(open);
                }
            }
        }
    }

    private static string Describe(PermissionRequest request) => $"`{request.Action}` for {DialogText.Show(string.Join(", ", request.Resources), 200)}";

    /// <summary>Returns the first one that this call has not handled, and names those that it has left open.</summary>
    private T? TakeNew<T>(IReadOnlyList<T> items, Func<T, string> id)
        where T : class
    {
        var next = items.FirstOrDefault(item => _handled.TryAdd(id(item), null));
        foreach (var open in next is null ? items.Select(item => _handled[id(item)]).OfType<string>() : [])
        {
            Open.Add(open);
        }

        return next;
    }

    private async Task HandleAsync(string id, string what, InteractionMode mode, Func<Task<string?>> settle)
    {
        try
        {
            if (await settle().ConfigureAwait(false) is { } note)
            {
                notes.Add($"{note}: {what}");
            }
            else if (!ForAgent.Exists(request => request.RequestId == id))
            {
                _handled[id] = $"OpenCode waits for an answer: {what}. {DescribeOpen(mode)}";
            }
        }
        catch (OpenCodeApiException error) when (error.Error is PermissionNotFoundError or FormNotFoundError or FormAlreadySettledError)
        {
            notes.Add($"A request was settled before the answer from here, together with another one or by the user in OpenCode: {what}");
        }
    }

    /// <summary>Returns what has become of the request, or null when it stays open.</summary>
    private async Task<string?> SettleAsync(SessionClient session, PermissionRequest request, CancellationToken cancellationToken)
    {
        // OpenCode's own `--auto` refuses a request that is marked as required, too. Only a person may allow it.
        var isRequired = request.Metadata?.TryGetValue("required", out var required) is true && required.ValueKind == JsonValueKind.True;
        var mode = Resolve(interaction.Permissions);
        if (isOurs && mode == InteractionMode.Orchestrator && !isRequired)
        {
            // The call that waits is in the newest answer. When it is not there, nobody knows what it does.
            var newest = await session.ListMessagesAsync(new SessionMessageListRequest { Limit = 10 }, cancellationToken: cancellationToken).ConfigureAwait(false);
            var calls = newest.Messages.OfType<SessionMessageAssistant>().Where(message => message.Id == request.Source?.MessageId).SelectMany(static message => message.Content).OfType<SessionMessageAssistantTool>();
            var directory = (await session.GetAsync(cancellationToken: cancellationToken).ConfigureAwait(false)).Session.Location.Directory;
            ForAgent.Add(AgentRequest.Create(request, directory, calls.FirstOrDefault(call => call.Id == request.Source?.Id)));
            return null;
        }

        if (isLooking || dialog is null)
        {
            return null;
        }

        var answer = mode == InteractionMode.AskUser && dialog.CanAsk ? await dialog.AskAsync(request, cancellationToken).ConfigureAwait(false) : null;
        if (answer is null && !isOurs)
        {
            return null;
        }

        var isAnswered = answer is not null;
        var isApproved = mode == InteractionMode.Auto && !isRequired && !await AgentReply.IsForbiddenAsync(client, session, request, cancellationToken).ConfigureAwait(false);
        answer ??= isApproved ? new SessionPermissionReplyRequest { Decision = PermissionReply.Once } : new SessionPermissionReplyRequest { Decision = PermissionReply.Reject, Message = Refusal };
        await session.ReplyToPermissionAsync(request.Id, answer, cancellationToken: cancellationToken).ConfigureAwait(false);
        return (isApproved, answer.Decision == PermissionReply.Reject) switch
        {
            (true, _) => "Approved without asking, by the interaction mode of the user",
            (_, true) when isAnswered => "Refused by the user",
            (_, true) when isRequired || mode != InteractionMode.AskUser => "Refused, because only a person may allow it",
            (_, true) => "Refused, because nobody answered. The user can allow it in OpenCode's configuration, or let you answer with `--interaction-mode orchestrator`",
            _ => "Allowed by the user",
        };
    }

    /// <summary>Returns what has become of the question, or null when it stays open.</summary>
    private async Task<string?> SettleAsync(SessionClient session, FormInfo form, OpenCodeRequestOptions? options, CancellationToken cancellationToken)
    {
        // The user sees a dialog where that is possible, and the calling agent can also get a question that is too long for one. That of an MCP server can belong to other work.
        var schema = FormDialog.Create(form);
        if ((IsForAgent || (isOurs && schema is null && options is null && interaction.Questions == InteractionMode.AskUserOrOrchestrator)) && FormDialog.Create(form, isForAgent: true) is { } fields)
        {
            var name = FormDialog.ReadText(form.Metadata, "server") is { } server ? $"The MCP server `{DialogText.Show(server, 60)}` asks: " : "";
            var asked = new AgentRequest(form.Id, "question", name + DialogText.Show(FormDialog.ReadText(form.Metadata, "message") ?? form.Title, AgentRequest.LongestText), fields) { Form = form, Options = options };
            if (asked.Size <= 2 * AgentRequest.LongestText)
            {
                ForAgent.Add(asked);
                return null;
            }
        }

        if (isLooking || dialog is null)
        {
            return null;
        }

        var question = dialog.Resume(form.Id);
        // A client can answer by itself, and then the same wrong answer would come for ever.
        while (Resolve(interaction.Questions) == InteractionMode.AskUser && question.Given.Count < 3 && question.Given.Distinct(StringComparer.Ordinal).Count() == question.Given.Count && dialog.CanAsk && schema is not null && await dialog.AskAsync(form, schema, question, cancellationToken).ConfigureAwait(false) is { } answer)
        {
            if (answer.Count == 0)
            {
                await session.CancelFormAsync(form.Id, new SessionFormCancelRequest { Message = NoAnswer }, options, cancellationToken).ConfigureAwait(false);
                return "The user did not answer a question, and OpenCode went on";
            }

            try
            {
                await session.ReplyToFormAsync(form.Id, new SessionFormReplyRequest { Answer = answer }, options, cancellationToken).ConfigureAwait(false);
                return "Answered by the user";
            }
            catch (OpenCodeApiException error) when (error.Error is FormInvalidAnswerError refused)
            {
                question = question with { Reason = refused.Message, Given = [.. question.Given, string.Join('\n', answer.Select(static pair => $"{pair.Key}={pair.Value}"))] };
            }
        }

        if (!isOurs)
        {
            return null;
        }

        await session.CancelFormAsync(form.Id, new SessionFormCancelRequest { Message = NoAnswer }, options, cancellationToken).ConfigureAwait(false);
        return FormDialog.ReadText(form.Metadata, "kind") == "websearch.provider"
            ? "OpenCode went on without searching the web. The user can allow it in OpenCode's configuration, \"websearch\": { \"provider\": \"random\" }"
            : "Nobody could answer a question, and OpenCode went on";
    }
}
