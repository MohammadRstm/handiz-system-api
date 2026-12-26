using ID_Indetails.api.Business.Auth;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Exceptions.Base;
using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Proton.Ui;
using ID_Indetails.api.Proton.Ui.Targets;
using Shouldly;

namespace ID_Indetails.UnitTests.Proton;

/// <summary>The spots Proton scrolls to (22 December 2026): one table, each spot on a page or record that exists, and its checks.</summary>
public class ProtonSpotsTests
{
    private static readonly UserAccess NoMoney = new(2, RoleCodes.Admin, DomainCodes.Design, [PermissionCodes.ClientView], false, [DomainCodes.Design]);

    private static readonly UserAccess Money = NoMoney with { Permissions = [PermissionCodes.ClientView, PermissionCodes.FinancialView] };

    public static TheoryData<ProtonSpot> Spots => new(Enum.GetValues<ProtonSpot>());

    [Fact]
    public void Every_spot_has_its_entry()
        => Enum.GetValues<ProtonSpot>().Where(spot => !ProtonSpots.All.ContainsKey(spot)).ShouldBeEmpty();

    /// <summary>A spot is on one page (and maybe one of its tabs) or on one kind of record's page, never both.</summary>
    [Theory]
    [MemberData(nameof(Spots))]
    public void Each_spot_is_on_a_page_or_a_record_that_exists(ProtonSpot spot)
    {
        var spec = ProtonSpots.All[spot];
        (spec.Page is null).ShouldNotBe(spec.Record is null, $"{spot} must be on a page or a record's page");
        if (spec.Page is { } page)
        {
            ProtonTargets.Pages.ShouldContainKey(page);
            spec.Section.ShouldBeNull();
            spec.Part.ShouldBeNull();
            if (spec.Tab is { } tab)
            {
                ProtonTargets.Pages[page].Tabs.ShouldContainKey(tab, $"{spot}: {page} has no {tab} tab");
            }
        }
        else
        {
            ProtonTargets.Records.ShouldContainKey(spec.Record!.Value);
            spec.Tab.ShouldBeNull();
            if (spec.Section is not null)
            {
                spec.Record.ShouldBe(ProtonRefType.Project, $"{spot}: only a project has tabs");
            }
        }
    }

    /// <summary>A site's part is on the financials tab of an Execution site, in a part the site has.</summary>
    [Theory]
    [MemberData(nameof(Spots))]
    public void A_part_is_a_sites_financials_part(ProtonSpot spot)
    {
        if (ProtonSpots.All[spot] is not { Part: { } part } spec)
        {
            return;
        }

        spec.Section.ShouldBe(ProtonProjectSection.Financials);
        spec.OnlyIn.ShouldBe(DomainCodes.Execution);
        OpenRecordTool.KnownParts.ShouldContain(part);
    }

    [Theory]
    [MemberData(nameof(Spots))]
    public void Each_spot_says_what_it_is_in_a_few_words(ProtonSpot spot)
    {
        var spec = ProtonSpots.All[spot];
        spec.Label.ShouldNotBeNullOrWhiteSpace();
        spec.Words.ShouldNotBeNullOrWhiteSpace();
        spec.Words.Split(' ').Length.ShouldBeLessThanOrEqualTo(10, $"{spot}'s words are sent with every turn: keep them short");
    }

    /// <summary>Only Design and Execution split a page by business; a permission is one the app has; a list's rows are records open_record opens.</summary>
    [Theory]
    [MemberData(nameof(Spots))]
    public void Its_business_permission_and_rows_are_known(ProtonSpot spot)
    {
        var spec = ProtonSpots.All[spot];
        if (spec.OnlyIn is { } only)
        {
            only.ShouldBeOneOf(DomainCodes.Design, DomainCodes.Execution);
            if (spec.Page is { } page)
            {
                ProtonTargets.Pages[page].Company.ShouldBeFalse($"{spot}: a company or service page has no business");
            }
        }

        if (spec.Permission is { } permission)
        {
            PermissionCatalog.Definitions.Select(d => d.Code).ShouldContain(permission);
        }

        if (spec.Rows is { } rows)
        {
            ProtonTargets.Records.ShouldContainKey(rows);
        }
    }

