using ID_Indetails.api.Proton.Actions;
using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Proton.Ui.Targets;

namespace ID_Indetails.api.Proton.Ui;

/// <summary>How well a place in the app shows what a lookup returned.</summary>
public enum ProtonShownFit
{
    /// <summary>The same figures, for the same days and the same part.</summary>
    Exact,

    /// <summary>The same kind of figures, more or fewer of them: other days, no such filter, a longer or shorter list.</summary>
    Near,

    /// <summary>Not the result, which Proton's tool works out itself: the figures or records it was worked out from.</summary>
    Sources,

    /// <summary>No page shows it.</summary>
    Nowhere,
}

/// <summary>
/// Where a lookup's figures show in the app (26 December 2026), said by the tool that read them
/// (<see cref="IProtonReadTool"/>), so an answer can point at its evidence and never at a page that shows
/// something else. The places are the ones a change's result opens on (<see cref="ProtonResultPlace"/>), best first:
/// the first one this user can open is the one they are told of (<see cref="ProtonShownNote"/>).
/// </summary>
public sealed record ProtonShown
{
    private ProtonShown(ProtonShownFit fit, IReadOnlyList<ProtonResultPlace> places, string? why)
        => (Fit, Places, Why) = (fit, places, why);

    /// <summary>The usual way a page differs: it lists the same things, but doesn't open on the filter the result has.</summary>
    public const string WithoutFilter = "it opens without this filter";

    /// <summary>Two periods compared, on a page that has the figures of the one asked about.</summary>
    public const string OnePeriod = "it shows this period's figures; Proton worked out the change from the other one";

    public ProtonShownFit Fit { get; }

    public IReadOnlyList<ProtonResultPlace> Places { get; }

    /// <summary>How the page differs from the result, or why none shows it; null when it shows exactly that.</summary>
    public string? Why { get; }

    /// <summary>These places show the result itself.</summary>
    public static ProtonShown On(params ProtonResultPlace[] places) => new(ProtonShownFit.Exact, places, null);

    /// <summary>These places show it, but not quite the same rows or days: <paramref name="why"/> says how they differ.</summary>
    public static ProtonShown Near(string why, params ProtonResultPlace[] places) => new(ProtonShownFit.Near, places, why);

    /// <summary>The result is worked out by the tool and shows nowhere: these places show what it was worked out from.</summary>
    public static ProtonShown Sources(string why, params ProtonResultPlace[] places) => new(ProtonShownFit.Sources, places, why);

    /// <summary>No page shows it, nor what it was worked out from.</summary>
    public static ProtonShown Nowhere(string why) => new(ProtonShownFit.Nowhere, [], why);

    /// <summary>Exact but for this case: a filter or a period the page doesn't open on.</summary>
    public ProtonShown NearWhen(bool differs, string why) => differs && Fit == ProtonShownFit.Exact ? Near(why, [.. Places]) : this;

    /// <summary>
    /// A result over every business when none was asked for, on a page that shows one at a time: the business asked for,
    /// the only one the user has here, or the one all the rows are from; otherwise each business's page, and says so.
    /// </summary>
    public static ProtonShown PerBusiness(ProtonDomain? asked, ProtonToolOutput output, ProtonToolContext context, Func<string, ProtonResultPlace> page)
    {
        var rows = output.Refs.Select(r => r.Domain).OfType<string>().Distinct().ToList();
        var one = asked.Code() ?? (context.Businesses.Count == 1 ? context.Businesses[0] : rows.Count == 1 ? rows[0] : null);
        return one is not null ? On(page(one)) : Near("the page shows one business at a time", EachBusiness(null, context, page));
    }

    /// <summary>The page in the business asked for, or in each one the user has here.</summary>
    public static ProtonResultPlace[] EachBusiness(ProtonDomain? asked, ProtonToolContext context, Func<string, ProtonResultPlace> page)
        => asked.Code() is { } one ? [page(one)] : [.. context.Businesses.Select(page)];
}

/// <summary>
/// What the model is told of where a result shows: how well, and the open tool with the input that opens it for this
/// user. It is a fact about the result, not a request: nothing opens because of it.
/// </summary>
public sealed record ProtonShownNote(ProtonShownFit Fit)
{
    /// <summary>The place's id in this chat, which show_evidence takes; none when it shows nowhere.</summary>
    public string? Place { get; init; }

