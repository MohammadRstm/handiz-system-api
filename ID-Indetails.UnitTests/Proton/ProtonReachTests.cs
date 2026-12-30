using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using ID_Indetails.api.Business.Auth;
using ID_Indetails.api.Constants;
using ID_Indetails.api.DTO.Response.Permissions;
using ID_Indetails.api.Exceptions.Base;
using ID_Indetails.api.Proton.Agent;
using ID_Indetails.api.Proton.Prompts;
using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Proton.Ui;
using ID_Indetails.api.Proton.Ui.Targets;
using ID_Indetails.api.Services.Permissions.Abstraction;
using Moq;
using Shouldly;

namespace ID_Indetails.UnitTests.Proton;

/// <summary>
/// What Proton is told each person can open and do, against what the app lets them: across roles, businesses, service
/// areas and permissions changed by hand, it offers nothing it would refuse and leaves out nothing it would open.
/// </summary>
public class ProtonReachTests
{
    private static readonly IReadOnlyList<IProtonPlacesTool> OpenTools = ProtonTestTools.All.OfType<IProtonPlacesTool>().ToList();

    public static TheoryData<string, bool> Everyone()
    {
        var data = new TheoryData<string, bool>();
        foreach (var person in ProtonTestPeople.All.Keys)
        {
            data.Add(person, false);
            // the demo app: Execution isn't shown at all
            data.Add(person, true);
        }

        return data;
    }

    private static ProtonToolContext Context(string person, bool withoutExecution = false)
        => ProtonTestPeople.Context(ProtonTestPeople.All[person], withoutExecution ? [DomainCodes.Execution] : []);

    private static async Task<ProtonToolOutput> OpenAsync(string tool, object input, ProtonToolContext context)
        => await ProtonTestTools.All.Single(t => t.Name == tool).RunAsync(JsonSerializer.SerializeToElement(input), context, CancellationToken.None);

    /// <summary>A super admin is taken to have everything, with no permission evaluated: exactly what evaluating each would find.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_super_admins_shortcut_is_what_the_full_check_finds(bool withoutExecution)
    {
        var context = Context("super admin", withoutExecution);
        var shortcut = await ProtonReach.OfAsync(context);
        var full = await ProtonReach.CheckedAsync(context);

        shortcut.Pages.Keys.ShouldBe(full.Pages.Keys, ignoreOrder: true);
        shortcut.Pages.ShouldAllBe(p => p.Value.SequenceEqual(full.Pages[p.Key]));
        shortcut.Surfaces.ShouldBe(full.Surfaces, ignoreOrder: true);
        shortcut.Records.ShouldBe(full.Records, ignoreOrder: true);
        shortcut.Businesses.ShouldBe(full.Businesses);
        shortcut.Sections.Keys.ShouldBe(full.Sections.Keys, ignoreOrder: true);
        shortcut.Sections.ShouldAllBe(s => s.Value.SequenceEqual(full.Sections[s.Key]));
        shortcut.Parts.ShouldBe(full.Parts, ignoreOrder: true);
        shortcut.Spots.ShouldBe(full.Spots, ignoreOrder: true);
        shortcut.ByPerson.ShouldBe(full.ByPerson, ignoreOrder: true);
        shortcut.Settings.ShouldBe(full.Settings, ignoreOrder: true);
        shortcut.CompanyTabs.ShouldBe(full.CompanyTabs, ignoreOrder: true);
        // nothing is closed to them by their access: what is left out is an employee's own, or not shown to anyone
        full.ClosedPages.ShouldBeEmpty();
        full.ClosedSurfaces.ShouldBeEmpty();
    }

    /// <summary>Every page of the app, asked for by each person: it opens if and only if Proton was told it is open.</summary>
    [Theory]
    [MemberData(nameof(Everyone))]
    public async Task A_page_opens_exactly_when_it_was_offered(string person, bool withoutExecution)
    {
        var context = Context(person, withoutExecution);
        var reach = await context.ReachAsync();
        foreach (var page in ProtonTargets.Pages.Keys)
        {
            var asked = OpenAsync(OpenPageTool.ToolName, new { page = ProtonTargets.Name(page) }, context);
            if (reach.Pages.ContainsKey(page))
            {
                (await asked).UiCommand!.Page.ShouldBe(page, $"{person}: {page}");
            }
            else if (reach.ClosedPages.Contains(page))
            {
                (await Should.ThrowAsync<ForbiddenException>(asked, $"{person}: {page}")).Message.ShouldContain("this user's access doesn't include it");
            }
            else
            {
                (await Should.ThrowAsync<ProtonToolInputException>(asked, $"{person}: {page}")).Message.ShouldNotContain("access doesn't include");
            }
        }
    }

