using System.Text.Json.Nodes;
using ID_Indetails.api.Proton.Ui.Targets;

namespace ID_Indetails.api.Proton.Tools;

/// <summary>
/// A tool that opens places in the app. The model is given it cut down to what the person asking can open (25 December
/// 2026), so a page, window or record that isn't theirs is neither named nor offered; the tool still refuses one, with
/// the reason, when it is asked for anyway.
/// </summary>
public interface IProtonPlacesTool : IProtonTool
{
    string DescriptionFor(ProtonReach reach);

    JsonObject SchemaFor(ProtonReach reach);

    /// <summary>Whether it has anything to open for them: a tool with nothing isn't offered.</summary>
    bool OffersAny(ProtonReach reach);
}

/// <summary>An <see cref="IProtonPlacesTool"/> whose input is <typeparamref name="TInput"/>. With no one asking it describes the whole catalog.</summary>
public abstract class ProtonPlacesTool<TInput> : ProtonTool<TInput>, IProtonPlacesTool where TInput : class
{
    /// <summary>The whole catalog's description, built once: one tool has each input type.</summary>
    private static string? _everything;

    public sealed override string Description => _everything ??= DescriptionFor(ProtonReach.Everything);

    public sealed override JsonObject InputSchema => SchemaFor(ProtonReach.Everything);

    public abstract string DescriptionFor(ProtonReach reach);

    public virtual bool OffersAny(ProtonReach reach) => true;

    public JsonObject SchemaFor(ProtonReach reach)
    {
        var schema = ProtonJson.SchemaOf(typeof(TInput));
        Narrow(schema, reach);
        return schema;
    }

    /// <summary>Leaves only the values and fields something open to them takes, and says what each is for.</summary>
    protected abstract void Narrow(JsonObject schema, ProtonReach reach);

    protected sealed override async Task<JsonObject> InputSchemaAsync(ProtonToolContext context) => SchemaFor(await context.ReachAsync());

    protected static IEnumerable<string> Names<T>(IEnumerable<T> values) where T : struct, Enum => values.Select(ProtonTargets.Name);
}
