using System.Text.Json.Nodes;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Data;
using ID_Indetails.api.DTO.Response.Auth;
using ID_Indetails.api.DTO.Response.Proton;
using ID_Indetails.api.DTO.Response.Talent;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Models;
using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Proton.Ui;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace ID_Indetails.IntegrationTests.Api;

/// <summary>
/// Proton opens the Website, Talent and Lead Search records and windows (16 December 2026): each found by name and
/// opened by id, read through its own page's service first, and refused to someone without the area. Opening never
/// starts a search or changes anything. Every test class shares one database, so each test follows its own rows.
/// </summary>
public class ProtonOpensServicesTests : IClassFixture<ProtonServicesApiFactory>
{
    private readonly ProtonServicesApiFactory _api;
    private readonly AuthTestSteps _steps;

    public ProtonOpensServicesTests(ProtonServicesApiFactory api)
    {
        _api = api;
        _steps = new AuthTestSteps(api);
        ((MemoryCache)api.Services.GetRequiredService<IMemoryCache>()).Clear();
    }

    private HttpClient Client => _steps.Client;

    private static string Unique(string text) => $"{text} {Guid.NewGuid().ToString("N")[..6]}";

    private async Task<T> OkAsync<T>(Task<HttpResponseMessage> call)
    {
        var response = await call;
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync());
        return await response.ReadAsync<T>();
    }

    private async Task<(ProtonUiCommand? Opened, JsonNode Result)> CallAsync(AuthResponse who, string tool, object input)
    {
        _api.Anthropic.Reset();
        _api.Anthropic.Reply(FakeAnthropic.ToolUse(tool, input), FakeAnthropic.Text("Done."));
        var response = await Client.PostJsonAsync("/api/proton/messages", new { text = "Open it" }, who.AccessToken);
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync());
        var reply = await response.ReadAsync<ProtonReplyResponse>();
        return (reply.UiCommands.SingleOrDefault(), JsonNode.Parse(_api.Anthropic.ToolResults(1).Single()["content"]!.GetValue<string>())!);
    }

    private static string Status(JsonNode result) => result["status"]!.GetValue<string>();

    private async Task<AuthResponse> OutsiderAsync(AuthResponse superAdmin)
    {
        var (_, _, person) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Admin, DomainCodes.Design);
        return person;
    }

    [Fact]
    public async Task A_website_service_is_found_by_name_and_opened_and_an_outsider_gets_nothing()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var title = Unique("Interior fit-out");
        var content = await OkAsync<ID_Indetails.api.DTO.Response.Website.WebsiteContentResponse>(
            Client.PostJsonAsync("/api/website/services", new { title, description = "Fit-out of homes and shops." }, superAdmin.AccessToken));
        var id = content.Services.Single(s => s.Title == title).Id;

        var (_, found) = await CallAsync(superAdmin, "find", new { text = title, types = new[] { "website_service" } });
        found["data"]!["matches"]!.AsArray().Single()!["id"]!.GetValue<long>().ShouldBe(id);

        var (opened, result) = await CallAsync(superAdmin, "open_record", new { type = "website_service", id });
        Status(result).ShouldBe("ok", result.ToJsonString());
        opened.ShouldBe(new ProtonUiCommand(ProtonUiCommandType.OpenRecord, title, id, DomainCodes.Website, Kind: ProtonRefType.WebsiteService));

        var (none, refused) = await CallAsync(await OutsiderAsync(superAdmin), "open_record", new { type = "website_service", id });
        none.ShouldBeNull();
        Status(refused).ShouldNotBe("ok");

        var (missing, _) = await CallAsync(superAdmin, "open_record", new { type = "website_service", id = long.MaxValue });
        missing.ShouldBeNull();
    }

    [Fact]
    public async Task A_website_link_and_the_new_service_window_open_and_change_nothing()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var label = Unique("Instagram");
        var content = await OkAsync<ID_Indetails.api.DTO.Response.Website.WebsiteContentResponse>(
            Client.PostJsonAsync("/api/website/social-links", new { label, url = "https://instagram.com/idindetails" }, superAdmin.AccessToken));
        var id = content.SocialLinks.Single(l => l.Label == label).Id;

        var (opened, _) = await CallAsync(superAdmin, "open_record", new { type = "website_social_link", id });
        (opened!.Type, opened.Kind, opened.Id, opened.Label).ShouldBe((ProtonUiCommandType.OpenRecord, ProtonRefType.WebsiteSocialLink, id, label));

        var before = (await OkAsync<ID_Indetails.api.DTO.Response.Website.WebsiteContentResponse>(Client.GetAsync("/api/website/content", superAdmin.AccessToken))).Services.Count;
        (await CallAsync(superAdmin, "open_surface", new { surface = "new_website_service" })).Opened!.Surface.ShouldBe(ProtonSurface.NewWebsiteService);
        (await OkAsync<ID_Indetails.api.DTO.Response.Website.WebsiteContentResponse>(Client.GetAsync("/api/website/content", superAdmin.AccessToken))).Services.Count.ShouldBe(before);
    }

    [Fact]
    public async Task A_job_opening_is_found_and_opened_and_its_edit_form_opens_on_it_for_talent_staff_only()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var title = Unique("Site architect");
        var job = await OkAsync<JobPositionResponse>(Client.PostJsonAsync("/api/talent/jobs", new
        {
            title, city = "Beirut", country = "LB", workplace = "hybrid", contractType = "full_time",
            description = "Designs villas from the first sketch to the construction drawings, with the site team.",
            payShown = false, portfolio = "optional", requirements = Array.Empty<object>(),
        }, superAdmin.AccessToken));
        var id = job.Summary.Id;

        var (_, found) = await CallAsync(superAdmin, "find", new { text = title, types = new[] { "talent_job" } });
        found["data"]!["matches"]!.AsArray().Single()!["id"]!.GetValue<long>().ShouldBe(id);

        var (opened, _) = await CallAsync(superAdmin, "open_record", new { type = "talent_job", id });
        opened.ShouldBe(new ProtonUiCommand(ProtonUiCommandType.OpenRecord, title, id, DomainCodes.Talent, Kind: ProtonRefType.TalentJob));

        (await CallAsync(superAdmin, "open_surface", new { surface = "edit_talent_job", id })).Opened!.Surface.ShouldBe(ProtonSurface.EditTalentJob);
        (await CallAsync(superAdmin, "open_surface", new { surface = "new_talent_job" })).Opened!.Surface.ShouldBe(ProtonSurface.NewTalentJob);

        var outsider = await OutsiderAsync(superAdmin);
        (await CallAsync(outsider, "open_record", new { type = "talent_job", id })).Opened.ShouldBeNull();
        (await CallAsync(outsider, "open_surface", new { surface = "edit_talent_job", id })).Opened.ShouldBeNull();

        // the job stays a draft: opening publishes nothing
        (await OkAsync<JobPositionResponse>(Client.GetAsync($"/api/talent/jobs/{id}", superAdmin.AccessToken))).Summary.Status.ShouldBe(JobPositionStatus.Draft);
    }

    [Fact]
    public async Task Talent_staff_find_an_applicant_by_name_and_open_the_application_and_its_cv_and_others_get_nothing()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var (_, _, recruiter) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Admin, DomainCodes.Talent);
        var grant = await Client.PutJsonAsync($"/api/users/{recruiter.User.Id}/permissions",
            new { changes = new[] { new { code = PermissionCodes.ProtonUse, action = "grant", reason = "Integration test" } } }, superAdmin.AccessToken);
        grant.IsSuccessStatusCode.ShouldBeTrue(await grant.Content.ReadAsStringAsync());

        var name = Unique("Sara Khoury");
        long id;
        using (var scope = _api.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<IdIndetailsDbContext>();
            var applicant = new Applicant { Name = name, Email = $"{Guid.NewGuid():N}@example.com", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow };
            applicant.Applications.Add(new JobApplication
            {
                CvKey = $"cv/{Guid.NewGuid():N}", CvName = "cv.pdf", CvType = "application/pdf", CvSize = 10,
                Status = JobApplicationStatus.New, SubmittedAt = DateTime.UtcNow,
            });
            db.Applicants.Add(applicant);
            await db.SaveChangesAsync();
            id = applicant.Applications.Single().Id;
        }

        var (_, found) = await CallAsync(recruiter, "find", new { text = name, types = new[] { "talent_application" } });
        found["data"]!["matches"]!.AsArray().Single()!["id"]!.GetValue<long>().ShouldBe(id);

        var (opened, _) = await CallAsync(recruiter, "open_record", new { type = "talent_application", id });
        opened.ShouldBe(new ProtonUiCommand(ProtonUiCommandType.OpenRecord, $"{name}, general", id, DomainCodes.Talent, Kind: ProtonRefType.TalentApplication));
        (await CallAsync(recruiter, "open_surface", new { surface = "talent_cv", id })).Opened!.Surface.ShouldBe(ProtonSurface.TalentCv);

        // opening moved no one and emailed no one
        using (var scope = _api.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<IdIndetailsDbContext>();
            var application = db.JobApplications.Single(a => a.Id == id);
            (application.Status, application.NotSelectedEmailedAt).ShouldBe((JobApplicationStatus.New, (DateTime?)null));
        }

        var outsider = await OutsiderAsync(superAdmin);
        (await CallAsync(outsider, "open_record", new { type = "talent_application", id })).Opened.ShouldBeNull();
        (await CallAsync(outsider, "open_surface", new { surface = "talent_cv", id })).Opened.ShouldBeNull();
        (await CallAsync(recruiter, "open_record", new { type = "talent_application", id = long.MaxValue })).Opened.ShouldBeNull();
    }

    [Fact]
    public async Task A_lead_is_found_by_organisation_and_opened_and_the_deeper_look_window_starts_no_search()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var organisation = Unique("Municipality of Byblos");
        long id;
        using (var scope = _api.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<IdIndetailsDbContext>();
            var key = Guid.NewGuid().ToString("N");
            var lead = new Lead
            {
                Url = $"https://example.com/{key}", UrlKey = $"example.com/{key}", UrlHash = (key + key)[..64], Organisation = organisation,
                Market = "LB", Language = "en", Label = LeadLabel.QualifiedExplicit, Score = 80, CheckedAt = DateTime.UtcNow,
                CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
            };
            db.Leads.Add(lead);
            await db.SaveChangesAsync();
            id = lead.Id;
        }

        var (_, found) = await CallAsync(superAdmin, "find", new { text = organisation, types = new[] { "lead_search_lead" } });
        found["data"]!["matches"]!.AsArray().Single()!["id"]!.GetValue<long>().ShouldBe(id);

        var (opened, _) = await CallAsync(superAdmin, "open_record", new { type = "lead_search_lead", id });
        opened.ShouldBe(new ProtonUiCommand(ProtonUiCommandType.OpenRecord, organisation, id, DomainCodes.Leads, Kind: ProtonRefType.LeadSearchLead));

        (await CallAsync(superAdmin, "open_surface", new { surface = "lead_deeper_look", id })).Opened!.Surface.ShouldBe(ProtonSurface.LeadDeeperLook);
        (await CallAsync(superAdmin, "open_surface", new { surface = "start_lead_search" })).Opened!.Surface.ShouldBe(ProtonSurface.StartLeadSearch);
        using (var scope = _api.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<IdIndetailsDbContext>();
            db.LeadSearchRuns.Count(r => r.LeadId == id).ShouldBe(0);
        }

        var outsider = await OutsiderAsync(superAdmin);
        (await CallAsync(outsider, "open_record", new { type = "lead_search_lead", id })).Opened.ShouldBeNull();
        (await CallAsync(superAdmin, "open_record", new { type = "lead_search_lead", id = long.MaxValue })).Opened.ShouldBeNull();
    }

    [Fact]
    public async Task A_search_run_or_objective_that_does_not_exist_opens_nothing()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();

        (await CallAsync(superAdmin, "open_record", new { type = "lead_search_run", id = long.MaxValue })).Opened.ShouldBeNull();
        (await CallAsync(superAdmin, "open_record", new { type = "lead_search_objective", id = long.MaxValue })).Opened.ShouldBeNull();
    }
}
