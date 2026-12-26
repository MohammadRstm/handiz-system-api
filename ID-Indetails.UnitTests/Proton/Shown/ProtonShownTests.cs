using System.Text.Json;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Proton.Ui;
using ID_Indetails.api.Proton.Ui.Targets;
using Shouldly;

namespace ID_Indetails.UnitTests.Proton.Shown;

/// <summary>
/// Every lookup says where what it found shows in the app, or that nothing does (26 December 2026), and the model is
/// told only a place the person asking can open.
/// </summary>
public class ProtonShownTests
{
    /// <summary>
    /// The tools that look nothing up, so have nothing to show: they open things, work on figures already in the
    /// conversation, or answer and keep something. Anything else that reads is a <see cref="ProtonReadTool{TInput}"/>.
    /// </summary>
    private static readonly string[] NotLookups =
    [
        "open_page", "open_record", "open_surface", "show_spot", "refresh_page", "set_preference", "fill_form", "offer_choices", "suggest_replies",
        "show_evidence", "present_data", "calculate", "add_up", "confirm_action", "cancel_action", "cancel_scheduled_change",
        "keep_follow_up", "change_follow_up", "close_follow_up", "save_to_memory", "forget_from_memory",
    ];

    private static readonly ProtonToolContext SuperAdmin = ProtonTestPeople.Context(ProtonTestPeople.All["super admin"]);

    public static TheoryData<ShownCase> Cases => new(ShownCases.All);

    public static TheoryData<string> People => new(ProtonTestPeople.All.Keys);

    [Fact]
    public void Every_tool_that_looks_something_up_says_where_it_shows()
        => ProtonTestTools.All.Where(t => t is not (IProtonReadTool or api.Proton.Actions.IProtonActionTool)).Select(t => t.Name).Order()
            .ShouldBe(NotLookups.Order(), "a new lookup derives from ProtonReadTool; only a tool that looks nothing up is listed here");

    [Fact]
    public void Every_lookup_has_a_case()
        => Shown.Tools.Keys.Except(ShownCases.All.Select(c => c.Tool)).ShouldBeEmpty("each lookup needs a ShownCase");

    [Theory]
    [MemberData(nameof(Cases))]
    public void Each_lookup_shows_where_its_case_says(ShownCase example)
        => Shown.Say(ProtonShownNote.Of(Shown.Of(example, SuperAdmin), ProtonReach.Everything, SuperAdmin)).ShouldBe(example.Expected);

