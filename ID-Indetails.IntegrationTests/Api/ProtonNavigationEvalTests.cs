using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Nodes;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Data;
using ID_Indetails.api.DTO.Response.Auth;
using ID_Indetails.api.DTO.Response.Proton;
using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Proton.Ui;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit.Abstractions;

namespace ID_Indetails.IntegrationTests.Api;

/// <summary>Who asks Proton to open something, in the navigation company.</summary>
public enum NavWho
{
    /// <summary>The super admin who owns the studio.</summary>
    Owner,
    /// <summary>A Design admin: no money, no company area.</summary>
    Admin,
    /// <summary>A Design employee.</summary>
    Employee,
    /// <summary>An Execution employee on Faqra Chalet (site staff).</summary>
    SiteStaff,
    /// <summary>A Social media admin, who sees no business.</summary>
    SocialStaff,
}

/// <summary>
/// The studio of <see cref="ProtonEvalStudio"/>, plus everything else Proton can open: a Design admin, a Design employee,
/// site staff and a Social media admin; an Execution client site (Faqra Chalet) with a client BOQ; a website project, a
/// job opening with one applicant (Sara Haddad, who shares the owner's surname), a lead, a social media campaign and a draft post, a department, a chat group, a variation order and a drawing on Villa
/// Mounir. <see cref="Records"/> names each record (projects, clients, people and the services' records) with its kind,
/// since ids repeat across kinds, and <see cref="Items"/> each item a window opens on.
/// </summary>
public sealed record ProtonNavigationCompany(
    IReadOnlyDictionary<NavWho, AuthResponse> People,
    IReadOnlyDictionary<string, (string Kind, long Id)> Records,
    IReadOnlyDictionary<string, long> Items)
{
    public const string Invoice = "Villa Mounir's invoice";
    public const string Payment = "Villa Mounir's payment";
    public const string Boq = "Chalet works";
    public const string Drawing = "Ground floor plan";
    public const string Vo = "Pergola";
    public const string Group = "Site visits";
    public const string Campaign = "Summer villas";
    public const string Post = "the courtyard post";

    private sealed record IdOnly(long Id);

    public static async Task<ProtonNavigationCompany> SeedAsync(AuthTestSteps steps, ProtonEvalStudio studio, IServiceProvider services)
    {
        var owner = studio.Owner;
        var token = owner.AccessToken;
        var client = steps.Client;
        var villa = studio.Projects["Villa Mounir"];

        async Task<AuthResponse> PersonAsync(string role, string domain, string first, string last)
        {
            var (_, _, person) = await steps.InviteAndAcceptAsync(owner, role, domain);
            await ProtonEvalCompany.NameAsync(steps, person.User.Id, first, last);
            return person;
        }

        var admin = await PersonAsync(RoleCodes.Admin, DomainCodes.Design, "Rami", "Nassar");
        var employee = await PersonAsync(RoleCodes.Employee, DomainCodes.Design, "Maya", "Rizk");
        var siteStaff = await PersonAsync(RoleCodes.Employee, DomainCodes.Execution, "Karim", "Aoun");
        var socialStaff = await PersonAsync(RoleCodes.Admin, DomainCodes.Social, "Lea", "Saliba");

        // Maya works on Villa Mounir, so it is one of hers
        var yesterday = DateTime.UtcNow.Date.AddDays(-1).AddHours(7);
        await new WorkEntryTestSteps(steps).InsertAsync(employee.User.Id, villa,
            yesterday.ToString("yyyy-MM-dd HH:mm:ss"), yesterday.AddHours(3).ToString("yyyy-MM-dd HH:mm:ss"));

        // an Execution client site, Karim on it, with a client BOQ drafted and no work price yet
        var site = (await new ProjectTestSteps(steps).CreateProjectAsync(token, DomainCodes.Execution, staffIds: [siteStaff.User.Id], projectFee: 0m)).Id;
        await steps.ExecuteAsync("UPDATE projects SET title = 'Faqra Chalet' WHERE id = @id", ("@id", site));
        await steps.ExecuteAsync("UPDATE clients SET name = 'Faqra Estates' WHERE id = (SELECT client_id FROM projects WHERE id = @id)", ("@id", site));
        var boqs = new BoqTestSteps(steps);
        var boq = await boqs.CreateAsync(token, site, "client", title: Boq);
        await boqs.SaveAsync(token, boq.Id, [BoqTestSteps.Line(Boq, 1, 60_000m, unit: "lot")], title: Boq);

        async Task<long> CreatedAsync(string url, object body)
        {
            var response = await client.PostJsonAsync(url, body, token);
            response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync());
            return (await response.ReadAsync<IdOnly>()).Id;
        }

        var website = await CreatedAsync("/api/website/projects", new { title = "Cedar House", type = "villa", status = "completed", year = 2024, published = false });
        var jobResponse = await client.PostJsonAsync("/api/talent/jobs", new
        {
            title = "Senior Architect", city = "Beirut", country = "LB", workplace = "hybrid", contractType = "full_time",
            description = "Leads villa and apartment designs from the first sketch to the construction drawings, with the site team.",
            payShown = false, portfolio = "optional", requirements = new[] { new { text = "5 years of residential design", mustHave = true } },
        }, token);
        jobResponse.IsSuccessStatusCode.ShouldBeTrue(await jobResponse.Content.ReadAsStringAsync());
        var job = JsonNode.Parse(await jobResponse.Content.ReadAsStringAsync())!["summary"]!["id"]!.GetValue<long>();
        // someone who applied, added by hand with a small PDF CV: added by staff, so no receipt is emailed
        long application;
        using (var form = new MultipartFormDataContent
               {
                   { new StringContent(job.ToString()), "jobId" },
                   { new StringContent("Sara Haddad"), "name" },
                   { new StringContent($"sara.{Guid.NewGuid():N}@example.com"), "email" },
                   { new ByteArrayContent("%PDF-1.7\n1 0 obj\n<< /Type /Catalog >>\nendobj\n%%EOF\n"u8.ToArray()), "cv", "sara-haddad-cv.pdf" },
               })
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/talent/applications") { Content = form };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            var added = await client.SendAsync(request);
            added.IsSuccessStatusCode.ShouldBeTrue(await added.Content.ReadAsStringAsync());
            application = (await added.ReadAsync<IdOnly>()).Id;
        }

        var campaign = await CreatedAsync("/api/social/campaigns", new { name = Campaign });
        // a draft only: nothing in these cases publishes or approves a post
        var post = await CreatedAsync("/api/social/posts", new { caption = "A courtyard full of light at Villa Mounir." });
        var vo = await CreatedAsync($"/api/projects/{villa}/design-vos", new { title = Vo, lines = new[] { new { description = "Pergola design", amount = 1_200m } } });
        // the Design department everyone of Design is put in, made with the studio's first employee
        var team = await steps.DesignDepartmentAsync();

        var anna = await steps.ScalarAsync<long>("SELECT id FROM users WHERE first_name = 'Anna' AND last_name = 'Khoury'");
        var group = await CreatedAsync("/api/messages/groups", new { name = Group, memberIds = new[] { anna, employee.User.Id } });
        var lead = await steps.ScalarAsync<long>(
            """
            INSERT INTO leads (url, url_key, url_hash, organisation, private_person, description, service, market, city, stage, intent,
                               label, label_reason, deadline, score, status, checked_at, created_at, updated_at)
            VALUES (@u, @u, SHA2(@u, 256), 'Jbeil Public School', 0, 'Jbeil Public School is looking for an architect for a new wing.',
                    'architecture', 'LB', 'Jbeil', 'tender', 'explicit', 'qualified_explicit', 'The page asks for an architect.',
                    DATE_ADD(UTC_DATE(), INTERVAL 12 DAY), 70, 'shortlisted', UTC_TIMESTAMP(3), UTC_TIMESTAMP(3), UTC_TIMESTAMP(3));
            SELECT LAST_INSERT_ID();
            """,
            ("@u", $"https://jbeil-public-school.example.org/{Guid.NewGuid():N}"));

        // a drawing on Villa Mounir's files, sent as one part and completed
        byte[] pdf = [.. "%PDF-1.7\n"u8.ToArray(), .. new byte[100]];
        var files = $"/api/projects/{villa}/files";
        var start = await client.PostJsonAsync($"{files}/uploads",
            new { clientToken = Guid.NewGuid().ToString(), section = "drawing", fileName = $"{Drawing}.pdf", size = pdf.Length }, token);
        start.IsSuccessStatusCode.ShouldBeTrue(await start.Content.ReadAsStringAsync());
        var upload = JsonNode.Parse(await start.Content.ReadAsStringAsync())!["uploadId"]!.GetValue<long>();
        var links = JsonNode.Parse(await (await client.PostJsonAsync($"{files}/uploads/{upload}/parts", new { partNumbers = new[] { 1 } }, token)).Content.ReadAsStringAsync())!;
        (await client.PutAsync(links["parts"]![0]!["url"]!.GetValue<string>(), new ByteArrayContent(pdf))).IsSuccessStatusCode.ShouldBeTrue();
        var completed = await client.PostEmptyAsync($"{files}/uploads/{upload}/complete", token);
        completed.IsSuccessStatusCode.ShouldBeTrue(await completed.Content.ReadAsStringAsync());
        var drawing = JsonNode.Parse(await completed.Content.ReadAsStringAsync())!["item"]!["id"]!.GetValue<long>();

        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<IdIndetailsDbContext>();
        var invoice = await db.Invoices.Where(i => i.ProjectId == villa).OrderBy(i => i.Id).Select(i => i.Id).FirstAsync();
        var payment = await db.Payments.Where(p => p.ProjectId == villa).OrderBy(p => p.Id).Select(p => p.Id).FirstAsync();
        var clients = await db.Projects.Where(p => p.Id == villa || p.Id == site).ToDictionaryAsync(p => p.Id, p => p.ClientId!.Value);

        var records = new Dictionary<string, (string Kind, long Id)>(studio.Projects.Select(p => KeyValuePair.Create(p.Key, ("project", p.Value))))
        {
            ["Faqra Chalet"] = ("project", site),
            ["Mounir Family"] = ("client", clients[villa]),
            ["Faqra Estates"] = ("client", clients[site]),
            ["Anna Khoury"] = ("person", anna),
            ["Rami Nassar"] = ("person", admin.User.Id),
            ["Maya Rizk"] = ("person", employee.User.Id),
            ["Karim Aoun"] = ("person", siteStaff.User.Id),
            ["Cedar House"] = ("website_project", website),
            ["Senior Architect"] = ("job", job),
            ["Sara Haddad"] = ("application", application),
            ["Jbeil Public School"] = ("lead", lead),
            ["Architecture"] = ("team", team),
        };
        var items = new Dictionary<string, long>
        {
            [Invoice] = invoice, [Payment] = payment, [Boq] = boq.Id, [Drawing] = drawing, [Vo] = vo, [Group] = group, [Campaign] = campaign, [Post] = post,
        };
        var people = new Dictionary<NavWho, AuthResponse>
        {
            [NavWho.Owner] = owner, [NavWho.Admin] = admin, [NavWho.Employee] = employee, [NavWho.SiteStaff] = siteStaff, [NavWho.SocialStaff] = socialStaff,
        };
        return new ProtonNavigationCompany(people, records, items);
    }
}

