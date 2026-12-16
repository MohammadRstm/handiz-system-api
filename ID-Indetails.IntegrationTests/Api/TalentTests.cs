using System.Net;
using System.Net.Http.Headers;
using System.Text;
using ID_Indetails.api.Configuration.Options;
using ID_Indetails.api.Constants;
using ID_Indetails.api.DTO.Response.Auth;
using ID_Indetails.api.DTO.Response.Common;
using ID_Indetails.api.DTO.Response.Notifications;
using ID_Indetails.api.DTO.Response.Talent;
using ID_Indetails.api.DTO.Response.Website;
using ID_Indetails.api.Enums;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Shouldly;

namespace ID_Indetails.IntegrationTests.Api;

/// <summary>The Talent area: job openings, the careers page's application form, and reviewing who applied (docs/talent.md).</summary>
public class TalentTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    private const string Public = "/api/public/website";
    private static readonly byte[] Pdf = Encoding.ASCII.GetBytes("%PDF-1.7\n1 0 obj\n<< /Type /Catalog >>\nendobj\n%%EOF\n");

    private readonly AuthTestSteps _steps = new(api);
    private HttpClient Client => _steps.Client;

    private static object Job(string title, bool payShown = true, params (string Text, bool MustHave)[] requirements) => new
    {
        title,
        city = "Beirut",
        country = "LB",
        workplace = "hybrid",
        contractType = "full_time",
        description = "Designs villas and apartments from the first sketch to the construction drawings, with the site team.",
        payMin = 1200,
        payMax = 1800,
        payCurrency = "USD",
        payShown,
        portfolio = "optional",
        requirements = (requirements.Length == 0 ? [("3 years of residential design", true), ("Knows Revit", false)] : requirements)
            .Select(r => new { text = r.Text, mustHave = r.MustHave }),
    };

    private async Task<AuthResponse> TalentStaffAsync()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var (_, _, staff) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Admin, DomainCodes.Talent);
        return staff;
    }

    private async Task<JobPositionResponse> CreateJobAsync(AuthResponse who, string? title = null, bool open = true)
    {
        var created = await Client.PostJsonAsync("/api/talent/jobs", Job(title ?? $"Architect {Guid.NewGuid():N}"), who.AccessToken);
        created.StatusCode.ShouldBe(HttpStatusCode.Created, await created.Content.ReadAsStringAsync());
        var job = await created.ReadAsync<JobPositionResponse>();
        return open ? await (await Client.PostEmptyAsync($"/api/talent/jobs/{job.Summary.Id}/open", who.AccessToken)).ReadAsync<JobPositionResponse>() : job;
    }

    private static string Email() => $"applicant-{Guid.NewGuid():N}@example.com";

    private async Task<HttpResponseMessage> ApplyAsync(
        string? jobSlug, string email, byte[]? cv = null, string fileName = "cv.pdf", params (string Name, string Value)[] fields)
    {
        using var form = new MultipartFormDataContent();
        var given = new Dictionary<string, string>
        {
            ["name"] = "Rima Test",
            ["email"] = email,
            ["consent"] = "true",
            ["privacyNoticeVersion"] = "2026-12",
        };
        if (jobSlug is not null)
        {
            given["job"] = jobSlug;
            given["rightToWork"] = "yes";
        }

        foreach (var (name, value) in fields)
        {
            given[name] = value;
        }

        foreach (var (name, value) in given)
        {
            form.Add(new StringContent(value), name);
        }

        var part = new ByteArrayContent(cv ?? Pdf);
        part.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        form.Add(part, "cv", fileName);
        return await Client.PostAsync($"{Public}/careers/applications", form);
    }

    private async Task<List<JobApplicationResponse>> ApplicationsAsync(AuthResponse who, long? jobId)
    {
        var response = await Client.GetAsync(jobId is null ? "/api/talent/applications" : $"/api/talent/applications?jobId={jobId}", who.AccessToken);
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync());
        return (await response.ReadAsync<JobApplicationsResponse>()).Applications.ToList();
    }

    private Task<HttpResponseMessage> SetStatusAsync(AuthResponse who, long applicationId, string status, bool tell = false)
        => Client.PutJsonAsync($"/api/talent/applications/{applicationId}/status", new { status, tellApplicant = tell }, who.AccessToken);

    [Fact]
    public async Task Talent_staff_are_admins_who_reach_only_talent_and_others_cannot_reach_it()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        await (await Client.PostJsonAsync("/api/invitations",
                new { email = $"talent-{Guid.NewGuid():N}@example.com", role = RoleCodes.Employee, domainCode = DomainCodes.Talent }, superAdmin.AccessToken))
            .ShouldFailWithAsync(403, ErrorCodes.InvitationNotAllowed);
        var (_, _, staff) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Admin, DomainCodes.Talent);
        var me = await (await Client.GetAsync("/api/auth/me", staff.AccessToken)).ReadAsync<CurrentUserResponse>();
        me.VisibleDomains.ShouldBe([DomainCodes.Talent]);
        me.Permissions.ShouldContain(PermissionCodes.TalentView);
        me.Permissions.ShouldContain(PermissionCodes.TalentManage);
        (await Client.GetAsync("/api/talent/jobs", staff.AccessToken)).IsSuccessStatusCode.ShouldBeTrue();
        await (await Client.GetAsync("/api/projects", staff.AccessToken)).ShouldFailWithAsync(403, ErrorCodes.Forbidden);
        // a job's place is chosen from the website's place lists, which they read, but nothing else of the website
        (await Client.GetAsync("/api/website/places/countries", staff.AccessToken)).IsSuccessStatusCode.ShouldBeTrue();
        (await Client.GetAsync("/api/website/places/cities?country=LB&search=be", staff.AccessToken)).IsSuccessStatusCode.ShouldBeTrue();
        (await Client.GetAsync("/api/website/places/cities-elsewhere?country=LB&search=accra", staff.AccessToken)).IsSuccessStatusCode.ShouldBeTrue();
        await (await Client.GetAsync("/api/website/projects", staff.AccessToken)).ShouldFailWithAsync(403, ErrorCodes.Forbidden);

        // a Design admin has no talent permissions: they read and change nothing here
        var (_, _, design) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Admin, DomainCodes.Design);
        var job = await CreateJobAsync(staff);
        await (await Client.GetAsync("/api/talent/jobs", design.AccessToken)).ShouldFailWithAsync(403, ErrorCodes.Forbidden);
        await (await Client.GetAsync("/api/talent/applications", design.AccessToken)).ShouldFailWithAsync(403, ErrorCodes.Forbidden);
        await (await Client.PostEmptyAsync($"/api/talent/jobs/{job.Summary.Id}/close", design.AccessToken)).ShouldFailWithAsync(403, ErrorCodes.Forbidden);
        await (await Client.PostJsonAsync("/api/talent/jobs", Job("Receptionist"), design.AccessToken)).ShouldFailWithAsync(403, ErrorCodes.Forbidden);
    }

    [Fact]
    public async Task A_job_is_a_draft_until_opened_and_the_careers_page_shows_only_what_candidates_should_see()
    {
        var staff = await TalentStaffAsync();
        var title = $"Senior Architect {Guid.NewGuid():N}";
        var draft = await CreateJobAsync(staff, title, open: false);
        draft.Summary.Status.ShouldBe(JobPositionStatus.Draft);
        draft.Summary.OwnerId.ShouldBe(staff.User.Id);
        draft.Summary.Slug.ShouldBe(title.ToLowerInvariant().Replace(' ', '-'));
        draft.Revision.ShouldBe(1);
        var slug = draft.Summary.Slug;

        await (await Client.GetAsync($"{Public}/careers/{slug}")).ShouldFailWithAsync(404, ErrorCodes.NotFound);
        (await (await Client.GetAsync($"{Public}/careers")).ReadAsync<PublicCareers>()).Jobs.ShouldNotContain(j => j.Slug == slug);

        var opened = await (await Client.PostEmptyAsync($"/api/talent/jobs/{draft.Summary.Id}/open", staff.AccessToken)).ReadAsync<JobPositionResponse>();
        opened.Summary.Status.ShouldBe(JobPositionStatus.Open);
        opened.Summary.TakingApplications.ShouldBeTrue();

        var listed = (await (await Client.GetAsync($"{Public}/careers")).ReadAsync<PublicCareers>()).Jobs.Single(j => j.Slug == slug);
        listed.Title.ShouldBe(title);
        listed.CountryCode.ShouldBe("LB");
        listed.Pay.ShouldBe(new PublicJobPay(1200, 1800, "USD"));
        var page = await (await Client.GetAsync($"{Public}/careers/{slug}")).ReadAsync<PublicJob>();
        page.MustHave.ShouldBe(["3 years of residential design"]);
        page.NiceToHave.ShouldBe(["Knows Revit"]);

        // once open, the address stays whatever the title becomes; a hidden pay leaves the page
        var renamed = await Client.PutJsonAsync($"/api/talent/jobs/{draft.Summary.Id}", Job(title + " II", payShown: false), staff.AccessToken);
        var changed = await renamed.ReadAsync<JobPositionResponse>();
        changed.Summary.Slug.ShouldBe(slug);
        changed.Revision.ShouldBe(2);
        (await (await Client.GetAsync($"{Public}/careers/{slug}")).ReadAsync<PublicJob>()).Summary.Pay.ShouldBeNull();

        await Client.PostEmptyAsync($"/api/talent/jobs/{draft.Summary.Id}/close", staff.AccessToken);
        await (await Client.GetAsync($"{Public}/careers/{slug}")).ShouldFailWithAsync(404, ErrorCodes.NotFound);
        (await Client.DeleteAsync($"/api/talent/jobs/{draft.Summary.Id}", staff.AccessToken)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        await (await Client.GetAsync($"/api/talent/jobs/{draft.Summary.Id}", staff.AccessToken)).ShouldFailWithAsync(404, ErrorCodes.NotFound);
    }

    private string Origin => api.Services.GetRequiredService<IOptions<WebsiteOptions>>().Value.Origin;

    private async Task<PublicWebsitePage> PageAsync(string path)
        => await (await Client.GetAsync($"{Public}/page?path={Uri.EscapeDataString(path)}")).ReadAsync<PublicWebsitePage>();

    [Fact]
    public async Task Crawlers_read_the_careers_pages_and_a_job_leaves_them_when_it_closes()
    {
        var staff = await TalentStaffAsync();
        var job = await CreateJobAsync(staff);
        var slug = job.Summary.Slug;

        var careers = await PageAsync("/careers");
        careers.Status.ShouldBe(200);
        careers.Head.ShouldContain("<title>Careers · ID-Indetails</title>");
        careers.Body.ShouldContain($"<a href=\"/careers/{slug}\">{job.Summary.Title}</a>");

        var page = await PageAsync($"/careers/{slug}");
        page.Status.ShouldBe(200);
        page.Head.ShouldContain($"<title>{job.Summary.Title} · Careers · ID-Indetails</title>");
        page.Head.ShouldContain($"<link rel=\"canonical\" href=\"{Origin}/careers/{slug}\">");
        page.Head.ShouldContain("\"@type\":\"JobPosting\"");
        page.Body.ShouldContain("<h2>What you need</h2><ul><li>3 years of residential design</li></ul>");

        var sitemap = await (await Client.GetAsync($"{Public}/sitemap.xml")).Content.ReadAsStringAsync();
        sitemap.ShouldContain($"<loc>{Origin}/careers/{slug}</loc>");
        (await (await Client.GetAsync($"{Public}/llms.txt")).Content.ReadAsStringAsync()).ShouldContain($"({Origin}/careers/{slug})");

        await Client.PostEmptyAsync($"/api/talent/jobs/{job.Summary.Id}/close", staff.AccessToken);
        var closed = await PageAsync($"/careers/{slug}");
        closed.Status.ShouldBe(404);
        closed.Head.ShouldContain("<title>Job closed · ID-Indetails</title>");
        (await PageAsync("/careers")).Body.ShouldNotContain($"/careers/{slug}\"");
        (await (await Client.GetAsync($"{Public}/sitemap.xml")).Content.ReadAsStringAsync()).ShouldNotContain($"/careers/{slug}<");
    }

    [Fact]
    public async Task A_job_asking_who_someone_is_is_refused_and_one_without_a_must_have_does_not_open()
    {
        var staff = await TalentStaffAsync();
        await (await Client.PostJsonAsync("/api/talent/jobs", Job("Site engineer", true, ("Lebanese nationals only", true)), staff.AccessToken))
            .ShouldFailWithAsync(422, ErrorCodes.JobRequirementUnfair);
        await (await Client.PostJsonAsync("/api/talent/jobs", Job("Young receptionist"), staff.AccessToken))
            .ShouldFailWithAsync(422, ErrorCodes.JobRequirementUnfair);

        var created = await Client.PostJsonAsync("/api/talent/jobs", Job($"Draughtsman {Guid.NewGuid():N}", true, ("Knows AutoCAD", false)), staff.AccessToken);
        var job = await created.ReadAsync<JobPositionResponse>();
        await (await Client.PostEmptyAsync($"/api/talent/jobs/{job.Summary.Id}/open", staff.AccessToken)).ShouldFailWithAsync(422, ErrorCodes.JobNotReady);
    }

    [Fact]
    public async Task An_application_keeps_its_cv_tells_the_owner_and_sends_a_receipt()
    {
        var staff = await TalentStaffAsync();
        var job = await CreateJobAsync(staff);
        var email = Email();

        (await ApplyAsync(job.Summary.Slug, email)).StatusCode.ShouldBe(HttpStatusCode.Accepted);
        api.Emails.LastTo(email).Subject.ShouldBe($"We received your application for {job.Summary.Title}");

        var application = (await ApplicationsAsync(staff, job.Summary.Id)).Single();
        application.Email.ShouldBe(email);
        application.Status.ShouldBe(JobApplicationStatus.New);
        application.CvType.ShouldBe("application/pdf");
        application.RightToWork.ShouldBe(RightToWork.Yes);
        application.StaffAdded.ShouldBeFalse();
        application.DeleteAfter.ShouldBeNull();
        var link = await (await Client.GetAsync($"/api/talent/applications/{application.Id}/cv", staff.AccessToken)).ReadAsync<CvLinkResponse>();
        link.Url.ShouldNotBeNullOrWhiteSpace();

        // the job's owner hears how many came in, never who
        var notifications = await (await Client.GetAsync("/api/notifications", staff.AccessToken)).ReadAsync<PagedResponse<NotificationResponse>>();
        var told = notifications.Items.Single(n => n.Kind == NotificationKinds.TalentApplications && n.SubjectId == job.Summary.Id);
        told.Payload!.Value.GetProperty("job").GetString().ShouldBe(job.Summary.Title);
        told.Payload.Value.ToString().ShouldNotContain(email);

        // applying again, however the address is typed, replaces the CV: still one application
        (await ApplyAsync(job.Summary.Slug, email.ToUpperInvariant(), fileName: "new cv.pdf")).StatusCode.ShouldBe(HttpStatusCode.Accepted);
        var again = (await ApplicationsAsync(staff, job.Summary.Id)).Single();
        again.Id.ShouldBe(application.Id);
        again.CvName.ShouldBe("new cv.pdf");
    }

    [Fact]
    public async Task The_application_form_refuses_what_is_not_a_cv_and_drops_what_a_robot_sends()
    {
        var staff = await TalentStaffAsync();
        var job = await CreateJobAsync(staff);

        await (await ApplyAsync(job.Summary.Slug, Email(), Encoding.ASCII.GetBytes("not really a pdf at all"))).ShouldFailWithAsync(422, ErrorCodes.FileTypeNotAllowed);
        await (await ApplyAsync(job.Summary.Slug, Email(), fields: ("consent", "false"))).ShouldFailWithAsync(400, ErrorCodes.ValidationFailed);
        await (await ApplyAsync(job.Summary.Slug, Email(), fields: ("rightToWork", ""))).ShouldFailWithAsync(400, ErrorCodes.ValidationFailed);
        await (await ApplyAsync("no-such-job", Email())).ShouldFailWithAsync(422, ErrorCodes.JobClosed);

        var robot = Email();
        (await ApplyAsync(job.Summary.Slug, robot, fields: ("website", "http://spam.example"))).StatusCode.ShouldBe(HttpStatusCode.Accepted);
        api.Emails.CountTo(robot).ShouldBe(0);
        (await ApplicationsAsync(staff, job.Summary.Id)).ShouldNotContain(a => a.Email == robot);
    }

    [Fact]
    public async Task Only_a_person_moves_an_application_on_and_the_applicant_is_told_once()
    {
        var staff = await TalentStaffAsync();
        var job = await CreateJobAsync(staff);
        var email = Email();
        await ApplyAsync(job.Summary.Slug, email);
        var application = (await ApplicationsAsync(staff, job.Summary.Id)).Single();

        (await (await SetStatusAsync(staff, application.Id, "shortlisted")).ReadAsync<JobApplicationResponse>()).Status.ShouldBe(JobApplicationStatus.Shortlisted);
        await (await SetStatusAsync(staff, application.Id, "interview", tell: true)).ShouldFailWithAsync(422, ErrorCodes.ApplicantNotTold);
        api.Emails.CountTo(email).ShouldBe(1);

        var noted = await Client.PutJsonAsync($"/api/talent/applications/{application.Id}/note", new { note = "Strong site experience." }, staff.AccessToken);
        (await noted.ReadAsync<JobApplicationResponse>()).Note.ShouldBe("Strong site experience.");

        var declined = await (await SetStatusAsync(staff, application.Id, "not_selected", tell: true)).ReadAsync<JobApplicationResponse>();
        declined.Status.ShouldBe(JobApplicationStatus.NotSelected);
        declined.NotSelectedEmailedAt.ShouldNotBeNull();
        api.Emails.LastTo(email).Subject.ShouldBe($"Your application for {job.Summary.Title}");
        await (await SetStatusAsync(staff, application.Id, "not_selected", tell: true)).ShouldFailWithAsync(422, ErrorCodes.ApplicantNotTold);
        api.Emails.CountTo(email).ShouldBe(2);

        // a job people applied to is closed, not deleted; once closed it takes no more
        await (await Client.DeleteAsync($"/api/talent/jobs/{job.Summary.Id}", staff.AccessToken)).ShouldFailWithAsync(422, ErrorCodes.JobHasApplications);
        await Client.PostEmptyAsync($"/api/talent/jobs/{job.Summary.Id}/close", staff.AccessToken);
        await (await ApplyAsync(job.Summary.Slug, Email())).ShouldFailWithAsync(422, ErrorCodes.JobClosed);
        // kept for its time from the day the job closed
        var kept = await (await Client.GetAsync($"/api/talent/applications/{application.Id}", staff.AccessToken)).ReadAsync<JobApplicationResponse>();
        kept.DeleteAfter.ShouldNotBeNull();
    }

    [Fact]
    public async Task A_general_application_can_be_put_forward_for_a_job_and_a_person_is_deleted_for_good()
    {
        var staff = await TalentStaffAsync();
        var job = await CreateJobAsync(staff);
        var email = Email();

        (await ApplyAsync(null, email, fields: ("keepForFuture", "true"))).StatusCode.ShouldBe(HttpStatusCode.Accepted);
        api.Emails.CountTo(email).ShouldBe(1);
        var general = (await ApplicationsAsync(staff, null)).Single(a => a.Email == email);
        general.JobId.ShouldBeNull();
        general.KeepForFuture.ShouldBeTrue();
        general.DeleteAfter.ShouldNotBeNull();

        var considered = await Client.PostJsonAsync($"/api/talent/applications/{general.Id}/consider", new { jobId = job.Summary.Id }, staff.AccessToken);
        considered.StatusCode.ShouldBe(HttpStatusCode.Created, await considered.Content.ReadAsStringAsync());
        var forJob = await considered.ReadAsync<JobApplicationResponse>();
        forJob.JobId.ShouldBe(job.Summary.Id);
        forJob.StaffAdded.ShouldBeTrue();
        forJob.OtherApplications.ShouldHaveSingleItem().Id.ShouldBe(general.Id);
        await (await Client.PostJsonAsync($"/api/talent/applications/{general.Id}/consider", new { jobId = job.Summary.Id }, staff.AccessToken))
            .ShouldFailWithAsync(409, ErrorCodes.ApplicationExists);

        // someone who sent their CV another way is added by hand, and gets no receipt
        var other = Email();
        using (var form = new MultipartFormDataContent
               {
                   { new StringContent(job.Summary.Id.ToString()), "jobId" },
                   { new StringContent("Karim Test"), "name" },
                   { new StringContent(other), "email" },
                   { new ByteArrayContent(Pdf), "cv", "karim.pdf" },
               })
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/talent/applications") { Content = form };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", staff.AccessToken);
            var added = await Client.SendAsync(request);
            added.StatusCode.ShouldBe(HttpStatusCode.Created, await added.Content.ReadAsStringAsync());
            (await added.ReadAsync<JobApplicationResponse>()).Source.ShouldBe("staff");
        }

        api.Emails.CountTo(other).ShouldBe(0);

        (await Client.DeleteAsync($"/api/talent/applicants/{general.ApplicantId}", staff.AccessToken)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        await (await Client.GetAsync($"/api/talent/applications/{general.Id}", staff.AccessToken)).ShouldFailWithAsync(404, ErrorCodes.NotFound);
        await (await Client.GetAsync($"/api/talent/applications/{forJob.Id}", staff.AccessToken)).ShouldFailWithAsync(404, ErrorCodes.NotFound);
        (await ApplicationsAsync(staff, job.Summary.Id)).ShouldHaveSingleItem().Email.ShouldBe(other);
    }
}
