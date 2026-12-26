using System.Text;
using System.Text.Json;
using ID_Indetails.api.Proton.Tools;

namespace ID_Indetails.api.Proton.Ui.Targets;

/// <summary>
/// Everything Proton can open, by area (16 December 2026): every page, form and window, and every kind of record, each
/// with what it needs and a short gloss. The three navigation tools read their entries here and build their
/// descriptions from the glosses, so a target is added, checked and described in one place: its area's file.
/// </summary>
public static class ProtonTargets
{
    /// <summary>The areas, in the order the descriptions list them.</summary>
    public static readonly IReadOnlyList<ProtonTargetArea> Areas =
    [
        SharedTargets.Area, DesignTargets.Area, ExecutionTargets.Area, CompanyTargets.Area,
        WebsiteTargets.Area, SocialTargets.Area, LeadSearchTargets.Area, TalentTargets.Area,
    ];

    public static readonly IReadOnlyDictionary<ProtonPage, ProtonPageSpec> Pages = Merge(a => a.Pages);

    public static readonly IReadOnlyDictionary<ProtonSurface, ProtonSurfaceSpec> Surfaces = Merge(a => a.Surfaces);

    public static readonly IReadOnlyDictionary<ProtonRefType, ProtonRecordKind> Records = Merge(a => a.Records);

    /// <summary>The record kinds that existed before the catalog, read by <see cref="ProtonRecords"/> itself; the rest by their area's reader.</summary>
    public static readonly IReadOnlySet<ProtonRefType> FirstKinds = new HashSet<ProtonRefType>
    {
        ProtonRefType.Project, ProtonRefType.Client, ProtonRefType.Person, ProtonRefType.Team, ProtonRefType.WebsiteProject,
    };

    /// <summary>A value as the model writes it: <c>social_posts</c>.</summary>
    public static string Name<T>(T value) where T : struct, Enum => JsonNamingPolicy.SnakeCaseLower.ConvertName(value.ToString());

    /// <summary>The pages open to someone by area, each with its gloss and what it takes, for open_page's description.</summary>
    public static string PageGlossary(ProtonReach reach) => Glossary(a => a.Pages
        .Where(p => reach.Pages.ContainsKey(p.Key))
        .Select(p => (Name(p.Key), $"{p.Value.Words}{Takes(p.Key, p.Value, reach)}")));

    /// <summary>The forms and windows open to someone by area, each with its gloss and what it takes, for open_surface's description.</summary>
    public static string SurfaceGlossary(ProtonReach reach) => Glossary(a => a.Surfaces
        .Where(s => reach.Surfaces.Contains(s.Key))
        .Select(s => (Name(s.Key), $"{s.Value.Words}{Takes(s.Value)}")));

    /// <summary>The record kinds open to someone by area, each with its gloss and where its id comes from, for open_record's description.</summary>
    public static string RecordGlossary(ProtonReach reach) => Glossary(a => a.Records
        .Where(r => reach.Records.Contains(r.Key))
        .Select(r => (Name(r.Key), $"{r.Value.Words}{IdsOf(r.Key, r.Value)}{SpotsOf(r.Key, reach)}")));

    private static string IdsOf(ProtonRefType type, ProtonRecordKind kind)
        => kind.Search is not null ? $"; find type {Name(type)}" : kind.IdsFrom is { } tool ? $"; id from {tool}" : "";

    private static string SpotsOf(ProtonRefType type, ProtonReach reach)
        => ProtonSpots.OfRecord(type).Where(reach.Spots.Contains).ToList() is { Count: > 0 } spots ? $"; spot {ProtonSpots.Names(spots)}" : "";

    private static string Takes(ProtonPage key, ProtonPageSpec page, ProtonReach reach)
    {
        var takes = new List<string>();
        if (reach.Pages[key] is { Count: > 0 } tabs)
        {
            takes.Add($"tab {string.Join('/', tabs.Select(Name))}");
        }

        if (page.TakesProject)
        {
            takes.Add("project_id");
        }

        if (reach.ByPerson.Contains(key))
        {
            takes.Add("person_id");
        }

        if (page.Days is { } days)
        {
            // the tabs that don't follow the page's period, of the ones open to them
            var months = reach.Pages[key].Where(days.ByMonth.Contains).Select(Name).ToList();
            var standing = reach.Pages[key].Where(days.Standing.Contains).Select(Name).ToList();
            takes.Add("a period" + (months.Count + standing.Count == 0 ? "" : $" ({string.Join("; ", new[]
            {
                months.Count == 0 ? null : $"{string.Join('/', months)}: one year and month",
                standing.Count == 0 ? null : $"{string.Join('/', standing)}: none",
            }.OfType<string>())})"));
        }

        takes.AddRange(page.Options.Select(o => $"option {Name(o)}"));
        if (ProtonSpots.OfPage(key).Where(reach.Spots.Contains).ToList() is { Count: > 0 } spots)
        {
            takes.Add($"spot {ProtonSpots.Names(spots)}");
        }

        return takes.Count == 0 ? "" : $"; {string.Join(", ", takes)}";
    }

    private static string Takes(ProtonSurfaceSpec surface)
    {
        var takes = new List<string>();
        if (surface.Record is { } record)
        {
            takes.Add(surface.RecordOptional ? $"id: {Name(record)}, optional" : $"id: {Name(record)}");
        }

        if (surface.TakesDay)
        {
            takes.Add("day");
        }

        takes.AddRange(surface.Options.Select(o => $"option {Name(o)}"));
        if (surface.EmailsSomeone)
        {
            takes.Add("only when the user asks in their own words");
        }

        return takes.Count == 0 ? "" : $"; {string.Join(", ", takes)}";
    }

    private static string Glossary(Func<ProtonTargetArea, IEnumerable<(string Name, string Words)>> entries)
    {
        var text = new StringBuilder();
        foreach (var area in Areas)
        {
            var listed = entries(area).ToList();
            if (listed.Count == 0)
            {
                continue;
            }

            text.Append($"\n{area.Name} ({area.Words}): ");
            text.AppendJoin("; ", listed.Select(e => $"{e.Name} ({e.Words})"));
            text.Append('.');
        }

        return text.ToString();
    }

    private static IReadOnlyDictionary<TKey, TValue> Merge<TKey, TValue>(Func<ProtonTargetArea, IReadOnlyDictionary<TKey, TValue>> of)
        where TKey : notnull
    {
        var all = new Dictionary<TKey, TValue>();
        foreach (var (key, value) in Areas.SelectMany(a => of(a)))
        {
            // two areas naming one target would leave one of them unreachable: refused when the catalog loads
            if (!all.TryAdd(key, value))
            {
                throw new InvalidOperationException($"{key} is in two areas' catalogs.");
            }
        }

        return all;
    }
}
