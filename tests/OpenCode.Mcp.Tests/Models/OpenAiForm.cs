using System.Text.Json.Nodes;

namespace OpenCode.Mcp.Tests.Models;

/// <summary>Translates a request and an answer between the forms of the Claude API and of OpenAI's Responses API.</summary>
internal static class OpenAiForm
{
    internal static JsonObject ToRequest(JsonObject claude) => new()
    {
        ["model"] = Copy(claude, "model"),
        ["max_output_tokens"] = Copy(claude, "max_tokens"),
        ["reasoning"] = Copy(claude, "output_config"),
        ["instructions"] = Copy(claude, "system"),
        ["store"] = false,
        // Without `strict: false` the API can rewrite a schema, so that optional inputs become required.
        ["tools"] = new JsonArray([.. claude["tools"]!.AsArray().Select(static tool => new JsonObject
        {
            ["type"] = "function",
            ["name"] = Copy(tool, "name"),
            ["description"] = Copy(tool, "description"),
            ["parameters"] = Copy(tool, "input_schema"),
            ["strict"] = false,
        })]),
        ["input"] = new JsonArray([.. claude["messages"]!.AsArray().SelectMany(ToItems)]),
    };

    internal static JsonObject ToAnswer(JsonNode answer) => new()
    {
        ["model"] = Copy(answer, "model"),
        ["stop_reason"] = (string?)answer["status"] == "completed" ? "end_turn" : answer.ToJsonString(),
        ["usage"] = Copy(answer, "usage"),
        ["content"] = new JsonArray([.. (answer["output"]?.AsArray() ?? []).Select(static item => (string?)item!["type"] switch
        {
            "function_call" => new JsonObject
            {
                ["type"] = "tool_use",
                ["name"] = Copy(item, "name"),
                ["input"] = JsonNode.Parse((string)item["arguments"]!),
            },
            "message" => new JsonObject
            {
                ["type"] = "text",
                ["text"] = string.Concat(item["content"]!.AsArray().Select(static part => (string?)part?["text"])),
            },
            _ => new JsonObject { ["type"] = "thinking" },
        })]),
    };

    private static IEnumerable<JsonNode?> ToItems(JsonNode? message) => message!["content"] is not JsonArray blocks
        ? [message.DeepClone()]
        : blocks.Select(static block => (string?)block!["type"] switch
        {
            "tool_use" => new JsonObject
            {
                ["type"] = "function_call",
                ["call_id"] = Copy(block, "id"),
                ["name"] = Copy(block, "name"),
                ["arguments"] = block["input"]!.ToJsonString(),
            },
            "tool_result" => new JsonObject
            {
                ["type"] = "function_call_output",
                ["call_id"] = Copy(block, "tool_use_id"),
                ["output"] = Copy(block, "content"),
            },
            _ => new JsonObject { ["role"] = "assistant", ["content"] = Copy(block, "text") },
        });

    private static JsonNode? Copy(JsonNode? node, string name) => node?[name]?.DeepClone();
}