    /// <summary>
    /// A period opens on every page offered with one, and the fields for it, for a figure and for one person are only
    /// described to those with a page that takes them (26 December 2026).
    /// </summary>
    [Theory]
    [MemberData(nameof(Everyone))]
    public async Task A_page_opens_on_a_period_exactly_when_it_was_offered(string person, bool withoutExecution)
    {
        var context = Context(person, withoutExecution);
        var reach = await context.ReachAsync();
        var tool = (IProtonPlacesTool)ProtonTestTools.All.Single(t => t.Name == OpenPageTool.ToolName);
        var fields = tool.SchemaFor(reach)["properties"]!.AsObject().Select(p => p.Key).ToList();
        var onDays = reach.Pages.Keys.Where(p => ProtonTargets.Pages[p].Days is not null).ToList();
        fields.Contains("from").ShouldBe(onDays.Count > 0, person);
        fields.Contains("to").ShouldBe(onDays.Count > 0, person);
        fields.Contains("person_id").ShouldBe(reach.ByPerson.Count > 0, person);
        fields.Contains("figure").ShouldBe(reach.Spots.Any(s => ProtonSpots.All[s] is { Page: not null, Figures.Count: > 0 }), person);

        var day = context.Today.AddDays(-40).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        foreach (var page in onDays)
        {
            var command = (await OpenAsync(OpenPageTool.ToolName, new { page = ProtonTargets.Name(page), from = day, to = day }, context)).UiCommand!;
            (command.Page, command.From, command.To).ShouldBe((page, context.Today.AddDays(-40), context.Today.AddDays(-40)), $"{person}: {page}");
        }
    }

    /// <summary>Every tab of the pages they have, the same way.</summary>
    [Theory]
    [MemberData(nameof(Everyone))]
    public async Task A_pages_tab_opens_exactly_when_it_was_offered(string person, bool withoutExecution)
    {
        var context = Context(person, withoutExecution);
        foreach (var (page, open) in (await context.ReachAsync()).Pages)
        {
            foreach (var tab in ProtonTargets.Pages[page].Tabs.Keys)
            {
                var asked = OpenAsync(OpenPageTool.ToolName, new { page = ProtonTargets.Name(page), tab = ProtonTargets.Name(tab) }, context);
                if (open.Contains(tab))
                {
                    (await asked).UiCommand!.Tab.ShouldBe(tab, $"{person}: {page} {tab}");
                }
                else
                {
                    await Should.ThrowAsync<ForbiddenException>(asked, $"{person}: {page} {tab}");
                }
            }
        }
    }

    /// <summary>Every form and window that needs no record, the same way; those on a record are the integration tests'.</summary>
    [Theory]
    [MemberData(nameof(Everyone))]
    public async Task A_form_opens_exactly_when_it_was_offered(string person, bool withoutExecution)
    {
        // some email someone, which only a person's own words may open
        var context = Context(person, withoutExecution);
        context.Turn = ProtonTurnOrigin.Typed;
        var reach = await context.ReachAsync();
        foreach (var (surface, spec) in ProtonTargets.Surfaces.Where(s => s.Value.Record is null || s.Value.RecordOptional))
        {
            // what each takes besides: any value they have, so only the access is in question
            object input = surface switch
            {
                ProtonSurface.SettingsSection => new { surface = ProtonTargets.Name(surface), section = "general" },
                _ => new { surface = ProtonTargets.Name(surface) },
            };
            var asked = OpenAsync(OpenSurfaceTool.ToolName, input, context);
            if (reach.Surfaces.Contains(surface))
            {
                var refusal = await Record.ExceptionAsync(() => asked);
                // a window may still ask for the detail it opens on; it is never their access
                refusal.ShouldNotBeOfType<ForbiddenException>($"{person}: {surface}");
            }
            else if (reach.ClosedSurfaces.Contains(surface))
            {
                await Should.ThrowAsync<ForbiddenException>(asked, $"{person}: {surface}");
            }
            else
            {
                await Should.ThrowAsync<ProtonToolInputException>(asked, $"{person}: {surface}");
            }
        }
    }

