using System.Net;
using System.Text.Json.Nodes;
using ID_Indetails.api.Constants;
using ID_Indetails.api.DTO.Response.Auth;
using ID_Indetails.api.DTO.Response.Projects;
using ID_Indetails.api.DTO.Response.Proton;
using ID_Indetails.api.DTO.Response.Talent;
using ID_Indetails.api.Proton.Ui;
using Shouldly;

namespace ID_Indetails.IntegrationTests.Api;

/// <summary>
/// The pages, tabs and windows Proton reaches for a super admin, with a scripted model: each opens only for whoever may
/// open it, its record or period is checked first, and the app is told what to open by meaning, never by address.
/// </summary>
public class ProtonNavigationReachTests(ProtonApiFactory api) : IClassFixture<ProtonApiFactory>
{
    private readonly AuthTestSteps _steps = new(api);
    private HttpClient Client => _steps.Client;
    private ProjectTestSteps Projects => new(_steps);

    private async Task<ProtonReplyResponse> AskAsync(AuthResponse who, object body)
    {
        var response = await Client.PostJsonAsync("/api/proton/messages", body, who.AccessToken);
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync());
        return await response.ReadAsync<ProtonReplyResponse>();
    }

    private JsonNode Result(int request) => JsonNode.Parse(api.Anthropic.ToolResults(request).Single()["content"]!.GetValue<string>())!;

    private async Task<(AuthResponse SuperAdmin, AuthResponse DesignAdmin)> PeopleAsync()
    {
        api.Anthropic.Reset();
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var (_, _, designAdmin) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Admin, DomainCodes.Design);
        return (superAdmin, designAdmin);
    }

    /// <summary>One tool call on its own typed question: what the app is told to open, if anything, and the tool's result.</summary>
    private async Task<(ProtonUiCommand? Opened, JsonNode Result)> CallAsync(AuthResponse who, string tool, object input)
    {
        api.Anthropic.Reset();
        api.Anthropic.Reply(FakeAnthropic.ToolUse(tool, input), FakeAnthropic.Text("Done."));
        var reply = await AskAsync(who, new { text = "Open it" });
        return (reply.UiCommands.SingleOrDefault(), Result(1));
    }

    private static string Status(JsonNode result) => result["status"]!.GetValue<string>();

    private async Task<ProjectResponse> InternalProjectAsync(AuthResponse who)
    {
        var response = await Client.PostJsonAsync("/api/projects",
            new { title = "Studio " + Guid.NewGuid().ToString("N")[..8], domainCode = DomainCodes.Design, billingType = "internal" }, who.AccessToken);
        ((int)response.StatusCode).ShouldBe(201, await response.Content.ReadAsStringAsync());
        return await response.ReadAsync<ProjectResponse>();
    }

    /// <summary>
    /// The pages a super admin couldn't reach before open, each behind its own endpoint's permission: a Design admin is
    /// refused the company's, and social_enquiries (missing from the table once) opens instead of failing.
    /// </summary>
    [Fact]
    public async Task The_pages_a_super_admin_was_missing_open_for_those_who_may_open_them()
    {
        var (superAdmin, designAdmin) = await PeopleAsync();

        (await CallAsync(superAdmin, "open_page", new { page = "social_enquiries" })).Opened.ShouldBe(new ProtonUiCommand(
            ProtonUiCommandType.OpenPage, "the website's enquiries", Page: ProtonPage.SocialEnquiries));
        (await CallAsync(superAdmin, "open_page", new { page = "not_logging" })).Opened.ShouldBe(new ProtonUiCommand(
            ProtonUiCommandType.OpenPage, "who isn't logging", Domain: DomainCodes.Design, Page: ProtonPage.NotLogging));
        (await CallAsync(superAdmin, "open_page", new { page = "time_off" })).Opened!.Page.ShouldBe(ProtonPage.TimeOff);
        (await CallAsync(superAdmin, "open_page", new { page = "my_advances" })).Opened.ShouldBe(new ProtonUiCommand(
            ProtonUiCommandType.OpenPage, "your salary advances", Domain: DomainCodes.Design, Page: ProtonPage.MyAdvances));
        (await CallAsync(superAdmin, "open_page", new { page = "assistant" })).Opened!.Page.ShouldBe(ProtonPage.Assistant);
        (await CallAsync(superAdmin, "open_page", new { page = "change_password" })).Opened.ShouldBe(new ProtonUiCommand(
            ProtonUiCommandType.OpenPage, "the change password page", Page: ProtonPage.ChangePassword));
        (await CallAsync(superAdmin, "open_page", new { page = "website_settings" })).Opened!.Page.ShouldBe(ProtonPage.WebsiteSettings);
        (await CallAsync(superAdmin, "open_page", new { page = "talent_staff" })).Opened!.Page.ShouldBe(ProtonPage.TalentStaff);
        (await CallAsync(superAdmin, "open_page", new { page = "talent_settings" })).Opened!.Page.ShouldBe(ProtonPage.TalentSettings);
        (await CallAsync(superAdmin, "open_page", new { page = "reports", tab = "money" })).Opened!.Tab.ShouldBe(ProtonPageTab.Money);

        // the company's own pages are not a Design admin's
        Status((await CallAsync(designAdmin, "open_page", new { page = "company_reports" })).Result).ShouldBe("forbidden");
        Status((await CallAsync(designAdmin, "open_page", new { page = "company_calendar" })).Result).ShouldBe("forbidden");
        Status((await CallAsync(designAdmin, "open_page", new { page = "social_enquiries" })).Result).ShouldBe("forbidden");
        // an admin's own time off is the company's page; an employee's page isn't theirs
        Status((await CallAsync(designAdmin, "open_page", new { page = "my_time_off" })).Result).ShouldNotBe("ok");
    }

    /// <summary>
    /// The person's own Calendar, with what Proton keeps track of for them, opens for admins and super admins too (16 Dec
    /// 2026), on a month when asked, and on no other period.
    /// </summary>
    [Fact]
    public async Task The_calendar_opens_for_admins_and_super_admins_on_a_month()
    {
        var (superAdmin, designAdmin) = await PeopleAsync();
        var year = DateTime.UtcNow.Year;

        (await CallAsync(designAdmin, "open_page", new { page = "calendar" })).Opened.ShouldBe(new ProtonUiCommand(
            ProtonUiCommandType.OpenPage, "your calendar", Domain: DomainCodes.Design, Page: ProtonPage.Calendar));
        (await CallAsync(superAdmin, "open_page", new { page = "calendar", domain = "execution", year, month = 2 })).Opened.ShouldBe(new ProtonUiCommand(
            ProtonUiCommandType.OpenPage, "your calendar", Domain: DomainCodes.Execution, Page: ProtonPage.Calendar, Year: year, Month: 2));

        // a month needs its year, and the calendar has no day or year of its own
        Status((await CallAsync(designAdmin, "open_page", new { page = "calendar", month = 2 })).Result).ShouldBe("invalid");
        Status((await CallAsync(designAdmin, "open_page", new { page = "calendar", year })).Result).ShouldBe("invalid");
        Status((await CallAsync(designAdmin, "open_page", new { page = "calendar", day = $"{year}-02-03" })).Result).ShouldBe("invalid");
    }

    /// <summary>The company's reports and calendar open on the period asked for, and on none that isn't one.</summary>
    [Fact]
    public async Task The_company_reports_and_calendar_open_on_a_real_period()
    {
        var (superAdmin, _) = await PeopleAsync();
        var lastYear = DateTime.UtcNow.Year - 1;

        (await CallAsync(superAdmin, "open_page", new { page = "company_reports", tab = "annual", year = lastYear })).Opened.ShouldBe(new ProtonUiCommand(
            ProtonUiCommandType.OpenPage, "the company's reports", Page: ProtonPage.CompanyReports, Tab: ProtonPageTab.Annual, Year: lastYear));
        (await CallAsync(superAdmin, "open_page", new { page = "company_reports", year = lastYear, month = 3 })).Opened!.Month.ShouldBe(3);
        (await CallAsync(superAdmin, "open_page", new { page = "company_calendar", year = lastYear, month = 11 })).Opened!.Year.ShouldBe(lastYear);
        var day = new DateOnly(lastYear, 11, 4);
        (await CallAsync(superAdmin, "open_page", new { page = "company_calendar", day = day.ToString("yyyy-MM-dd") })).Opened!.Day.ShouldBe(day);

        // a report for a year still to come, an annual report's month, a day with a month, or a period on a page without one
        Status((await CallAsync(superAdmin, "open_page", new { page = "company_reports", year = lastYear + 2 })).Result).ShouldBe("invalid");
        Status((await CallAsync(superAdmin, "open_page", new { page = "company_reports", tab = "annual", year = lastYear, month = 2 })).Result).ShouldBe("invalid");
        Status((await CallAsync(superAdmin, "open_page", new { page = "company_calendar", day = day.ToString("yyyy-MM-dd"), month = 2 })).Result).ShouldBe("invalid");
        Status((await CallAsync(superAdmin, "open_page", new { page = "company_calendar", month = 13, year = lastYear })).Result).ShouldBe("invalid");
        Status((await CallAsync(superAdmin, "open_page", new { page = "projects", year = lastYear })).Result).ShouldBe("invalid");
    }

    /// <summary>
    /// The tabs, topics and sections a page has, as the page shows them: analytics' paid tab for those who run the ads,
    /// a settings section only for whoever may change something in it, media in the Social media area, departments on
    /// the company overview for those who reach it, and a Design project's BOA for those who keep it.
    /// </summary>
    [Fact]
    public async Task Tabs_topics_and_sections_open_as_their_pages_show_them()
    {
        var (superAdmin, designAdmin) = await PeopleAsync();
        var project = await Projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Design);
        var site = await Projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Execution);

        (await CallAsync(superAdmin, "open_page", new { page = "social_analytics", tab = "paid" })).Opened!.Tab.ShouldBe(ProtonPageTab.Paid);
        (await CallAsync(superAdmin, "open_page", new { page = "pocket", tab = "transactions" })).Opened.ShouldBe(new ProtonUiCommand(
            ProtonUiCommandType.OpenPage, "the pocket money", Domain: DomainCodes.Execution, Page: ProtonPage.Pocket, Tab: ProtonPageTab.Transactions));
        (await CallAsync(superAdmin, "open_page", new { page = "help", topic = "money" })).Opened!.HelpTopic.ShouldBe(ProtonHelpTopic.Money);
        Status((await CallAsync(superAdmin, "open_page", new { page = "projects", topic = "money" })).Result).ShouldBe("invalid");
        Status((await CallAsync(superAdmin, "open_page", new { page = "pocket", tab = "paid" })).Result).ShouldBe("invalid");

        (await CallAsync(superAdmin, "open_record", new { type = "project", id = project.Id, section = "boa" })).Opened!.Section.ShouldBe(ProtonProjectSection.Boa);
        // a site has no BOA, and a Design admin doesn't keep it by default: each opens on the first tab
        (await CallAsync(superAdmin, "open_record", new { type = "project", id = site.Id, section = "boa" })).Opened!.Section.ShouldBeNull();

        (await CallAsync(superAdmin, "open_surface", new { surface = "settings_section", section = "types" })).Opened!.SettingsSection.ShouldBe(ProtonSettingsSection.Types);
        (await CallAsync(superAdmin, "open_surface", new { surface = "settings_section", section = "media" })).Opened.ShouldBe(new ProtonUiCommand(
            ProtonUiCommandType.OpenSurface, "settings", Domain: DomainCodes.Social, Surface: ProtonSurface.SettingsSection, SettingsSection: ProtonSettingsSection.Media));
        Status((await CallAsync(designAdmin, "open_surface", new { surface = "settings_section", section = "types" })).Result).ShouldBe("forbidden");
        Status((await CallAsync(designAdmin, "open_surface", new { surface = "settings_section", section = "media" })).Result).ShouldBe("forbidden");
        // a super admin manages departments on the company overview
        Status((await CallAsync(superAdmin, "open_surface", new { surface = "settings_section", section = "teams" })).Result).ShouldBe("invalid");
        (await CallAsync(superAdmin, "open_surface", new { surface = "company_overview_tab", tab = "meetings" })).Opened!.CompanyTab.ShouldBe(ProtonCompanyTab.Meetings);
    }

    /// <summary>
    /// A project's windows that already had their own link: each needs its endpoint, opens only where the page offers
    /// it, and an invoice, payment or blocked change opens only on its own project.
    /// </summary>
    [Fact]
    public async Task A_projects_windows_open_on_their_own_records_only()
    {
        var (superAdmin, designAdmin) = await PeopleAsync();
        var project = await Projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Design);
        var other = await Projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Design);
        var studio = await InternalProjectAsync(superAdmin);
        var site = await Projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Execution);
        await Projects.SetUpBillingAsync(superAdmin.AccessToken, DomainCodes.Design);
        var drafted = await Client.PostJsonAsync($"/api/projects/{project.Id}/invoices",
            new { lines = new[] { new { description = "Stage 1", amount = 500m } } }, superAdmin.AccessToken);
        ((int)drafted.StatusCode).ShouldBe(201, await drafted.Content.ReadAsStringAsync());
        var invoice = await drafted.ReadAsync<ID_Indetails.api.DTO.Response.Billing.InvoiceResponse>();
        var paid = await Client.PostJsonAsync($"/api/projects/{project.Id}/payments",
            new { amount = 300m, currency = "USD", receivedOn = DateTime.UtcNow.ToString("yyyy-MM-dd"), method = "bank" }, superAdmin.AccessToken);
        ((int)paid.StatusCode).ShouldBe(201, await paid.Content.ReadAsStringAsync());
        var payment = await paid.ReadAsync<ID_Indetails.api.DTO.Response.Billing.PaymentResponse>();

        async Task<string> OpenAsync(string surface, long id, long? item = null, AuthResponse? who = null)
        {
            var (opened, result) = await CallAsync(who ?? superAdmin, "open_surface", new { surface, id, item_id = item });
            if (Status(result) == "ok")
            {
                (opened!.Id, opened.ItemId).ShouldBe((id, item));
            }

            return Status(result);
        }

        (await OpenAsync("view_invoice", project.Id, invoice.Id)).ShouldBe("ok");
        (await OpenAsync("record_payment", project.Id, invoice.Id)).ShouldBe("ok");
        (await OpenAsync("send_invoice", project.Id, invoice.Id)).ShouldBe("ok");
        (await OpenAsync("view_receipt", project.Id, payment.Id)).ShouldBe("ok");
        (await OpenAsync("auto_invoice", project.Id)).ShouldBe("ok");
        (await OpenAsync("project_progress", project.Id)).ShouldBe("ok");
        (await OpenAsync("project_about", project.Id)).ShouldBe("ok");
        (await OpenAsync("payment_history", project.Id)).ShouldBe("ok");
        (await OpenAsync("project_client", project.Id)).ShouldBe("ok");

        // another project's invoice or payment, a record that isn't one, or a window the project doesn't have
        (await OpenAsync("view_invoice", other.Id, invoice.Id)).ShouldBe("not_found");
        (await OpenAsync("view_receipt", other.Id, payment.Id)).ShouldBe("not_found");
        (await OpenAsync("blocked_change", project.Id, 9_999_999)).ShouldBe("not_found");
        (await OpenAsync("view_invoice", project.Id)).ShouldBe("invalid");
        (await OpenAsync("payment_history", studio.Id)).ShouldBe("invalid");
        (await OpenAsync("auto_invoice", studio.Id)).ShouldBe("invalid");
        (await OpenAsync("project_client", site.Id)).ShouldBe("invalid");

        // the chats everyone has, and a chat group only when the user is in it
        (await CallAsync(designAdmin, "open_surface", new { surface = "announcements" })).Opened!.Surface.ShouldBe(ProtonSurface.Announcements);
        Status((await CallAsync(designAdmin, "open_surface", new { surface = "message_group", item_id = 9_999_999 })).Result).ShouldBe("not_found");
    }

    /// <summary>
    /// A notification says what it is about, and opens as clicking it would, only for the person it is for.
    /// </summary>
    [Fact]
    public async Task A_notification_says_what_it_is_about_and_opens_only_for_its_reader()
    {
        var (superAdmin, designAdmin) = await PeopleAsync();
        var (_, _, employee) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Employee, DomainCodes.Design);
        var project = await Projects.CreateProjectAsync(designAdmin.AccessToken, DomainCodes.Design);
        var assigned = await Client.PostJsonAsync($"/api/projects/{project.Id}/requirements",
            new { text = "Issue the stair details", assigneeIds = new[] { employee.User.Id } }, designAdmin.AccessToken);
        ((int)assigned.StatusCode).ShouldBe(201, await assigned.Content.ReadAsStringAsync());

        var (_, listed) = await CallAsync(employee, "get_my_notifications", new { unread_only = true });
        var row = listed["data"]!.AsArray().Single(n => n!["what"]!.GetValue<string>() == "requirement assigned")!;
        row["subject"]!.GetValue<string>().ShouldBe("requirement");
        row["subject_id"].ShouldNotBeNull();
        var id = row["id"]!.GetValue<long>();

        (await CallAsync(employee, "open_page", new { page = "notifications", notification_id = id })).Opened.ShouldBe(new ProtonUiCommand(
            ProtonUiCommandType.OpenPage, "the notification", Domain: DomainCodes.Design, Page: ProtonPage.Notifications, ItemId: id));
        // another person's notification, or a notification on another page
        Status((await CallAsync(designAdmin, "open_page", new { page = "notifications", notification_id = id })).Result).ShouldBe("not_found");
        Status((await CallAsync(employee, "open_page", new { page = "projects", notification_id = id })).Result).ShouldBe("invalid");
    }

    /// <summary>
    /// The budget, variation order, supervision and permissions windows: each where its page has it, for those the
    /// page shows it to, and a variation order to send only when it is the project's.
    /// </summary>
    [Fact]
    public async Task The_budget_variation_order_supervision_and_permissions_windows_open_where_their_pages_have_them()
    {
        var (superAdmin, _) = await PeopleAsync();
        var (_, _, employee) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Employee, DomainCodes.Design);
        var project = await Projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Design);
        var studio = await InternalProjectAsync(superAdmin);
        var site = await Projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Execution);

        async Task<string> OpenAsync(string surface, long? id, long? item = null, AuthResponse? who = null)
            => Status((await CallAsync(who ?? superAdmin, "open_surface", new { surface, id, item_id = item })).Result);

        (await OpenAsync("project_budget", project.Id)).ShouldBe("ok");
        (await OpenAsync("project_budget", site.Id)).ShouldBe("ok");
        (await OpenAsync("budget_history", studio.Id)).ShouldBe("ok");
        (await OpenAsync("new_design_vo", project.Id)).ShouldBe("ok");
        (await OpenAsync("supervision_taken", site.Id)).ShouldBe("ok");
        (await CallAsync(employee, "open_surface", new { surface = "my_access" })).Opened.ShouldBe(new ProtonUiCommand(
            ProtonUiCommandType.OpenSurface, "your permissions", Domain: DomainCodes.Design, Surface: ProtonSurface.MyAccess));

        // where the page has no such window, a record that isn't the project's, or someone the page doesn't show it to
        (await OpenAsync("new_design_vo", studio.Id)).ShouldBe("invalid");
        (await OpenAsync("new_design_vo", site.Id)).ShouldBe("invalid");
        (await OpenAsync("supervision_taken", project.Id)).ShouldBe("invalid");
        (await OpenAsync("send_design_vo", project.Id, 9_999_999)).ShouldBe("not_found");
        (await OpenAsync("project_budget", project.Id, who: employee)).ShouldBe("forbidden");
    }

    /// <summary>The new post form opens in the Social media area, on a day still to come and in a campaign that exists.</summary>
    [Fact]
    public async Task The_new_post_form_opens_on_a_day_to_come_for_those_who_draft_posts()
    {
        var (superAdmin, designAdmin) = await PeopleAsync();
        var tomorrow = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(2);

        (await CallAsync(superAdmin, "open_surface", new { surface = "new_social_post", day = tomorrow.ToString("yyyy-MM-dd") })).Opened.ShouldBe(new ProtonUiCommand(
            ProtonUiCommandType.OpenSurface, "the new post form", Domain: DomainCodes.Social, Surface: ProtonSurface.NewSocialPost, Day: tomorrow));
        Status((await CallAsync(superAdmin, "open_surface", new { surface = "new_social_post", day = tomorrow.AddDays(-10).ToString("yyyy-MM-dd") })).Result).ShouldBe("invalid");
        Status((await CallAsync(superAdmin, "open_surface", new { surface = "new_social_post", item_id = 9_999_999 })).Result).ShouldBe("not_found");
        Status((await CallAsync(superAdmin, "open_surface", new { surface = "new_project", day = tomorrow.ToString("yyyy-MM-dd") })).Result).ShouldBe("invalid");
        Status((await CallAsync(designAdmin, "open_surface", new { surface = "new_social_post" })).Result).ShouldBe("forbidden");
    }

    /// <summary>A job opening, or the people who applied to it, by its id: its title comes from the job, an id that isn't one opens nothing.</summary>
    [Fact]
    public async Task A_job_opening_opens_by_its_id_for_those_who_see_the_talent_area()
    {
        var (superAdmin, designAdmin) = await PeopleAsync();
        var title = $"Architect {Guid.NewGuid():N}"[..20];
        var created = await Client.PostJsonAsync("/api/talent/jobs", new
        {
            title, city = "Beirut", country = "LB", workplace = "hybrid", contractType = "full_time",
            description = "Designs villas and apartments from the first sketch to the construction drawings, with the site team.",
            payShown = false, portfolio = "optional", requirements = new[] { new { text = "3 years of residential design", mustHave = true } },
        }, superAdmin.AccessToken);
        created.StatusCode.ShouldBe(HttpStatusCode.Created, await created.Content.ReadAsStringAsync());
        var job = (await created.ReadAsync<JobPositionResponse>()).Summary;

        (await CallAsync(superAdmin, "open_page", new { page = "talent_jobs", job_id = job.Id })).Opened.ShouldBe(new ProtonUiCommand(
            ProtonUiCommandType.OpenPage, title, job.Id, Page: ProtonPage.TalentJobs));
        Status((await CallAsync(superAdmin, "open_page", new { page = "talent_jobs", job_id = 9_999_999 })).Result).ShouldBe("not_found");
        (await CallAsync(superAdmin, "open_page", new { page = "talent_applicants", job_id = job.Id })).Opened.ShouldBe(new ProtonUiCommand(
            ProtonUiCommandType.OpenPage, $"the people who applied to {title}", job.Id, Page: ProtonPage.TalentApplicants));
        Status((await CallAsync(designAdmin, "open_page", new { page = "talent_jobs", job_id = job.Id })).Result).ShouldBe("forbidden");
    }

    /// <summary>
    /// The customer payment window is checked on the endpoint it saves through and only on a Design client project;
    /// Contact the developer opens on a click too, since opening it sends nothing.
    /// </summary>
    [Fact]
    public async Task The_payment_window_and_contact_the_developer_open_as_their_pages_offer_them()
    {
        var (superAdmin, _) = await PeopleAsync();
        var project = await Projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Design);
        var studio = await InternalProjectAsync(superAdmin);

        (await CallAsync(superAdmin, "open_surface", new { surface = "project_payment_terms", id = project.Id })).Opened!.Surface
            .ShouldBe(ProtonSurface.ProjectPaymentTerms);
        Status((await CallAsync(superAdmin, "open_surface", new { surface = "project_payment_terms", id = studio.Id })).Result).ShouldBe("invalid");

        api.Anthropic.Reset();
        var other = await Projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Design);
        api.Anthropic.Reply(
            FakeAnthropic.ToolUse("find", new { text = project.Title }),
            FakeAnthropic.ToolUse("find", new { text = other.Title }),
            FakeAnthropic.ToolUse("offer_choices", new { question = "Which?", options = new[] { new { type = "project", id = project.Id }, new { type = "project", id = other.Id } } }),
            FakeAnthropic.Text("Which one?"),
            // a click, not the user's words: opening the form is still fine, as it sends nothing
            FakeAnthropic.ToolUse("open_surface", new { surface = "report_bug" }),
            FakeAnthropic.Text("Opened."));
        var offered = await AskAsync(superAdmin, new { text = "Which project?" });
        var picked = await AskAsync(superAdmin, new { conversationId = offered.ConversationId, choice = new { type = "project", id = project.Id } });
        picked.UiCommands.ShouldBe([new ProtonUiCommand(ProtonUiCommandType.OpenSurface, "the Contact the developer form", Domain: DomainCodes.Design, Surface: ProtonSurface.ReportBug)]);
    }
}
