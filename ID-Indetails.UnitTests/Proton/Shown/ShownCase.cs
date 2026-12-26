using System.Text.Json;
using ID_Indetails.api.Business.Proton;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Proton.Ui;

namespace ID_Indetails.UnitTests.Proton.Shown;

/// <summary>
/// One lookup and where the model is told it shows, for a super admin who sees both businesses:
/// <paramref name="Expected"/> is <see cref="Shown.Say"/>'s one line ("exact page=financials domain=design").
/// </summary>
/// <param name="Input">The call's arguments, as an anonymous object with the names the model sends.</param>
/// <param name="Output">What the lookup returned; null for a result that names no record and no period.</param>
public sealed record ShownCase(string Tool, object Input, string Expected, ProtonToolOutput? Output = null)
{
    public override string ToString() => $"{Tool} {JsonSerializer.Serialize(Input)}";
}

internal static class Shown
{
    /// <summary>Every lookup of the API, by name.</summary>
    public static readonly IReadOnlyDictionary<string, IProtonReadTool> Tools = ProtonTestTools.All.OfType<IProtonReadTool>().ToDictionary(t => t.Name);

    public static readonly DayRange November = new(new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30));

    /// <summary>A result over a period, about these records.</summary>
    public static ProtonToolOutput Over(DayRange period, params ProtonRef[] refs) => new(new object(), refs, period);

    public static ProtonToolOutput About(params ProtonRef[] refs) => ProtonToolOutput.Of(new object(), refs);

    /// <summary>A result whose data says something of where it shows.</summary>
    public static ProtonToolOutput With(object data) => ProtonToolOutput.Of(data);

    public static ProtonRef Villa { get; } = new(ProtonRefType.Project, 7, "Villa Mounir", DomainCodes.Design);

    public static ProtonRef Tower { get; } = new(ProtonRefType.Project, 9, "Plateau Tower", DomainCodes.Execution);

    /// <summary>Where a lookup says its result shows, before whoever asks is considered.</summary>
    public static ProtonShown Of(ShownCase example, ProtonToolContext context)
        => Tools[example.Tool].ShownOf(JsonSerializer.SerializeToElement(example.Input), example.Output ?? About(), context);

    /// <summary>The note as one line: the fit, then what opens and each argument it opens with.</summary>
    public static string Say(ProtonShownNote note)
    {
        var place = JsonSerializer.SerializeToElement(note, ProtonJson.Options).EnumerateObject()
            .Where(p => p.Value.ValueKind == JsonValueKind.Object)
            .SelectMany(p => p.Value.EnumerateObject())
            .Select(p => $"{p.Name}={p.Value}");
        return string.Join(' ', place.Prepend(JsonNamingPolicy.SnakeCaseLower.ConvertName(note.Fit.ToString())));
    }
}
