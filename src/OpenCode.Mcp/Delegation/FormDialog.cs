using System.Text.Json;
using System.Text.RegularExpressions;
using ModelContextProtocol.Protocol;
using OpenCode.Sdk.Models;

namespace OpenCode.Mcp.Delegation;

/// <summary>Turns the fields of an OpenCode question into those of a dialog, and the answer back. OpenCode checks the answer and says why it does not take one.</summary>
internal static partial class FormDialog
{
    private const string Other = "_custom";

    /// <summary>Reads a value that is a text. OpenCode and the client can send anything.</summary>
    public static string? ReadText(IEnumerable<KeyValuePair<string, JsonElement>>? values, string name) =>
        values?.FirstOrDefault(value => value.Key == name).Value is { ValueKind: JsonValueKind.String } text ? text.GetString() : null;

    /// <summary>Names a question in a note. OpenCode's own question tool calls each one "Questions", so its fields say more.</summary>
    public static string GetName(FormInfo form) => DialogText.Show(ReadText(form.Metadata, "kind") == "question" ? string.Join("; ", form.Fields.Select(static field => field.Title ?? field.Key)) : form.Title, 200);

    /// <summary>Creates the fields of the dialog. Returns null for a question that a dialog cannot show, or that asks for a secret. The calling agent can read a longer one.</summary>
    public static ElicitRequestParams.RequestSchema? Create(FormInfo form, bool isForAgent = false)
    {
        var schema = new ElicitRequestParams.RequestSchema { Required = [] };
        foreach (var field in form.Fields)
        {
            // An MCP server can name the secret only in the message of the whole question.
            var (definition, isRequired, canType) = Convert(field, [form.Title, ReadText(form.Metadata, "message")], isForAgent ? int.MaxValue : 30);
            if (definition is null || field.Key is not { } key || schema.Properties.Count >= (isForAgent ? int.MaxValue : 10) || !schema.Properties.TryAdd(key, definition))
            {
                return null;
            }

            definition.Title = DialogText.Show(field.Title ?? key, 150);
            definition.Description = field.Description is { } text ? DialogText.Show(text) : null;
            // The dialog cannot say "a choice or an own answer". OpenCode checks that one of the two is there.
            if (isRequired && !canType)
            {
                schema.Required.Add(key);
            }

            // Another field can have this name, and then one answer would count for both.
            if (canType && !schema.Properties.TryAdd(key + Other, new ElicitRequestParams.StringSchema { Title = definition.Title + " (other)", Description = "Type your own answer" }))
            {
                return null;
            }
        }

        return schema;
    }

    /// <summary>Reads the answer. What the user has left empty is missing in it.</summary>
    public static Dictionary<string, FormValue> ReadAnswer(FormInfo form, IDictionary<string, JsonElement>? content)
    {
        var answer = new Dictionary<string, FormValue>(StringComparer.Ordinal);
        foreach (var field in form.Fields)
        {
            var typed = ReadText(content, field.Key + Other) is { } text && !string.IsNullOrWhiteSpace(text) ? text : null;
            var chosen = content?.TryGetValue(field.Key!, out var value) is true ? value : default;
            var result = (field, chosen.ValueKind) switch
            {
                (FormMultiselectField, JsonValueKind.Array) => FormValue.FromTextList([.. chosen.EnumerateArray().Select(static item => item.ToString()), .. typed is null ? Array.Empty<string>() : [typed]]),
                (FormMultiselectField, _) when typed is not null => FormValue.FromTextList([typed]),
                _ when typed is not null => FormValue.FromText(typed),
                (_, JsonValueKind.String) => FormValue.FromText(chosen.ToString()),
                (_, JsonValueKind.Number) => FormValue.FromNumber(chosen.GetDouble()),
                (_, JsonValueKind.True or JsonValueKind.False) => FormValue.FromBoolean(chosen.GetBoolean()),
                _ => null,
            };
            if (result is { } given)
            {
                answer[field.Key!] = given;
            }
        }

        return answer;
    }

    /// <summary>Says how to show a field, whether it needs an answer, and whether the user can type an own one beside the choices.</summary>
    private static (ElicitRequestParams.PrimitiveSchemaDefinition? Definition, bool IsRequired, bool CanType) Convert(IFormField field, string?[] about, int mostOptions) => field switch
    {
        FormStringField { Hidden: not true, When: null or [], Options: { Count: > 0 } options } choice when options.Count <= mostOptions =>
            (new ElicitRequestParams.TitledSingleSelectEnumSchema { OneOf = Convert(options) }, choice.Required is true, choice.Custom is true && !IsSecret(field, [.. about, .. options.Select(static option => option.Label)])),
        FormMultiselectField { Hidden: not true, When: null or [], Options: { Count: > 0 } options } choice when options.Count <= mostOptions =>
            (new ElicitRequestParams.TitledMultiSelectEnumSchema { Items = new() { AnyOf = Convert(options) } }, choice.Required is true, choice.Custom is true && !IsSecret(field, [.. about, .. options.Select(static option => option.Label)])),
        FormBooleanField { Hidden: not true, When: null or [] } flag => (new ElicitRequestParams.BooleanSchema { Default = flag.Default }, flag.Required is true, false),
        _ when IsSecret(field, about) => default,
        FormStringField { Hidden: not true, When: null or [], Options: null or [] } text => (new ElicitRequestParams.StringSchema(), text.Required is true, false),
        FormNumberField { Hidden: not true, When: null or [] } number => (new ElicitRequestParams.NumberSchema { Default = number.Default }, number.Required is true, false),
        FormIntegerField { Hidden: not true, When: null or [] } number => (new ElicitRequestParams.NumberSchema { Type = "integer", Default = number.Default }, number.Required is true, false),
        _ => default,
    };

    private static List<ElicitRequestParams.EnumSchemaOption> Convert(IReadOnlyList<FormOption> options) =>
        [.. options.Select(static option => new ElicitRequestParams.EnumSchemaOption { Const = option.Value, Title = DialogText.Show(option.Description is null ? option.Label : $"{option.Label}: {option.Description}", 150) })];

    /// <summary>An MCP dialog must not ask for a secret. A choice cannot carry one, but a typed answer can. The words are those of OpenCode's own editor connection.</summary>
    private static bool IsSecret(IFormField field, IEnumerable<string?> about) =>
        about.Concat([field.Key, field.Title, field.Description]).Any(static text => text is not null && Secret().IsMatch(text));

    [GeneratedRegex("password|passphrase|secret|token|api[_ -]?key|credential|private[_ -]?key", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Secret();
}