    /// <summary>A strip's figures are its own, each once; a list isn't a strip, and every figure is on a strip that can show it.</summary>
    [Fact]
    public void A_strips_figures_are_named_once_and_every_figure_is_on_a_strip()
    {
        foreach (var (spot, spec) in ProtonSpots.All.Where(s => s.Value.Figures.Count > 0))
        {
            spec.Figures.ShouldBeUnique();
            spec.Rows.ShouldBeNull($"{spot} is a strip of figures, not a list");
        }

        ProtonSpots.All.Values.SelectMany(s => s.Figures).Distinct().ShouldBe(Enum.GetValues<ProtonSpotFigure>(), ignoreOrder: true);
    }

    [Fact]
    public void A_figure_the_strip_doesnt_have_is_refused_with_its_list()
    {
        var strip = ProtonSpots.All[ProtonSpot.FinancialsFigures];
        ProtonSpots.Figure(strip, ProtonSpotFigure.Margin).ShouldBe(ProtonSpotFigure.Margin);
        ProtonSpots.Figure(strip, null).ShouldBeNull();
        ProtonSpots.Figure(null, null).ShouldBeNull();

        Should.Throw<ProtonToolInputException>(() => ProtonSpots.Figure(strip, ProtonSpotFigure.Visitors)).Message
            .ShouldContain("have no visitors: only revenue, labour, expenses, profit, margin");
        // a part that isn't a strip, or no part at all
        Should.Throw<ProtonToolInputException>(() => ProtonSpots.Figure(ProtonSpots.All[ProtonSpot.ClientsList], ProtonSpotFigure.Revenue)).Message.ShouldContain("strip of figures");
        Should.Throw<ProtonToolInputException>(() => ProtonSpots.Figure(null, ProtonSpotFigure.Revenue)).Message.ShouldContain("strip of figures");
    }

    /// <summary>Two parts of one page never share a label: the app names the part it couldn't find by it.</summary>
    [Fact]
    public void A_pages_parts_have_their_own_labels()
        => ProtonSpots.All
            .GroupBy(s => (s.Value.Page, s.Value.Record, s.Value.Section, s.Value.Part, s.Value.Tab))
            .SelectMany(place => place.GroupBy(s => s.Value.Label).Where(g => g.Count() > 1).Select(g => $"{place.Key}: {g.Key}"))
            .ShouldBeEmpty();

    [Fact]
    public void A_spot_of_another_page_is_refused_with_the_pages_own_list()
    {
        ProtonSpots.OnPage(ProtonSpot.ClientsList, ProtonPage.Clients, "the clients").ShouldBe(ProtonSpots.All[ProtonSpot.ClientsList]);

        var wrong = Should.Throw<ProtonToolInputException>(() => ProtonSpots.OnPage(ProtonSpot.ProjectsList, ProtonPage.Clients, "the clients"));
        wrong.Message.ShouldContain("has no spot projects_list");
        wrong.Message.ShouldContain("clients_figures");
        wrong.Message.ShouldContain("clients_list (row_id)");

        var none = Should.Throw<ProtonToolInputException>(() => ProtonSpots.OnPage(ProtonSpot.ClientsList, ProtonPage.Help, "help"));
        none.Message.ShouldContain("open it without one");
    }

    [Fact]
    public void A_spot_of_another_kind_of_record_is_refused_with_its_list()
    {
        ProtonSpots.OnRecord(ProtonSpot.ProjectRequirements, ProtonRefType.Project, "a project's page").Section.ShouldBe(ProtonProjectSection.Requirements);

        var wrong = Should.Throw<ProtonToolInputException>(() => ProtonSpots.OnRecord(ProtonSpot.ClientsList, ProtonRefType.Project, "a project's page"));
        wrong.Message.ShouldContain("project_requirements (requirements tab, row_id)");
        wrong.Message.ShouldContain("site_money (financials tab, part overview, execution only)");
    }