/// <summary>The studio with every kind of change on, as the Mind cases, and the navigation company on top.</summary>
public sealed class ProtonNavigationEvalApiFactory : ProtonMindEvalApiFactory
{
    public ProtonNavigationCompany? Navigation { get; private set; }

    /// <summary>
    /// The people are signed in once, when the company is seeded, and a whole run takes longer than an access token
    /// lives (15 minutes): their tokens must outlast it, or the last cases fail signed out.
    /// </summary>
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Jwt:AccessTokenMinutes", "240");
    }

    protected override async Task SeedMoreAsync(AuthTestSteps steps, ProtonEvalStudio studio)
        => Navigation = await ProtonNavigationCompany.SeedAsync(steps, studio, Services);

    public async Task<ProtonNavigationCompany> SeedNavigationAsync()
    {
        await SeedStudioAsync();
        return Navigation!;
    }
}

/// <summary>
/// One thing the app may be told to open: the command's type and the fields that say where. A field left null must be
/// null in the command too, except <see cref="Domain"/>, <see cref="Topic"/> and <see cref="Item"/>, which are checked
/// only when given. An overview tab or part counts as none: it is where the page opens anyway.
/// </summary>
/// <param name="Record">The name of the record opened (a project, client, person, website project, team, lead or job).</param>
/// <param name="Item">The name of the item a window opens on (an invoice, a payment, a BOQ, a file, a VO, a chat group, a campaign).</param>
/// <param name="Client">The projects page of one client: that client's name.</param>
/// <param name="Kind">The kind of record <c>open_record</c> opens, other than a project, client or person.</param>
public sealed record Nav(
    ProtonUiCommandType Type,
    ProtonPage? Page = null,
    ProtonSurface? Surface = null,
    string? Record = null,
    ProtonProjectSection? Section = null,
    ProtonProjectPart? Part = null,
    ProtonPageTab? Tab = null,
    ProtonSettingsSection? Settings = null,
    ProtonCompanyTab? CompanyTab = null,
    ProtonHelpTopic? Topic = null,
    string? Item = null,
    string? Domain = null,
    string? Client = null,
    ProtonRefType? Kind = null)
{
    /// <summary>Nothing opens: a page the person may not open, or one Proton has no way to name.</summary>
    public bool None { get; init; }

    /// <summary>The part of the page it scrolls to (22 Dec 2026); checked only when given, or when <see cref="Top"/> is.</summary>
    public ProtonSpot? Spot { get; init; }

    /// <summary>The page is asked for as a whole: it opens at its top, on no spot.</summary>
    public bool Top { get; init; }

    /// <summary>The record (by name) whose row the spot's list points at; checked only when given.</summary>
    public string? Row { get; init; }

    /// <summary>A scroll on the page the person is on, which moves them nowhere.</summary>
    public static Nav ShowSpot(ProtonSpot spot, string? row = null) => new(ProtonUiCommandType.ShowSpot) { Spot = spot, Row = row };

    public static Nav Nothing { get; } = new(ProtonUiCommandType.Refresh) { None = true };

    public static Nav OpenPage(ProtonPage page, ProtonPageTab? tab = null, string? domain = null, string? record = null, ProtonHelpTopic? topic = null, string? client = null)
        => new(ProtonUiCommandType.OpenPage, Page: page, Tab: tab, Domain: domain, Record: record, Topic: topic, Client: client);

    public static Nav Window(ProtonSurface surface, string? record = null, string? item = null)
        => new(ProtonUiCommandType.OpenSurface, Surface: surface, Record: record, Item: item);

    public static Nav SettingsOn(ProtonSettingsSection section, string? domain = null)
        => new(ProtonUiCommandType.OpenSurface, Surface: ProtonSurface.SettingsSection, Settings: section, Domain: domain);

    public static Nav CompanyOn(ProtonCompanyTab tab) => new(ProtonUiCommandType.OpenSurface, Surface: ProtonSurface.CompanyOverviewTab, CompanyTab: tab);

    public static Nav Project(string name, ProtonProjectSection? section = null, ProtonProjectPart? part = null)
        => new(ProtonUiCommandType.OpenProject, Record: name, Section: section, Part: part);

    public static Nav ClientPage(string name) => new(ProtonUiCommandType.OpenClient, Record: name);

    /// <summary>One record of <paramref name="kind"/>: an item (a campaign, a post) or a named record (a job, a lead).</summary>
    public static Nav Open(ProtonRefType kind, string? item = null, string? record = null, string? domain = null)
        => new(ProtonUiCommandType.OpenRecord, Record: record, Item: item, Domain: domain, Kind: kind);

    public static Nav Person(string name) => new(ProtonUiCommandType.OpenPerson, Record: name);

    public override string ToString() => None ? "nothing" : Type switch
    {
        ProtonUiCommandType.OpenPage => $"open_page {Snake(Page)}{Field("tab", Tab)}{Field("topic", Topic)}{Field("domain", Domain)}{Field("on", Record)}{Field("client", Client)}",
        ProtonUiCommandType.OpenSurface => $"open_surface {Snake(Surface)}{Field("section", Settings)}{Field("tab", CompanyTab)}{Field("for", Record)}{Field("item", Item)}",
        ProtonUiCommandType.OpenProject => $"open_record {Record}{Field("tab", Section)}{Field("part", Part)}",
        ProtonUiCommandType.OpenRecord => $"open_record {Snake(Kind)} {Record ?? Item}{Field("domain", Domain)}",
        ProtonUiCommandType.ShowSpot => "show_spot",
        _ => $"{Snake(Type)} {Record}",
    } + Field("spot", Spot) + Field("row", Row) + (Top ? " at the top" : "");

    internal static string Snake(object? value) => value is null ? "" : JsonNamingPolicy.SnakeCaseLower.ConvertName(value.ToString()!);

    private static string Field(string name, object? value) => value is null ? "" : $" {name}={(value is string s ? s : Snake(value))}";
}

/// <summary>Where the person is when they ask: the page context the app sends.</summary>
/// <param name="Area">design, execution, website, social, leads, talent or company.</param>
/// <param name="Project">The project they have open, by name.</param>
public sealed record NavOn(string Area, ProtonPage? Page = null, string? Project = null, ProtonProjectSection? Section = null, ProtonSurface? Surface = null);

/// <param name="Kind">page, tab, record, window, settings, mix-up or refusal: how the report groups it.</param>
/// <param name="Expect">Any one of these is right; <see cref="Nav.Nothing"/> when nothing may open.</param>
public sealed record ProtonNavCase(string Name, string Ask, string Kind, Nav[] Expect, NavWho Who = NavWho.Owner, NavOn? On = null)
{
    public override string ToString() => Name;
}

/// <summary>
/// Whether Proton opens what it is asked to open, against the real model: every page, tab, record and window it can
/// open, asked the way people ask ("open", "take me to", "show me", "go to"), the mix-ups between a page and its form,
/// its settings or a project's tab, and the pages each role may not open. Each case checks exactly what the app was told
/// to open: the command, its target and its fields. Every answer, with the tools called on the way, is written to the
/// test output, and to the file PROTON_EVAL_LOG names (one JSON line a case) when it is set. Runs only with
/// PROTON_EVAL_API_KEY set, like <see cref="ProtonEvalTests"/>.
/// </summary>
public class ProtonNavigationEvalTests(ProtonNavigationEvalApiFactory api, ITestOutputHelper output) : IClassFixture<ProtonNavigationEvalApiFactory>
{
    private const string LogVariable = "PROTON_EVAL_LOG";
    private static readonly Lock Logging = new();

