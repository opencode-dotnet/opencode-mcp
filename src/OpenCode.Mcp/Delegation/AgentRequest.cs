using System.Text;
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

    /// <summary>Gets how much the request takes in a result.</summary>
    [JsonIgnore]
    public int Size => JsonSerializer.SerializeToUtf8Bytes(this, DelegationJson.Default.AgentRequest).Length;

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

    /// <summary>Shows everything that a permission request allows. The calling agent reads a result and no window, and cannot look into OpenCode.</summary>
    /// <param name="request">The request. Its short names leave out the directory of a command, the task of a subagent, and what a tool of an MCP server gets.</param>
    /// <param name="directory">The directory of the session that asks. Its paths are relative to it, and OpenCode can move a session.</param>
    /// <param name="call">The tool call that has asked, or null when OpenCode does not have it.</param>
    public static AgentRequest Create(PermissionRequest request, string directory, SessionMessageAssistantTool? call)
    {
        static string ShowAll(string text) => DialogText.Show(text, int.MaxValue);
        var text = new StringBuilder($"{ShowAll(request.Action)}:{string.Concat(request.Resources.Select(resource => (request.Resources.Count == 1 ? " " : "\n- ") + ShowAll(resource)))}\nin {ShowAll(directory)}");
        var input = (request.Metadata, call) switch
        {
            ({ } metadata, _) when metadata.ContainsKey("input") => metadata,
            // A script asks for all of its calls, and OpenCode shortens what it keeps of them.
            (_, { Name: not "execute", State: SessionMessageToolStateRunning running }) => running.Input,
            _ => null,
        };
        var isKnown = input is not null;
        if (request.Action == "edit")
        {
            JsonElement files = default;
            isKnown = request.Metadata?.TryGetValue("files", out files) is true && files.ValueKind == JsonValueKind.Array && files.GetArrayLength() > 0
                && files.EnumerateArray().All(static file => file.TryGetProperty("patch", out _) && !file.TryGetProperty("more", out _)); // It marks a list that OpenCode has not finished.
            foreach (var file in isKnown ? files.EnumerateArray() : default)
            {
                text.Append("\n\n").Append(ShowAll($"{file.GetProperty("file")} ({file.GetProperty("status")})"));
                foreach (var line in file.GetProperty("patch").ToString().Split('\n'))
                {
                    text.Append('\n').Append(ShowAll(line));
                }
            }

            // The change stands under the new name.
            text.Append(isKnown ? string.Concat(request.Resources.Except(files.EnumerateArray().Select(static file => file.GetProperty("file").ToString()), StringComparer.Ordinal).Select(static old => $"\nThis also moves a file: {ShowAll(old)} will be gone.")) : "");
        }
        else if (input is not null)
        {
            text.Append(string.Concat(input.Select(static pair => "\n" + ShowAll($"{pair.Key}: {pair.Value}"))));
        }

        text.Append(isKnown ? "" : "\n[CUT: This request is not complete, so you cannot allow it]");
        return new AgentRequest(request.Id, "permission", DialogText.Cut(text.ToString(), LongestText), Answers: null) { Permission = request, IsCut = !isKnown || text.Length > LongestText };
    }
}
