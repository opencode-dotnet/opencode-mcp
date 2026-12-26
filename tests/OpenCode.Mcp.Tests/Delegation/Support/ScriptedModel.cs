using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace OpenCode.Mcp.Tests.Delegation.Support;

/// <summary>
/// A model provider on this machine that does what the prompt says, so the tests need no account and no network. Each line of the prompt is
/// one step: <c>CALL tool {input}</c>, <c>HOLD</c> until the test releases it, or <c>HOLD word</c> only when the model has read the word since the prompt, <c>FAIL</c>, and <c>SAY text</c>. <c>;;</c> separates steps too, for a client with one line for the prompt.
/// </summary>
internal sealed class ScriptedModel : IAsyncDisposable
{
    private readonly WebApplication _app;
    private readonly TaskCompletionSource _held = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private ScriptedModel(WebApplication app) => _app = app;

    /// <summary>Gets all that the model got to read.</summary>
    public ConcurrentQueue<string> Requests { get; } = new();

    /// <summary>Gets the configuration with which OpenCode uses this model.</summary>
    public string Configuration => new JsonObject
    {
        ["model"] = "p/m",
        ["permissions"] = new JsonArray(new JsonObject { ["action"] = "*", ["resource"] = "*private.txt", ["effect"] = "deny" }),
        ["agents"] = new JsonObject { ["reviewer"] = new JsonObject { ["system"] = "You are the reviewer of the test.", ["mode"] = "primary" } },
        ["providers"] = new JsonObject
        {
            ["p"] = new JsonObject
            {
                ["package"] = "@opencode/ai/providers/openai-compatible",
                ["settings"] = new JsonObject { ["baseURL"] = Address + "/v1", ["apiKey"] = "none" },
                ["models"] = new JsonObject { ["m"] = new JsonObject { ["cost"] = new JsonObject { ["input"] = 1_000_000, ["output"] = 0 } }, ["other"] = new JsonObject() },
            },
        },
    }.ToJsonString();

    /// <summary>Gets where it listens.</summary>
    public string Address => _app.Urls.Single();

    /// <summary>Starts it. A container reaches it only when it listens on every address.</summary>
    public static async Task<ScriptedModel> StartAsync(CancellationToken token, string host = "127.0.0.1")
    {
        var builder = WebApplication.CreateSlimBuilder(["--urls", $"http://{host}:0"]);
        builder.Logging.ClearProviders();
        var model = new ScriptedModel(builder.Build());
        model._app.MapPost("/v1/chat/completions", model.AnswerAsync);
        await model._app.StartAsync(token);
        return model;
    }

    /// <summary>Waits until the model waits for the test.</summary>
    public Task WaitUntilHeldAsync(CancellationToken token) => _held.Task.WaitAsync(token);

    /// <summary>Lets every <c>HOLD</c> go on, now and later.</summary>
    public void Release() => _release.TrySetResult();

    public async ValueTask DisposeAsync()
    {
        Release();
        await _app.DisposeAsync();
    }

    private async Task AnswerAsync(HttpContext context)
    {
        using var reader = new StreamReader(context.Request.Body);
        var request = await reader.ReadToEndAsync(context.RequestAborted);
        Requests.Enqueue(request);
        var messages = JsonNode.Parse(request)!["messages"]!.AsArray();
        var start = messages.ToList().FindLastIndex(static message => Text(message).Contains("SAY ", StringComparison.Ordinal) && (string?)message!["role"] == "user");
        // OpenCode also asks for a title, without a script.
        var steps = start < 0 ? ["SAY title"] : Text(messages[start]).Split(["\n", ";;"], StringSplitOptions.None);
        // OpenCode asks with the whole goal in the question whether it is met, and wants no call then.
        var calls = steps.Where(step => step.StartsWith("CALL ", StringComparison.Ordinal) && !steps[0].Contains("the reviewer for", StringComparison.Ordinal)).ToArray();
        var done = messages.Skip(start + 1).Count(static message => (string?)message!["role"] == "tool");
        JsonObject delta;
        if (done < calls.Length)
        {
            var parts = calls[done].Split(' ', 3);
            var function = new JsonObject { ["name"] = parts[1], ["arguments"] = parts[2] };
            delta = new JsonObject { ["tool_calls"] = new JsonArray(new JsonObject { ["index"] = 0, ["id"] = $"call_{Requests.Count}", ["type"] = "function", ["function"] = function }) };
        }
        else
        {
            var read = string.Concat(messages.Skip(start + 1).Select(Text));
            if (steps.Any(step => step.StartsWith("HOLD", StringComparison.Ordinal) && read.Contains(step[4..].Trim(), StringComparison.Ordinal)))
            {
                _held.TrySetResult();
                await _release.Task.WaitAsync(context.RequestAborted);
            }

            if (steps.Contains("FAIL", StringComparer.Ordinal))
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }

            delta = new JsonObject { ["content"] = steps.Last(static step => step.StartsWith("SAY ", StringComparison.Ordinal))[4..] };
        }

        delta["role"] = "assistant";
        context.Response.ContentType = "text/event-stream";
        await context.Response.WriteAsync($"data: {Chunk(delta, null)}\n\ndata: {Chunk([], done < calls.Length ? "tool_calls" : "stop")}\n\ndata: [DONE]\n\n", context.RequestAborted);
    }

    private static string Text(JsonNode? message) => message?["content"] is JsonArray parts
        ? string.Concat(parts.Select(static part => (string?)part?["text"]))
        : (string?)message?["content"] ?? "";

    private static string Chunk(JsonObject delta, string? finish) => new JsonObject
    {
        ["id"] = "x",
        ["object"] = "chat.completion.chunk",
        ["created"] = 1,
        ["model"] = "m",
        ["usage"] = finish is null ? null : new JsonObject { ["prompt_tokens"] = 1, ["completion_tokens"] = 0 },
        ["choices"] = new JsonArray(new JsonObject { ["index"] = 0, ["delta"] = delta, ["finish_reason"] = finish }),
    }.ToJsonString();
}
