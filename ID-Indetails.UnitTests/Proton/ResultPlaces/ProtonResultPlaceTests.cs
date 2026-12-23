using ID_Indetails.api.Proton.Actions;
using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Proton.Ui;
using Shouldly;

namespace ID_Indetails.UnitTests.Proton.ResultPlaces;

/// <summary>
/// Every action Proton can carry out says where its result shows, so the app opens it once the change is done (16 December
/// 2026): each built action has at least one case, in its area's <see cref="IResultPlaceCases"/>, and gives that case's
/// place, or <see cref="ProtonResultPlace.Nowhere"/> with why nothing opens.
/// </summary>
public class ProtonResultPlaceTests
{
    private static readonly IReadOnlyList<ResultPlaceCase> AllCases = typeof(ProtonResultPlaceTests).Assembly.GetTypes()
        .Where(t => typeof(IResultPlaceCases).IsAssignableFrom(t) && t is { IsAbstract: false, IsInterface: false })
        .SelectMany(t => ((IResultPlaceCases)Activator.CreateInstance(t)!).Cases)
        .ToList();

    private static IEnumerable<string> BuiltActions => ProtonCoverage.Entries.Concat(ProtonCoverage.SecondWays)
        .Where(e => e.Kind == ProtonCoverageKind.Action)
        .Select(e => e.Tool!)
        .Distinct();

    public static TheoryData<ResultPlaceCase> Cases => new(AllCases);

    [Fact]
    public void Every_built_action_says_where_its_result_shows()
    {
        var covered = AllCases.Select(c => c.Tool).ToHashSet();
        BuiltActions.Where(tool => !covered.Contains(tool)).ShouldBeEmpty("each built action needs a ResultPlaceCase in its area's cases");
    }

    [Fact]
    public void Every_case_is_for_a_built_action()
        => AllCases.Select(c => c.Tool).Where(tool => !BuiltActions.Contains(tool)).ShouldBeEmpty();

    [Theory]
    [MemberData(nameof(Cases))]
    public void Each_case_opens_its_place(ResultPlaceCase example)
    {
        var place = ResultPlaces.PlaceOf(example.Tool, example.Args, example.Done);

        place.ShouldNotBeNull($"{example} doesn't say where its result shows");
        Describe(place).ShouldBe(Describe(example.Expected));
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Nothing_opens_without_a_reason(ResultPlaceCase example)
    {
        if (example.Expected is ProtonResultPlace.Nowhere nowhere)
        {
            nowhere.Why.Trim().Length.ShouldBeGreaterThan(10, $"{example}: say why nothing opens");
        }
    }

    [Fact]
    public void A_place_is_opened_by_the_tool_that_opens_it()
    {
        ProtonResultPlace.Of(ProtonRefType.Client, 4).ShouldBe(new ProtonResultPlace.Record(new OpenRecordInput { Type = ProtonRefType.Client, Id = 4 }));
        ProtonResultPlace.OnPage(ProtonPage.Clients, "execution")
            .ShouldBe(new ProtonResultPlace.Page(new OpenPageInput { Page = ProtonPage.Clients, Domain = ProtonDomain.Execution }));
        ProtonResultPlace.OnPage(ProtonPage.SocialPosts, "social")
            .ShouldBe(new ProtonResultPlace.Page(new OpenPageInput { Page = ProtonPage.SocialPosts }));
        ProtonResultPlace.OnSurface(ProtonSurface.ViewInvoice, 7, 31)
            .ShouldBe(new ProtonResultPlace.Surface(new OpenSurfaceInput { Surface = ProtonSurface.ViewInvoice, Id = 7, ItemId = 31 }));
        ProtonResultPlace.Either(ProtonResultPlace.OnPage(ProtonPage.MyTimeOff), ProtonResultPlace.OnPage(ProtonPage.TimeOff))
            .ShouldBe(ProtonResultPlace.Either(ProtonResultPlace.OnPage(ProtonPage.MyTimeOff), ProtonResultPlace.OnPage(ProtonPage.TimeOff)));
    }

    /// <summary>Equality in words: the open tools' inputs are records, but a mismatch reads better this way.</summary>
    private static string Describe(ProtonResultPlace place) => place switch
    {
        ProtonResultPlace.Record r => $"record {r.Open.Type} {r.Open.Id} {r.Open.Section} {r.Open.Part} spot {r.Open.Spot} row {r.Open.RowId}",
        ProtonResultPlace.Page p => $"page {p.Open.Page} {p.Open.Domain} {p.Open.Tab} client {p.Open.ClientId} lead {p.Open.LeadId} job {p.Open.JobId} {p.Open.Year}-{p.Open.Month} {p.Open.Day} spot {p.Open.Spot} row {p.Open.RowId}",
        ProtonResultPlace.Surface s => $"surface {s.Open.Surface} {s.Open.Id} item {s.Open.ItemId} {s.Open.Domain} {s.Open.Section} {s.Open.Tab}",
        ProtonResultPlace.Nowhere => "nowhere",
        ProtonResultPlace.FirstOf f => $"first of [{string.Join("; ", f.Places.Select(Describe))}]",
        _ => place.ToString()!,
    };
}