    [Fact]
    public void A_part_in_another_business_or_hidden_from_the_user_is_refused()
    {
        Should.Throw<ProtonToolInputException>(() => ProtonSpots.Check(ProtonSpots.All[ProtonSpot.SiteSpending], Money, DomainCodes.Design))
            .Message.ShouldContain("only on execution pages");
        // about their access, so it is told apart from a wrong input
        Should.Throw<ForbiddenException>(() => ProtonSpots.Check(ProtonSpots.All[ProtonSpot.DashboardMoneyOwed], NoMoney, DomainCodes.Design))
            .Message.ShouldContain("isn't shown to this user");

        Should.NotThrow(() => ProtonSpots.Check(ProtonSpots.All[ProtonSpot.DashboardMoneyOwed], Money, DomainCodes.Design));
        Should.NotThrow(() => ProtonSpots.Check(ProtonSpots.All[ProtonSpot.ClientsList], NoMoney, DomainCodes.Execution));
    }

    /// <summary>show_spot's description lists every spot with its words; the page and record glossaries name each page's.</summary>
    /// <summary>
    /// The command that opens a spot's place, which the app's tests open it with: open_page on its page and tab, in its
    /// business, or the record's own command on its tab and part; either way it names the spot.
    /// </summary>
    [Theory]
    [MemberData(nameof(Spots))]
    public void A_spots_place_opens_with_the_command_its_tool_sends(ProtonSpot spot)
    {
        var spec = ProtonSpots.All[spot];
        var command = ProtonSpots.Opens(spot, 7);
        (command.Spot, command.Label).ShouldBe((spot, spec.Label));
        if (spec.Page is { } page)
        {
            (command.Type, command.Page, command.Tab).ShouldBe((ProtonUiCommandType.OpenPage, page, spec.Tab));
            var target = ProtonTargets.Pages[page];
            command.Domain.ShouldBe(target.Company ? null : target.OnlyIn ?? spec.OnlyIn ?? DomainCodes.Design, $"{spot}: the business its page opens in");
            return;
        }

        command.Id.ShouldBe(7);
        if (spec.Record == ProtonRefType.Project)
        {
            command.Type.ShouldBe(ProtonUiCommandType.OpenProject);
            command.Domain.ShouldBe(spec.OnlyIn ?? DomainCodes.Design);
            command.Section.ShouldBe(spec.Section == ProtonProjectSection.Overview ? null : spec.Section);
            command.Part.ShouldBe(spec.Part);
        }
    }

    [Fact]
    public void A_sites_part_opens_its_financials_part_and_a_service_records_its_area()
    {
        var spending = ProtonSpots.Opens(ProtonSpot.SiteSpending, 3);
        (spending.Type, spending.Domain, spending.Section, spending.Part).ShouldBe((ProtonUiCommandType.OpenProject, DomainCodes.Execution, ProtonProjectSection.Financials, ProtonProjectPart.Accounts));

        var preview = ProtonSpots.Opens(ProtonSpot.PostPreview, 3);
        (preview.Type, preview.Kind, preview.Domain).ShouldBe((ProtonUiCommandType.OpenRecord, ProtonRefType.SocialPost, DomainCodes.Social));

        var analytics = ProtonSpots.Opens(ProtonSpot.WebsiteSources, 3);
        (analytics.Page, analytics.Domain).ShouldBe((ProtonPage.WebsiteAnalytics, null));
    }

    [Fact]
    public void The_tools_name_every_spot()
    {
        var glossary = ProtonSpots.Glossary(ProtonReach.Everything);
        foreach (var spot in Enum.GetValues<ProtonSpot>())
        {
            glossary.ShouldContain(ProtonSpots.Name(spot));
        }

        glossary.ShouldContain("clients_list (the clients table, all clients; row_id)");
        glossary.ShouldContain("client_activity (projects and hours at the top; figure projects/hours)");
        ProtonTargets.PageGlossary(ProtonReach.Everything).ShouldContain("spot clients_figures/clients_charts/clients_list");
        ProtonTargets.RecordGlossary(ProtonReach.Everything).ShouldContain("spot campaign_brief/campaign_posts");
    }
}
