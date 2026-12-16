using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Data;
using ID_Indetails.api.Business.Social;
using ID_Indetails.api.Business.Website;
using ID_Indetails.api.DTO.Response.Auth;
using ID_Indetails.api.DTO.Response.Company;
using ID_Indetails.api.DTO.Response.Files;
using ID_Indetails.api.DTO.Response.LeadSearch;
using ID_Indetails.api.DTO.Response.Projects;
using ID_Indetails.api.DTO.Response.Social;
using ID_Indetails.api.DTO.Response.Proton;
using ID_Indetails.api.DTO.Response.Talent;
using ID_Indetails.api.DTO.Response.Website;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Models;
using ID_Indetails.api.Proton.Actions;
using ID_Indetails.api.Services.ContentStore.Abstraction;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace ID_Indetails.IntegrationTests.Api;

/// <summary>Every family of Proton's actions switched on, with Meta, Google Analytics and Higgsfield answered by the fakes: for the service areas' reach.</summary>
public sealed class ProtonServicesApiFactory : ProtonApiFactory
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        foreach (var family in new[] { "Lifecycle", "Deletes", "Access", "CompanyRules", "PayRules", "Money", "Messaging", "Website", "Social" })
        {
            builder.UseSetting($"Proton:Actions:{family}", "true");
        }

        builder.UseSetting("Proton:Actions:MaxConfirmedActionsPerHour", "500");
        builder.UseSetting("Social:Meta:Enabled", "true");
        builder.UseSetting("Social:Meta:AppId", "1000");
        builder.UseSetting("Social:Meta:AppSecret", "not a real secret");
        builder.UseSetting("Social:Meta:AccessToken", "not a real token");
        builder.UseSetting("Social:Meta:PageId", "111");
        builder.UseSetting("Social:Publishing:PublicBaseUrl", SocialPublishingApiFactory.PublicAddress);
        builder.UseSetting("Social:Ads:Enabled", "true");
        builder.UseSetting("Social:Ads:AdAccountId", "333");
        builder.UseSetting("Social:Ads:ReadingEnabled", "false");
        builder.UseSetting("Social:Higgsfield:Enabled", "true");
        builder.UseSetting("Social:Higgsfield:KeyId", "not-a-real-key");
        builder.UseSetting("Social:Higgsfield:KeySecret", "not a real secret");
        builder.UseSetting("GoogleAnalytics:Enabled", "true");
        builder.UseSetting("GoogleAnalytics:PropertyId", "123456789");
        builder.UseSetting("GoogleAnalytics:ServiceAccountKeyBase64", Convert.ToBase64String(Encoding.UTF8.GetBytes(
            """{"type":"service_account","client_email":"ga@test.iam.gserviceaccount.com","private_key":"not a real key"}""")));
    }
}

/// <summary>
/// What Proton reaches in the service areas (the public website, Talent, Lead Search and Social media), with a scripted
/// model: each read for those who may read it and no one else, and each card proposed with nothing changed, confirmed
/// through the area's own service, and refused to someone without the endpoint's permission. Every test class shares
/// one database, so each test follows its own rows.
/// </summary>
public class ProtonServicesReachTests : IClassFixture<ProtonServicesApiFactory>
{
    private readonly ProtonServicesApiFactory _api;
    private readonly AuthTestSteps _steps;

    public ProtonServicesReachTests(ProtonServicesApiFactory api)
    {
        _api = api;
        _steps = new AuthTestSteps(api);
        ((MemoryCache)api.Services.GetRequiredService<IMemoryCache>()).Clear();
        api.Meta.Reset();
        api.Analytics.Reset();
        api.Higgsfield.Reset();
    }

    private HttpClient Client => _steps.Client;

    private static string Unique(string text) => $"{text} {Guid.NewGuid().ToString("N")[..6]}";

