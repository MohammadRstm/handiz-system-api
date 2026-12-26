using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using ID_Indetails.api.Proton.Ui.Targets;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi;

namespace ID_Indetails.api.Proton.Ui;

/// <summary>
/// Puts the spots table on the ProtonSpot schema of the API document (x-proton-spots): for each spot, the command that
/// opens its place (<see cref="ProtonSpots.Opens"/>, on record 1), the kind of record its rows are, and the figures a
/// strip has. The app's api:types script keeps it next to its types, and its tests open each place with it to find the
/// spot's marker there.
/// </summary>
public sealed class ProtonSpotsSchemaTransformer(IOptions<Microsoft.AspNetCore.Mvc.JsonOptions> json) : IOpenApiSchemaTransformer
{
    public const string Extension = "x-proton-spots";

    // the commands as the app receives them, without the fields they leave empty
    private readonly JsonSerializerOptions options = new(json.Value.JsonSerializerOptions) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    public Task TransformAsync(OpenApiSchema schema, OpenApiSchemaTransformerContext context, CancellationToken cancellationToken)
    {
        // every use of it is a ProtonSpot? (a command's spot, a tool's input), which shares the one schema
        if ((Nullable.GetUnderlyingType(context.JsonTypeInfo.Type) ?? context.JsonTypeInfo.Type) == typeof(ProtonSpot))
        {
            schema.Extensions ??= new Dictionary<string, IOpenApiExtension>();
            schema.Extensions[Extension] = new JsonNodeExtension(Table());
        }

        return Task.CompletedTask;
    }

    /// <summary>Every spot by its name: <c>{ "clients_list": { "open": {...}, "rows": "client" } }</c>.</summary>
    public JsonObject Table()
    {
        var table = new JsonObject();
        foreach (var (spot, spec) in ProtonSpots.All)
        {
            var entry = new JsonObject { ["open"] = JsonSerializer.SerializeToNode(ProtonSpots.Opens(spot, 1), options) };
            if (spec.Rows is { } rows)
            {
                entry["rows"] = ProtonTargets.Name(rows);
            }

            if (spec.Figures.Count > 0)
            {
                entry["figures"] = new JsonArray([.. spec.Figures.Select(f => (JsonNode)ProtonTargets.Name(f))]);
            }

            table[ProtonSpots.Name(spot)] = entry;
        }

        return table;
    }
}