    /// <summary>What the model reads names nothing closed: not in a list of values, not in a description.</summary>
    [Theory]
    [MemberData(nameof(Everyone))]
    public async Task The_tools_name_only_what_is_open(string person, bool withoutExecution)
    {
        var reach = await Context(person, withoutExecution).ReachAsync();
        foreach (var tool in OpenTools.Where(t => t.OffersAny(reach)))
        {
            // a page or window's name never stands for something else in these texts when it is of two words or more
            var said = Regex.Matches($"{tool.DescriptionFor(reach)} {tool.SchemaFor(reach).ToJsonString()}", "[a-z]+(?:_[a-z]+)+").Select(m => m.Value).ToHashSet();
            var closed = ProtonTargets.Pages.Keys.Where(p => !reach.Pages.ContainsKey(p)).Select(ProtonTargets.Name)
                .Concat(ProtonTargets.Surfaces.Keys.Where(s => !reach.Surfaces.Contains(s)).Select(ProtonTargets.Name));
            // a word that also names something open to them (a record kind, a tab, a field) is that
            var open = reach.Pages.Keys.Select(ProtonTargets.Name).Concat(reach.Surfaces.Select(ProtonTargets.Name))
                .Concat(reach.Records.Select(ProtonTargets.Name)).Concat(reach.Sections.Keys.Select(ProtonTargets.Name)).Concat(reach.Parts.Select(ProtonTargets.Name))
                .Concat(reach.Spots.Select(ProtonTargets.Name)).Concat(reach.Pages.Values.SelectMany(t => t).Select(ProtonTargets.Name)).ToHashSet();
            said.Intersect(closed).Except(open).ShouldBeEmpty($"{person}: {tool.Name}");
            // and it never costs more than the whole catalog did
            tool.DescriptionFor(reach).Length.ShouldBeLessThanOrEqualTo(tool.Description.Length);
        }
    }

    [Theory]
    [MemberData(nameof(Everyone))]
    public async Task The_prompt_lists_what_is_closed_and_nothing_that_is_open(string person, bool withoutExecution)
    {
        var context = Context(person, withoutExecution);
        var reach = await context.ReachAsync();
        var (open, closed) = await ProtonTestPeople.ToolsAsync(context);
        var note = ProtonAccessNote.Write(context, reach, open, closed);
        if (context.Access.IsSuperAdmin)
        {
            note.ShouldBe(ProtonPrompts.FullAccess);
            return;
        }

        note.ShouldNotContain("{access}");
        var listed = note.Split('\n').Where(l => l.StartsWith("- Pages:") || l.StartsWith("- Forms and windows:"))
            .SelectMany(l => l[(l.IndexOf(':') + 1)..].Trim(' ', '.', '\r').Split(", ")).Select(n => n.Replace(' ', '_')).ToList();
        listed.ShouldNotContain(n => reach.Pages.Keys.Any(p => ProtonTargets.Name(p) == n));
        listed.Intersect(reach.Surfaces.Select(ProtonTargets.Name)).ShouldBeEmpty();
        var searches = note.Split('\n').SingleOrDefault(l => l.StartsWith("- Looking up by name:")) is { } line
            ? line[(line.IndexOf(':') + 1)..].Trim(' ', '.', '\r').Split(", ").Select(n => n.Replace(' ', '_')).ToList() : [];
        foreach (var name in searches)
        {
            (await FindTool.SearchesAsync(FindTool.Searched.Single(s => ProtonTargets.Name(s) == name), context)).ShouldBeFalse($"{person}: {name}");
        }

        // every closed one is in it: by its name, with its whole area, or as a window on a kind of record they can't open
        foreach (var area in ProtonTargets.Areas)
        {
            var name = area == DesignTargets.Area && withoutExecution ? "Design" : area.Name;
            var whole = note.Split('\n').Any(l => l.StartsWith("- Everything in") && l.Contains(name));
            var shut = area.Pages.Keys.Where(reach.ClosedPages.Contains).Select(ProtonTargets.Name).Concat(area.Surfaces.Keys.Where(reach.ClosedSurfaces.Contains)
                .Where(s => ProtonTargets.Surfaces[s].Record is not { } kind || reach.Records.Contains(kind)).Select(ProtonTargets.Name));
            shut.ShouldAllBe(n => whole || listed.Contains(n), $"{person}: {area.Name}");
            area.Records.Keys.Where(reach.ClosedSearches.Contains).ShouldAllBe(r => whole || searches.Contains(ProtonTargets.Name(r)), $"{person}: {area.Name}");
        }

        if (withoutExecution)
        {
            // said once, with the question, and the same to everyone: never as a matter of their access
            note.ShouldNotContain("Execution", Case.Insensitive);
        }

        // cached, but still sent to everyone who isn't a super admin: a few hundred tokens at most, and far less than
        // the names of closed places it takes out of the tools
        note.Length.ShouldBeLessThan(4_000, person);
    }