    /// <summary>One tool call on a question of its own, in the words <paramref name="said"/>: the reply and the tool's result.</summary>
    private async Task<(ProtonReplyResponse Reply, JsonNode Result)> AskAsync(AuthResponse who, string tool, object input, string said = "Please make that change.")
    {
        _api.Anthropic.Reset();
        _api.Anthropic.Reply(FakeAnthropic.ToolUse(tool, input), FakeAnthropic.Text("Here it is."));
        var response = await Client.PostJsonAsync("/api/proton/messages", new { text = said }, who.AccessToken);
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync());
        // a tool that shows the model pictures answers in blocks: its result is the text one
        var content = _api.Anthropic.ToolResults(1).Single()["content"]!;
        var text = content is JsonArray blocks ? blocks.First(b => b!["type"]!.GetValue<string>() == "text")!["text"]! : content;
        var result = JsonNode.Parse(text.GetValue<string>())!;
        return (await response.ReadAsync<ProtonReplyResponse>(), result);
    }

    private async Task<JsonNode> ReadAsync(AuthResponse who, string tool, object input)
    {
        var (_, result) = await AskAsync(who, tool, input, "Tell me about it.");
        result["status"]!.GetValue<string>().ShouldBe("ok", result.ToJsonString());
        return result["data"]!;
    }

    private async Task<string> StatusAsync(AuthResponse who, string tool, object input, string said = "Please make that change.")
        => (await AskAsync(who, tool, input, said)).Result["status"]!.GetValue<string>();

    private Task<HttpResponseMessage> TryConfirmAsync(AuthResponse who, ProtonReplyResponse reply)
        => Client.PostJsonAsync($"/api/proton/actions/{reply.PendingAction.ShouldNotBeNull().Id}/confirm", new { reply.ConversationId }, who.AccessToken);

    private async Task<ProtonActionOutcomeResponse> ConfirmAsync(AuthResponse who, ProtonReplyResponse reply)
    {
        var response = await TryConfirmAsync(who, reply);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return await response.ReadAsync<ProtonActionOutcomeResponse>();
    }

    private async Task<T> OkAsync<T>(Task<HttpResponseMessage> request)
    {
        var response = await request;
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync());
        return await response.ReadAsync<T>();
    }

    /// <summary>Someone of <paramref name="domain"/> given <paramref name="codes"/> by the super admin.</summary>
    private async Task<AuthResponse> GrantedAsync(AuthResponse superAdmin, string role, string domain, params string[] codes)
    {
        var (_, _, person) = await _steps.InviteAndAcceptAsync(superAdmin, role, domain);
        if (codes.Length > 0)
        {
            var grant = await Client.PutJsonAsync($"/api/users/{person.User.Id}/permissions",
                new { changes = codes.Select(code => new { code, action = "grant", reason = "Integration test" }) }, superAdmin.AccessToken);
            grant.IsSuccessStatusCode.ShouldBeTrue(await grant.Content.ReadAsStringAsync());
        }

        return person;
    }

    // ---- The website's content (the read declared the projects' endpoint until 14 December 2026) ----

    [Fact]
    public async Task The_websites_content_is_read_with_website_view_and_refused_without_it()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var viewer = await GrantedAsync(superAdmin, RoleCodes.Admin, DomainCodes.Design, PermissionCodes.WebsiteView);
        var (_, _, outsider) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Admin, DomainCodes.Design);

        (await ReadAsync(superAdmin, "get_website_content", new { }))["services"].ShouldNotBeNull();
        (await ReadAsync(viewer, "get_website_content", new { }))["social_links"].ShouldNotBeNull();

        (await StatusAsync(outsider, "get_website_content", new { }, "What does the website say?")).ShouldBe("forbidden");
        _api.Anthropic.ToolsOffered(0).ShouldNotContain("get_website_content");
    }

    // ---- Talent's job openings ----

    private const string JobText = "Designs villas and apartments from the first sketch to the construction drawings, with the site team.";

    private Task<JobPositionResponse> JobAsync(AuthResponse who, long id) => OkAsync<JobPositionResponse>(Client.GetAsync($"/api/talent/jobs/{id}", who.AccessToken));

    /// <summary>A draft job written on its page, with a pay range shown: Proton never reads or changes it.</summary>
    private async Task<JobPositionResponse> JobWithPayAsync(AuthResponse who) => await OkAsync<JobPositionResponse>(Client.PostJsonAsync("/api/talent/jobs", new
    {
        title = Unique("Site architect"), city = "Beirut", country = "LB", workplace = "hybrid", contractType = "full_time", description = JobText,
        payMin = 1200, payMax = 1800, payCurrency = "USD", payShown = true, portfolio = "optional",
        requirements = new[] { new { text = "3 years of residential design", mustHave = true } },
    }, who.AccessToken));

    [Fact]
    public async Task A_job_is_read_whole_and_changed_opened_and_closed_through_cards_keeping_its_pay()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var job = await JobWithPayAsync(superAdmin);
        var id = job.Summary.Id;

        var read = await ReadAsync(superAdmin, "get_job_opening", new { job_id = id });
        read["description"]!.GetValue<string>().ShouldBe(JobText);
        read["requirements"]!.AsArray().Single()!["must_have"]!.GetValue<bool>().ShouldBeTrue();
        read.AsObject().Select(p => p.Key).ShouldNotContain(key => key.Contains("pay"));

        var changed = "Leads the design of villas from the first sketch to the handover, and guides two juniors on site.";
        var (reply, result) = await AskAsync(superAdmin, "propose_job", new
        {
            step = "update", job_id = id, description = changed,
            requirements = new[] { new { text = "5 years of residential design", must_have = true }, new { text = "Knows Revit", must_have = false } },
        });
        result["status"]!.GetValue<string>().ShouldBe("proposed", result.ToJsonString());
        reply.PendingAction!.Preview.Changes.ShouldContain(c => c.Label == "Description" && c.After == changed);
        reply.PendingAction.Preview.Changes.ShouldContain(c => c.Label == "Requirement 2" && c.After == "nice-to-have: Knows Revit");
        (await JobAsync(superAdmin, id)).Description.ShouldBe(JobText);

        await ConfirmAsync(superAdmin, reply);
        var updated = await JobAsync(superAdmin, id);
        updated.Description.ShouldBe(changed);
        updated.Requirements.Count.ShouldBe(2);
        (updated.PayMin, updated.PayMax, updated.PayCurrency, updated.PayShown).ShouldBe((1200m, 1800m, "USD", true));

        var (open, _) = await AskAsync(superAdmin, "propose_job", new { step = "open", job_id = id });
        open.PendingAction!.Preview.Note.ShouldNotBeNull().ShouldContain("careers page");
        (await JobAsync(superAdmin, id)).Summary.Status.ShouldBe(JobPositionStatus.Draft);
        await ConfirmAsync(superAdmin, open);
        (await JobAsync(superAdmin, id)).Summary.TakingApplications.ShouldBeTrue();

        var (close, _) = await AskAsync(superAdmin, "propose_job", new { step = "close", job_id = id });
        await ConfirmAsync(superAdmin, close);
        (await JobAsync(superAdmin, id)).Summary.Status.ShouldBe(JobPositionStatus.Closed);
    }

    [Fact]
    public async Task A_job_proton_writes_is_a_draft_without_pay_and_one_nobody_applied_to_is_deleted()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var title = Unique("Interior designer");
        var (reply, result) = await AskAsync(superAdmin, "propose_job", new
        {
            step = "create", title, city = "Beirut", country = "LB", workplace = "on_site", contract_type = "full_time", description = JobText,
            requirements = new[] { new { text = "2 years of interior design", must_have = true } },
        });
        result["status"]!.GetValue<string>().ShouldBe("proposed", result.ToJsonString());
        reply.PendingAction!.Preview.Changes.ShouldContain(c => c.Label == "Description" && c.After == JobText);
        reply.PendingAction.Preview.Changes.ShouldContain(new ProtonChange("Place", null, "Beirut, Lebanon"));
        reply.PendingAction.Preview.Phrase.ShouldBe(title);

        var created = await ConfirmAsync(superAdmin, reply);
        var jobs = await OkAsync<JobPositionsResponse>(Client.GetAsync("/api/talent/jobs", superAdmin.AccessToken));
        var job = await JobAsync(superAdmin, jobs.Jobs.Single(j => j.Title == title).Id);
        job.Summary.Status.ShouldBe(JobPositionStatus.Draft);
        (job.PayMin, job.PayShown, job.Summary.Country).ShouldBe((null, false, "Lebanon"), created.Message);

        var (delete, _) = await AskAsync(superAdmin, "propose_delete_job", new { job_id = job.Summary.Id });
        delete.PendingAction!.Preview.Irreversible.ShouldBeTrue();
        await ConfirmAsync(superAdmin, delete);
        (await Client.GetAsync($"/api/talent/jobs/{job.Summary.Id}", superAdmin.AccessToken)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task A_job_asking_who_someone_is_is_refused_on_the_card()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var (reply, result) = await AskAsync(superAdmin, "propose_job", new
        {
            step = "create", title = Unique("Draughtsman"), city = "Beirut", country = "LB", workplace = "on_site", contract_type = "full_time",
            description = JobText, requirements = new[] { new { text = "Under 30 years old", must_have = true } },
        });

        result["status"]!.GetValue<string>().ShouldBe("refused", result.ToJsonString());
        reply.PendingAction.ShouldBeNull();
    }

    [Fact]
    public async Task Job_cards_need_talent_manage_and_the_talent_area()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var job = await JobWithPayAsync(superAdmin);
        var reader = await GrantedAsync(superAdmin, RoleCodes.Admin, DomainCodes.Talent, PermissionCodes.ProtonUse);
        var revoke = await Client.PutJsonAsync($"/api/users/{reader.User.Id}/permissions",
            new { changes = new[] { new { code = PermissionCodes.TalentManage, action = "revoke", reason = "Integration test" } } }, superAdmin.AccessToken);
        revoke.IsSuccessStatusCode.ShouldBeTrue(await revoke.Content.ReadAsStringAsync());
        var (_, _, outsider) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Admin, DomainCodes.Design);

        (await ReadAsync(reader, "get_job_opening", new { job_id = job.Summary.Id }))["title"]!.GetValue<string>().ShouldBe(job.Summary.Title);
        (await StatusAsync(reader, "propose_job", new { step = "close", job_id = job.Summary.Id })).ShouldBe("forbidden");
        (await StatusAsync(reader, "propose_delete_job", new { job_id = job.Summary.Id })).ShouldBe("forbidden");

        (await StatusAsync(outsider, "get_job_opening", new { job_id = job.Summary.Id }, "Tell me about the job.")).ShouldBe("forbidden");
        _api.Anthropic.ToolsOffered(0).ShouldNotContain("propose_job");
    }

    // ---- Lead Search: its setup, and a lead's decision ----

    /// <summary>A lead as a search would leave it, written straight to the database: no search runs in this class.</summary>
    private async Task<Lead> LeadAsync(string organisation)
    {
        using var scope = _api.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IdIndetailsDbContext>();
        var key = Guid.NewGuid().ToString("N");
        var lead = new Lead
        {
            Url = $"https://example.com/{key}", UrlKey = $"example.com/{key}", UrlHash = (key + key)[..64], Organisation = organisation,
            Market = "LB", Language = "en", Label = LeadLabel.QualifiedExplicit, Score = 80, CheckedAt = DateTime.UtcNow, CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow,
        };
        db.Leads.Add(lead);
        await db.SaveChangesAsync();
        return lead;
    }

    private Task<LeadResponse> LeadOfAsync(AuthResponse who, long id) => OkAsync<LeadResponse>(Client.GetAsync($"/api/lead-search/leads/{id}", who.AccessToken));

    [Fact]
    public async Task A_lead_is_shortlisted_and_noted_through_a_card_and_only_by_someone_who_may_run_lead_search()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var organisation = Unique("Municipality of Byblos");
        var lead = await LeadAsync(organisation);

        var (reply, result) = await AskAsync(superAdmin, "propose_lead_decision", new { lead_id = lead.Id, status = "shortlisted", note = "Call them on Monday." });
        result["status"]!.GetValue<string>().ShouldBe("proposed", result.ToJsonString());
        reply.PendingAction!.Preview.Changes.ShouldBe(
            [new ProtonChange("Status", "new", "shortlisted"), new ProtonChange("Note", "none", "Call them on Monday.")]);
        reply.PendingAction.Preview.Phrase.ShouldBe(organisation);
        (await LeadOfAsync(superAdmin, lead.Id)).Status.ShouldBe(LeadStatus.New);

        await ConfirmAsync(superAdmin, reply);
        var decided = await LeadOfAsync(superAdmin, lead.Id);
        (decided.Status, decided.Note, decided.DecidedBy?.Id).ShouldBe((LeadStatus.Shortlisted, "Call them on Monday.", (long?)superAdmin.User.Id));

        // a card proposed before someone else changed the lead is refused
        var (stale, _) = await AskAsync(superAdmin, "propose_lead_decision", new { lead_id = lead.Id, status = "dismissed" });
        await OkAsync<LeadResponse>(Client.PatchJsonAsync($"/api/lead-search/leads/{lead.Id}", new { note = "Changed on the page." }, superAdmin.AccessToken));
        await (await TryConfirmAsync(superAdmin, stale)).ShouldFailWithAsync(422, ErrorCodes.ProtonActionStale);
        (await LeadOfAsync(superAdmin, lead.Id)).Status.ShouldBe(LeadStatus.Shortlisted);

        var viewer = await GrantedAsync(superAdmin, RoleCodes.Admin, DomainCodes.Design, PermissionCodes.LeadSearchView);
        (await ReadAsync(viewer, "get_leads", new { lead_id = lead.Id }))["who"]!.GetValue<string>().ShouldBe(organisation);
        (await StatusAsync(viewer, "propose_lead_decision", new { lead_id = lead.Id, status = "dismissed" })).ShouldBe("forbidden");
    }

    [Fact]
    public async Task Lead_searchs_setup_is_read_as_its_page_shows_it_and_refused_outside_the_leads_area()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var viewer = await GrantedAsync(superAdmin, RoleCodes.Admin, DomainCodes.Design, PermissionCodes.LeadSearchView);
        var (_, _, outsider) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Admin, DomainCodes.Design);
        var settings = await OkAsync<LeadSearchSettingsResponse>(Client.GetAsync("/api/lead-search/settings", superAdmin.AccessToken));

        var setup = await ReadAsync(viewer, "get_lead_search_setup", new { include_inactive = true });
        setup["description"]!.GetValue<string>().ShouldBe(settings.Description);
        setup["can_edit"]!.GetValue<bool>().ShouldBeFalse();
        setup["shown"]!.AsArray().Count.ShouldBe(Math.Min(setup["matching"]!.GetValue<int>(), 20));
        setup["matching"]!.GetValue<int>().ShouldBe(setup["objectives"]!.GetValue<int>());
        setup.ToJsonString().ShouldNotContain("not a real");

        (await StatusAsync(outsider, "get_lead_search_setup", new { }, "What does Lead Search look for?")).ShouldBe("forbidden");
        _api.Anthropic.ToolsOffered(0).ShouldNotContain("get_lead_search_setup");
    }

    // ---- The website from stored pictures, and its fields Proton couldn't reach ----

    /// <summary>A Design project with a photo of its own, and a draft website project linked to it.</summary>
    private async Task<(ProjectResponse Project, long PhotoId, WebsiteProjectResponse Website)> WebsiteWithPhotoAsync(AuthResponse superAdmin)
    {
        var project = await new ProjectTestSteps(_steps).CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Design);
        var upload = await FileTests.UploadAsync(Client, FileTests.Photo, "house.png", superAdmin.AccessToken);
        ((int)upload.StatusCode).ShouldBe(201, await upload.Content.ReadAsStringAsync());
        var photo = await upload.ReadAsync<FileResponse>();
        (await Client.PutJsonAsync($"/api/projects/{project.Id}/photo", new { fileId = photo.Id }, superAdmin.AccessToken)).IsSuccessStatusCode.ShouldBeTrue();
        var website = await OkAsync<WebsiteProjectResponse>(Client.PostJsonAsync("/api/website/projects", new
        {
            title = Unique("Cedar house"), type = "villa", status = "completed", year = 2024, projectId = project.Id, published = false,
        }, superAdmin.AccessToken));
        return (project, photo.Id, website);
    }

    private Task<WebsiteProjectResponse> WebsiteProjectAsync(AuthResponse who, long id)
        => OkAsync<WebsiteProjectResponse>(Client.GetAsync($"/api/website/projects/{id}", who.AccessToken));

    [Fact]
    public async Task A_company_projects_picture_goes_into_a_website_projects_gallery_and_becomes_the_favicon()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var (project, photoId, website) = await WebsiteWithPhotoAsync(superAdmin);

        var (add, result) = await AskAsync(superAdmin, "propose_website_picture", new { step = "add", website_project_id = website.Id, alt = "The house at dusk" });
        result["status"]!.GetValue<string>().ShouldBe("proposed", result.ToJsonString());
        add.PendingAction!.Preview.Changes.ShouldBe([
            new ProtonChange("Picture in the gallery", null, "the project's photo"), new ProtonChange("Copied from", null, project.Title),
            new ProtonChange("Description", null, "The house at dusk")]);
        (await WebsiteProjectAsync(superAdmin, website.Id)).Gallery.ShouldBeEmpty();

        await ConfirmAsync(superAdmin, add);
        var picture = (await WebsiteProjectAsync(superAdmin, website.Id)).Gallery.ShouldHaveSingleItem();
        picture.Alt.ShouldBe("The house at dusk");

        var (favicon, _) = await AskAsync(superAdmin, "propose_website_favicon", new { project_id = project.Id });
        favicon.PendingAction!.Preview.Phrase.ShouldBe(ProposeWebsiteFaviconTool.SetPhrase);
        await ConfirmAsync(superAdmin, favicon);
        var content = await OkAsync<WebsiteContentResponse>(Client.GetAsync("/api/website/content", superAdmin.AccessToken));
        // the website takes a copy, and the project keeps its own photo
        content.FaviconFileId.ShouldNotBeNull().ShouldNotBe(photoId);

        // a website admin who can't see the company project can't copy from it
        var websiteAdmin = await GrantedAsync(superAdmin, RoleCodes.Admin, DomainCodes.Website, PermissionCodes.ProtonUse);
        (await StatusAsync(websiteAdmin, "propose_website_favicon", new { project_id = project.Id })).ShouldBe("not_found");
    }

    [Fact]
    public async Task A_website_projects_concept_point_main_picture_text_and_link_are_read_and_changed()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var (project, _, website) = await WebsiteWithPhotoAsync(superAdmin);

        var (change, _) = await AskAsync(superAdmin, "propose_website_project", new
        {
            step = "update", website_project_id = website.Id, concept_description = "Every room faces the cedars.", hero_alt = "The house from the valley",
            latitude = 33.9m, longitude = 35.5m, unlink = true,
        });
        change.PendingAction!.Preview.Changes.ShouldBe([
            new ProtonChange("Concept", "none", "Every room faces the cedars."), new ProtonChange("Map point", website.Latitude is { } lat ? FormattableString.Invariant($"{lat}, {website.Longitude}") : "none", "33.9, 35.5"),
            new ProtonChange("Main picture's description", "none", "The house from the valley"), new ProtonChange("Linked to", project.Title, "none: its own status and year")],
            ignoreOrder: true);
        await ConfirmAsync(superAdmin, change);

        var changed = await WebsiteProjectAsync(superAdmin, website.Id);
        (changed.ConceptDescription, changed.HeroAlt, changed.Latitude, changed.Longitude, changed.LinkedProject).ShouldBe(
            ("Every room faces the cedars.", "The house from the valley", 33.9m, 35.5m, null));

        var (link, _) = await AskAsync(superAdmin, "propose_website_project", new { step = "update", website_project_id = website.Id, linked_project_id = project.Id });
        link.PendingAction!.Preview.Changes.ShouldBe([new ProtonChange("Linked to", "none", project.Title)]);
        await ConfirmAsync(superAdmin, link);

        var row = (await ReadAsync(superAdmin, "get_website_projects", new { website_project_id = website.Id }))["projects"]!.AsArray().Single()!;
        (row["slug"]!.GetValue<string>(), row["linked_project_id"]!.GetValue<long>()).ShouldBe((website.Slug, project.Id));
        row["text"]!["concept"]!.GetValue<string>().ShouldBe("Every room faces the cedars.");
        row["text"]!["main_picture_alt"]!.GetValue<string>().ShouldBe("The house from the valley");
        row["text"]!["latitude"]!.GetValue<decimal>().ShouldBe(33.9m);
    }

    [Fact]
    public async Task The_websites_offices_carry_their_map_point_and_its_analytics_their_days()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var phone = $"+961 1 {Random.Shared.Next(100_000, 999_999)}";
        var (office, _) = await AskAsync(superAdmin, "propose_website_location",
            new { step = "add", city = "Beirut", country = "Lebanon", address = "Gemmayze", phone, latitude = 33.895m, longitude = 35.515m });
        office.PendingAction!.Preview.Changes.ShouldContain(new ProtonChange("Map point", null, "33.895, 35.515"));
        await ConfirmAsync(superAdmin, office);
        var row = (await ReadAsync(superAdmin, "get_website_content", new { }))["locations"]!.AsArray().Single(l => l!["phone"]!.GetValue<string>() == phone)!;
        (row["latitude"]!.GetValue<decimal>(), row["longitude"]!.GetValue<decimal>()).ShouldBe((33.895m, 35.515m));

        _api.Analytics.Report = FakeGoogleAnalytics.NothingRecorded with
        {
            Totals = new AnalyticsCounts(40, 30, 50, 20, 150, 2400, 900, 6),
            Days = [new AnalyticsDayCounts(new DateOnly(2026, 10, 2), 5, 6, 9)],
        };
        var report = await ReadAsync(superAdmin, "get_website_analytics", new { period = "custom", from = "2026-10-01", to = "2026-10-07", by_day = true });
        var days = report["days"]!.AsArray();
        days.Count.ShouldBe(7);
        days.Single(d => d!["date"]!.GetValue<string>() == "2026-10-02")!["views"]!.GetValue<long>().ShouldBe(9);
        (await ReadAsync(superAdmin, "get_website_analytics", new { period = "custom", from = "2026-10-01", to = "2026-10-07" }))["days"].ShouldBeNull();
    }

    // ---- Social media: how a lead or an enquiry was handled, campaigns, the library, drafts and ads ----

    private async Task<(SocialLead Lead, WebsiteEnquiry Enquiry)> ContactsAsync()
    {
        using var scope = _api.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IdIndetailsDbContext>();
        var key = Guid.NewGuid().ToString("N");
        var lead = new SocialLead
        {
            ExternalId = key, FormId = "form-1", FormName = "Villa enquiries", FullName = Unique("Rania"), Phone = "+961 3 000000", Email = $"{key[..8]}@example.com",
            SentAt = DateTime.UtcNow, ReceivedAt = DateTime.UtcNow, Status = SocialLeadStatus.New,
        };
        var enquiry = new WebsiteEnquiry
        {
            Name = Unique("Karim"), Email = $"{key[8..16]}@example.com", Message = "We would like a house above Batroun.", ReceivedAt = DateTime.UtcNow,
            Status = SocialLeadStatus.New,
        };
        db.SocialLeads.Add(lead);
        db.WebsiteEnquiries.Add(enquiry);
        await db.SaveChangesAsync();
        return (lead, enquiry);
    }

    [Fact]
    public async Task A_lead_and_an_enquiry_are_marked_handled_through_cards_each_by_those_who_may_see_its_list()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var (lead, enquiry) = await ContactsAsync();
        var client = await new ProjectTestSteps(_steps).CreateClientAsync(superAdmin.AccessToken, DomainCodes.Design);

        (await ReadAsync(superAdmin, "get_social_lead", new { id = lead.Id }))["name"]!.GetValue<string>().ShouldBe(lead.FullName);
        (await ReadAsync(superAdmin, "get_social_enquiry", new { id = enquiry.Id }))["message"]!.GetValue<string>().ShouldBe(enquiry.Message);

        var (became, _) = await AskAsync(superAdmin, "propose_social_contact_status",
            new { kind = "lead", id = lead.Id, status = "became_client", client_id = client.Id, note = "Met on site." });
        became.PendingAction!.Preview.Changes.ShouldBe([
            new ProtonChange("Status", "new", "became client"), new ProtonChange("Client", "none", client.Name), new ProtonChange("Note", "none", "Met on site.")]);
        (await OkAsync<SocialLeadResponse>(Client.GetAsync($"/api/social/leads/{lead.Id}", superAdmin.AccessToken))).Status.ShouldBe(SocialLeadStatus.New);
        await ConfirmAsync(superAdmin, became);
        var marked = await OkAsync<SocialLeadResponse>(Client.GetAsync($"/api/social/leads/{lead.Id}", superAdmin.AccessToken));
        (marked.Status, marked.ClientId, marked.Note).ShouldBe((SocialLeadStatus.BecameClient, (long?)client.Id, "Met on site."));

        // the area's admin holds the enquiries by default, never the leads
        var socialAdmin = await GrantedAsync(superAdmin, RoleCodes.Admin, DomainCodes.Social);
        var (contacted, _) = await AskAsync(socialAdmin, "propose_social_contact_status", new { kind = "enquiry", id = enquiry.Id, status = "contacted" });
        contacted.PendingAction!.Preview.Changes.ShouldBe([new ProtonChange("Status", "new", "contacted")]);
        await ConfirmAsync(socialAdmin, contacted);
        (await OkAsync<SocialEnquiryResponse>(Client.GetAsync($"/api/social/enquiries/{enquiry.Id}", superAdmin.AccessToken))).Status.ShouldBe(SocialLeadStatus.Contacted);
        (await StatusAsync(socialAdmin, "propose_social_contact_status", new { kind = "lead", id = lead.Id, status = "contacted" })).ShouldBe("forbidden");
        (await StatusAsync(socialAdmin, "get_social_lead", new { id = lead.Id }, "Tell me about it.")).ShouldBe("forbidden");

        // a card goes stale when someone marks the enquiry on the page meanwhile
        var (stale, _) = await AskAsync(socialAdmin, "propose_social_contact_status", new { kind = "enquiry", id = enquiry.Id, note = "Sent the brochure." });
        (await Client.PatchJsonAsync($"/api/social/enquiries/{enquiry.Id}", new { status = "not_interested" }, superAdmin.AccessToken)).IsSuccessStatusCode.ShouldBeTrue();
        await (await TryConfirmAsync(socialAdmin, stale)).ShouldFailWithAsync(422, ErrorCodes.ProtonActionStale);
    }

    private async Task<long> FacebookAccountAsync(AuthResponse superAdmin)
    {
        var connection = await OkAsync<SocialConnectionResponse>(Client.PostEmptyAsync("/api/social/connection/check", superAdmin.AccessToken));
        return connection.Accounts.Single(a => a is { Platform: SocialPlatform.Facebook, Status: SocialAccountStatus.Ok }).Id;
    }

    [Fact]
    public async Task A_campaign_its_posts_and_the_library_are_kept_in_order_through_cards_and_a_draft_is_the_only_post_deleted()
    {
        var social = new SocialTestSteps(_api, _steps);
        var (superAdmin, staff) = await social.PeopleAsync();
        var account = await FacebookAccountAsync(superAdmin);
        var campaign = await OkAsync<SocialCampaignResponse>(Client.PostJsonAsync("/api/social/campaigns", new { name = Unique("Spring villas") }, staff.AccessToken));
        var draft = await OkAsync<SocialPostResponse>(Client.PostJsonAsync("/api/social/posts", new
        {
            caption = "A courtyard full of light.", media = Array.Empty<object>(), targets = new object[] { new { accountId = account, placement = "feed" } },
        }, staff.AccessToken));

        var (rename, _) = await AskAsync(staff, "propose_social_campaign_change", new { step = "update", campaign_id = campaign.Id, name = "Summer villas", brief = "Houses with courtyards." });
        rename.PendingAction!.Preview.Changes.ShouldBe([new ProtonChange("Name", campaign.Name, "Summer villas"), new ProtonChange("Brief", "none", "Houses with courtyards.")]);
        await ConfirmAsync(staff, rename);
        var renamed = await OkAsync<SocialCampaignResponse>(Client.GetAsync($"/api/social/campaigns/{campaign.Id}", staff.AccessToken));
        (renamed.Name, renamed.Brief).ShouldBe(("Summer villas", "Houses with courtyards."));

        var (join, _) = await AskAsync(staff, "propose_social_campaign_change", new { step = "set_post_campaign", post_id = draft.Id, campaign_id = campaign.Id });
        join.PendingAction!.Preview.Changes.ShouldContain(new ProtonChange("Campaign", "none", "Summer villas"));
        await ConfirmAsync(staff, join);
        (await OkAsync<SocialPostResponse>(Client.GetAsync($"/api/social/posts/{draft.Id}", staff.AccessToken))).Campaign!.Id.ShouldBe(campaign.Id);

        var picture = await social.PictureAsync(staff, "courtyard.jpg");
        var (credit, _) = await AskAsync(staff, "propose_social_library_item", new { id = picture.Id, credit = "Studio Nour", note = "Taken at dusk." });
        credit.PendingAction!.Preview.Changes.ShouldBe([new ProtonChange("Note", "none", "Taken at dusk."), new ProtonChange("Credit", "none", "Studio Nour")]);
        await ConfirmAsync(staff, credit);
        var item = (await OkAsync<SocialAssetDetailResponse>(Client.GetAsync($"/api/social/assets/{picture.Id}", staff.AccessToken))).Asset;
        (item.Note, item.Credit).ShouldBe(("Taken at dusk.", "Studio Nour"));

        // deleting: a library item, the campaign (its post stays) and the draft, each named on its card
        var (dropItem, _) = await AskAsync(staff, "propose_delete_social_item", new { kind = "library_item", id = picture.Id });
        (dropItem.PendingAction!.Preview.Irreversible, dropItem.PendingAction.Preview.Phrase).ShouldBe((true, item.Name));
        await ConfirmAsync(staff, dropItem);
        (await Client.GetAsync($"/api/social/assets/{picture.Id}", staff.AccessToken)).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        var (dropCampaign, _) = await AskAsync(staff, "propose_delete_social_item", new { kind = "campaign", id = campaign.Id });
        dropCampaign.PendingAction!.Preview.Changes.ShouldContain(new ProtonChange("Its posts", null, "1 kept, in no campaign"));
        await ConfirmAsync(staff, dropCampaign);
        (await OkAsync<SocialPostResponse>(Client.GetAsync($"/api/social/posts/{draft.Id}", staff.AccessToken))).Campaign.ShouldBeNull();

        var (dropDraft, _) = await AskAsync(staff, "propose_delete_social_item", new { kind = "post", id = draft.Id });
        await ConfirmAsync(staff, dropDraft);
        (await Client.GetAsync($"/api/social/posts/{draft.Id}", staff.AccessToken)).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        // a post past its draft is never deleted through a card
        var sent = await OkAsync<SocialPostResponse>(Client.PostJsonAsync("/api/social/posts", new
        {
            caption = "Out already.", media = Array.Empty<object>(), targets = new object[] { new { accountId = account, placement = "feed" } },
        }, staff.AccessToken));
        await OkAsync<SocialPostResponse>(Client.PostJsonAsync($"/api/social/posts/{sent.Id}/submit", new { }, staff.AccessToken));
        (await StatusAsync(staff, "propose_delete_social_item", new { kind = "post", id = sent.Id })).ShouldBe("invalid");
    }

    [Fact]
    public async Task Media_is_made_with_Higgsfield_through_a_card_that_names_its_price_and_shows_the_month()
    {
        var social = new SocialTestSteps(_api, _steps);
        var (superAdmin, staff) = await social.PeopleAsync();
        var lobby = await social.PictureAsync(staff, "lobby.jpg");
        var facade = await social.PictureAsync(staff, "facade.jpg");

        var (make, _) = await AskAsync(staff, "propose_social_media_make", new { kind = "relight", picture_id = lobby.Id, preset = "golden_hour", note = "The pool lights on." });
        var card = make.PendingAction!.Preview;
        (card.Confirm, card.Phrase).ShouldBe((ProtonConfirm.Typed, "0.05 USD"));
        card.Changes.Take(4).ShouldBe([
            new ProtonChange("Make", null, "Another light, golden hour"),
            new ProtonChange("From", null, lobby.Name),
            new ProtonChange("Note", null, "The pool lights on."),
            new ProtonChange("Costs about", null, "0.05 USD")]);
        card.Changes.Last().Label.ShouldBe("This month");
        // nothing is asked for until the card is confirmed
        (await JobsAsync(staff)).ShouldNotContain(j => j.Source.Id == lobby.Id);

        await ConfirmAsync(staff, make);
        var job = (await JobsAsync(staff)).Single(j => j.Source.Id == lobby.Id);
        (job.Kind, job.Preset, job.Note, job.Status, job.ByProton, job.RequestedBy.Id)
            .ShouldBe((SocialGenerationKind.Relight, "golden_hour", "The pool lights on.", SocialGenerationStatus.Queued, true, staff.User.Id));

        // a transition names the picture it ends on, and a video is 5 seconds unless asked otherwise
        var (move, _) = await AskAsync(staff, "propose_social_media_make", new { kind = "transition", picture_id = lobby.Id, end_picture_id = facade.Id, preset = "smooth" });
        move.PendingAction!.Preview.Changes[0].After.ShouldBe("A move from one picture to another, smooth, 5 seconds");
        move.PendingAction.Preview.Changes.ShouldContain(new ProtonChange("Ends on", null, facade.Name));
        move.PendingAction.Preview.Phrase.ShouldBe("0.56 USD");

        // what Higgsfield doesn't offer, and what would pass the month's cap, is refused before any card
        (await StatusAsync(staff, "propose_social_media_make", new { kind = "relight", picture_id = lobby.Id, preset = "sunrise" })).ShouldBe("invalid");
        (await StatusAsync(staff, "propose_social_media_make", new { kind = "transition", picture_id = lobby.Id, preset = "smooth" })).ShouldBe("invalid");
        _api.Higgsfield.UsdPerPicture = 60m;
        (await StatusAsync(staff, "propose_social_media_make", new { kind = "stage", picture_id = lobby.Id, preset = "classic" })).ShouldBe("invalid");

        // making with no card works only inside a plan run given money for media
        (await StatusAsync(staff, "make_social_media", new { kind = "relight", picture_id = lobby.Id, preset = "dusk" })).ShouldBe("invalid");
        _api.Higgsfield.UsdPerPicture = 0.05m;

        // a prompt the user or Proton writes is shown on the card in full
        var (own, _) = await AskAsync(staff, "propose_social_media_make", new { kind = "relight", picture_id = facade.Id, preset = "own", prompt = "Moonlight, the facade lit from below." });
        own.PendingAction!.Preview.Changes[0].After.ShouldBe("Another light, own prompt");
        own.PendingAction.Preview.Changes.ShouldContain(new ProtonChange("Prompt", null, "Moonlight, the facade lit from below."));
        await ConfirmAsync(staff, own);
        (await JobsAsync(staff)).Single(j => j.Source.Id == facade.Id && j.Kind == SocialGenerationKind.Relight).Prompt.ShouldBe("Moonlight, the facade lit from below.");

        // or one someone saved, named on the card; the library lists them
        var name = $"Blue facade {Guid.NewGuid():N}"[..30];
        var saved = await OkAsync<SocialPromptResponse>(Client.PostJsonAsync("/api/social/prompts", new { kind = "relight", name, text = "Blue hour, every window lit." }, staff.AccessToken));
        var library = await ReadAsync(staff, "get_social_library", new { });
        library["saved_prompts"]!.AsArray().ShouldContain(p => p!["id"]!.GetValue<long>() == saved.Id && p["text"]!.GetValue<string>() == "Blue hour, every window lit.");
        var (fromSaved, _) = await AskAsync(staff, "propose_social_media_make", new { kind = "relight", picture_id = facade.Id, preset = "own", saved_prompt_id = saved.Id });
        fromSaved.PendingAction!.Preview.Changes.ShouldContain(new ProtonChange($"Prompt (saved: {name})", null, "Blue hour, every window lit."));
        // a saved prompt is for its own recipe, and comes alone
        (await StatusAsync(staff, "propose_social_media_make", new { kind = "stage", picture_id = facade.Id, preset = "own", saved_prompt_id = saved.Id })).ShouldBe("invalid");
        (await StatusAsync(staff, "propose_social_media_make", new { kind = "relight", picture_id = facade.Id, preset = "own", saved_prompt_id = saved.Id, prompt = "Also this." })).ShouldBe("invalid");
        (await StatusAsync(staff, "propose_social_media_make", new { kind = "relight", picture_id = facade.Id, preset = "own" })).ShouldBe("invalid");

        // only someone who makes media may ask
        var viewer = await GrantedAsync(superAdmin, RoleCodes.Admin, DomainCodes.Design, PermissionCodes.SocialView);
        (await StatusAsync(viewer, "propose_social_media_make", new { kind = "relight", picture_id = lobby.Id, preset = "dusk" })).ShouldBe("forbidden");
    }

    [Fact]
    public async Task Higgsfield_s_spending_is_read_and_its_cap_set_on_a_typed_card_only_by_those_who_hold_it()
    {
        var social = new SocialTestSteps(_api, _steps);
        var (superAdmin, staff) = await social.PeopleAsync();
        const string budget = "/api/social/generations/budget";
        try
        {
            var read = await ReadAsync(superAdmin, "get_higgsfield_budget", new { });
            read["cap_usd"]!.GetValue<decimal>().ShouldBe(50m);
            read["months"]!.AsArray().Count.ShouldBe(12);
            read["by_who"]!.AsArray().Select(w => w!["name"]!.GetValue<string>()).ShouldBe(["by_hand", "proton", "plan_run"]);
            (await StatusAsync(staff, "get_higgsfield_budget", new { }, "What has Higgsfield cost?")).ShouldBe("forbidden");

            // only an amount the user gave
            var (untyped, _) = await AskAsync(superAdmin, "propose_higgsfield_cap", new { amount_usd = 40m }, "Lower Higgsfield's cap");
            untyped.PendingAction.ShouldBeNull();

            var (card, _) = await AskAsync(superAdmin, "propose_higgsfield_cap", new { amount_usd = 40m, note = "A quiet month" }, "Set Higgsfield's cap to 40 dollars");
            var preview = card.PendingAction!.Preview;
            (preview.Confirm, preview.Phrase).ShouldBe((ProtonConfirm.Typed, "40"));
            preview.Changes[0].Label.ShouldStartWith("Monthly cap from");
            preview.Changes[0].After!.ShouldContain("40");
            preview.Changes.ShouldContain(new ProtonChange("Note", null, "A quiet month"));
            // nothing changes until the card is confirmed
            (await OkAsync<HiggsfieldBudgetResponse>(Client.GetAsync(budget, superAdmin.AccessToken))).CapUsd.ShouldBe(50m);

            await ConfirmAsync(superAdmin, card);
            var set = await OkAsync<HiggsfieldBudgetResponse>(Client.GetAsync(budget, superAdmin.AccessToken));
            (set.CapUsd, set.Cap!.Note).ShouldBe((40m, "A quiet month"));

            // the library's own figures read the new cap
            (await ReadAsync(staff, "get_social_library", new { }))["higgsfield_month"]!["cap"]!.GetValue<decimal>().ShouldBe(40m);
            (await StatusAsync(staff, "propose_higgsfield_cap", new { amount_usd = 60m }, "Set the cap to 60 dollars")).ShouldBe("forbidden");
        }
        finally
        {
            // the class's other tests count on the configured cap
            var reset = await Client.PostJsonAsync($"{budget}/caps", new { amountUsd = 50m }, superAdmin.AccessToken);
            reset.IsSuccessStatusCode.ShouldBeTrue(await reset.Content.ReadAsStringAsync());
        }
    }

    [Fact]
    public async Task A_library_video_is_looked_at_beside_pictures_and_one_that_cant_be_read_is_said_so()
    {
        var social = new SocialTestSteps(_api, _steps);
        var (superAdmin, staff) = await social.PeopleAsync();
        var picture = await social.PictureAsync(staff, "terrace.jpg");
        var video = await NotAVideoAsync(staff);
        var original = await OkAsync<CompanySettingsResponse>(Client.GetAsync("/api/company/settings", superAdmin.AccessToken));
        await OkAsync<CompanySettingsResponse>(Client.PutJsonAsync("/api/company/proton-files", new { enabled = true }, superAdmin.AccessToken));
        try
        {
            var seen = await ReadAsync(staff, "look_at_social_pictures", new { library_ids = new[] { picture.Id, video } });
            seen["pictures"]!.AsArray().Select(p => p!.GetValue<string>()).ShouldBe([$"Library picture {picture.Id}: {picture.Name}"]);
            // its few bytes aren't a video, or reading videos isn't set up here: said, while the picture is still seen
            seen["not_read"]!.AsArray().Single()!.GetValue<string>().ShouldStartWith($"Video {video}: ");
        }
        finally
        {
            await Client.PutJsonAsync("/api/company/proton-files", new { enabled = original.ProtonReadsFiles }, superAdmin.AccessToken);
        }
    }

    private async Task<IReadOnlyList<SocialGenerationResponse>> JobsAsync(AuthResponse who)
        => (await OkAsync<SocialGenerationsResponse>(Client.GetAsync("/api/social/generations", who.AccessToken))).Items;

    /// <summary>A ready library video whose working copy is a few bytes that aren't one, as <c>SocialVideoTests</c> puts them.</summary>
    private async Task<long> NotAVideoAsync(AuthResponse who)
    {
        await using var db = _api.Database.CreateContext();
        var asset = new SocialAsset
        {
            Kind = SocialAssetKind.Video,
            Status = SocialAssetStatus.Ready,
            Source = SocialAssetSource.Upload,
            Name = "Walkthrough",
            ContentType = "video/mp4",
            OriginalBytes = 64,
            StoredBytes = 64,
            Width = 1080,
            Height = 1920,
            DurationMs = 5000,
            WorkingContentType = SocialMediaRules.VideoContentType,
            UploadedById = who.User.Id,
            CreatedAt = DateTime.UtcNow,
        };
        db.SocialAssets.Add(asset);
        await db.SaveChangesAsync();
        asset.WorkingKey = SocialMediaRules.WorkingKey(asset.Id, "mp4");
        await db.SaveChangesAsync();
        await using var scope = _api.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IContentStore>()
            .PutAsync(asset.WorkingKey, new MemoryStream(Encoding.UTF8.GetBytes("Not really a video.")), SocialMediaRules.VideoContentType);
        return asset.Id;
    }

    [Fact]
    public async Task An_ad_is_paused_resumed_and_stopped_through_strong_cards_that_show_its_budget_and_spend()
    {
        var social = new SocialTestSteps(_api, _steps);
        var (superAdmin, staff) = await social.PeopleAsync();
        var account = await FacebookAccountAsync(superAdmin);
        await OkAsync<SocialAdCapsResponse>(Client.PutJsonAsync("/api/social/ads/caps", new { perBoost = (decimal?)null, perMonth = (decimal?)null }, superAdmin.AccessToken));
        var picture = await social.PictureAsync(staff, "villa.jpg");
        var draft = await OkAsync<SocialPostResponse>(Client.PostJsonAsync("/api/social/posts", new
        {
            caption = "A villa above the sea.", media = new object[] { new { assetId = picture.Id } }, targets = new object[] { new { accountId = account, placement = "feed" } },
        }, staff.AccessToken));
        await OkAsync<SocialPostResponse>(Client.PostEmptyAsync($"/api/social/posts/{draft.Id}/publish", superAdmin.AccessToken));
        await social.PublishDueAsync();
        var post = await OkAsync<SocialPostResponse>(Client.GetAsync($"/api/social/posts/{draft.Id}", staff.AccessToken));
        var boost = await OkAsync<SocialAdResponse>(Client.PostJsonAsync("/api/social/ads/boosts", new
        {
            targetId = post.Targets.Single().Id, goal = "seen", dailyBudget = 10m, days = 5,
            audience = new { places = new object[] { new { key = "LB", name = "Lebanon", kind = "country" } }, ageMin = 25, ageMax = 55, interests = Array.Empty<object>(), facebook = true, instagram = true },
        }, superAdmin.AccessToken));
        var id = boost.Campaign.Id;

        var ad = await ReadAsync(superAdmin, "get_social_ad", new { id });
        ad["can"]!.AsArray().Select(c => c!.GetValue<string>()).ShouldContain("pause");
        ad["daily_budget"]!.GetValue<decimal>().ShouldBe(10m);

        var (pause, _) = await AskAsync(superAdmin, "propose_social_ad_step", new { step = "pause", id });
        var card = pause.PendingAction!.Preview;
        (card.Phrase, card.Irreversible).ShouldBe((boost.Campaign.Name, false));
        card.Changes.ShouldContain(c => c.Label == "Budget" && c.After.StartsWith("10"));
        card.Changes.ShouldContain(c => c.Label == "Spent so far");
        await ConfirmAsync(superAdmin, pause);
        (await OkAsync<SocialAdResponse>(Client.GetAsync($"/api/social/ads/{id}", superAdmin.AccessToken))).Campaign.Status.ShouldBe(SocialAdStatus.Paused);

        // a paused ad isn't paused again, and resumes through its own card
        (await StatusAsync(superAdmin, "propose_social_ad_step", new { step = "pause", id })).ShouldBe("invalid");
        var (resume, _) = await AskAsync(superAdmin, "propose_social_ad_step", new { step = "resume", id });
        await ConfirmAsync(superAdmin, resume);
        var (stop, _) = await AskAsync(superAdmin, "propose_social_ad_step", new { step = "stop", id });
        stop.PendingAction!.Preview.Irreversible.ShouldBeTrue();
        await ConfirmAsync(superAdmin, stop);
        (await OkAsync<SocialAdResponse>(Client.GetAsync($"/api/social/ads/{id}", superAdmin.AccessToken))).Campaign.Status.ShouldBe(SocialAdStatus.Stopped);

        // the area's admin neither reads nor moves an ad: ads are the super admins'
        (await StatusAsync(staff, "get_social_ad", new { id }, "Tell me about it.")).ShouldBe("forbidden");
        (await StatusAsync(staff, "propose_social_ad_step", new { step = "resume", id })).ShouldBe("forbidden");
    }

    [Fact]
    public async Task A_plan_run_is_read_only_by_those_who_may_plan_with_proton()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var social = await GrantedAsync(superAdmin, RoleCodes.Admin, DomainCodes.Social);
        (await StatusAsync(social, "get_social_plan_run", new { }, "Tell me about it.")).ShouldBe("forbidden");
        (await StatusAsync(superAdmin, "get_social_plan_run", new { id = long.MaxValue }, "Tell me about it.")).ShouldBe("not_found");
    }

    [Fact]
    public async Task A_posts_figures_and_what_the_platforms_give_are_read_by_those_who_see_social_medias_figures()
    {
        var social = new SocialTestSteps(_api, _steps);
        var (superAdmin, staff) = await social.PeopleAsync();
        var account = await FacebookAccountAsync(superAdmin);
        var draft = await OkAsync<SocialPostResponse>(Client.PostJsonAsync("/api/social/posts", new
        {
            caption = "Not out yet.", media = Array.Empty<object>(), targets = new object[] { new { accountId = account, placement = "feed" } },
        }, staff.AccessToken));

        var figures = await ReadAsync(staff, "get_social_post_figures", new { post_id = draft.Id });
        (figures["post_id"]!.GetValue<long>(), figures["places"]!.AsArray().Count).ShouldBe((draft.Id, 0));
        (await ReadAsync(staff, "get_social_metric_checks", new { }))["configured"]!.GetValue<bool>().ShouldBeTrue();

        var designAdmin = await GrantedAsync(superAdmin, RoleCodes.Admin, DomainCodes.Design);
        (await StatusAsync(designAdmin, "get_social_metric_checks", new { }, "Tell me about it.")).ShouldBe("forbidden");
        (await StatusAsync(designAdmin, "get_social_post_figures", new { post_id = draft.Id }, "Tell me about it.")).ShouldBe("forbidden");
    }
}
