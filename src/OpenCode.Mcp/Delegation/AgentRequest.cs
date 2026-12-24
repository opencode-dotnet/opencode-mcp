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
    /// <summary>Gets the permission request, or null for a question.</summary>
    [JsonIgnore]
    public PermissionRequest? Permission { get; init; }

    /// <summary>Gets the question, or null for a permission request.</summary>
    [JsonIgnore]
    public FormInfo? Form { get; init; }

    /// <summary>Gets the directory of a question that belongs to no session.</summary>
    [JsonIgnore]
    public OpenCodeRequestOptions? Options { get; init; }
}