    /// <summary>One permission more or less moves exactly what hangs on it, with nothing kept from before.</summary>
    [Fact]
    public async Task A_permission_given_or_taken_away_changes_what_is_open()
    {
        var before = await Context("design admin").ReachAsync();
        var after = await Context("design admin who sees money").ReachAsync();
        before.ClosedPages.ShouldContain(ProtonPage.Financials);
        before.Sections.ShouldNotContainKey(ProtonProjectSection.Financials);
        after.Pages.ShouldContainKey(ProtonPage.Financials);
        after.Sections.ShouldContainKey(ProtonProjectSection.Financials);
        before.Pages.Keys.ShouldBeSubsetOf(after.Pages.Keys);
    }

    [Fact]
    public async Task A_person_sees_the_area_they_work_in_and_no_other()
    {
        var social = await Context("social admin").ReachAsync();
        social.Pages.ShouldContainKey(ProtonPage.SocialPosts);
        social.ClosedPages.ShouldContain(ProtonPage.Projects);
        social.ClosedPages.ShouldContain(ProtonPage.WebsiteAnalytics);

        var site = await Context("site staff").ReachAsync();
        site.Pages.ShouldContainKey(ProtonPage.MySites);
        // My sites is theirs instead: not a matter of access, so it isn't called closed
        site.Pages.ShouldNotContainKey(ProtonPage.Projects);
        site.ClosedPages.ShouldNotContain(ProtonPage.Projects);
    }

    // ---------------------------------------------------------------- closed, or not in the app

    [Fact]
    public async Task A_search_tells_a_closed_thing_from_one_the_app_does_not_have()
    {
        var (open, closed) = await ProtonTestPeople.ToolsAsync(Context("design admin"));
        var finder = new ProtonToolFinder(open, closed);

        // their own, found and loaded as ever
        finder.Find("list_holidays").ShouldBe(["list_holidays"]);
        finder.ClosedFor("list_holidays").ShouldBeEmpty();
        finder.ClosedFor("propose meeting").ShouldBeEmpty();
        // in the app, not theirs
        finder.ClosedFor("get_leads").ShouldBe(["get_leads"]);
        finder.Find("get_leads").ShouldNotContain("get_leads");
        // not in the app
        finder.ClosedFor("helicopter").ShouldBeEmpty();
        finder.Find("helicopter").ShouldBeEmpty();
    }

    [Fact]
    public async Task A_business_the_app_does_not_show_is_never_said_to_be_closed()
    {
        var (_, closed) = await ProtonTestPeople.ToolsAsync(Context("designer", withoutExecution: true));
        closed.ShouldNotContain(t => t.OnlyInDomain == DomainCodes.Execution);
        closed.ShouldNotBeEmpty();
    }

    // ---------------------------------------------------------------- a part of the app it doesn't show

    /// <summary>The demo app: Execution isn't shown, nor a Design project's BOA.</summary>
    private static ProtonToolContext Demo(string person)
        => ProtonTestPeople.Context(ProtonTestPeople.All[person], [DomainCodes.Execution], [PermissionCodes.BoaManage]);

    private static bool NamesTheBoa(string text) => Regex.IsMatch(text, "(?<![a-z])boa(?![a-z])", RegexOptions.IgnoreCase);

