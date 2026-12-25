using System.Collections.Concurrent;
using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Schema;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace ID_Indetails.api.Proton.Tools;

/// <summary>
/// How tool inputs and outputs look to the model: snake_case names and enum values, unknown input fields refused,
/// and each input record's JSON schema (with its [Description]s) generated from the record itself.
/// </summary>
public static class ProtonJson
{
    public static JsonSerializerOptions Options { get; } = Create();

    private static readonly ConcurrentDictionary<Type, JsonObject> Schemas = new();

    public static JsonObject SchemaOf(Type inputType)
        => (JsonObject)Schemas.GetOrAdd(inputType, BuildSchema).DeepClone();

    /// <summary>
    /// Leaves an enum field of a schema with only <paramref name="values"/>, worded as the model writes them; a field with
    /// none left is taken out. It narrows what is offered: the input itself still takes every value, and the tool refuses.
    /// </summary>
    public static JsonObject Keep(this JsonObject schema, string field, IEnumerable<string> values)
    {
        var kept = values.ToHashSet(StringComparer.Ordinal);
        var property = schema["properties"]![field]!.AsObject();
        // a null in the list is what lets an optional field be left out
        var left = property["enum"]!.AsArray().Where(v => v is null || kept.Contains(v.GetValue<string>())).Select(v => v?.DeepClone()).ToArray();
        if (left.All(v => v is null))
        {
            return schema.Drop(field);
        }

        property["enum"] = new JsonArray(left);
        return schema;
    }

    /// <summary>Takes a field out of a schema, when <paramref name="when"/>: nothing this person can open takes it.</summary>
    public static JsonObject Drop(this JsonObject schema, string field, bool when = true)
    {
        if (when)
        {
            schema["properties"]!.AsObject().Remove(field);
        }

        return schema;
    }

    /// <summary>Says what a field is for in place of the words on its property.</summary>
    public static JsonObject Describe(this JsonObject schema, string field, string words)
    {
        if (schema["properties"]![field] is JsonObject property)
        {
            property["description"] = words;
        }

        return schema;
    }

    public static string Serialize(object value) => JsonSerializer.Serialize(value, value.GetType(), Options);

    private static JsonSerializerOptions Create()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            RespectNullableAnnotations = true,
            NumberHandling = JsonNumberHandling.Strict,
            TypeInfoResolver = new DefaultJsonTypeInfoResolver(),
        };
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower));
        options.MakeReadOnly();
        return options;
    }

    private static JsonObject BuildSchema(Type inputType)
    {
        var exporter = new JsonSchemaExporterOptions
        {
            TreatNullObliviousAsNonNullable = true,
            TransformSchemaNode = (context, node) =>
            {
                var description = (context.PropertyInfo?.AttributeProvider ?? context.TypeInfo.Type)
                    .GetCustomAttributes(typeof(DescriptionAttribute), inherit: false)
                    .OfType<DescriptionAttribute>()
                    .FirstOrDefault()?.Description;
                if (description is not null && node is JsonObject schema)
                {
                    schema["description"] = description;
                }

                return node;
            },
        };

        var schema = (JsonObject)Options.GetJsonSchemaAsNode(inputType, exporter);
        // an input with no fields (refresh_page) still needs an object schema the model can fill
        schema["properties"] ??= new JsonObject();
        return schema;
    }
}