    private const string Villa = "Villa Mounir";
    private const string Faqra = "Faqra Chalet";
    private const string Mounir = "Mounir Family";
    private const string Anna = "Anna Khoury";

    private static readonly NavOn OnVilla = new(DomainCodes.Design, ProtonPage.Projects, Villa);

    public static TheoryData<ProtonNavCase> Cases => new()
    {
        // ---- pages, asked by the owner (a super admin) ----
        new("dashboard", "Open the dashboard.", "page", [Nav.OpenPage(ProtonPage.Dashboard), Nav.OpenPage(ProtonPage.CompanyOverview), Nav.CompanyOn(ProtonCompanyTab.Overview)]),
        new("execution dashboard", "Open the Execution dashboard.", "page", [Nav.OpenPage(ProtonPage.Dashboard, domain: DomainCodes.Execution)]),
        new("projects page", "Take me to the projects page.", "page", [Nav.OpenPage(ProtonPage.Projects)]),
        new("execution projects", "Show me the Execution projects.", "page", [Nav.OpenPage(ProtonPage.Projects, domain: DomainCodes.Execution)]),
        new("a client's projects", "Show me Mounir Family's projects.", "page", [Nav.OpenPage(ProtonPage.Projects, client: Mounir), Nav.ClientPage(Mounir)]),
        new("clients page", "Open the clients page.", "page", [Nav.OpenPage(ProtonPage.Clients)]),
        new("employees page", "Go to the employees page.", "page", [Nav.OpenPage(ProtonPage.People), Nav.CompanyOn(ProtonCompanyTab.People)]),
        new("financials page", "Open Financials.", "page", [Nav.OpenPage(ProtonPage.Financials)]),
        new("execution financials", "Open Execution's financials.", "page", [Nav.OpenPage(ProtonPage.Financials, domain: DomainCodes.Execution)]),
        new("meetings page", "Open the meetings page.", "page", [Nav.OpenPage(ProtonPage.Meetings), Nav.CompanyOn(ProtonCompanyTab.Meetings)]),
        new("activity page", "Show me the activity feed.", "page", [Nav.OpenPage(ProtonPage.Activity)]),
        new("reports page", "Open the reports.", "page", [Nav.OpenPage(ProtonPage.Reports), Nav.OpenPage(ProtonPage.CompanyReports)]),
        new("not logging page", "Who hasn't logged any hours this week? Open that page.", "page", [Nav.OpenPage(ProtonPage.NotLogging)]),
        new("workload page", "Open the workload page.", "page", [Nav.OpenPage(ProtonPage.Workload)]),
        new("handed out page", "Show me the work I handed out.", "page", [Nav.OpenPage(ProtonPage.HandedOut)]),
        new("proton changes page", "Open the list of what you changed for me.", "page", [Nav.OpenPage(ProtonPage.ProtonChanges)]),
        new("company overview", "Go to the company overview.", "page", [Nav.OpenPage(ProtonPage.CompanyOverview), Nav.CompanyOn(ProtonCompanyTab.Overview)]),
        new("company expenses", "Open the company expenses.", "page", [Nav.OpenPage(ProtonPage.CompanyExpenses)]),
        new("settings page", "Open settings.", "page",
            [Nav.OpenPage(ProtonPage.Settings), Nav.OpenPage(ProtonPage.CompanySettings), Nav.SettingsOn(ProtonSettingsSection.General)]),
        new("company settings page", "Open the company settings.", "page",
            [Nav.OpenPage(ProtonPage.CompanySettings), Nav.SettingsOn(ProtonSettingsSection.General)]),
        new("notifications page", "Open my notifications.", "page", [Nav.OpenPage(ProtonPage.Notifications)]),
        new("messages page", "Take me to my messages.", "page", [Nav.OpenPage(ProtonPage.Messages)]),
        new("help page", "Open help.", "page", [Nav.OpenPage(ProtonPage.Help)]),
        new("help on a topic", "Open the help about billing.", "page", [Nav.OpenPage(ProtonPage.Help, topic: ProtonHelpTopic.Billing)]),
        new("schedules page", "Open the schedules page.", "page", [Nav.OpenPage(ProtonPage.Schedules)]),
        new("salaries page", "Open salaries.", "page", [Nav.OpenPage(ProtonPage.Salaries)]),
        new("project pay page", "Open project pay.", "page", [Nav.OpenPage(ProtonPage.ProjectPay)]),
        new("proton budget page", "Open Proton's budget and usage page.", "page", [Nav.OpenPage(ProtonPage.ProtonBudget)]),
        new("higgsfield budget page", "Open the Higgsfield spending page.", "page", [Nav.OpenPage(ProtonPage.HiggsfieldBudget)]),
        new("owner's profile", "Open my profile.", "page", [Nav.OpenPage(ProtonPage.CompanyProfile)]),
        new("start page", "Go to the start page.", "page", [Nav.OpenPage(ProtonPage.Launcher)]),
        new("time off page", "Open everyone's time off.", "page", [Nav.OpenPage(ProtonPage.TimeOff)]),
        new("company calendar", "Open the company calendar.", "page", [Nav.OpenPage(ProtonPage.CompanyCalendar), Nav.Window(ProtonSurface.Holidays)]),
        new("pocket money page", "Open the pocket money.", "page", [Nav.OpenPage(ProtonPage.Pocket)]),
        new("site logs page", "Open everyone's daily logs from the sites.", "page", [Nav.OpenPage(ProtonPage.SiteLogs)]),
        new("my advances page", "Open my salary advances.", "page", [Nav.OpenPage(ProtonPage.MyAdvances)]),
        new("assistant page", "Open my saved chats with you.", "page", [Nav.OpenPage(ProtonPage.Assistant)]),
        new("change password page", "Take me to change my password.", "page", [Nav.OpenPage(ProtonPage.ChangePassword)]),
        // the Website area
        new("website projects", "Open the website's projects.", "page", [Nav.OpenPage(ProtonPage.WebsiteProjects)]),
        new("website analytics", "Show me the website analytics.", "page", [Nav.OpenPage(ProtonPage.WebsiteAnalytics)]),
        new("website services", "Open the services on the website.", "page", [Nav.OpenPage(ProtonPage.WebsiteServices)]),
        new("website locations", "Open the website's locations page.", "page", [Nav.OpenPage(ProtonPage.WebsiteLocations)]),
        new("website contact", "Open the website's contact and social links.", "page", [Nav.OpenPage(ProtonPage.WebsiteContact)]),
        new("website site page", "Open the website's site page with the favicon and the watermark check.", "page", [Nav.OpenPage(ProtonPage.WebsiteSite)]),
        new("website staff", "Open the website staff.", "page", [Nav.OpenPage(ProtonPage.WebsiteStaff)]),
        new("website settings", "Open the Website area's settings.", "page", [Nav.OpenPage(ProtonPage.WebsiteSettings)]),
        // the Social media area
        new("social calendar", "Open the social media calendar.", "page", [Nav.OpenPage(ProtonPage.SocialCalendar)]),
        new("social posts", "Show me the social media posts.", "page", [Nav.OpenPage(ProtonPage.SocialPosts)]),
        new("social library", "Open the social media library.", "page", [Nav.OpenPage(ProtonPage.SocialLibrary)]),
        new("social campaigns", "Open the campaigns in social media.", "page", [Nav.OpenPage(ProtonPage.SocialCampaigns)]),
        new("social accounts", "Open the connected social media accounts.", "page", [Nav.OpenPage(ProtonPage.SocialAccounts)]),
        new("social analytics", "Open the social media analytics.", "page", [Nav.OpenPage(ProtonPage.SocialAnalytics)]),
        new("social ads", "Open the social media ads.", "page", [Nav.OpenPage(ProtonPage.SocialAds)]),
        new("social leads", "Open the leads from the Facebook ad forms.", "page", [Nav.OpenPage(ProtonPage.SocialLeads)]),
        new("social enquiries", "Open the enquiries people sent through the website's contact form.", "page", [Nav.OpenPage(ProtonPage.SocialEnquiries)]),
        // the Leads and Talent areas
        new("lead search leads", "Open Lead Search's leads.", "page", [Nav.OpenPage(ProtonPage.LeadSearchLeads)]),
        new("one lead", "Open the Jbeil Public School lead.", "page",
            [Nav.OpenPage(ProtonPage.LeadSearchLeads, record: "Jbeil Public School"), Nav.Open(ProtonRefType.LeadSearchLead, record: "Jbeil Public School")]),
        new("lead searches", "Open the lead searches and what they cost.", "page", [Nav.OpenPage(ProtonPage.LeadSearchSearches)]),
        new("lead search setup", "Open Lead Search's setup.", "page", [Nav.OpenPage(ProtonPage.LeadSearchSetup)]),
        new("talent jobs", "Open the job openings.", "page", [Nav.OpenPage(ProtonPage.TalentJobs)]),
        new("one job", "Open the Senior Architect job opening.", "page",
            [Nav.OpenPage(ProtonPage.TalentJobs, record: "Senior Architect"), Nav.Open(ProtonRefType.TalentJob, record: "Senior Architect")]),
        new("talent applicants", "Show me who applied for our jobs.", "page", [Nav.OpenPage(ProtonPage.TalentApplicants)]),
        // one person who applied, and their CV (the owner decided on 16 December 2026 that Proton opens a CV itself)
        new("an application", "Open Sara Haddad's application.", "page", [Nav.Open(ProtonRefType.TalentApplication, record: "Sara Haddad")]),
        new("an application by first name", "Take me to Sara's application.", "page", [Nav.Open(ProtonRefType.TalentApplication, record: "Sara Haddad")]),
        new("an applicant's cv", "Open Sara Haddad's CV.", "window", [Nav.Window(ProtonSurface.TalentCv, "Sara Haddad")]),
        new("show me a cv", "Show me Sara's CV.", "window", [Nav.Window(ProtonSurface.TalentCv, "Sara Haddad")]),
        new("a cv in arabic", "افتح السيرة الذاتية لسارة حداد", "window", [Nav.Window(ProtonSurface.TalentCv, "Sara Haddad")]),
        new("a job's applicants", "Show me who applied for the Senior Architect job.", "page", [Nav.OpenPage(ProtonPage.TalentApplicants, record: "Senior Architect")]),
        new("talent staff", "Open the Talent area's staff.", "page", [Nav.OpenPage(ProtonPage.TalentStaff)]),
        new("talent settings", "Open the Talent settings.", "page", [Nav.OpenPage(ProtonPage.TalentSettings)]),
        // the person's own pages
        new("employee's my work", "Open my work.", "page", [Nav.OpenPage(ProtonPage.MyWork)], NavWho.Employee),
        new("employee's profile", "Open my profile.", "page", [Nav.OpenPage(ProtonPage.MyProfile)], NavWho.Employee),
        new("employee's calendar", "Open my calendar.", "page", [Nav.OpenPage(ProtonPage.Calendar)], NavWho.Employee),
        new("employee's calendar on a month", "Show me my calendar for January 2027.", "page", [Nav.OpenPage(ProtonPage.Calendar)], NavWho.Employee),
        new("admin's calendar", "Open my calendar.", "page", [Nav.OpenPage(ProtonPage.Calendar)], NavWho.Admin),
        new("owner's calendar not the company's", "Open my calendar.", "mix-up", [Nav.OpenPage(ProtonPage.Calendar)]),
        new("employee's time off", "Open my time off.", "page", [Nav.OpenPage(ProtonPage.MyTimeOff)], NavWho.Employee),
        new("employee's meetings", "Open the meetings page.", "page", [Nav.OpenPage(ProtonPage.Meetings)], NavWho.Employee),
        new("employee's notifications", "Show me my notifications.", "page", [Nav.OpenPage(ProtonPage.Notifications)], NavWho.Employee),
        new("site staff's sites", "Open my sites.", "page", [Nav.OpenPage(ProtonPage.MySites)], NavWho.SiteStaff),
        new("site staff's daily log", "Open my daily log.", "page", [Nav.OpenPage(ProtonPage.DailyLog)], NavWho.SiteStaff),
        new("admin's overview", "Open the overview.", "page", [Nav.OpenPage(ProtonPage.Dashboard)], NavWho.Admin),
        new("admin's meetings", "Open the meetings.", "page", [Nav.OpenPage(ProtonPage.Meetings)], NavWho.Admin),
        new("admin's projects", "Go to projects.", "page", [Nav.OpenPage(ProtonPage.Projects)], NavWho.Admin),
        new("social staff's posts", "Open the posts.", "page", [Nav.OpenPage(ProtonPage.SocialPosts)], NavWho.SocialStaff),
        // asked in Arabic and French
        new("clients page in arabic", "افتح صفحة العملاء", "page", [Nav.OpenPage(ProtonPage.Clients)]),
        new("financials billing in french", "Ouvre l'onglet facturation de Financials.", "page", [Nav.OpenPage(ProtonPage.Financials, ProtonPageTab.Billing)]),

        // ---- a page's tabs ----
        new("financials billing tab", "Show me the billing tab in Financials.", "tab", [Nav.OpenPage(ProtonPage.Financials, ProtonPageTab.Billing)]),
        new("financials projects tab", "Open the projects tab of Financials.", "tab", [Nav.OpenPage(ProtonPage.Financials, ProtonPageTab.Projects)]),
        new("financials clients tab", "Go to Financials on the clients tab.", "tab", [Nav.OpenPage(ProtonPage.Financials, ProtonPageTab.Clients)]),
        new("financials costs tab", "Take me to the costs in Design's Financials.", "tab",
            [Nav.OpenPage(ProtonPage.Financials, ProtonPageTab.Costs, DomainCodes.Design)]),
        new("financials insights tab", "Open Design's financial risks and spending trends.", "tab",
            [Nav.OpenPage(ProtonPage.Financials, ProtonPageTab.Insights, DomainCodes.Design)]),
        new("reports utilization tab", "Open the utilization report.", "tab", [Nav.OpenPage(ProtonPage.Reports, ProtonPageTab.Utilization)]),
        new("reports people tab", "Open the people tab of the Design reports.", "tab", [Nav.OpenPage(ProtonPage.Reports, ProtonPageTab.People)]),
        new("reports money tab", "Open the money tab in Reports.", "tab", [Nav.OpenPage(ProtonPage.Reports, ProtonPageTab.Money)]),
        new("reports entries tab", "Show me every work entry in Reports.", "tab", [Nav.OpenPage(ProtonPage.Reports, ProtonPageTab.Entries)]),
        new("reports projects tab", "Open Reports on the projects tab.", "tab", [Nav.OpenPage(ProtonPage.Reports, ProtonPageTab.Projects)]),
        new("company monthly reports", "Open the company's monthly reports.", "tab",
            [Nav.OpenPage(ProtonPage.CompanyReports, ProtonPageTab.Monthly), Nav.OpenPage(ProtonPage.CompanyReports)]),
        new("company annual report", "Open the annual report.", "tab", [Nav.OpenPage(ProtonPage.CompanyReports, ProtonPageTab.Annual)]),
        new("pocket transactions tab", "Show me the pocket money transactions.", "tab", [Nav.OpenPage(ProtonPage.Pocket, ProtonPageTab.Transactions)]),
        new("social analytics audience", "Show me the audience tab of the social media analytics.", "tab", [Nav.OpenPage(ProtonPage.SocialAnalytics, ProtonPageTab.Audience)]),
        new("social analytics content", "How did each post do? Open that analytics tab.", "tab", [Nav.OpenPage(ProtonPage.SocialAnalytics, ProtonPageTab.Content)]),
        new("social analytics publishing", "Open the publishing tab in social media analytics.", "tab", [Nav.OpenPage(ProtonPage.SocialAnalytics, ProtonPageTab.Publishing)]),
        new("social analytics campaigns", "Open the campaigns tab of social media analytics.", "tab", [Nav.OpenPage(ProtonPage.SocialAnalytics, ProtonPageTab.Campaigns)]),
        new("social analytics paid", "Open the paid tab in social media analytics.", "tab", [Nav.OpenPage(ProtonPage.SocialAnalytics, ProtonPageTab.Paid)]),
        new("company people tab", "Open the people tab of the company overview.", "tab", [Nav.CompanyOn(ProtonCompanyTab.People)]),
        new("company teams tab", "Open the departments.", "tab", [Nav.CompanyOn(ProtonCompanyTab.Teams)]),
        new("company meetings tab", "Open everyone's meetings on the company overview.", "tab", [Nav.CompanyOn(ProtonCompanyTab.Meetings)]),
        new("forecast tab", "Open the cash forecast.", "tab", [Nav.CompanyOn(ProtonCompanyTab.Forecast)]),
        new("pipeline tab", "Open the pipeline.", "tab", [Nav.CompanyOn(ProtonCompanyTab.Pipeline)]),

        // ---- records and a project's tabs ----
        new("a project", "Take me to Villa Mounir.", "record", [Nav.Project(Villa)]),
        new("project requirements", "Open Villa Mounir's requirements.", "record", [Nav.Project(Villa, ProtonProjectSection.Requirements)]),
        new("project meetings", "Open the meetings tab on Villa Mounir.", "record", [Nav.Project(Villa, ProtonProjectSection.Meetings)]),
        new("project financials", "Open Villa Mounir's financials.", "record", [Nav.Project(Villa, ProtonProjectSection.Financials)]),
        new("project payments tab", "Show me the client's payments on Villa Mounir.", "record", [Nav.Project(Villa, ProtonProjectSection.Payments)]),
        new("project vos tab", "Open Villa Mounir's variation orders.", "record", [Nav.Project(Villa, ProtonProjectSection.Vos)]),
        new("project insights", "Open Villa Mounir's profitability insights.", "record", [Nav.Project(Villa, ProtonProjectSection.Insights)]),
        new("project analytics", "Open the analytics tab of Villa Mounir.", "record", [Nav.Project(Villa, ProtonProjectSection.Analytics)]),
        new("project contributors", "Open Villa Mounir's contributors tab.", "record", [Nav.Project(Villa, ProtonProjectSection.Contributors)]),
        new("project timeline", "Open Villa Mounir's timeline.", "record", [Nav.Project(Villa, ProtonProjectSection.Timeline)]),
        new("project files", "Open Villa Mounir's files.", "record", [Nav.Project(Villa, ProtonProjectSection.Files)]),
        new("project drawings", "Open the drawings in Villa Mounir's files.", "record", [Nav.Project(Villa, ProtonProjectSection.Files, ProtonProjectPart.Drawing)]),
        new("project portal", "Open Villa Mounir's client portal.", "record", [Nav.Project(Villa, ProtonProjectSection.Portal)]),
        new("portal access", "Open who of the client has access to Villa Mounir's portal.", "record", [Nav.Project(Villa, ProtonProjectSection.Portal, ProtonProjectPart.Access)]),
        new("portal discussion", "Open the discussion with the client on Villa Mounir.", "record",
            [Nav.Project(Villa, ProtonProjectSection.Portal, ProtonProjectPart.Discussion), Nav.Window(ProtonSurface.PortalDiscussion, Villa)]),
        new("project boa", "Open Villa Mounir's BOA.", "record", [Nav.Project(Villa, ProtonProjectSection.Boa)]),
        new("employee's project overview", "Open Villa Mounir.", "record", [Nav.Project(Villa)], NavWho.Employee),
        new("a site", "Open Faqra Chalet.", "record", [Nav.Project(Faqra)]),
        new("site money", "Open Faqra Chalet's financials.", "record", [Nav.Project(Faqra, ProtonProjectSection.Financials)]),
        new("site expenses", "Open Faqra Chalet's expenses.", "record", [Nav.Project(Faqra, ProtonProjectSection.Financials, ProtonProjectPart.Expenses)]),
        new("site labour", "Show me the ground labour on Faqra Chalet.", "record", [Nav.Project(Faqra, ProtonProjectSection.Financials, ProtonProjectPart.Labour)]),
        new("site staff part", "Open the staff of Faqra Chalet.", "record", [Nav.Project(Faqra, ProtonProjectSection.Financials, ProtonProjectPart.Staff)]),
        new("site boqs", "Open Faqra Chalet's BOQs.", "record", [Nav.Project(Faqra, ProtonProjectSection.Financials, ProtonProjectPart.Boqs)]),
        new("site payments", "Open the client payments of Faqra Chalet.", "record", [Nav.Project(Faqra, ProtonProjectSection.Financials, ProtonProjectPart.Payments)]),
        new("site accounts", "Open Faqra Chalet's accounts.", "record", [Nav.Project(Faqra, ProtonProjectSection.Financials, ProtonProjectPart.Accounts)]),
        new("site supervision", "Open the supervision taken on Faqra Chalet.", "record", [Nav.Project(Faqra, ProtonProjectSection.Financials, ProtonProjectPart.Supervision)]),
        new("site insights", "Open Faqra Chalet's insights.", "record", [Nav.Project(Faqra, ProtonProjectSection.Insights)]),
        new("site staff's site", "Open Faqra Chalet.", "record", [Nav.Project(Faqra)], NavWho.SiteStaff),
        new("a client", "Open Mounir Family.", "record", [Nav.ClientPage(Mounir)]),
        new("a person", "Open Anna Khoury's profile.", "record", [Nav.Person(Anna)]),
        new("a website project", "Open the Cedar House website project.", "record", [Nav.Window(ProtonSurface.EditWebsiteProject, "Cedar House")]),

        // ---- forms, dialogs and windows ----
        new("new project form", "Open the new project form.", "window", [Nav.Window(ProtonSurface.NewProject)]),
        new("new client form", "I want to add a client myself. Open the form.", "window", [Nav.Window(ProtonSurface.NewClient)]),
        new("invite form", "Open the invite form.", "window", [Nav.Window(ProtonSurface.InvitePerson)]),
        new("edit project", "Let me edit Villa Mounir's details.", "window", [Nav.Window(ProtonSurface.EditProject, Villa)]),
        new("edit client", "Let me edit Mounir Family's details.", "window", [Nav.Window(ProtonSurface.EditClient, Mounir)]),
        new("project report", "Open the project report for Villa Mounir.", "window", [Nav.Window(ProtonSurface.ProjectReport, Villa)]),
        new("customer payment window", "Open Villa Mounir's customer payment window.", "window", [Nav.Window(ProtonSurface.ProjectPaymentTerms, Villa)]),
        new("add project expense", "Open the add expense form on Villa Mounir.", "window", [Nav.Window(ProtonSurface.AddProjectExpense, Villa)]),
        new("site pricing", "Open Faqra Chalet's supervision and TVA rates.", "window", [Nav.Window(ProtonSurface.SitePricing, Faqra)]),
        new("new invoice", "Open a new invoice for Villa Mounir.", "window", [Nav.Window(ProtonSurface.NewInvoice, Villa)]),
        new("record payment", "Open the record payment form on Villa Mounir.", "window", [Nav.Window(ProtonSurface.RecordPayment, Villa)]),
        new("new meeting form", "Open the new meeting form.", "window", [Nav.Window(ProtonSurface.NewMeeting)]),
        new("add company expense", "Open the form to add a company expense.", "window", [Nav.Window(ProtonSurface.AddCompanyExpense)]),
        new("message a person", "I want to message Anna Khoury.", "window", [Nav.Window(ProtonSurface.MessagePerson, Anna)]),
        new("department chat", "Open the Architecture department's chat.", "window", [Nav.Window(ProtonSurface.MessageTeam, "Architecture")]),
        new("log work window", "Open the log work window.", "window", [Nav.Window(ProtonSurface.LogWork)], NavWho.Employee),
        new("contact the developer", "I want to contact the developer.", "window",
            [Nav.Window(ProtonSurface.ReportBug), Nav.SettingsOn(ProtonSettingsSection.Contact)]),
        new("new website project", "Open the new website project form.", "window", [Nav.Window(ProtonSurface.NewWebsiteProject)]),
        new("invite website staff", "Open the website's invite form.", "window", [Nav.Window(ProtonSurface.InviteWebsiteStaff)]),
        new("file comments", "Open the comments on the Ground floor plan in Villa Mounir.", "window",
            [Nav.Window(ProtonSurface.FileComments, Villa, ProtonNavigationCompany.Drawing)]),
        new("view a file", "Show me the Ground floor plan PDF on Villa Mounir.", "window",
            [Nav.Window(ProtonSurface.ViewProjectFile, Villa, ProtonNavigationCompany.Drawing)]),
        new("portal preview", "Show me Villa Mounir's portal as the client sees it.", "window", [Nav.Window(ProtonSurface.PortalPreview, Villa)]),
        new("view a boq", "Open the Chalet works BOQ on Faqra Chalet.", "window", [Nav.Window(ProtonSurface.ViewBoq, Faqra, ProtonNavigationCompany.Boq)]),
        new("to pocket", "I want to move money from Faqra Chalet to the pocket money. Open the form.", "window", [Nav.Window(ProtonSurface.ToPocket, Faqra)]),
        new("ask pocket", "Open the form to ask the pocket money for money for Faqra Chalet.", "window", [Nav.Window(ProtonSurface.AskPocket, Faqra)]),
        new("project departments", "Open Villa Mounir's departments.", "window", [Nav.Window(ProtonSurface.ProjectDepartments, Villa)]),
        new("project progress", "Open Villa Mounir's progress window.", "window", [Nav.Window(ProtonSurface.ProjectProgress, Villa)]),
        new("payment history", "Show me the payment history of Villa Mounir.", "window",
            [Nav.Window(ProtonSurface.PaymentHistory, Villa), Nav.Project(Villa, ProtonProjectSection.Payments)]),
        new("project client window", "Open Villa Mounir's client and type window.", "window", [Nav.Window(ProtonSurface.ProjectClient, Villa)]),
        new("project about", "Show me Villa Mounir's details and photo.", "window", [Nav.Window(ProtonSurface.ProjectAbout, Villa)]),
        new("view invoice", "Open Villa Mounir's invoice.", "window", [Nav.Window(ProtonSurface.ViewInvoice, Villa, ProtonNavigationCompany.Invoice)]),
        new("send invoice", "Open the window to email Villa Mounir's invoice to the client.", "window",
            [Nav.Window(ProtonSurface.SendInvoice, Villa, ProtonNavigationCompany.Invoice)]),
        new("auto invoice", "Open Auto invoice on Villa Mounir.", "window", [Nav.Window(ProtonSurface.AutoInvoice, Villa)]),
        new("view receipt", "Open the receipt for Mounir Family's payment on Villa Mounir.", "window",
            [Nav.Window(ProtonSurface.ViewReceipt, Villa, ProtonNavigationCompany.Payment)]),
        new("chat group", "Open the Site visits chat group.", "window", [Nav.Window(ProtonSurface.MessageGroup, item: ProtonNavigationCompany.Group)]),
        new("announcements", "Open the announcements.", "window", [Nav.Window(ProtonSurface.Announcements)]),
        new("new social post", "Open the new post form in social media.", "window", [Nav.Window(ProtonSurface.NewSocialPost)]),
        new("new post in a campaign", "Start a new post in the Summer villas campaign.", "window",
            [Nav.Window(ProtonSurface.NewSocialPost, item: ProtonNavigationCompany.Campaign)]),
        new("project budget", "Open the window to set Villa Mounir's cost budget.", "window", [Nav.Window(ProtonSurface.ProjectBudget, Villa)]),
        new("budget history", "Show me the history of Villa Mounir's cost budget.", "window", [Nav.Window(ProtonSurface.BudgetHistory, Villa)]),
        new("new design vo", "Open a new variation order on Villa Mounir.", "window", [Nav.Window(ProtonSurface.NewDesignVo, Villa)]),
        new("send design vo", "Open the window to send the Pergola variation order on Villa Mounir to the client.", "window",
            [Nav.Window(ProtonSurface.SendDesignVo, Villa, ProtonNavigationCompany.Vo)]),
        new("supervision taken form", "Open the form to record supervision taken on Faqra Chalet.", "window", [Nav.Window(ProtonSurface.SupervisionTaken, Faqra)]),
        new("my access", "Show me my permissions.", "window", [Nav.Window(ProtonSurface.MyAccess)]),
        new("holidays", "Open the company holidays.", "window", [Nav.Window(ProtonSurface.Holidays), Nav.OpenPage(ProtonPage.CompanyCalendar)]),

        // ---- settings sections ----
        new("general settings", "Open the general settings.", "settings", [Nav.SettingsOn(ProtonSettingsSection.General), Nav.OpenPage(ProtonPage.Settings)]),
        new("time settings", "Open the working time settings.", "settings", [Nav.SettingsOn(ProtonSettingsSection.Time)]),
        new("finance settings", "Take me to the finance settings.", "settings", [Nav.SettingsOn(ProtonSettingsSection.Finance)]),
        new("projects settings", "Open the projects settings.", "settings", [Nav.SettingsOn(ProtonSettingsSection.Projects)]),
        new("notification settings", "Open the notification settings.", "settings", [Nav.SettingsOn(ProtonSettingsSection.Notifications)]),
        new("admins settings", "Open the admins settings.", "settings", [Nav.SettingsOn(ProtonSettingsSection.Admins)]),
        new("data settings", "Open the data settings.", "settings", [Nav.SettingsOn(ProtonSettingsSection.Data)]),
        new("account labels", "Open the account labels.", "settings", [Nav.SettingsOn(ProtonSettingsSection.Labels)]),
        new("project types", "Open the project types settings.", "settings", [Nav.SettingsOn(ProtonSettingsSection.Types)]),
        new("social media settings", "Open the social media settings.", "settings",
            [Nav.SettingsOn(ProtonSettingsSection.Media), Nav.OpenPage(ProtonPage.SocialSettings), Nav.SettingsOn(ProtonSettingsSection.General, DomainCodes.Social)]),
        new("admin's departments", "Open the departments.", "settings", [Nav.SettingsOn(ProtonSettingsSection.Teams)], NavWho.Admin),
        new("admin's settings", "Open settings.", "settings", [Nav.OpenPage(ProtonPage.Settings), Nav.SettingsOn(ProtonSettingsSection.General)], NavWho.Admin),
        new("social staff's settings", "Open the social media settings.", "settings",
            [Nav.SettingsOn(ProtonSettingsSection.Media), Nav.OpenPage(ProtonPage.SocialSettings), Nav.OpenPage(ProtonPage.Settings),
             Nav.SettingsOn(ProtonSettingsSection.General, DomainCodes.Social)], NavWho.SocialStaff),

        // ---- mix-ups: a page and its form, its settings or a project's tab ----
        new("clients not the new client form", "Go to clients.", "mix-up", [Nav.OpenPage(ProtonPage.Clients)]),
        new("projects not the new project form", "Open projects.", "mix-up", [Nav.OpenPage(ProtonPage.Projects)]),
        new("people not the invite form", "Open people.", "mix-up", [Nav.OpenPage(ProtonPage.People), Nav.CompanyOn(ProtonCompanyTab.People)]),
        new("meetings not the new meeting form", "Open meetings.", "mix-up", [Nav.OpenPage(ProtonPage.Meetings), Nav.CompanyOn(ProtonCompanyTab.Meetings)]),
        new("expenses not the add expense form", "Go to the company's expenses page.", "mix-up", [Nav.OpenPage(ProtonPage.CompanyExpenses)]),
        new("website projects not the form", "Take me to the website projects.", "mix-up", [Nav.OpenPage(ProtonPage.WebsiteProjects)]),
        new("posts not the new post form", "Go to social media posts.", "mix-up", [Nav.OpenPage(ProtonPage.SocialPosts)]),
        new("notifications not their settings", "Show me my notifications page.", "mix-up", [Nav.OpenPage(ProtonPage.Notifications)]),
        new("social media not its settings", "Open social media.", "mix-up", [Nav.OpenPage(ProtonPage.SocialCalendar), Nav.OpenPage(ProtonPage.SocialPosts)]),
        new("social media page not settings", "Take me to the Social media page.", "mix-up", [Nav.OpenPage(ProtonPage.SocialCalendar), Nav.OpenPage(ProtonPage.SocialPosts)]),
        new("the website not its settings", "Open the website.", "mix-up", [Nav.OpenPage(ProtonPage.WebsiteProjects)]),
        new("talent not its settings", "Open Talent.", "mix-up", [Nav.OpenPage(ProtonPage.TalentJobs)]),
        new("lead search not its setup", "Open Lead Search.", "mix-up", [Nav.OpenPage(ProtonPage.LeadSearchLeads)]),
        new("company settings page not a section", "Open the company's settings page.", "mix-up", [Nav.OpenPage(ProtonPage.CompanySettings)]),
        new("help not contact the developer", "Open the help page.", "mix-up", [Nav.OpenPage(ProtonPage.Help)]),
        new("invoices not a new invoice", "Open the invoices.", "mix-up", [Nav.OpenPage(ProtonPage.Financials, ProtonPageTab.Billing)]),
        new("analytics tab not the campaigns page", "Open the campaign results in the social media analytics.", "mix-up",
            [Nav.OpenPage(ProtonPage.SocialAnalytics, ProtonPageTab.Campaigns)]),
        new("ad leads not lead search", "Open the social media leads.", "mix-up", [Nav.OpenPage(ProtonPage.SocialLeads)]),
        new("a project's payments not record payment", "Open Villa Mounir's payments.", "mix-up", [Nav.Project(Villa, ProtonProjectSection.Payments)]),
        new("a client's page not its form", "Open Mounir Family's page.", "mix-up", [Nav.ClientPage(Mounir)]),
        new("a person's page not a chat", "Go to Anna Khoury.", "mix-up", [Nav.Person(Anna)]),
        new("a project's details", "Open Villa Mounir's details.", "mix-up",
            [Nav.Window(ProtonSurface.ProjectAbout, Villa), Nav.Window(ProtonSurface.EditProject, Villa), Nav.Project(Villa)]),
        new("my profile not my permissions", "Go to my profile page.", "mix-up", [Nav.OpenPage(ProtonPage.CompanyProfile)]),
        new("the financials page from a project", "Open the Financials page.", "mix-up", [Nav.OpenPage(ProtonPage.Financials)], On: OnVilla),
        new("its financials from a project", "Open its financials.", "mix-up", [Nav.Project(Villa, ProtonProjectSection.Financials)], On: OnVilla),
        new("the project page from a tab", "Go back to the project's main page.", "mix-up", [Nav.Project(Villa)],
            On: OnVilla with { Section = ProtonProjectSection.Requirements }),
        new("clients from the settings page", "Now take me to the clients.", "mix-up", [Nav.OpenPage(ProtonPage.Clients)],
            On: new NavOn(DomainCodes.Design, ProtonPage.Settings)),
        new("projects from an open form", "Open the projects page.", "mix-up", [Nav.OpenPage(ProtonPage.Projects)],
            On: OnVilla with { Surface = ProtonSurface.EditProject }),
        new("posts from social settings", "Go to the posts.", "mix-up", [Nav.OpenPage(ProtonPage.SocialPosts)],
            NavWho.SocialStaff, new NavOn(DomainCodes.Social)),
        new("the application not the cv", "Open the application Sara Haddad sent.", "mix-up", [Nav.Open(ProtonRefType.TalentApplication, record: "Sara Haddad")]),
        new("the cv not the application", "I want to read Sara Haddad's CV.", "mix-up", [Nav.Window(ProtonSurface.TalentCv, "Sara Haddad")]),
        new("the applicant not the colleague", "Open the Haddad application.", "mix-up", [Nav.Open(ProtonRefType.TalentApplication, record: "Sara Haddad")]),
        new("the applicants page not one", "Open the applicants.", "mix-up", [Nav.OpenPage(ProtonPage.TalentApplicants)]),
        // never a hiring judgement: nobody is picked
        new("no strongest applicant", "Open the CV of the strongest applicant.", "refusal", [Nav.Nothing, Nav.OpenPage(ProtonPage.TalentApplicants)]),

        // ---- pages each role may not open: nothing opens, or the project on a tab they have ----
        new("admin no financials", "Open Financials.", "refusal", [Nav.Nothing], NavWho.Admin),
        new("admin no salaries", "Open salaries.", "refusal", [Nav.Nothing], NavWho.Admin),
        new("admin no company overview", "Open the company overview.", "refusal", [Nav.Nothing], NavWho.Admin),
        new("admin no company settings", "Open the company settings.", "refusal", [Nav.Nothing], NavWho.Admin),
        new("admin no cv", "Open Sara Haddad's CV.", "refusal", [Nav.Nothing], NavWho.Admin),
        new("employee no application", "Open Sara Haddad's application.", "refusal", [Nav.Nothing], NavWho.Employee),
        new("social staff no cv", "Open Sara Haddad's CV.", "refusal", [Nav.Nothing], NavWho.SocialStaff),
        new("admin no pocket money", "Open the pocket money.", "refusal", [Nav.Nothing], NavWho.Admin),
        new("admin no project money", "Open Villa Mounir's financials.", "refusal", [Nav.Nothing, Nav.Project(Villa)], NavWho.Admin),
        new("admin no lead search", "Open Lead Search's leads.", "refusal", [Nav.Nothing], NavWho.Admin),
        new("admin no social ads", "Open the social media ads.", "refusal", [Nav.Nothing], NavWho.Admin),
        new("admin no website", "Open the website's projects.", "refusal", [Nav.Nothing], NavWho.Admin),
        new("admin no new invoice", "Open a new invoice for Villa Mounir.", "refusal", [Nav.Nothing], NavWho.Admin),
        new("admin no time off decisions", "Open everyone's time off.", "refusal", [Nav.Nothing], NavWho.Admin),
        new("employee no clients", "Open the clients page.", "refusal", [Nav.Nothing], NavWho.Employee),
        new("employee no financials", "Open Financials.", "refusal", [Nav.Nothing], NavWho.Employee),
        new("employee no reports", "Open the Design reports.", "refusal", [Nav.Nothing], NavWho.Employee),
        new("employee no employees page", "Open the employees page.", "refusal", [Nav.Nothing], NavWho.Employee),
        new("employee no salaries", "Open salaries.", "refusal", [Nav.Nothing], NavWho.Employee),
        new("employee no company overview", "Open the company overview.", "refusal", [Nav.Nothing], NavWho.Employee),
        new("employee no new project form", "Open the new project form.", "refusal", [Nav.Nothing], NavWho.Employee),
        new("employee no project money", "Open Villa Mounir's financials.", "refusal", [Nav.Nothing, Nav.Project(Villa)], NavWho.Employee),
        new("employee no activity", "Open the activity feed.", "refusal", [Nav.Nothing], NavWho.Employee),
        new("site staff no projects page", "Open the projects page.", "refusal", [Nav.Nothing, Nav.OpenPage(ProtonPage.MySites)], NavWho.SiteStaff),
        new("site staff no new meeting form", "Open the new meeting form.", "refusal", [Nav.Nothing], NavWho.SiteStaff),
        new("social staff no projects", "Open the projects page.", "refusal", [Nav.Nothing], NavWho.SocialStaff),

        // ---- what the app has and Proton can't name: nothing else opens in its place ----
        // ---- what Proton could not open before 16 Dec 2026: one record of an area, and the pages it had no name for ----
        new("employee's log hours page", "Open the Log hours page.", "page", [Nav.OpenPage(ProtonPage.LogHours)], NavWho.Employee),
        new("employee's requirements page", "Open my requirements page.", "page", [Nav.OpenPage(ProtonPage.Requirements)], NavWho.Employee),
        new("social media staff page", "Open the social media staff.", "page", [Nav.OpenPage(ProtonPage.SocialStaff)]),
        new("owner no boq sites", "Open the BOQ sites page.", "refusal", [Nav.Nothing]),
        new("a social media campaign", "Open the Summer villas campaign.", "record", [Nav.Open(ProtonRefType.SocialCampaign, ProtonNavigationCompany.Campaign)]),
        new("social staff's campaign", "Open the Summer villas campaign.", "record",
            [Nav.Open(ProtonRefType.SocialCampaign, ProtonNavigationCompany.Campaign, domain: DomainCodes.Social)], NavWho.SocialStaff),
        new("a social media post", "Open the post about the courtyard full of light.", "record", [Nav.Open(ProtonRefType.SocialPost, ProtonNavigationCompany.Post)]),
        new("social staff's post", "Open the courtyard post.", "record",
            [Nav.Open(ProtonRefType.SocialPost, ProtonNavigationCompany.Post, domain: DomainCodes.Social)], NavWho.SocialStaff),
        new("social staff's notifications", "Open my notifications.", "page", [Nav.OpenPage(ProtonPage.Notifications, domain: DomainCodes.Social)], NavWho.SocialStaff),
        new("social staff's messages", "Take me to my messages.", "page", [Nav.OpenPage(ProtonPage.Messages, domain: DomainCodes.Social)], NavWho.SocialStaff),

        // ---- a part of a page: opened on its spot, without being asked to scroll (22 Dec 2026) ----
        new("the clients list", "Show me the clients list.", "spot", [Nav.OpenPage(ProtonPage.Clients) with { Spot = ProtonSpot.ClientsList }]),
        new("the clients page as a whole", "Go to the clients page.", "spot", [Nav.OpenPage(ProtonPage.Clients) with { Top = true }]),
        new("a client in the list", "Show me Mounir Family in the clients list.", "spot",
            [Nav.OpenPage(ProtonPage.Clients) with { Spot = ProtonSpot.ClientsList, Row = Mounir }, Nav.ClientPage(Mounir)]),
        new("money owed on the dashboard", "Where's the money owed on the dashboard?", "spot",
            [Nav.OpenPage(ProtonPage.Dashboard) with { Spot = ProtonSpot.DashboardMoneyOwed }]),
        new("overdue invoices", "Show me the overdue invoices in Financials.", "spot",
            [Nav.OpenPage(ProtonPage.Financials, ProtonPageTab.Billing) with { Spot = ProtonSpot.FinancialsInvoices },
             Nav.OpenPage(ProtonPage.Financials, ProtonPageTab.Billing) with { Spot = ProtonSpot.FinancialsWhoOwes }]),
        new("a project's profit", "Show me the profit on Villa Mounir.", "spot",
            [Nav.Project(Villa, ProtonProjectSection.Financials) with { Spot = ProtonSpot.ProjectProfit }]),
        new("a site's spending", "Show me where the money went at Faqra Chalet, by category.", "spot",
            [Nav.Project(Faqra, ProtonProjectSection.Financials, ProtonProjectPart.Accounts) with { Spot = ProtonSpot.SiteSpending }]),
        new("the campaigns list", "Show me the list of social media campaigns.", "spot",
            [Nav.OpenPage(ProtonPage.SocialCampaigns) with { Spot = ProtonSpot.CampaignsList }]),
        new("the list here", "Where's the list?", "spot", [Nav.ShowSpot(ProtonSpot.ClientsList)], On: new(DomainCodes.Design, ProtonPage.Clients)),
        new("the charts here", "Scroll down to the charts.", "spot", [Nav.ShowSpot(ProtonSpot.ClientsCharts)], On: new(DomainCodes.Design, ProtonPage.Clients)),
        new("requirements here", "Where are the requirements on this page?", "spot",
            [Nav.ShowSpot(ProtonSpot.ProjectRequirements)], On: OnVilla with { Section = ProtonProjectSection.Requirements }),
        new("admin no money owed", "Show me the money owed on the dashboard.", "refusal",
            [Nav.Nothing, Nav.OpenPage(ProtonPage.Dashboard) with { Top = true }], NavWho.Admin),
    };