    [Fact]
    public async Task A_super_admin_has_the_BOA_where_the_app_shows_it()
    {
        var context = Context("super admin", withoutExecution: true);
        var reach = await context.ReachAsync();
        reach.Sections.ShouldContainKey(ProtonProjectSection.Boa);
        reach.Surfaces.ShouldContain(ProtonSurface.BoaEntry);
        (await ProtonTestPeople.ToolsAsync(context)).Open.ShouldContain(t => t.Name == "get_project_boa");
        OpenTools.ShouldContain(t => NamesTheBoa(t.DescriptionFor(reach)));
    }

    /// <summary>Whoever asks, nothing Proton reads names it: no tool, tab or window, and nothing said to be closed to them.</summary>
    [Theory]
    [MemberData(nameof(Everyone))]
    public async Task What_the_app_does_not_show_is_named_to_no_one(string person, bool _)
    {
        var context = Demo(person);
        var reach = await context.ReachAsync();
        var (open, closed) = await ProtonTestPeople.ToolsAsync(context);

        open.Concat(closed).ShouldNotContain(t => t.Name == "get_project_boa", person);
        reach.Sections.ShouldNotContainKey(ProtonProjectSection.Boa, person);
        reach.Surfaces.ShouldNotContain(ProtonSurface.BoaEntry, person);
        reach.ClosedSurfaces.ShouldNotContain(ProtonSurface.BoaEntry, person);
        NamesTheBoa(ProtonAccessNote.Write(context, reach, open, closed)).ShouldBeFalse(person);
        NamesTheBoa(ProtonToolList.Write(open, [DomainCodes.Execution])).ShouldBeFalse(person);
        foreach (var tool in open)
        {
            var text = tool is IProtonPlacesTool places
                ? $"{places.DescriptionFor(reach)} {places.SchemaFor(reach).ToJsonString()}"
                : $"{tool.Description} {tool.InputSchema.ToJsonString()}";
            NamesTheBoa(text).ShouldBeFalse($"{person}: {tool.Name}");
        }
    }

    [Fact]
    public void The_prompt_does_not_name_a_part_the_app_may_not_show()
        => NamesTheBoa(ProtonPrompts.ChatFor("Handiz")).ShouldBeFalse();

    [Fact]
    public async Task A_super_admins_shortcut_leaves_out_what_the_app_does_not_show_as_the_full_check_does()
    {
        var context = Demo("super admin");
        var shortcut = await ProtonReach.OfAsync(context);
        var full = await ProtonReach.CheckedAsync(context);

        shortcut.Pages.Keys.ShouldBe(full.Pages.Keys, ignoreOrder: true);
        shortcut.Pages.ShouldAllBe(p => p.Value.SequenceEqual(full.Pages[p.Key]));
        shortcut.Surfaces.ShouldBe(full.Surfaces, ignoreOrder: true);
        shortcut.Sections.Keys.ShouldBe(full.Sections.Keys, ignoreOrder: true);
        shortcut.Spots.ShouldBe(full.Spots, ignoreOrder: true);
        full.ClosedSurfaces.ShouldBeEmpty();
    }

    /// <summary>A refusal says it isn't there, never that their access leaves it out.</summary>
    [Theory]
    [InlineData("super admin")]
    [InlineData("design admin")]
    public async Task Asked_to_open_what_the_app_does_not_show_it_says_so(string person)
    {
        var context = Demo(person);
        foreach (var closed in new[]
        {
            await ProtonPlaces.SectionAsync(ProtonProjectSection.Boa, DomainCodes.Design, context),
            await ProtonPlaces.SurfaceAsync(ProtonSurface.BoaEntry, DomainCodes.Design, context),
        })
        {
            closed.ShouldNotBeNull().Reason.ShouldContain("isn't available here");
            closed.ByAccess.ShouldBeFalse();
        }
    }

    [Fact]
    public async Task Its_permission_is_not_among_the_ones_listed()
    {
        var management = new Mock<IPermissionManagementService>();
        async Task<MyPermissionsResult> Find(ProtonToolContext context)
            => (await new GetMyPermissionsTool(management.Object).RunAsync(
                JsonSerializer.SerializeToElement(new { query = "boa" }), context, CancellationToken.None)).Data.ShouldBeOfType<MyPermissionsResult>();

        (await Find(Context("super admin"))).Matches!.ShouldContain(m => NamesTheBoa(m.Allows));
        (await Find(Demo("super admin"))).Matches!.ShouldBeEmpty();
    }