    [Theory]
    [MemberData(nameof(Cases))]
    public void A_place_that_differs_from_the_result_says_how(ShownCase example)
    {
        var shown = Shown.Of(example, SuperAdmin);

        (shown.Why is null).ShouldBe(shown.Fit == ProtonShownFit.Exact);
        (shown.Places.Count == 0).ShouldBe(shown.Fit == ProtonShownFit.Nowhere);
        shown.Why?.Length.ShouldBeInRange(10, 110, "a few words: every result carries them");
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Every_place_is_one_the_open_tools_take(ShownCase example)
    {
        foreach (var place in Businesses(example).SelectMany(e => Shown.Of(e, SuperAdmin).Places))
        {
            Misfit(place).ShouldBeNull();
        }
    }

    [Theory]
    [MemberData(nameof(People))]
    public async Task Nobody_is_told_of_a_place_they_cannot_open(string who)
    {
        var context = ProtonTestPeople.Context(ProtonTestPeople.All[who]);
        var reach = await context.ReachAsync();
        foreach (var example in ShownCases.All)
        {
            var note = ProtonShownNote.Of(Shown.Of(example, SuperAdmin), reach, context);

            if (note.OpenPage is { } page)
            {
                reach.Pages.ShouldContainKey(page.Page, example.ToString());
                page.Tab?.ShouldBeOneOf([.. reach.Pages[page.Page]]);
                page.Spot?.ShouldBeOneOf([.. reach.Spots]);
                (page.PersonId is null || reach.ByPerson.Contains(page.Page)).ShouldBeTrue(example.ToString());
                (page.Domain is null || reach.Businesses.Contains(page.Domain.Code()!)).ShouldBeTrue(example.ToString());
            }

            if (note.OpenRecord is { } record)
            {
                reach.Records.ShouldContain(record.Type, example.ToString());
                (record.Section is not { } section || reach.Sections.ContainsKey(section)).ShouldBeTrue(example.ToString());
                (record.Part is not { } part || reach.Parts.Contains(part)).ShouldBeTrue(example.ToString());
                record.Spot?.ShouldBeOneOf([.. reach.Spots]);
            }

            if (note.OpenSurface is { } surface)
            {
                reach.Surfaces.ShouldContain(surface.Surface, example.ToString());
                (surface.Section is not { } section || reach.Settings.Contains(section)).ShouldBeTrue(example.ToString());
                (surface.Tab is not { } tab || reach.CompanyTabs.Contains(tab)).ShouldBeTrue(example.ToString());
            }
        }
    }

    [Fact]
    public async Task The_next_place_is_told_when_the_first_is_closed()
    {
        var admin = ProtonTestPeople.Context(ProtonTestPeople.All["design admin"]);
        var teams = Shown.Of(ShownCases.All.First(c => c.Tool == "list_teams"), admin);

        Shown.Say(ProtonShownNote.Of(teams, ProtonReach.Everything, SuperAdmin)).ShouldBe("exact surface=company_overview_tab tab=teams");
        Shown.Say(ProtonShownNote.Of(teams, await admin.ReachAsync(), admin)).ShouldBe("exact surface=settings_section section=teams");
    }

    [Fact]
    public async Task Someone_who_can_open_none_of_them_is_told_so()
    {
        var designer = ProtonTestPeople.Context(ProtonTestPeople.All["designer"]);
        var finance = Shown.Of(ShownCases.All.First(c => c.Tool == "get_domain_finance"), designer);

        var note = ProtonShownNote.Of(finance, await designer.ReachAsync(), designer);

        note.ShouldBe(new ProtonShownNote(ProtonShownFit.Nowhere) { Why = "none of the pages open to this user shows it" });
    }

    [Fact]
    public void A_part_they_do_not_have_is_left_out_of_the_place()
    {
        var shown = ProtonShown.On(ProtonResultPlace(ProtonSpot.DashboardMoneyOwed));
        var reach = With(ProtonReach.Everything, ProtonReach.Everything.Spots.Where(s => s != ProtonSpot.DashboardMoneyOwed));

        Shown.Say(ProtonShownNote.Of(shown, reach, SuperAdmin)).ShouldBe("exact page=dashboard domain=design");
    }

    [Fact]
    public void A_period_the_page_cannot_open_on_is_dropped_and_said()
    {
        var early = ShownCases.All.Where(c => c.Tool == "get_domain_finance").Skip(1).First();

        var note = ProtonShownNote.Of(Shown.Of(early, SuperAdmin), ProtonReach.Everything, SuperAdmin);

        note.Fit.ShouldBe(ProtonShownFit.Near);
        note.Why.ShouldBe("the page can't open on this period, so it opens on its own");
        note.OpenPage!.From.ShouldBeNull();
    }

    /// <summary>A case that names a business, in the other one too: a page or a part only one of them has must not be named for both.</summary>
    private static IEnumerable<ShownCase> Businesses(ShownCase example)
    {
        yield return example;
        var asked = JsonSerializer.SerializeToNode(example.Input)!;
        if (asked["domain"]?.GetValue<string>() == DomainCodes.Design)
        {
            asked["domain"] = DomainCodes.Execution;
            yield return example with { Input = asked };
        }
    }

    private static api.Proton.Actions.ProtonResultPlace ProtonResultPlace(ProtonSpot spot)
        => api.Proton.Actions.ProtonResultPlace.OnPage(ProtonPage.Dashboard, DomainCodes.Design, spot: spot);

    private static ProtonReach With(ProtonReach reach, IEnumerable<ProtonSpot> spots) => new()
    {
        Pages = reach.Pages, Surfaces = reach.Surfaces, Records = reach.Records, Businesses = reach.Businesses, Sections = reach.Sections,
        Parts = reach.Parts, Spots = spots.ToHashSet(), ByPerson = reach.ByPerson, Settings = reach.Settings, CompanyTabs = reach.CompanyTabs,
    };

    /// <summary>What the open tool would refuse about a place whoever asks, null when nothing: a part of another page, a filter the page doesn't take.</summary>
    private static string? Misfit(api.Proton.Actions.ProtonResultPlace place)
    {
        switch (place)
        {
            case api.Proton.Actions.ProtonResultPlace.Page { Open: var open }:
                var page = ProtonTargets.Pages[open.Page];
                var onPage = open.Spot is { } s ? ProtonSpots.All[s] : null;
                return open.Tab is { } tab && !page.Tabs.ContainsKey(tab) ? $"{open.Page} has no {tab} tab"
                    : onPage is not null && onPage.Page != open.Page ? $"{open.Spot} isn't on {open.Page}"
                    : onPage?.Tab is { } on && open.Tab is { } asked && on != asked ? $"{open.Spot} is on {on}, not {asked}"
                    : onPage?.OnlyIn is { } only && open.Domain.Code() is { } there && only != there ? $"{open.Spot} is only in {only}"
                    : page.OnlyIn is { } business && open.Domain.Code() is { } wrong && business != wrong ? $"{open.Page} is only in {business}"
                    : open.ProjectId is not null && !page.TakesProject && open.Page != ProtonPage.MyWork ? $"{open.Page} takes no project"
                    : open.PersonId is not null && page.TakesPerson is null ? $"{open.Page} takes no person"
                    : open.Option is { } option && !page.Options.Contains(option) ? $"{open.Page} has no {option}"
                    : null;
            case api.Proton.Actions.ProtonResultPlace.Record { Open: var open }:
                var onRecord = open.Spot is { } r ? ProtonSpots.All[r] : null;
                return !ProtonTargets.Records.ContainsKey(open.Type) ? $"{open.Type} doesn't open"
                    : onRecord is not null && onRecord.Record != open.Type ? $"{open.Spot} isn't on a {open.Type}"
                    : onRecord?.Section is { } section && open.Section is { } askedFor && section != askedFor ? $"{open.Spot} is on {section}"
                    : onRecord?.Part is { } part && open.Part is { } askedPart && part != askedPart ? $"{open.Spot} is in {part}"
                    : null;
            case api.Proton.Actions.ProtonResultPlace.Surface { Open: var open }:
                var window = ProtonTargets.Surfaces[open.Surface];
                return window.Record is not null && !window.RecordOptional && open.Id is null ? $"{open.Surface} needs its record" : null;
            default:
                return $"{place.GetType().Name} isn't a place that opens";
        }
    }
}
