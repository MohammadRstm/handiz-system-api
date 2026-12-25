using System.Text.Json;
using System.Text.Json.Nodes;

namespace ID_Indetails.api.Proton.Tools;

/// <summary>
/// What is wrong with a tool call's input, in words the model can act on: the field, and what the tool takes there. The
/// serializer's own message names .NET types and none of the values allowed, so the model could only guess again.
/// </summary>
public static class ProtonInputErrors
{
    /// <summary>A longer list of values is in the tool's own definition; the message names the field.</summary>
    private const int MostValues = 40;

    public static string Explain(JsonElement input, JsonObject schema, JsonException exception)
    {
        if (input.ValueKind != JsonValueKind.Object)
        {
            return $"The input must be an object with this tool's fields. {FieldsOf(schema)}";
        }

        var fields = schema["properties"]!.AsObject();
        var unknown = input.EnumerateObject().Select(p => p.Name).Where(name => !fields.ContainsKey(name)).ToList();
        if (unknown.Count > 0)
        {
            return $"{Listed(unknown)} {(unknown.Count == 1 ? "isn't a field" : "aren't fields")} of this tool. {FieldsOf(schema)}";
        }

        var missing = Required(schema).Where(name => !input.TryGetProperty(name, out _)).ToList();
        if (missing.Count > 0)
        {
            return $"{Listed(missing)} {(missing.Count == 1 ? "is" : "are")} missing. {FieldsOf(schema)}";
        }

        // where the serializer stopped: "$.period", "$.lines[0].amount"
        var at = exception.Path?.TrimStart('$', '.');
        if (string.IsNullOrEmpty(at))
        {
            return $"The input can't be read. {FieldsOf(schema)}";
        }

        var takes = fields[at] is JsonObject field ? Takes(field) : null;
        return $"\"{at}\" has a value this tool doesn't take{(takes is null ? "" : $". It takes {takes}")}.";
    }

    private static string FieldsOf(JsonObject schema)
    {
        var required = Required(schema);
        var names = schema["properties"]!.AsObject().Select(p => required.Contains(p.Key) ? $"{p.Key} (required)" : p.Key).ToList();
        return names.Count == 0 ? "It takes none." : $"Its fields: {string.Join(", ", names)}.";
    }

    private static List<string> Required(JsonObject schema)
        => schema["required"]?.AsArray().Select(r => r!.GetValue<string>()).ToList() ?? [];

    private static string? Takes(JsonObject field)
    {
        if (field["enum"] is JsonArray values)
        {
            var words = values.Where(v => v is not null).Select(v => v!.ToString()).ToList();
            return words.Count > MostValues ? "only the values its definition lists" : $"one of: {string.Join(", ", words)}";
        }

        var type = field["type"] is JsonArray types ? types.Select(t => t!.ToString()).FirstOrDefault(t => t != "null") : field["type"]?.ToString();
        return (type, field["format"]?.ToString()) switch
        {
            ("string", "date") => "a day as yyyy-mm-dd",
            ("integer", _) => "a whole number",
            ("number", _) => "a number",
            ("boolean", _) => "true or false",
            ("array", _) => "a list",
            ("string", _) => "text",
            _ => null,
        };
    }

    private static string Listed(IReadOnlyList<string> names) => string.Join(", ", names.Select(n => $"\"{n}\""));
}