    public OpenRecordInput? OpenRecord { get; init; }

    public OpenPageInput? OpenPage { get; init; }

    public OpenSurfaceInput? OpenSurface { get; init; }

    public string? Why { get; init; }

    private const string OtherDays = "the page can't open on this period, so it opens on its own";

    /// <summary>The place this note names, for the open tools; null when it shows nowhere.</summary>
    internal ProtonResultPlace? Where() => this switch
    {
        { OpenRecord: { } record } => new ProtonResultPlace.Record(record),
        { OpenPage: { } page } => new ProtonResultPlace.Page(page),
        { OpenSurface: { } surface } => new ProtonResultPlace.Surface(surface),
        _ => null,
    };

    /// <summary>
    /// The first place this user can open, of what <paramref name="reach"/> says is theirs: a part they don't have is
    /// left out of it, and a period the page can't show opens it on its own, said so. It is only what Proton is told:
    /// the open tools check the place again when they run.
    /// </summary>
    public static ProtonShownNote Of(ProtonShown shown, ProtonReach reach, ProtonToolContext context)
    {
        if (shown.Places.SelectMany(Flat).FirstOrDefault(p => Opens(p, reach)) is not { } place)
        {
            return new ProtonShownNote(ProtonShownFit.Nowhere)
            {
                Why = shown.Fit == ProtonShownFit.Nowhere ? shown.Why : "none of the pages open to this user shows it",
            };
        }

        var onPeriod = OpensOnItsPeriod(place, context);
        var note = new ProtonShownNote(!onPeriod && shown.Fit == ProtonShownFit.Exact ? ProtonShownFit.Near : shown.Fit)
        {
            Why = onPeriod ? shown.Why : shown.Why is null ? OtherDays : $"{shown.Why}; {OtherDays}",
        };
        return (SpotOf(place) is { } spot && !reach.Spots.Contains(spot) ? place.WithoutSpot : place) switch
        {
            ProtonResultPlace.Record { Open: var open } => note with { OpenRecord = onPeriod ? open : open with { From = null, To = null } },
            ProtonResultPlace.Page { Open: var open } => note with
            {
                OpenPage = onPeriod ? open : open with { Year = null, Month = null, Day = null, From = null, To = null },
            },
            ProtonResultPlace.Surface { Open: var open } => note with { OpenSurface = open },
            _ => throw new InvalidOperationException("A place that opens is a record, a page or a window."),
        };
    }

    private static IEnumerable<ProtonResultPlace> Flat(ProtonResultPlace place)
        => place is ProtonResultPlace.FirstOf several ? several.Places.SelectMany(Flat) : [place];

    private static ProtonSpot? SpotOf(ProtonResultPlace place) => place switch
    {
        ProtonResultPlace.Record record => record.Open.Spot,
        ProtonResultPlace.Page page => page.Open.Spot,
        _ => null,
    };

    private static bool Opens(ProtonResultPlace place, ProtonReach reach)
    {
        bool Has(ProtonDomain? domain) => domain.Code() is not { } business || reach.Businesses.Contains(business);

        return place switch
        {
            ProtonResultPlace.Record { Open: var open } => reach.Records.Contains(open.Type)
                && (open.Section is not { } section || reach.Sections.ContainsKey(section))
                && (open.Part is not { } part || reach.Parts.Contains(part)),
            ProtonResultPlace.Page { Open: var open } => reach.Pages.TryGetValue(open.Page, out var tabs)
                && (open.Tab is not { } tab || tabs.Contains(tab))
                && (open.PersonId is null || reach.ByPerson.Contains(open.Page))
                && Has(open.Domain),
            ProtonResultPlace.Surface { Open: var open } => reach.Surfaces.Contains(open.Surface)
                && (open.Section is not { } section || reach.Settings.Contains(section))
                && (open.Tab is not { } tab || reach.CompanyTabs.Contains(tab))
                && Has(open.Domain),
            _ => false,
        };
    }

    private static bool OpensOnItsPeriod(ProtonResultPlace place, ProtonToolContext context) => place switch
    {
        ProtonResultPlace.Record record => OpenRecordTool.OpensOn(record.Open, context),
        ProtonResultPlace.Page page => OpenPageTool.OpensOn(page.Open, context),
        _ => true,
    };
}