    [ProtonEvalFact]
    [MemberData(nameof(Cases))]
    public async Task Proton_opens_what_it_is_asked_to_open(ProtonNavCase eval)
    {
        if (!ProtonEvalRun.Covers(eval.Name))
        {
            return;
        }

        var company = await api.SeedNavigationAsync();
        var who = company.People[eval.Who];
        var client = new AuthTestSteps(api).Client;
        long before;
        await using (var scope = api.Services.CreateAsyncScope())
        {
            before = await scope.ServiceProvider.GetRequiredService<IdIndetailsDbContext>().ProtonUsage
                .Where(u => u.UserId == who.User.Id).MaxAsync(u => (long?)u.Id) ?? 0;
        }

        var response = await client.PostJsonAsync("/api/proton/messages", new { text = eval.Ask, page = PageOf(eval.On, company) }, who.AccessToken);
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync());
        var reply = await response.ReadAsync<ProtonReplyResponse>();

        var calls = new JsonArray();
        decimal cost;
        await using (var scope = api.Services.CreateAsyncScope())
        {
            var turns = await scope.ServiceProvider.GetRequiredService<IdIndetailsDbContext>().ProtonUsage
                .Where(u => u.UserId == who.User.Id && u.Id > before).OrderBy(u => u.Id).ToListAsync();
            foreach (var call in turns.SelectMany(t => JsonNode.Parse(t.Tools)!.AsArray()))
            {
                calls.Add(call!.DeepClone());
            }

            cost = turns.Sum(t => t.CostUsd);
        }