    // ---------------------------------------------------------------- get_my_permissions

    private static async Task<MyPermissionsResult> MineAsync(UserAccess access, string? search, IPermissionManagementService permissions, params string[] hidden)
        => (await new GetMyPermissionsTool(permissions).RunAsync(
            JsonSerializer.SerializeToElement(new { query = search }), ProtonTestPeople.Context(access, hidden), CancellationToken.None)).Data.ShouldBeOfType<MyPermissionsResult>();

    [Fact]
    public async Task A_super_admins_permissions_are_one_sentence_and_nothing_is_read()
    {
        var permissions = new Mock<IPermissionManagementService>(MockBehavior.Strict);
        var mine = await MineAsync(ProtonTestPeople.All["super admin"], null, permissions.Object);
        mine.HoldsEverything.ShouldNotBeNull();
        mine.Holds.ShouldBeNull();

        var salaries = await MineAsync(ProtonTestPeople.All["super admin"], "salaries", permissions.Object);
        salaries.Matches!.ShouldNotBeEmpty();
        salaries.Matches!.ShouldAllBe(m => m.Held);
        (await MineAsync(ProtonTestPeople.All["super admin"], "log own work entries", permissions.Object)).Matches!
            .ShouldContain(m => !m.Held && m.EmployeesOnly == true);
    }

    [Fact]
    public async Task Words_say_whether_they_hold_it_whether_it_is_closed_or_whether_there_is_none()
    {
        var designer = ProtonTestPeople.All["designer"];
        var closed = await MineAsync(designer, "salaries", Mock.Of<IPermissionManagementService>());
        closed.Matches!.ShouldNotBeEmpty();
        closed.Matches!.ShouldAllBe(m => !m.Held);
        closed.Note.ShouldBeNull();

        (await MineAsync(designer, "view projects", Mock.Of<IPermissionManagementService>())).Matches!.ShouldContain(m => m.Held && m.Allows == "View projects");

        var none = await MineAsync(designer, "helicopter", Mock.Of<IPermissionManagementService>());
        none.Matches!.ShouldBeEmpty();
        none.Note.ShouldNotBeNull();
    }

    [Fact]
    public async Task What_they_hold_says_what_was_given_and_taken_by_hand()
    {
        var permissions = new Mock<IPermissionManagementService>();
        permissions.Setup(p => p.GetMineAsync(It.IsAny<CancellationToken>())).ReturnsAsync(
        [
            new MyPermissionResponse(PermissionCodes.ProjectView, "View projects", "", PermissionSource.Role),
            new MyPermissionResponse(PermissionCodes.FinancialView, "View financials", "", PermissionSource.Granted),
            new MyPermissionResponse(PermissionCodes.MeetingCreate, "Set meetings", "", PermissionSource.Removed),
            new MyPermissionResponse(PermissionCodes.SiteLogCreate, "Write daily logs", "", PermissionSource.Role),
        ]);

        var mine = await MineAsync(ProtonTestPeople.All["designer who sees money"], null, permissions.Object, DomainCodes.Execution);
        mine.Holds.ShouldBe(["View projects", "View financials"]);
        mine.GivenByHand.ShouldBe(["View financials"]);
        mine.TakenAway.ShouldBe(["Set meetings"]);
        mine.Sees.ShouldBe(["Design"]);
    }

    /// <summary>It takes no person: there is no way to ask it about anyone else.</summary>
    [Fact]
    public void It_reads_only_the_callers_own_and_changes_nothing()
    {
        var tool = ProtonTestTools.All.Single(t => t.Name == "get_my_permissions");
        tool.InputSchema["properties"]!.AsObject().Select(p => p.Key).ShouldBe(["query"]);
        tool.Endpoint.Writes.ShouldBeFalse();
        tool.Saves.ShouldBeFalse();
        tool.Endpoint.Policies.ShouldBe([ID_Indetails.api.Authorization.AuthorizationPolicies.PermissionPrefix + PermissionCodes.ProtonUse]);
    }
}
