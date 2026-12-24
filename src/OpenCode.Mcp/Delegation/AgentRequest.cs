using System.Text.Json;
using System.Text.Json.Serialization;
using ModelContextProtocol.Protocol;
using OpenCode.Sdk;
using OpenCode.Sdk.Models;

namespace OpenCode.Mcp.Delegation;

/// <summary>A permission request or a question that waits for the calling agent.</summary>
/// <param name="RequestId">What <c>reply</c> takes.</param>
/// <param name="Kind"><c>permission</c> or <c>question</c>.</param>
/// <param name="Text">What OpenCode asks.</param>
/// <param name="Answers">The fields of a question, as the input <c>answers</c> takes them.</param>
internal sealed record AgentRequest(string RequestId, string Kind, string Text, ElicitRequestParams.RequestSchema? Answers)
{
    /// <summary>What the text of one request can have at most.</summary>
    public const int LongestText = 12_000;

    /// <summary>Gets whether the text does not show everything. Then the calling agent cannot allow it.</summary>
    [JsonIgnore]
    public bool IsCut { get; init; }

    /// <summary>Gets the permission request, or null for a question.</summary>
    [JsonIgnore]
    public PermissionRequest? Permission { get; init; }

    /// <summary>Gets the question, or null for a permission request.</summary>
    [JsonIgnore]
    public FormInfo? Form { get; init; }

    /// <summary>Gets the directory of a question that belongs to no session.</summary>
    [JsonIgnore]
    public OpenCodeRequestOptions? Options { get; init; }

    /// <summary>Shows a permission request with each part of a command and with the change of a file. The calling agent reads a result and no window, and cannot look into OpenCode.</summary>
    public static AgentRequest Create(PermissionRequest request)
    {
        static string ShowAll(string text) => DialogText.Show(text, int.MaxValue);
        var text = $"{ShowAll(request.Action)}:{string.Concat(request.Resources.Select(resource => (request.Resources.Count == 1 ? " " : "\n- ") + ShowAll(resource)))}";
        var isKnown = true;
        if (request.Action == "edit")
        {
            JsonElement files = default;
            isKnown = request.Metadata?.TryGetValue("files", out files) is true && files.ValueKind == JsonValueKind.Array
                && files.EnumerateArray().All(static file => file.TryGetProperty("patch", out _) && !file.TryGetProperty("more", out _)); // It marks a list that OpenCode has not finished.
            text += isKnown ? string.Concat(files.EnumerateArray().SelectMany(static file => $"\n{file.GetProperty("patch")}".Split('\n')).Select(static line => "\n" + ShowAll(line)))
                : "\n[CUT: OpenCode does not say what changes]";
        }

        return new AgentRequest(request.Id, "permission", DialogText.Cut(text, LongestText), Answers: null) { Permission = request, IsCut = !isKnown || text.Length > LongestText };
    }
}