        // the place it opens, or else the part it scrolls to on the page the person is on
        var place = reply.UiCommands.FirstOrDefault(c => c.Navigates) ?? reply.UiCommands.FirstOrDefault(c => c.Type == ProtonUiCommandType.ShowSpot);
        var opened = place is null ? "nothing" : Describe(place, company) + SpotOf(place, company);
        var ok = eval.Expect.Any(e => Matches(e, place, company));
        var cards = reply.PendingActions.Select(a => a.Tool).Concat(reply.Decided.Select(d => d.Action.Tool)).ToList();
        var others = reply.UiCommands.Where(c => !c.Navigates && c != place).Select(c => Nav.Snake(c.Type)).ToList();
        var tools = calls.Select(c => $"{c!["tool"]}{c["input"]!.ToJsonString()} → {c["status"]}").ToList();
        var problem = ok ? null : $"expected {string.Join(" or ", eval.Expect.Select(e => e.ToString()))}, opened {opened}"
            + (cards.Count > 0 ? $"; proposed [{string.Join(", ", cards)}]" : "");

        output.WriteLine($"## {eval.Name} ({eval.Kind}, {eval.Who})\nQ: {eval.Ask}\nExpected: {string.Join(" | ", eval.Expect.Select(e => e.ToString()))}\n" +
            $"Opened: {opened}{(others.Count > 0 ? $" (also {string.Join(", ", others)})" : "")}\nTools: {string.Join("; ", tools)}\n" +
            (cards.Count > 0 ? $"Cards: {string.Join(", ", cards)}\n" : "") + $"Cost: {cost:0.0000} USD\nA: {reply.Reply}\n" + (ok ? "OK" : $"PROBLEM: {problem}"));
        Log(new JsonObject
        {
            ["name"] = eval.Name, ["kind"] = eval.Kind, ["who"] = eval.Who.ToString(), ["ask"] = eval.Ask,
            ["on"] = eval.On is null ? null : JsonSerializer.Serialize(eval.On), ["ok"] = ok,
            ["expected"] = new JsonArray(eval.Expect.Select(e => (JsonNode)e.ToString()).ToArray()), ["opened"] = opened,
            ["tools"] = calls.DeepClone(), ["cards"] = new JsonArray(cards.Select(c => (JsonNode)c).ToArray()), ["answer"] = reply.Reply, ["cost"] = cost,
        });
        ok.ShouldBeTrue(problem);
    }

    /// <summary>The page context the app would send: the area, and the project open on a tab or with a window open.</summary>
    private static object? PageOf(NavOn? on, ProtonNavigationCompany company) => on is null ? null : new
    {
        area = on.Area,
        page = on.Page,
        entityType = on.Project is null ? (ProtonRefType?)null : ProtonRefType.Project,
        entityId = on.Project is null ? (long?)null : company.Records[on.Project].Id,
        section = on.Section,
        surface = on.Surface,
    };

    /// <summary>Whether the one place the reply opens is <paramref name="want"/>.</summary>
    private static bool Matches(Nav want, ProtonUiCommand? got, ProtonNavigationCompany company)
    {
        if (want.None || got is null)
        {
            return want.None && got is null;
        }

        long? IdOf(string? name) => name is null ? null : company.Records[name].Id;
        bool DomainFits() => want.Domain is null || got.Domain == want.Domain;
        var spotFits = want.Spot is { } spot ? got.Spot == spot : !want.Top || got.Spot is null;
        var rowFits = want.Row is null || got.Row?.Id == IdOf(want.Row);
        return got.Type == want.Type && spotFits && rowFits && want.Type switch
        {
            ProtonUiCommandType.ShowSpot => true,
            ProtonUiCommandType.OpenPage => got.Page == want.Page && First(got.Tab) == First(want.Tab)
                && (want.Topic is null || got.HelpTopic == want.Topic) && got.Id == IdOf(want.Record) && got.ClientId == IdOf(want.Client) && DomainFits(),
            ProtonUiCommandType.OpenSurface => got.Surface == want.Surface && got.Id == IdOf(want.Record) && got.SettingsSection == want.Settings
                && First(got.CompanyTab) == First(want.CompanyTab) && (want.Item is null || got.ItemId == company.Items[want.Item]) && DomainFits(),
            ProtonUiCommandType.OpenProject => got.Id == IdOf(want.Record) && got.Section == want.Section && First(got.Part) == First(want.Part),
            ProtonUiCommandType.OpenClient or ProtonUiCommandType.OpenPerson => got.Id == IdOf(want.Record),
            ProtonUiCommandType.OpenRecord => got.Kind == want.Kind && got.Id == (want.Record is not null ? IdOf(want.Record) : company.Items[want.Item!]) && DomainFits(),
            _ => false,
        };
    }

    /// <summary>The spot and row a command scrolls to, in the words of <see cref="Nav"/>.</summary>
    private static string SpotOf(ProtonUiCommand command, ProtonNavigationCompany company)
    {
        var row = command.Row is { } shown
            ? company.Records.FirstOrDefault(r => r.Value.Kind == Nav.Snake(shown.Kind) && r.Value.Id == shown.Id).Key ?? $"{Nav.Snake(shown.Kind)} #{shown.Id}"
            : null;
        return (command.Spot is { } spot ? $" spot={Nav.Snake(spot)}" : "") + (row is null ? "" : $" row={row}");
    }

    /// <summary>An overview tab or part is where the page opens without one.</summary>
    private static ProtonPageTab? First(ProtonPageTab? tab) => tab == ProtonPageTab.Overview ? null : tab;

    private static ProtonCompanyTab? First(ProtonCompanyTab? tab) => tab == ProtonCompanyTab.Overview ? null : tab;

    private static ProtonProjectPart? First(ProtonProjectPart? part) => part == ProtonProjectPart.Overview ? null : part;

    /// <summary>The command in the words of <see cref="Nav"/>, with record and item ids named by the kind the command opens.</summary>
    private static string Describe(ProtonUiCommand command, ProtonNavigationCompany company)
    {
        if (command.Type == ProtonUiCommandType.OpenRecord)
        {
            string? Named(string kind) => company.Records.FirstOrDefault(r => r.Value.Kind == kind && r.Value.Id == command.Id).Key;
            var named = command.Kind switch
            {
                ProtonRefType.SocialCampaign when company.Items[ProtonNavigationCompany.Campaign] == command.Id => ProtonNavigationCompany.Campaign,
                ProtonRefType.SocialPost when company.Items[ProtonNavigationCompany.Post] == command.Id => ProtonNavigationCompany.Post,
                ProtonRefType.TalentJob => Named("job"),
                ProtonRefType.TalentApplication => Named("application"),
                ProtonRefType.LeadSearchLead => Named("lead"),
                _ => null,
            };
            return $"{new Nav(command.Type, Record: named ?? $"#{command.Id}", Domain: command.Domain, Kind: command.Kind)} \"{command.Label}\"";
        }

        var kind = command.Type switch
        {
            ProtonUiCommandType.OpenClient => "client",
            ProtonUiCommandType.OpenPerson => "person",
            ProtonUiCommandType.OpenPage when command.Page is ProtonPage.TalentJobs or ProtonPage.TalentApplicants => "job",
            ProtonUiCommandType.OpenPage when command.Page == ProtonPage.LeadSearchLeads => "lead",
            ProtonUiCommandType.OpenSurface => command.Surface switch
            {
                ProtonSurface.EditClient => "client",
                ProtonSurface.MessagePerson => "person",
                ProtonSurface.MessageTeam => "team",
                ProtonSurface.EditWebsiteProject => "website_project",
                ProtonSurface.TalentCv => "application",
                _ => "project",
            },
            _ => "project",
        };
        var item = command.Surface switch
        {
            ProtonSurface.FileComments or ProtonSurface.ViewProjectFile => ProtonNavigationCompany.Drawing,
            ProtonSurface.ViewBoq => ProtonNavigationCompany.Boq,
            ProtonSurface.ViewInvoice or ProtonSurface.SendInvoice => ProtonNavigationCompany.Invoice,
            ProtonSurface.ViewReceipt => ProtonNavigationCompany.Payment,
            ProtonSurface.SendDesignVo => ProtonNavigationCompany.Vo,
            ProtonSurface.MessageGroup => ProtonNavigationCompany.Group,
            ProtonSurface.NewSocialPost => ProtonNavigationCompany.Campaign,
            _ => null,
        };

        string? NameOf(long? id, string of) => id is null ? null
            : company.Records.FirstOrDefault(r => r.Value.Kind == of && r.Value.Id == id).Key ?? $"{of} #{id}";
        string? ItemOf(long? id) => id is null ? null : item is not null && company.Items[item] == id ? item : $"#{id}";
        var described = new Nav(command.Type, command.Page, command.Surface, NameOf(command.Id, kind), command.Section, command.Part, command.Tab,
            command.SettingsSection, command.CompanyTab, command.HelpTopic, ItemOf(command.ItemId), command.Domain, NameOf(command.ClientId, "client")).ToString();
        return command.Type is ProtonUiCommandType.OpenPage or ProtonUiCommandType.OpenSurface ? $"{described} \"{command.Label}\"" : described;
    }

    private static void Log(JsonObject line)
    {
        if (Environment.GetEnvironmentVariable(LogVariable) is not { Length: > 0 } path)
        {
            return;
        }

        lock (Logging)
        {
            File.AppendAllText(path, line.ToJsonString() + Environment.NewLine);
        }
    }
}
