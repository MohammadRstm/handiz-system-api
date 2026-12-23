using System.Text.Json.Nodes;
using ID_Indetails.api.Constants;
using ID_Indetails.api.DTO.Response.Auth;
using ID_Indetails.api.DTO.Response.Projects;
using ID_Indetails.api.DTO.Response.Proton;
using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Proton.Ui;
using Shouldly;
using static ID_Indetails.IntegrationTests.Api.BoqTestSteps;

namespace ID_Indetails.IntegrationTests.Api;

/// <summary>
/// Proton opens an Execution site's BOQ, its windows that start or send one, its expenses sheet, a week of ground labour,
/// its staff window and the pocket money's round-off (16 December 2026), with a scripted model. Each is read or checked
/// as its page does it, for the caller; opening sends, makes and records nothing. Every test follows its own site, since
/// the classes share one database.
/// </summary>
public class ProtonOpensExecutionTests(ProtonAllActionsApiFactory api) : IClassFixture<ProtonAllActionsApiFactory>
{
    private readonly AuthTestSteps _steps = new(api);
    private HttpClient Client => _steps.Client;
    private ProjectTestSteps Projects => new(_steps);
    private BoqTestSteps Boqs => new(_steps);

    /// <summary>One tool call on its own typed question: what the app is told to open, if anything, and the tool's result.</summary>
    private async Task<(ProtonUiCommand? Opened, JsonNode Result)> CallAsync(AuthResponse who, string tool, object input)
    {
        api.Anthropic.Reset();
        api.Anthropic.Reply(FakeAnthropic.ToolUse(tool, input), FakeAnthropic.Text("Done."));
        var response = await Client.PostJsonAsync("/api/proton/messages", new { text = "Open it" }, who.AccessToken);
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync());
        var reply = await response.ReadAsync<ProtonReplyResponse>();
        return (reply.UiCommands.SingleOrDefault(), JsonNode.Parse(api.Anthropic.ToolResults(1).Single()["content"]!.GetValue<string>())!);
    }

    private static string Status(JsonNode result) => result["status"]!.GetValue<string>();

    private async Task<ProjectResponse> NewSiteAsync(AuthResponse superAdmin)
        => await Projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Execution, projectFee: 0m);

    /// <summary>A client BOQ saved with a line, so it can be sent.</summary>
    private async Task<long> BoqWithLinesAsync(AuthResponse by, long siteId, string title)
    {
        var boq = await Boqs.CreateAsync(by.AccessToken, siteId, title: title);
        await Boqs.SaveAsync(by.AccessToken, boq.Id, [Line("Slab", 10, 100m, code: "1", unit: "m3")], title);
        return boq.Id;
    }

    /// <summary>An Execution admin the super admin granted exactly <paramref name="codes"/>, on top of an admin's defaults.</summary>
    private async Task<AuthResponse> AdminWithAsync(AuthResponse superAdmin, params string[] codes)
    {
        var (_, _, admin) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Admin, DomainCodes.Execution);
        if (codes.Length > 0)
        {
            var granted = await Client.PutJsonAsync($"/api/users/{admin.User.Id}/permissions",
                new { changes = codes.Select(code => new { code, action = "grant", reason = "BOQ work" }) }, superAdmin.AccessToken);
            granted.IsSuccessStatusCode.ShouldBeTrue(await granted.Content.ReadAsStringAsync());
        }

        return admin;
    }

    [Fact]
    public async Task A_BOQ_opens_as_its_BOQ_window_on_its_site_and_a_missing_one_or_another_area_opens_nothing()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var site = await NewSiteAsync(superAdmin);
        var boqId = await BoqWithLinesAsync(superAdmin, site.Id, "Villa Mounir");

        var (opened, result) = await CallAsync(superAdmin, "open_record", new { type = "boq", id = boqId });
        Status(result).ShouldBe("ok", result.ToJsonString());
        opened.ShouldNotBeNull();
        (opened.Type, opened.Surface, opened.Id, opened.ItemId, opened.Domain)
            .ShouldBe((ProtonUiCommandType.OpenSurface, ProtonSurface.ViewBoq, site.Id, boqId, DomainCodes.Execution));
        opened.Label.ShouldContain("Villa Mounir");

        var (none, missing) = await CallAsync(superAdmin, "open_record", new { type = "boq", id = long.MaxValue });
        none.ShouldBeNull();
        Status(missing).ShouldNotBe("ok");

        // a Design admin sees no Execution site, so no BOQ of one
        var (_, _, designAdmin) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Admin, DomainCodes.Design);
        var (refusedCommand, refused) = await CallAsync(designAdmin, "open_record", new { type = "boq", id = boqId });
        refusedCommand.ShouldBeNull();
        Status(refused).ShouldNotBe("ok");
    }

    [Fact]
    public async Task The_windows_that_start_a_BOQ_open_for_whoever_may_start_that_kind_and_a_VO_waits_for_an_agreed_client_BOQ()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var site = await NewSiteAsync(superAdmin);
        var author = await AdminWithAsync(superAdmin, PermissionCodes.BoqCreate);
        var plain = await AdminWithAsync(superAdmin);

        // an author starts private drafts, and no more than that
        (await CallAsync(author, "open_surface", new { surface = "new_boq_draft", id = site.Id })).Opened!.Surface.ShouldBe(ProtonSurface.NewBoqDraft);
        var (client, refusedClient) = await CallAsync(author, "open_surface", new { surface = "new_client_boq", id = site.Id });
        client.ShouldBeNull();
        Status(refusedClient).ShouldNotBe("ok");
        (await CallAsync(plain, "open_surface", new { surface = "new_boq_draft", id = site.Id })).Opened.ShouldBeNull();

        var (opened, result) = await CallAsync(superAdmin, "open_surface", new { surface = "new_client_boq", id = site.Id });
        Status(result).ShouldBe("ok", result.ToJsonString());
        (opened!.Surface, opened.Id, opened.Domain).ShouldBe((ProtonSurface.NewClientBoq, site.Id, DomainCodes.Execution));

        // no VO before a client BOQ is agreed
        var (early, notYet) = await CallAsync(superAdmin, "open_surface", new { surface = "new_site_vo", id = site.Id });
        early.ShouldBeNull();
        Status(notYet).ShouldNotBe("ok");
        await Boqs.AgreeClientBoqAsync(superAdmin.AccessToken, site.Id, 10_000m);
        (await CallAsync(superAdmin, "open_surface", new { surface = "new_site_vo", id = site.Id })).Opened!.Surface.ShouldBe(ProtonSurface.NewSiteVo);

        // opening made nothing
        var list = await Client.GetAsync($"/api/projects/{site.Id}/boqs", superAdmin.AccessToken);
        (await list.ReadAsync<ID_Indetails.api.DTO.Response.Boqs.BoqListResponse>()).Vos.ShouldBeEmpty();
    }

    [Fact]
    public async Task The_send_window_opens_on_a_client_BOQ_of_the_site_that_has_lines_and_sends_nothing()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var site = await NewSiteAsync(superAdmin);
        var other = await NewSiteAsync(superAdmin);
        var boqId = await BoqWithLinesAsync(superAdmin, site.Id, "Villa Mounir");
        var otherBoq = await BoqWithLinesAsync(superAdmin, other.Id, "Chalet");
        var empty = (await Boqs.CreateAsync(superAdmin.AccessToken, site.Id, title: "Empty")).Id;
        var draft = (await Boqs.CreateAsync(superAdmin.AccessToken, site.Id, "internal", "Draft")).Id;

        var (opened, result) = await CallAsync(superAdmin, "open_surface", new { surface = "send_boq", id = site.Id, item_id = boqId });
        Status(result).ShouldBe("ok", result.ToJsonString());
        (opened!.Surface, opened.Id, opened.ItemId).ShouldBe((ProtonSurface.SendBoq, site.Id, boqId));
        (await Boqs.GetAsync(superAdmin.AccessToken, boqId)).Deliveries.ShouldBeEmpty();

        foreach (var item in new[] { otherBoq, empty, draft })
        {
            var (command, refused) = await CallAsync(superAdmin, "open_surface", new { surface = "send_boq", id = site.Id, item_id = item });
            command.ShouldBeNull();
            Status(refused).ShouldNotBe("ok");
        }

        // sending is the pricing managers': an author doesn't get the window
        var author = await AdminWithAsync(superAdmin, PermissionCodes.BoqCreate);
        (await CallAsync(author, "open_surface", new { surface = "send_boq", id = site.Id, item_id = boqId })).Opened.ShouldBeNull();
    }

    [Fact]
    public async Task A_sites_expenses_sheet_labour_week_staff_window_and_pocket_round_off_open()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var site = await NewSiteAsync(superAdmin);

        (await CallAsync(superAdmin, "open_surface", new { surface = "new_site_expense", id = site.Id })).Opened!
            .ShouldSatisfyAllConditions(c => c.Surface.ShouldBe(ProtonSurface.NewSiteExpense), c => c.Id.ShouldBe(site.Id));
        (await CallAsync(superAdmin, "open_surface", new { surface = "site_staff", id = site.Id })).Opened!.Surface.ShouldBe(ProtonSurface.SiteStaff);

        var (week, weekResult) = await CallAsync(superAdmin, "open_surface", new { surface = "labour_week", id = site.Id, day = "2026-12-10" });
        Status(weekResult).ShouldBe("ok", weekResult.ToJsonString());
        (week!.Surface, week.Day).ShouldBe((ProtonSurface.LabourWeek, new DateOnly(2026, 12, 10)));

        var (pocket, pocketResult) = await CallAsync(superAdmin, "open_surface", new { surface = "to_pocket", id = site.Id, option = "round_off" });
        Status(pocketResult).ShouldBe("ok", pocketResult.ToJsonString());
        (pocket!.Surface, pocket.Option).ShouldBe((ProtonSurface.ToPocket, ProtonOpenOption.RoundOff));

        // a Design admin has no Execution site
        var (_, _, designAdmin) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Admin, DomainCodes.Design);
        (await CallAsync(designAdmin, "open_surface", new { surface = "new_site_expense", id = site.Id })).Opened.ShouldBeNull();
        (await CallAsync(designAdmin, "open_surface", new { surface = "labour_week", id = site.Id })).Opened.ShouldBeNull();
    }

    [Fact]
    public async Task A_BOQ_authors_sites_page_opens_for_an_author_and_not_for_others()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var author = await AdminWithAsync(superAdmin, PermissionCodes.BoqCreate);
        var plain = await AdminWithAsync(superAdmin);

        var (opened, result) = await CallAsync(author, "open_page", new { page = "boq_sites" });
        Status(result).ShouldBe("ok", result.ToJsonString());
        opened!.Page.ShouldBe(ProtonPage.BoqSites);
        (await CallAsync(plain, "open_page", new { page = "boq_sites" })).Opened.ShouldBeNull();
    }
}
