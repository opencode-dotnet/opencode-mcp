using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using ModelContextProtocol;
using OpenCode.Mcp.Hosting;

namespace OpenCode.Mcp.Delegation;

/// <summary>Writes the reports without reflection, with the names that the tools' texts use.</summary>
[JsonSerializable(typeof(SessionReport))]
[JsonSerializable(typeof(CatalogReport))]
[JsonSerializable(typeof(SessionList))]
[JsonSerializable(typeof(Dictionary<string, string>))]
[JsonSerializable(typeof(SessionGoal))]
[JsonSerializable(typeof(CallState))]
internal sealed partial class DelegationJson : JsonSerializerContext
{
    /// <summary>Creates the options for the inputs and results of the tools.</summary>
    public static JsonSerializerOptions CreateToolOptions() => new(McpJsonUtilities.DefaultOptions)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        // The text goes to a model and not into a web page, and each escape would cost it tokens.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        TypeInfoResolver = JsonTypeInfoResolver.Combine(Default, McpJsonUtilities.DefaultOptions.TypeInfoResolver),
    };
}
