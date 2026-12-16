using System.ComponentModel;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Configuration.Options;
using ID_Indetails.api.Controllers;
using ID_Indetails.api.DTO.Request.Notifications;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Proton.Actions;
using ID_Indetails.api.Proton.Ui;
using ID_Indetails.api.Services.Billing.Abstraction;
using ID_Indetails.api.Services.Boqs.Abstraction;
using ID_Indetails.api.Services.LeadSearch.Abstraction;
using ID_Indetails.api.Services.Messaging.Abstraction;
using ID_Indetails.api.Services.Notifications.Abstraction;
using ID_Indetails.api.Services.Portal.Abstraction;
using ID_Indetails.api.Services.Projects.Abstraction;
using ID_Indetails.api.Services.Social.Abstraction;
using ID_Indetails.api.Services.Talent.Abstraction;
using Microsoft.Extensions.Options;

namespace ID_Indetails.api.Proton.Tools;

/// <summary>What a UI tool tells the model: what the app will open, and that the user sees it once the answer is shown.</summary>
public sealed record UiOutcome(string Opens, string Note);

public sealed record OpenRecordInput
{
    public required ProtonRefType Type { get; init; }

    [Description("The id from find or another tool. Never guess one.")]
    public required long Id { get; init; }

    [Description("Projects only: the tab to open. Leave out for the project's first tab for this user.")]
    public ProtonProjectSection? Section { get; init; }

    [Description("With the files or portal tab: presentation, model or drawing (a section of the files), and on the portal tab also access (who of the client can see it) or discussion (the chat with the client). With an Execution site's financials tab: overview (its money), payments (the client's payments), accounts, boqs (its BOQs and VOs), supervision (supervision taken), expenses, labour (ground labour) or staff (its staff and their daily logs).")]
    public ProtonProjectPart? Part { get; init; }
}

/// <summary>
/// Opens a project (optionally on a tab), a client, a person or a website project in the app. The record is read first
/// exactly as its own page would read it, so an id the user can't see is "not found" and nothing opens.
/// </summary>
public sealed class OpenRecordTool(ProtonRecords records, ProtonPortalTab portal, IProjectService projects) : ProtonTool<OpenRecordInput>
{
    private static readonly IReadOnlySet<ProtonProjectPart> FileParts = new HashSet<ProtonProjectPart>
    {
        ProtonProjectPart.Presentation, ProtonProjectPart.Model, ProtonProjectPart.Drawing,
    };

    private static readonly IReadOnlySet<ProtonProjectPart> PortalParts = new HashSet<ProtonProjectPart>(FileParts)
    {
        ProtonProjectPart.Access, ProtonProjectPart.Discussion,
    };

    private static readonly IReadOnlySet<ProtonProjectPart> SiteParts = new HashSet<ProtonProjectPart>
    {
        ProtonProjectPart.Overview, ProtonProjectPart.Payments, ProtonProjectPart.Accounts, ProtonProjectPart.Boqs,
        ProtonProjectPart.Supervision, ProtonProjectPart.Expenses, ProtonProjectPart.Labour, ProtonProjectPart.Staff,
    };

    private static readonly ProtonEndpoint Requirements = ProtonEndpoint.Of<RequirementsController>(nameof(RequirementsController.List));
    private static readonly ProtonEndpoint Timeline = ProtonEndpoint.Of<WorkInsightsController>(nameof(WorkInsightsController.Timeline));
    private static readonly ProtonEndpoint ProjectWork = ProtonEndpoint.Of<WorkInsightsController>(nameof(WorkInsightsController.ProjectWork));
    private static readonly ProtonEndpoint Meetings = ProtonEndpoint.Of<MeetingsController>(nameof(MeetingsController.List));
    private static readonly ProtonEndpoint Insights = ProtonEndpoint.Of<FinanceInsightsController>(nameof(FinanceInsightsController.Project));
    private static readonly ProtonEndpoint Boa = ProtonEndpoint.Of<BoaController>(nameof(BoaController.List));

    /// <summary>Every part a tab can open on: a part no tab has would never open.</summary>
    public static IEnumerable<ProtonProjectPart> KnownParts => PortalParts.Concat(SiteParts).Distinct();

    public override string Name => "open_record";

    public override string Description =>
        "Open a project, client, person or website project in the app for the user (\"take me to…\", \"open…\", \"show me " +
        "its requirements\"). Use the id from find. Projects can open on a tab: requirements, meetings or financials (on " +
        "a Design project its money; on an Execution site everything about the site, its expenses, labour, BOQs, payments, " +
        "supervision and staff, for whoever sees the site), on a Design client project payments (the client's payments) " +
        "and vos (its variation orders) for those who see its money, insights (its profitability, where its profit comes from " +
        "and what-if simulations) on a Design client project or a site for those who see its money, and on Design projects analytics (charts of its work), contributors (who worked on it and how much), " +
        "timeline (its history as a calendar), files (the project's files, optionally one section), portal (what its " +
        "client sees in the client portal, who of them has access, and the discussion with them) or boa (a Design project's dated " +
        "record for the client of requests, submissions, meetings and comments). Opening needs no other " +
        "lookup; only read data too if the user also asked a question about it.";

    public override ProtonEndpoint Endpoint { get; } = ProtonRecords.ProjectGet;

    protected override async Task<ProtonToolOutput> RunAsync(OpenRecordInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var record = await records.FindAsync(input.Type, input.Id, context, cancellationToken)
            ?? throw new Exceptions.Base.NotFoundException("Not found.");
        var section = input.Type == ProtonRefType.Project ? input.Section : null;
        var site = section == ProtonProjectSection.Financials && record.Domain == DomainCodes.Execution;
        var parts = section switch
        {
            ProtonProjectSection.Files => FileParts,
            ProtonProjectSection.Portal => PortalParts,
            _ => site ? SiteParts : new HashSet<ProtonProjectPart>(),
        };
        var part = input.Part is { } wanted && parts.Contains(wanted) ? wanted : (ProtonProjectPart?)null;
        var note = "The app opens it when your answer is shown. Say what you opened in a few words.";
        if (section is { } asked && !await CanOpenAsync(asked, site ? null : part, record, context, cancellationToken))
        {
            note = $"The {asked.ToString().ToLowerInvariant()} tab{(part is { } p ? $" ({p.ToString().ToLowerInvariant()})" : "")} isn't available to this user here, so the project opens on its first tab. Say so.";
            section = null;
            part = null;
        }
        else if (site && part is { } sitePart && !await CanOpenSitePartAsync(sitePart, record, context, cancellationToken))
        {
            note = $"The site's {sitePart.ToString().ToLowerInvariant()} isn't available to this user, so its financials tab opens on its first part. Say so.";
            part = null;
        }
        else if (input.Part is { } ignored && part is null && section is not null)
        {
            note = $"The {section.ToString()!.ToLowerInvariant()} tab has no {ignored.ToString().ToLowerInvariant()} part, so it opens on its first. Say so.";
        }

        var command = ProtonUiCommand.Open(record, section, part);
        return new ProtonToolOutput(new UiOutcome(Describe(command), note), [record]) { UiCommand = command };
    }

    /// <summary>The project page's own rules for its tabs: a tab the person may not open isn't asked for.</summary>
    private async Task<bool> CanOpenAsync(
        ProtonProjectSection section, ProtonProjectPart? part, ProtonRef project, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var design = project.Domain == DomainCodes.Design;
        var access = context.Access;
        return section switch
        {
            // everything a site shows is a part of its Financials tab, open to everyone who sees the site
            ProtonProjectSection.Financials => !design || access.Has(PermissionCodes.FinancialView),
            // a Design client project's client payments and variation orders, for those who see its money
            ProtonProjectSection.Payments or ProtonProjectSection.Vos => design && access.Has(PermissionCodes.FinancialView)
                && (await projects.GetAsync(project.Id, cancellationToken)).BillingType == BillingType.Client,
            // a Design client project's or a site's Financial Intelligence, for those who may read it
            ProtonProjectSection.Insights => await context.CanCallAsync(Insights)
                && (!design || (await projects.GetAsync(project.Id, cancellationToken)).BillingType == BillingType.Client),
            // a Design project's overview is the person's own work: those who see money or everyone's work have their own tabs
            ProtonProjectSection.Overview => design && (access.Has(PermissionCodes.WorkEntryViewOwn)
                || (!access.Has(PermissionCodes.FinancialView) && !access.Has(PermissionCodes.WorkEntryViewAll))),
            ProtonProjectSection.Analytics or ProtonProjectSection.Contributors => design && await context.CanCallAsync(ProjectWork),
            ProtonProjectSection.Requirements => await context.CanCallAsync(Requirements),
            ProtonProjectSection.Timeline => design && await context.CanCallAsync(Timeline),
            ProtonProjectSection.Meetings => await context.CanCallAsync(Meetings),
            ProtonProjectSection.Files => await portal.CanOpenFilesAsync(project, part, context),
            ProtonProjectSection.Portal => await portal.CanOpenPortalAsync(project, part, context, cancellationToken),
            // a Design project's BOA, for those who keep it
            ProtonProjectSection.Boa => design && await context.CanCallAsync(Boa),
            _ => false,
        };
    }

    /// <summary>
    /// The site page's own rules for the parts of its financials tab (the client's siteParts): everyone who sees the
    /// site has its expenses, labour and staff; its money's overview needs financial:view; payments, accounts and
    /// supervision financial:view on a client site; the BOQs, on a client site, whoever writes drafts, sees money or
    /// manages the pricing.
    /// </summary>
    private async Task<bool> CanOpenSitePartAsync(ProtonProjectPart part, ProtonRef site, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var access = context.Access;
        var money = access.Has(PermissionCodes.FinancialView);
        if (part is ProtonProjectPart.Expenses or ProtonProjectPart.Labour or ProtonProjectPart.Staff)
        {
            return true;
        }

        if (part == ProtonProjectPart.Overview)
        {
            return money;
        }

        var project = await projects.GetAsync(site.Id, cancellationToken);
        var client = project.BillingType == BillingType.Client && project.Client is not null;
        return client && (part == ProtonProjectPart.Boqs
            ? money || access.Has(PermissionCodes.BoqCreate) || access.Has(PermissionCodes.ProjectPricingManage)
            : money);
    }

    internal static string Describe(ProtonUiCommand command)
        => command.Section is { } section
            ? $"{command.Label}: {section.ToString().ToLowerInvariant()}{(command.Part is { } part ? $", {part.ToString().ToLowerInvariant()}" : "")}"
            : command.Label;
}

public sealed record OpenPageInput
{
    public required ProtonPage Page { get; init; }

    [Description("Which business. Leave out for the user's own; company pages have none. People, activity and reports are Design only.")]
    public ProtonDomain? Domain { get; init; }

    [Description("projects page only: show this client's projects (id from find).")]
    public long? ClientId { get; init; }

    [Description("financials: overview, projects, clients, billing, costs or insights (the business's Financial Intelligence: its projects' financial risks, its spending's trends and anomalies, and in Design its labour cost). reports: overview, projects, people, utilization (each Design employee's logged against expected hours), money or entries. company_reports: monthly or annual. social_analytics: overview, content, audience, publishing, campaigns or paid (the ads' money). pocket: overview or transactions. No other page has a tab.")]
    public ProtonPageTab? Tab { get; init; }

    [Description("lead_search_leads only: open this lead (id from get_leads).")]
    public long? LeadId { get; init; }

    [Description("talent_jobs only: open this job opening (id from get_job_openings).")]
    public long? JobId { get; init; }

    [Description("company_reports, company_calendar and calendar only: the year to open on.")]
    public int? Year { get; init; }

    [Description("company_reports, company_calendar and calendar only, with year: the month to open on, 1 to 12.")]
    public int? Month { get; init; }

    [Description("company_calendar only: the day to open, instead of a year or month.")]
    public DateOnly? Day { get; init; }

    [Description("help only: the topic to list.")]
    public ProtonHelpTopic? Topic { get; init; }

    [Description("notifications only: open what this notification is about, as clicking it would (its id from get_my_notifications).")]
    public long? NotificationId { get; init; }
}

/// <summary>Opens one of a fixed set of pages, if the user may open it: each page needs what its own endpoint needs.</summary>
public sealed class OpenPageTool(ProtonRecords records, ILeadService leads, ITalentJobService jobs, INotificationService notifications)
    : ProtonTool<OpenPageInput>
{
    /// <summary>How far back a notification is looked for: get_my_notifications shows the newest 15.</summary>
    private const int RecentNotifications = 100;

    /// <summary>
    /// The endpoint behind each page, whose permission the page needs (none for pages every signed-in person has, where
    /// the app's own route access still decides), the one business it is in (if only one), and whether it is in the
    /// company area.
    /// </summary>
    private static readonly IReadOnlyDictionary<ProtonPage, (ProtonEndpoint? Endpoint, string? OnlyIn, bool Company, string Label)> Pages =
        new Dictionary<ProtonPage, (ProtonEndpoint?, string?, bool, string)>
        {
            [ProtonPage.Dashboard] = (ProtonEndpoint.Of<DashboardController>(nameof(DashboardController.Get)), null, false, "the dashboard"),
            [ProtonPage.Projects] = (ProtonEndpoint.Of<ProjectsController>(nameof(ProjectsController.List)), null, false, "projects"),
            [ProtonPage.Clients] = (ProtonEndpoint.Of<ClientsController>(nameof(ClientsController.List)), null, false, "clients"),
            [ProtonPage.People] = (ProtonEndpoint.Of<EmployeesController>(nameof(EmployeesController.List)), DomainCodes.Design, false, "people"),
            [ProtonPage.Financials] = (ProtonEndpoint.Of<FinanceController>(nameof(FinanceController.Summary)), null, false, "financials"),
            [ProtonPage.Meetings] = (ProtonEndpoint.Of<MeetingsController>(nameof(MeetingsController.List)), null, false, "meetings"),
            [ProtonPage.Activity] = (ProtonEndpoint.Of<ActivityController>(nameof(ActivityController.List)), DomainCodes.Design, false, "activity"),
            [ProtonPage.Reports] = (ProtonEndpoint.Of<ReportsController>(nameof(ReportsController.Work)), DomainCodes.Design, false, "reports"),
            [ProtonPage.NotLogging] = (ProtonEndpoint.Of<ReportsController>(nameof(ReportsController.NotLogging)), DomainCodes.Design, false, "who isn't logging"),
            [ProtonPage.Workload] = (ProtonEndpoint.Of<ReportsController>(nameof(ReportsController.Workload)), null, false, "the workload"),
            [ProtonPage.HandedOut] = (ProtonEndpoint.Of<MyWorkController>(nameof(MyWorkController.HandedOut)), null, false, "the work you handed out"),
            [ProtonPage.ProtonChanges] = (ProtonEndpoint.Of<ProtonController>(nameof(ProtonController.Changes)), null, false, "what Proton changed"),
            [ProtonPage.CompanyOverview] = (ProtonEndpoint.Of<CompanyOverviewController>(nameof(CompanyOverviewController.Get)), null, true, "the company overview"),
            [ProtonPage.CompanyExpenses] = (ProtonEndpoint.Of<OverheadController>(nameof(OverheadController.Get)), null, true, "company expenses"),
            [ProtonPage.Settings] = (null, null, false, "settings"),
            [ProtonPage.Notifications] = (null, null, false, "notifications"),
            [ProtonPage.Messages] = (null, null, false, "messages"),
            [ProtonPage.Help] = (null, null, false, "help"),
            // the person's own salary advances (Proton never reads them) and Proton's own page of saved chats
            [ProtonPage.MyAdvances] = (null, null, false, "your salary advances"),
            [ProtonPage.Assistant] = (null, null, false, "your chats with Proton"),
            // the app's own page, outside every area
            [ProtonPage.ChangePassword] = (null, null, true, "the change password page"),
            // the figures on these never reach Proton: it only opens them
            [ProtonPage.Schedules] = (ProtonEndpoint.Of<SchedulesController>(nameof(SchedulesController.List)), null, true, "schedules"),
            [ProtonPage.Salaries] = (ProtonEndpoint.Of<SalariesController>(nameof(SalariesController.List)), null, true, "salaries"),
            [ProtonPage.ProjectPay] = (ProtonEndpoint.Of<ProjectPayController>(nameof(ProjectPayController.Get)), null, true, "project pay"),
            [ProtonPage.ProtonBudget] = (ProtonEndpoint.Of<ProtonController>(nameof(ProtonController.Budget)), null, true, "Proton's budget"),
            [ProtonPage.HiggsfieldBudget] = (ProtonEndpoint.Of<SocialGenerationsController>(nameof(SocialGenerationsController.Budget)), null, true, "Higgsfield's spending"),
            [ProtonPage.CompanySettings] = (null, null, true, "company settings"),
            [ProtonPage.CompanyProfile] = (null, null, true, "your profile"),
            [ProtonPage.Launcher] = (null, null, true, "the start page"),
            [ProtonPage.TimeOff] = (ProtonEndpoint.Of<TimeOffController>(nameof(TimeOffController.List)), null, true, "time off"),
            [ProtonPage.CompanyReports] = (ProtonEndpoint.Of<CompanyReportsController>(nameof(CompanyReportsController.Monthly)), null, true, "the company's reports"),
            [ProtonPage.CompanyCalendar] = (ProtonEndpoint.Of<CompanyCalendarController>(nameof(CompanyCalendarController.Year)), null, true, "the company calendar"),
            // everyone's own Calendar in the two businesses (since 16 Dec 2026): the meetings they see and what Proton keeps track of for them
            [ProtonPage.Calendar] = (ProtonEndpoint.Of<MeetingsController>(nameof(MeetingsController.List)), null, false, "your calendar"),
            // the person's own pages: their route decides who has them (employees)
            [ProtonPage.MyWork] = (null, null, false, "your work"),
            [ProtonPage.MyProfile] = (null, null, false, "your profile"),
            [ProtonPage.MyTimeOff] = (ProtonEndpoint.Of<MeTimeOffController>(nameof(MeTimeOffController.Mine)), DomainCodes.Design, false, "your time off"),
            // Execution's own: the pocket money and everyone's daily logs for admins, a site staff member's daily log and sites
            [ProtonPage.Pocket] = (ProtonEndpoint.Of<PocketController>(nameof(PocketController.Get)), DomainCodes.Execution, false, "the pocket money"),
            [ProtonPage.SiteLogs] = (ProtonEndpoint.Of<SiteLogsController>(nameof(SiteLogsController.List)), DomainCodes.Execution, false, "the daily logs"),
            [ProtonPage.DailyLog] = (ProtonEndpoint.Of<SiteLogsController>(nameof(SiteLogsController.Mine)), DomainCodes.Execution, false, "your daily log"),
            [ProtonPage.MySites] = (ProtonEndpoint.Of<SiteLogsController>(nameof(SiteLogsController.MySites)), DomainCodes.Execution, false, "your sites"),
            // the Website area: no business of its own, so like the company area it has no domain
            // its content pages read what its projects page reads, behind the same permission (Content can't be named:
            // ControllerBase has methods of that name too)
            [ProtonPage.WebsiteProjects] = (WebsiteRead, null, true, "the website's projects"),
            [ProtonPage.WebsiteAnalytics] = (ProtonEndpoint.Of<WebsiteAnalyticsController>(nameof(WebsiteAnalyticsController.Report)), null, true, "the website's analytics"),
            [ProtonPage.WebsiteServices] = (WebsiteRead, null, true, "the website's services"),
            [ProtonPage.WebsiteLocations] = (WebsiteRead, null, true, "the website's locations"),
            [ProtonPage.WebsiteContact] = (WebsiteRead, null, true, "the website's contact and social links"),
            [ProtonPage.WebsiteSite] = (WebsiteRead, null, true, "the website's site settings"),
            [ProtonPage.WebsiteStaff] = (ProtonEndpoint.Of<EmployeesController>(nameof(EmployeesController.List)), null, true, "the website's staff"),
            [ProtonPage.WebsiteSettings] = (null, null, true, "the Website area's settings"),
            // the Social media area: a service like the website, so it has no business domain either
            [ProtonPage.SocialCalendar] = (ProtonEndpoint.Of<SocialCalendarController>(nameof(SocialCalendarController.Get)), null, true, "the social media calendar"),
            [ProtonPage.SocialPosts] = (ProtonEndpoint.Of<SocialPostsController>(nameof(SocialPostsController.List)), null, true, "the social media posts"),
            [ProtonPage.SocialLibrary] = (ProtonEndpoint.Of<SocialAssetsController>(nameof(SocialAssetsController.List)), null, true, "the social media library"),
            [ProtonPage.SocialCampaigns] = (ProtonEndpoint.Of<SocialCampaignsController>(nameof(SocialCampaignsController.List)), null, true, "the social media campaigns"),
            [ProtonPage.SocialAccounts] = (ProtonEndpoint.Of<SocialController>(nameof(SocialController.Connection)), null, true, "the social media accounts"),
            [ProtonPage.SocialAnalytics] = (ProtonEndpoint.Of<SocialAnalyticsController>(nameof(SocialAnalyticsController.Get)), null, true, "the social media analytics"),
            [ProtonPage.SocialAds] = (ProtonEndpoint.Of<SocialAdsController>(nameof(SocialAdsController.Get)), null, true, "the social media ads"),
            [ProtonPage.SocialLeads] = (ProtonEndpoint.Of<SocialLeadsController>(nameof(SocialLeadsController.List)), null, true, "the social media leads"),
            [ProtonPage.SocialEnquiries] = (ProtonEndpoint.Of<SocialEnquiriesController>(nameof(SocialEnquiriesController.List)), null, true, "the website's enquiries"),
            // the Leads area: Lead Search, a service with no business domain either
            [ProtonPage.LeadSearchLeads] = (ProtonEndpoint.Of<LeadsController>(nameof(LeadsController.List)), null, true, "the leads"),
            [ProtonPage.LeadSearchSearches] = (ProtonEndpoint.Of<LeadSearchesController>(nameof(LeadSearchesController.List)), null, true, "the lead searches"),
            [ProtonPage.LeadSearchSetup] = (ProtonEndpoint.Of<LeadSearchSetupController>(nameof(LeadSearchSetupController.GetSettings)), null, true, "Lead Search's setup"),
            // the Talent area: a service too, with no business domain
            [ProtonPage.TalentJobs] = (ProtonEndpoint.Of<TalentController>(nameof(TalentController.Jobs)), null, true, "the job openings"),
            [ProtonPage.TalentApplicants] = (ProtonEndpoint.Of<TalentController>(nameof(TalentController.Applications)), null, true, "the people who applied"),
            [ProtonPage.TalentStaff] = (ProtonEndpoint.Of<EmployeesController>(nameof(EmployeesController.List)), null, true, "the Talent area's staff"),
            [ProtonPage.TalentSettings] = (null, null, true, "the Talent area's settings"),
        };

    /// <summary>Every page this tool can open, and every tab one of them has: a value missing here would throw on a user's question.</summary>
    public static IEnumerable<ProtonPage> KnownPages => Pages.Keys;

    public static IEnumerable<ProtonPageTab> KnownTabs => Tabs.Values.SelectMany(t => t).Distinct();

    private static ProtonEndpoint WebsiteRead => ProtonEndpoint.Of<WebsiteController>(nameof(WebsiteController.Projects));

    /// <summary>The Financials page's insights tab reads the domain's Financial Intelligence (financial:view, as the page).</summary>
    private static readonly ProtonEndpoint FinancialsInsights = ProtonEndpoint.Of<FinanceInsightsController>(nameof(FinanceInsightsController.Risks));

    /// <summary>The Design Reports page's utilization tab reads each Design employee's hours (report:view).</summary>
    private static readonly ProtonEndpoint ReportsUtilization = ProtonEndpoint.Of<ReportsController>(nameof(ReportsController.Utilization));

    /// <summary>The tabs each page has: only these pages have any.</summary>
    private static readonly IReadOnlyDictionary<ProtonPage, IReadOnlySet<ProtonPageTab>> Tabs = new Dictionary<ProtonPage, IReadOnlySet<ProtonPageTab>>
    {
        [ProtonPage.Financials] = new HashSet<ProtonPageTab>
            { ProtonPageTab.Overview, ProtonPageTab.Projects, ProtonPageTab.Clients, ProtonPageTab.Billing, ProtonPageTab.Costs, ProtonPageTab.Insights },
        [ProtonPage.Reports] = new HashSet<ProtonPageTab>
            { ProtonPageTab.Overview, ProtonPageTab.Projects, ProtonPageTab.People, ProtonPageTab.Utilization, ProtonPageTab.Money, ProtonPageTab.Entries },
        [ProtonPage.CompanyReports] = new HashSet<ProtonPageTab> { ProtonPageTab.Monthly, ProtonPageTab.Annual },
        [ProtonPage.SocialAnalytics] = new HashSet<ProtonPageTab>
            { ProtonPageTab.Overview, ProtonPageTab.Content, ProtonPageTab.Audience, ProtonPageTab.Publishing, ProtonPageTab.Campaigns, ProtonPageTab.Paid },
        [ProtonPage.Pocket] = new HashSet<ProtonPageTab> { ProtonPageTab.Overview, ProtonPageTab.Transactions },
    };

    /// <summary>Social media analytics' paid tab reads what the ads spent (social_ads:manage too, as the page).</summary>
    private static readonly ProtonEndpoint SocialPaid = ProtonEndpoint.Of<SocialAnalyticsController>(nameof(SocialAnalyticsController.Paid));

    /// <summary>The first year the company's reports and calendar go back to (MonthlyReportService.MinYear).</summary>
    private const int FirstYear = 2000;

    /// <summary>The person's own pages: only employees have them (an admin's profile is the company area's).</summary>
    private static readonly IReadOnlySet<ProtonPage> EmployeePages = new HashSet<ProtonPage>
    {
        ProtonPage.MyWork, ProtonPage.MyProfile, ProtonPage.DailyLog, ProtonPage.MySites, ProtonPage.MyTimeOff,
    };

    /// <summary>Pages an employee has only in Design: site staff work from My sites and their daily log instead.</summary>
    private static readonly IReadOnlySet<ProtonPage> EmployeeDesignPages = new HashSet<ProtonPage> { ProtonPage.Projects, ProtonPage.Meetings, ProtonPage.MyWork };

    /// <summary>An employee outside Design (site staff), who has no projects or meetings page, no My work and no new meeting form.</summary>
    internal static bool EmployeeOutsideDesign(ProtonToolContext context, string? domain)
        => context.Access.Role == RoleCodes.Employee && domain != DomainCodes.Design;

    /// <summary>The pages of the Website area: only for those who see the website, as its area is.</summary>
    internal static readonly IReadOnlySet<ProtonPage> WebsiteArea = new HashSet<ProtonPage>
    {
        ProtonPage.WebsiteProjects, ProtonPage.WebsiteAnalytics, ProtonPage.WebsiteServices, ProtonPage.WebsiteLocations,
        ProtonPage.WebsiteContact, ProtonPage.WebsiteSite, ProtonPage.WebsiteStaff, ProtonPage.WebsiteSettings,
    };

    /// <summary>The pages of the Social media area: only for those who see it.</summary>
    internal static readonly IReadOnlySet<ProtonPage> SocialArea = new HashSet<ProtonPage>
    {
        ProtonPage.SocialCalendar, ProtonPage.SocialPosts, ProtonPage.SocialLibrary, ProtonPage.SocialCampaigns, ProtonPage.SocialAccounts,
        ProtonPage.SocialAnalytics, ProtonPage.SocialAds, ProtonPage.SocialLeads, ProtonPage.SocialEnquiries,
    };

    /// <summary>The pages of the Leads area (Lead Search): only for those who see it.</summary>
    internal static readonly IReadOnlySet<ProtonPage> LeadsArea = new HashSet<ProtonPage>
    {
        ProtonPage.LeadSearchLeads, ProtonPage.LeadSearchSearches, ProtonPage.LeadSearchSetup,
    };

    /// <summary>The pages of the Talent area: only for those who see it.</summary>
    internal static readonly IReadOnlySet<ProtonPage> TalentArea = new HashSet<ProtonPage>
    {
        ProtonPage.TalentJobs, ProtonPage.TalentApplicants, ProtonPage.TalentStaff, ProtonPage.TalentSettings,
    };

    public override string Name => "open_page";

    public override string Description =>
        "Open a page of the app for the user: dashboard, projects (optionally one client's), clients, people (Design), financials " +
        "(optionally a tab: overview, projects, clients, billing, costs, or insights, its projects' financial risks, its " +
        "spending's trends and anomalies and Design's labour cost), meetings, activity, reports (Design; optionally a tab: overview, " +
        "projects, people, utilization, each Design employee's logged against expected hours, money or entries), not_logging (Design: " +
        "who logged nothing this week), workload (Design or Execution: who is overloaded and who has room), handed_out (Design or Execution: the work the user handed out and where it stands), proton_changes (what you changed for the user, with Undo), settings, notifications, messages, help (optionally on a topic), my_advances (the user's own salary advances), " +
        "assistant (the user's saved chats with you), change_password, and in the company area " +
        "the overview, expenses, schedules, salaries, project pay, Proton's budget, company settings, the profile, the " +
        "start page, time_off (everyone's time off, for those who decide it), company_reports (the monthly or annual reports, " +
        "optionally on a year and month) and company_calendar (Design hours, holidays and time off, optionally on a year, month or day); " +
        "in Execution the pocket money (optionally its transactions tab) and everyone's daily logs (site_logs); calendar, the user's own " +
        "Calendar in Design or Execution (the meetings they see and what you keep track of for them, by month; optionally a year and month); " +
        "for employees their own my_work (Design), my_time_off (Design), daily_log and my_sites (Execution site staff) and my_profile (they " +
        "don't see their pay); in the Website area (the company's public " +
        "website) its projects, analytics, services, locations, contact (email and social links), site (favicon, under " +
        "construction, watermark check), staff and settings; in the Social media area (the company's posts on Facebook and Instagram) its " +
        "social_calendar, social_posts, social_library, social_campaigns, social_accounts, social_analytics (optionally a tab), social_ads (what the ads spent and brought) social_leads (who filled in the ad forms) and social_enquiries (who wrote through the website's contact form); in the Leads area " +
        "(Lead Search) lead_search_leads (with lead_id for one lead), lead_search_searches and lead_search_setup; in the Talent area " +
        "(the company's job openings) talent_jobs (with job_id for one job), talent_applicants, the people who applied, where hiring " +
        "decisions are made, talent_staff and talent_settings. " +
        "Only these pages exist for Proton; it can't open any address. It never reads what salary or pay pages show.";

    // anyone who uses Proton, social media staff included (they see no projects): each page or window checks its own permission
    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.OfRuleBased<NotificationsController>(nameof(NotificationsController.List));

    protected override async Task<ProtonToolOutput> RunAsync(OpenPageInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var (endpoint, onlyIn, company, label) = Pages[input.Page];
        if (endpoint is not null)
        {
            await context.RequireAsync(endpoint);
        }

        // a tab only on a page that has it; another page's tab is left out, as before
        var tab = input.Tab is { } asked && Tabs.TryGetValue(input.Page, out var tabs)
            ? (tabs.Contains(asked) ? asked : throw new ProtonToolInputException($"{label} has no {asked.ToString().ToLowerInvariant()} tab."))
            : (ProtonPageTab?)null;
        if (input.Page == ProtonPage.Financials && tab == ProtonPageTab.Insights)
        {
            await context.RequireAsync(FinancialsInsights);
        }

        if (input.Page == ProtonPage.Reports && tab == ProtonPageTab.Utilization)
        {
            await context.RequireAsync(ReportsUtilization);
        }

        if (input.Page == ProtonPage.SocialAnalytics && tab == ProtonPageTab.Paid)
        {
            await context.RequireAsync(SocialPaid);
        }

        if (input.Topic is not null && input.Page != ProtonPage.Help)
        {
            throw new ProtonToolInputException("Only help opens on a topic.");
        }

        // the Reports page's own rules for its money and entries tabs
        if (input.Page == ProtonPage.Reports
            && ((tab == ProtonPageTab.Money && !context.Access.Has(PermissionCodes.FinancialView))
                || (tab == ProtonPageTab.Entries && !context.Access.Has(PermissionCodes.WorkEntryViewAll))))
        {
            throw new ProtonToolInputException($"The reports' {tab.ToString()!.ToLowerInvariant()} tab isn't available to this user.");
        }

        var (year, month, day) = PeriodOf(input, tab, context);

        if (WebsiteArea.Contains(input.Page) && !context.Access.VisibleDomains.Contains(DomainCodes.Website))
        {
            throw new ProtonToolInputException("This user doesn't have the Website area.");
        }

        if (SocialArea.Contains(input.Page) && !context.Access.VisibleDomains.Contains(DomainCodes.Social))
        {
            throw new ProtonToolInputException("This user doesn't have the Social media area.");
        }

        if (TalentArea.Contains(input.Page) && !context.Access.VisibleDomains.Contains(DomainCodes.Talent))
        {
            throw new ProtonToolInputException("This user doesn't have the Talent area.");
        }

        if (LeadsArea.Contains(input.Page) && !context.Access.VisibleDomains.Contains(DomainCodes.Leads))
        {
            throw new ProtonToolInputException("This user doesn't have the Leads area.");
        }

        long? leadId = null;
        if (input.LeadId is { } askedLead)
        {
            if (input.Page != ProtonPage.LeadSearchLeads)
            {
                throw new ProtonToolInputException("Only lead_search_leads opens on one lead.");
            }

            // the lead's own GET decides whether it exists for this user; its name comes from the record, never the model
            var lead = await leads.GetAsync(askedLead, cancellationToken);
            leadId = lead.Id;
            label = lead.PrivatePerson ? "a private person's request" : lead.Organisation ?? "the lead";
        }

        if (input.JobId is { } askedJob)
        {
            if (input.Page != ProtonPage.TalentJobs || leadId is not null)
            {
                throw new ProtonToolInputException("Only talent_jobs opens on one job.");
            }

            // the job's own GET (the jobs page's permission) decides whether it exists; its title comes from the record
            var job = (await jobs.GetAsync(askedJob, cancellationToken)).Summary;
            leadId = job.Id;
            label = job.Title;
        }

        long? notificationId = null;
        if (input.NotificationId is { } askedNotification)
        {
            if (input.Page != ProtonPage.Notifications)
            {
                throw new ProtonToolInputException("Only notifications opens on one notification.");
            }

            // only the user's own, as the bell lists them (the domains they can see); the app works out where it leads
            var recent = await notifications.ListAsync(new NotificationListQuery { UnreadOnly = false, PageSize = RecentNotifications }, cancellationToken);
            notificationId = recent.Items.Any(n => n.Id == askedNotification) ? askedNotification : throw new Exceptions.Base.NotFoundException("Not found.");
            label = "the notification";
        }

        string? domain = null;
        if (!company)
        {
            domain = onlyIn ?? input.Domain?.Code() ?? HomeDomain(context);
            if (domain is null || !context.Access.VisibleDomains.Contains(domain))
            {
                throw new ProtonToolInputException(onlyIn is not null ? $"{label} is only in {onlyIn}, which this user can't see." : "This user can't see that business.");
            }
        }

        ProtonRef? client = null;
        if (input.ClientId is { } clientId && input.Page == ProtonPage.Projects)
        {
            client = await records.FindAsync(ProtonRefType.Client, clientId, context, cancellationToken)
                ?? throw new Exceptions.Base.NotFoundException("Not found.");
            domain = client.Domain;
            label = $"{client.Name}'s projects";
        }

        if (EmployeePages.Contains(input.Page) && context.Access.Role != RoleCodes.Employee)
        {
            throw new ProtonToolInputException(
                $"{label} is an employee's page.{(input.Page == ProtonPage.MyProfile ? " An admin's own profile is company_profile." : "")}");
        }

        if (EmployeeDesignPages.Contains(input.Page) && EmployeeOutsideDesign(context, domain))
        {
            throw new ProtonToolInputException(
                $"Site staff don't have {label}: they work from my_sites and daily_log.");
        }

        var command = new ProtonUiCommand(
            ProtonUiCommandType.OpenPage, label, leadId, Domain: domain, Page: input.Page, ClientId: client?.Id,
            Tab: tab, ItemId: notificationId, Year: year, Month: month, Day: day, HelpTopic: input.Topic);
        return new ProtonToolOutput(
            new UiOutcome(label, "The app opens it when your answer is shown. Say what you opened in a few words."),
            client is null ? [] : [client]) { UiCommand = command };
    }

    /// <summary>
    /// The period the company's reports or calendar open on: a year, a month of a year, or (the calendar) a day; the
    /// person's own Calendar on a month. The reports go no further than this month; the calendars to the end of next
    /// year, as the pages do.
    /// </summary>
    private static (int? Year, int? Month, DateOnly? Day) PeriodOf(OpenPageInput input, ProtonPageTab? tab, ProtonToolContext context)
    {
        if (input.Year is null && input.Month is null && input.Day is null)
        {
            return default;
        }

        var reports = input.Page == ProtonPage.CompanyReports;
        if (!reports && input.Page != ProtonPage.CompanyCalendar && input.Page != ProtonPage.Calendar)
        {
            throw new ProtonToolInputException("Only company_reports, company_calendar and calendar open on a period.");
        }

        if (input.Page == ProtonPage.Calendar && (input.Day is not null || input.Month is null))
        {
            throw new ProtonToolInputException("The calendar opens on a year and month.");
        }

        var today = context.Today;
        if (input.Day is { } day)
        {
            return reports || input.Year is not null || input.Month is not null
                ? throw new ProtonToolInputException("The calendar opens on a day, or on a year and month, not both; the reports on a year or a month.")
                : day.Year < FirstYear || day.Year > today.Year + 1
                    ? throw new ProtonToolInputException("That day is outside the calendar.")
                    : (null, null, day);
        }

        if (input.Year is not { } year)
        {
            throw new ProtonToolInputException("Give the month's year too.");
        }

        var last = reports ? today.Year : today.Year + 1;
        if (year < FirstYear || year > last || input.Month is < 1 or > 12
            || (reports && year == today.Year && input.Month > today.Month))
        {
            throw new ProtonToolInputException(reports ? "There is no report for that period." : "That period is outside the calendar.");
        }

        return reports && tab == ProtonPageTab.Annual && input.Month is not null
            ? throw new ProtonToolInputException("An annual report has no month.")
            : (year, input.Month, null);
    }

    /// <summary>
    /// The user's own business when they can see it, otherwise the first one they can: Design or Execution, never the
    /// Website area, which isn't a business.
    /// </summary>
    internal static string? HomeDomain(ProtonToolContext context)
    {
        static bool Business(string domain) => domain is DomainCodes.Design or DomainCodes.Execution;
        return context.Access.Domain is { } home && Business(home) && context.Access.VisibleDomains.Contains(home)
            ? home
            : context.Access.VisibleDomains.FirstOrDefault(Business);
    }
}

public sealed record ChoiceOption
{
    public required ProtonRefType Type { get; init; }

    public required long Id { get; init; }
}

public sealed record OfferChoicesInput
{
    [Description("The question, short: \"Which Alpha do you mean?\"")]
    public required string Question { get; init; }

    [Description("2 to 6 records a tool returned in this conversation (from find or a list). Leave out when offering replies.")]
    public IReadOnlyList<ChoiceOption>? Options { get; init; }

    [Description("Instead of records: 2 to 6 answers to your question (a period, design or execution, yes or no).")]
    public IReadOnlyList<ProtonQuickReply>? Replies { get; init; }
}

public sealed record ChoicesOffered(string Question, IReadOnlyList<ProtonChoice> Options, string Note);

public sealed record RepliesOffered(string Question, IReadOnlyList<ProtonQuickReplyOption> Replies, string Note);

/// <summary>
/// Lets the user answer with a click instead of typing: a pick between several matches, or one of a few fixed answers
/// to Proton's question. Only records the user's own tools found can be offered, and every label comes from the record
/// or the app, never from the model.
/// </summary>
public sealed class OfferChoicesTool : ProtonTool<OfferChoicesInput>
{
    private const string Shown = ProtonButtons.Shown;

    public override string Name => "offer_choices";

    public override string Description =>
        "Show buttons to answer your question with a click. Either options: when several records could be what the user " +
        "means (only records find or another tool returned in this conversation). Or replies: when your question has a " +
        "few fixed answers (which period, which business, yes or no). Ask the same question in your answer.";

    public override ProtonEndpoint Endpoint { get; } = ProtonRecords.ProjectGet;

    protected override Task<ProtonToolOutput> RunAsync(OfferChoicesInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var question = ProtonText.Cut(input.Question, 200)!;
        if ((input.Options is { Count: > 0 }) == (input.Replies is { Count: > 0 }))
        {
            throw new ProtonToolInputException("Offer either options (records) or replies, not both.");
        }

        return Task.FromResult(input.Replies is { Count: > 0 } replies ? Replies(question, replies, context) : Records(question, input.Options!, context));
    }

    private static ProtonToolOutput Replies(string question, IReadOnlyList<ProtonQuickReply> asked, ProtonToolContext context)
    {
        var replies = asked.Distinct().ToList();
        if (replies.Count is < ProtonUiRules.MinChoices or > ProtonUiRules.MaxChoices)
        {
            throw new ProtonToolInputException($"Offer {ProtonUiRules.MinChoices} to {ProtonUiRules.MaxChoices} replies.");
        }

        if (context.ActionPending && replies.Any(ProtonUiRules.IsYesOrNo))
        {
            throw new ProtonToolInputException("A proposal is waiting for the user's Confirm, so no yes or no buttons: the card is how they answer it.");
        }

        if ((replies.Contains(ProtonQuickReply.Design) && !context.Access.CanSee(DomainCodes.Design))
            || (replies.Contains(ProtonQuickReply.Execution) && !context.Access.CanSee(DomainCodes.Execution)))
        {
            throw new ProtonToolInputException("Offer only the businesses this user can see.");
        }

        var options = replies.Select(ProtonUiRules.Option).ToList();
        return new ProtonToolOutput(new RepliesOffered(question, options, Shown), []) { QuickReplies = options };
    }

    private static ProtonToolOutput Records(string question, IReadOnlyList<ChoiceOption> asked, ProtonToolContext context)
    {
        var options = asked.DistinctBy(o => (o.Type, o.Id)).ToList();
        if (options.Count is < ProtonUiRules.MinChoices or > ProtonUiRules.MaxChoices)
        {
            throw new ProtonToolInputException($"Offer {ProtonUiRules.MinChoices} to {ProtonUiRules.MaxChoices} options.");
        }

        var known = options.Select(o => context.KnownRecord(o.Type, o.Id)).ToList();
        if (known.Any(r => r is null))
        {
            throw new ProtonToolInputException("Offer only records a tool returned in this conversation: call find first.");
        }

        var choices = known.Select(r => new ProtonChoice(r!.Type, r.Id, r.Name, Detail(r), r.Domain)).ToList();
        return new ProtonToolOutput(new ChoicesOffered(question, choices, Shown), known.Select(r => r!).ToList()) { Choices = choices };
    }

    private static string Detail(ProtonRef record)
    {
        var kind = record.Type switch { ProtonRefType.Project => "Project", ProtonRefType.Client => "Client", ProtonRefType.Team => "Department chat", ProtonRefType.WebsiteProject => "Website project", _ => "Person" };
        return record.Domain is { } domain ? $"{kind} · {char.ToUpperInvariant(domain[0])}{domain[1..]}" : kind;
    }
}

public sealed record SuggestRepliesInput
{
    [Description("1 to 3 short replies the user might send next, in their words and language: \"Show last month too\", \"Open it\".")]
    public required IReadOnlyList<string> Replies { get; init; }
}

public sealed record RepliesSuggested(IReadOnlyList<string> Replies, string Note);

/// <summary>
/// Offers a few next things the user might say, as buttons. A tap sends back only the button's place in the list and
/// the server rebuilds the text, so the composer never holds model text and the turn is known not to be typed. None
/// while a proposal waits for its Confirm.
/// </summary>
public sealed class SuggestRepliesTool : ProtonTool<SuggestRepliesInput>
{
    public override string Name => "suggest_replies";

    public override string Description =>
        "Offer up to 3 short replies the user might send next, as buttons under your answer: natural follow-ups to what " +
        "you just said. Never one that confirms, sends, deletes or changes anything. Only when there are obvious next steps.";

    // anyone who uses Proton, social media staff included (they see no projects): each page or window checks its own permission
    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.OfRuleBased<NotificationsController>(nameof(NotificationsController.List));

    protected override Task<ProtonToolOutput> RunAsync(SuggestRepliesInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        if (context.ActionPending)
        {
            throw new ProtonToolInputException("A proposal is waiting for the user's Confirm, so no suggested replies now.");
        }

        var replies = input.Replies.Select(r => r.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (replies.Count is < 1 or > ProtonUiRules.MaxSuggestions
            || replies.Any(r => r.Length is < 2 or > ProtonUiRules.MaxSuggestionLength || r.Any(char.IsControl)))
        {
            throw new ProtonToolInputException(
                $"Suggest 1 to {ProtonUiRules.MaxSuggestions} replies of at most {ProtonUiRules.MaxSuggestionLength} characters each, on one line.");
        }

        return Task.FromResult(new ProtonToolOutput(new RepliesSuggested(replies, ProtonButtons.Shown), [])
        {
            Suggestions = replies,
        });
    }
}

public sealed record RefreshInput;

/// <summary>Fetches the page the user is on again, for "refresh" or after something changed outside the app's view.</summary>
public sealed class RefreshPageTool : ProtonTool<RefreshInput>
{
    public override string Name => "refresh_page";

    public override string Description => "Reload the data of the page the user is on, when they ask to refresh it.";

    // anyone who uses Proton, social media staff included (they see no projects): each page or window checks its own permission
    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.OfRuleBased<NotificationsController>(nameof(NotificationsController.List));

    protected override Task<ProtonToolOutput> RunAsync(RefreshInput input, ProtonToolContext context, CancellationToken cancellationToken)
        => Task.FromResult(new ProtonToolOutput(new UiOutcome("this page", "The page reloads its data when your answer is shown."), [])
        {
            UiCommand = ProtonUiCommand.Refresh,
        });
}

public sealed record OpenSurfaceInput
{
    public required ProtonSurface Surface { get; init; }

    [Description("The record it is for, from find or another tool: a project for edit_project, project_report, " +
                 "project_payment_terms, add_project_expense, site_pricing, new_invoice, record_payment, " +
                 "view_project_file, file_comments, portal_discussion, portal_preview, and on an Execution client site view_boq, " +
                 "to_pocket and ask_pocket, and project_progress, payment_history, project_client, blocked_change, project_about, " +
                 "view_invoice, send_invoice, auto_invoice, view_receipt, project_budget, budget_history, new_design_vo, send_design_vo " +
                 "and supervision_taken; a client for edit_client; a person for " +
                 "message_person; a website project for edit_website_project. Leave out for the others.")]
    public long? Id { get; init; }

    [Description("view_project_file and file_comments (required), portal_discussion (optional, to open one file's thread): the project file's item_id, from get_project_files. view_boq (required): the BOQ's id, from list_boqs. " +
                 "view_invoice and send_invoice (required), record_payment (optional, to pay one invoice): the invoice's id. view_receipt: the payment's id. " +
                 "blocked_change: the blocked change's id (from get_my_notifications). message_group: the chat group's id (from find_recipient). " +
                 "new_social_post (optional): the campaign's id. send_design_vo (required): the variation order's id.")]
    public long? ItemId { get; init; }

    [Description("new_social_post only (optional): the day the post's time starts on, today or later.")]
    public DateOnly? Day { get; init; }

    [Description("Which business, for surfaces not tied to a record (new project, new client, invite, new meeting, settings). " +
                 "Leave out for the user's own.")]
    public ProtonDomain? Domain { get; init; }

    [Description("settings_section only. media is the Social media area's; labels and types are company-wide.")]
    public ProtonSettingsSection? Section { get; init; }

    [Description("company_overview_tab only: overview, people, teams, meetings, forecast or pipeline.")]
    public ProtonCompanyTab? Tab { get; init; }
}

/// <summary>
/// Opens a form, dialog or drawer for the user, on its own page: only one they could open themselves (the endpoint
/// it saves through, a record they can see), never a one-click confirm. Opening fills and saves nothing; anything that
/// emails someone opens only when the user asked in their own words.
/// </summary>
public sealed class OpenSurfaceTool(
    ProtonRecords records, ProtonPortalTab portal, IProjectFileCommentService fileComments, IPortalDiscussionService discussion,
    IProjectService projects, IBoqService boqs, IBlockedChangeService blockedChanges, IInvoiceService invoices, IPaymentService payments,
    IMessagingService messaging, ISocialCampaignService campaigns, IDesignVoService vos)
    : ProtonTool<OpenSurfaceInput>
{
    /// <summary>A budget, a variation order and supervision taken are shown only to those who see the money.</summary>
    private static readonly ProtonEndpoint BudgetRead = ProtonEndpoint.Of<ProjectBudgetsController>(nameof(ProjectBudgetsController.Get));

    private static readonly ProtonEndpoint VoRead = ProtonEndpoint.Of<DesignVosController>(nameof(DesignVosController.List));

    private static readonly ProtonEndpoint SupervisionRead = ProtonEndpoint.Of<SupervisionWithdrawalsController>(nameof(SupervisionWithdrawalsController.List));

    /// <summary>The billing windows are shown only to those who see the money (the app's billing windows check financial:view first).</summary>
    private static readonly ProtonEndpoint BillingRead = ProtonEndpoint.Of<InvoicesController>(nameof(InvoicesController.Get));

    /// <summary>A campaign's posts are read with the campaigns page's own permission.</summary>
    private static readonly ProtonEndpoint CampaignRead = ProtonEndpoint.Of<SocialCampaignsController>(nameof(SocialCampaignsController.Get));

    /// <summary>
    /// Who has each settings section: whoever may change something in it, as the app's settingsSections.ts shows them;
    /// none for the sections everyone has (the theme, Contact the developer, and the Social media area's media).
    /// </summary>
    public static readonly IReadOnlyDictionary<ProtonSettingsSection, string[]> SettingsSections = new Dictionary<ProtonSettingsSection, string[]>
    {
        [ProtonSettingsSection.General] = [],
        [ProtonSettingsSection.Time] = [PermissionCodes.DomainSettingsManage, PermissionCodes.WorkingTimeManage],
        [ProtonSettingsSection.Finance] = [PermissionCodes.BillingSettingsManage, PermissionCodes.ExchangeRateManage, PermissionCodes.CompanySettingsManage, PermissionCodes.WorkingTimeManage],
        [ProtonSettingsSection.Projects] = [PermissionCodes.DomainSettingsManage],
        [ProtonSettingsSection.Notifications] = [PermissionCodes.DomainSettingsManage],
        [ProtonSettingsSection.Teams] = [PermissionCodes.TeamManage],
        [ProtonSettingsSection.Admins] = [PermissionCodes.EmployeeInvite, PermissionCodes.EmployeeInviteSuperAdmin, PermissionCodes.PermissionManage],
        [ProtonSettingsSection.Data] = [PermissionCodes.WorkEntryViewAll],
        [ProtonSettingsSection.Labels] = [PermissionCodes.CompanySettingsManage],
        [ProtonSettingsSection.Contact] = [],
        [ProtonSettingsSection.Types] = [PermissionCodes.CompanySettingsManage],
        [ProtonSettingsSection.Media] = [],
    };

    /// <summary>Site staff have no meetings page: they add a meeting on the site's own Meetings tab.</summary>
    internal const string MeetingOnSite =
        "Site staff add a meeting on the site's Meetings tab, not in a form opened from here: open the site there with open_record, or propose the meeting on a card.";

    public override string Name => "open_surface";

    public override string Description =>
        "Open a form, dialog or tab for the user (\"open the new project form\", \"let me edit Acme's details\", \"take me " +
        "to the finance settings\", \"I want to message Sara\", \"open the comments on the floor plan\", \"show me the " +
        "discussion with the client\", \"show me the floor plan PDF\", \"open the website project form\", \"open the VO for the second " +
        "bathroom\", \"I want to move money to the pocket money\", \"show me invoice 12\", \"open the blocked change\", \"start a post " +
        "for Friday\"). It only opens it: the user fills it in and " +
        "saves it themselves. Use the record's id from find when the surface is for one. Changes you can propose go on a card instead.";

    // anyone who uses Proton, social media staff included (they see no projects): each page or window checks its own permission
    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.OfRuleBased<NotificationsController>(nameof(NotificationsController.List));

    protected override async Task<ProtonToolOutput> RunAsync(OpenSurfaceInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var spec = ProtonSurfaces.All[input.Surface];
        if (spec.Endpoint is { } endpoint)
        {
            await context.RequireAsync(endpoint);
        }

        if (spec.EmailsSomeone && !context.OwnWords)
        {
            throw new ProtonToolInputException("This form emails someone, so it opens only when the user asks for it in their own words.");
        }

        var settings = input.Surface == ProtonSurface.SettingsSection ? SettingsSectionOf(input, context) : (ProtonSettingsSection?)null;
        var companyTab = input.Surface == ProtonSurface.CompanyOverviewTab ? input.Tab ?? ProtonCompanyTab.Overview : (ProtonCompanyTab?)null;
        if (companyTab == ProtonCompanyTab.Meetings && !context.Access.Has(PermissionCodes.MeetingManage))
        {
            throw new ProtonToolInputException("The company overview's meetings tab is for those who manage meetings.");
        }

        if (companyTab == ProtonCompanyTab.Forecast && !context.Access.Has(PermissionCodes.FinancialView))
        {
            throw new ProtonToolInputException("The company overview's forecast tab is for those who see the money.");
        }

        if (companyTab == ProtonCompanyTab.Pipeline && !context.Access.Has(PermissionCodes.FinancialView))
        {
            throw new ProtonToolInputException("The company overview's pipeline tab is for those who see the money.");
        }

        ProtonRef? record = null;
        string? domain = null;
        if (spec.Record is { } kind)
        {
            record = input.Id is { } id ? await records.FindAsync(kind, id, context, cancellationToken) ?? throw new Exceptions.Base.NotFoundException("Not found.")
                : throw new ProtonToolInputException($"Which {kind.ToString().ToLowerInvariant()}? Give its id from find.");
            domain = record.Domain;
        }
        else if (!spec.Company)
        {
            // the media section is the Social media area's Settings, not a business's
            domain = settings == ProtonSettingsSection.Media ? DomainCodes.Social : spec.OnlyIn ?? input.Domain?.Code() ?? OpenPageTool.HomeDomain(context);
        }

        if (!spec.Company && (domain is null || !context.Access.VisibleDomains.Contains(domain)))
        {
            throw new ProtonToolInputException("This user can't see that business.");
        }

        if (spec.OnlyIn is { } only && domain != only)
        {
            throw new ProtonToolInputException(only == DomainCodes.Website ? $"{spec.Label} is in the Website area." : $"{spec.Label} is only for {only} projects.");
        }

        if (input.Surface == ProtonSurface.NewMeeting && OpenPageTool.EmployeeOutsideDesign(context, domain))
        {
            throw new ProtonToolInputException(MeetingOnSite);
        }

        var day = input.Day is { } asked
            ? input.Surface != ProtonSurface.NewSocialPost ? throw new ProtonToolInputException("Only new_social_post opens on a day.")
                : asked < context.Today ? throw new ProtonToolInputException("A new post starts today or later.") : asked
            : (DateOnly?)null;

        var itemId = await ItemOfAsync(input, record, context, cancellationToken);
        var label = record is null ? spec.Label : $"{spec.Label} for {record.Name}";
        var command = new ProtonUiCommand(
            ProtonUiCommandType.OpenSurface, label, record?.Id, domain, Surface: input.Surface,
            SettingsSection: settings,
            CompanyTab: companyTab,
            ItemId: itemId, Day: day);
        return new ProtonToolOutput(
            new UiOutcome(label, "The app opens it when your answer is shown, without filling or saving anything. Say what you opened."),
            record is null ? [] : [record]) { UiCommand = command };
    }

    /// <summary>
    /// The settings section asked for, when this user has it: a section shows only to whoever may change something in it,
    /// and departments are on the company overview for those who reach it.
    /// </summary>
    private static ProtonSettingsSection SettingsSectionOf(OpenSurfaceInput input, ProtonToolContext context)
    {
        var section = input.Section ?? ProtonSettingsSection.General;
        var codes = SettingsSections[section];
        if (codes.Length > 0 && !codes.Any(context.Access.Has))
        {
            throw new ProtonToolInputException($"The {section.ToString().ToLowerInvariant()} settings aren't available to this user.");
        }

        return section == ProtonSettingsSection.Teams && context.Access.Has(PermissionCodes.CompanyView)
            ? throw new ProtonToolInputException("This user manages departments on the company overview's teams tab: open company_overview_tab with tab teams.")
            : section;
    }

    /// <summary>
    /// The project file a surface opens on, read as its page reads it, and the checks of a project's portal surfaces:
    /// the discussion opens only for those taking part in it, the preview only on a project with a client.
    /// </summary>
    private async Task<long?> ItemOfAsync(OpenSurfaceInput input, ProtonRef? project, ProtonToolContext context, CancellationToken cancellationToken)
    {
        switch (input.Surface)
        {
            case ProtonSurface.FileComments or ProtonSurface.ViewProjectFile:
                var item = input.ItemId ?? throw new ProtonToolInputException("Which file? Give its item id from the project's files.");
                await fileComments.ListAsync(project!.Id, item, cancellationToken);
                return item;
            case ProtonSurface.PortalDiscussion:
                if (!await portal.TakesPartAsync(project!.Id, cancellationToken))
                {
                    throw new Exceptions.Base.NotFoundException("Not found.");
                }

                if (input.ItemId is { } thread)
                {
                    await discussion.ThreadAsync(Business.Portal.DiscussionSide.Staff, project.Id, thread, cancellationToken);
                }

                return input.ItemId;
            case ProtonSurface.PortalPreview:
                return await portal.CanOpenPortalAsync(project!, ProtonProjectPart.Presentation, context, cancellationToken)
                    ? null
                    : throw new Exceptions.Base.NotFoundException("Not found.");
            case ProtonSurface.ProjectPaymentTerms:
                // the customer payment window is a Design client project's, as its page offers it
                return (await projects.GetAsync(project!.Id, cancellationToken)).BillingType == BillingType.Client
                    ? null
                    : throw new ProtonToolInputException("The customer payment is only on a Design client project.");
            case ProtonSurface.ProjectDepartments:
                // the window is on a Design client project still open to changes, as its page offers it
                var design = await projects.GetAsync(project!.Id, cancellationToken);
                if (design.BillingType != BillingType.Client)
                {
                    throw new ProtonToolInputException("Departments are only on a Design client project.");
                }

                return design.Status is ProjectStatus.Completed or ProjectStatus.Archived || design.FinalizedAt is not null
                    ? throw new ProtonToolInputException("The project is completed, archived or finalized: its departments no longer change.")
                    : null;
            case ProtonSurface.ViewBoq or ProtonSurface.ToPocket or ProtonSurface.AskPocket:
                // a site's BOQs and pocket money are a client site's, as its page shows them
                var site = await projects.GetAsync(project!.Id, cancellationToken);
                if (site.BillingType != BillingType.Client || site.Client is null)
                {
                    throw new ProtonToolInputException($"{ProtonSurfaces.All[input.Surface].Label} is only on a site with a client.");
                }

                if (input.Surface != ProtonSurface.ViewBoq)
                {
                    return null;
                }

                var boq = input.ItemId ?? throw new ProtonToolInputException("Which BOQ? Give its id from list_boqs.");
                return (await boqs.GetAsync(boq, cancellationToken)).ProjectId == project.Id
                    ? boq
                    : throw new Exceptions.Base.NotFoundException("Not found.");
            default:
                return await WindowItemAsync(input, project, context, cancellationToken);
        }
    }

    /// <summary>
    /// The project windows' own rules, as the page offers them, and the record each opens on, read through its own
    /// service and only when it is that project's: an invoice, a payment or a blocked change of another project is
    /// "not found", as is a chat group the user isn't in or a campaign that doesn't exist.
    /// </summary>
    private async Task<long?> WindowItemAsync(OpenSurfaceInput input, ProtonRef? project, ProtonToolContext context, CancellationToken cancellationToken)
    {
        switch (input.Surface)
        {
            case ProtonSurface.ProjectProgress:
                var open = await projects.GetAsync(project!.Id, cancellationToken);
                return open.Status is ProjectStatus.Completed or ProjectStatus.Archived
                    ? throw new ProtonToolInputException("The project is completed or archived: its progress no longer changes.")
                    : null;
            case ProtonSurface.PaymentHistory:
                // a site's payment, or a Design client project's
                return project!.Domain == DomainCodes.Execution || (await projects.GetAsync(project.Id, cancellationToken)).BillingType == BillingType.Client
                    ? null
                    : throw new ProtonToolInputException("Only a site or a Design client project has a payment history.");
            case ProtonSurface.BlockedChange:
                var change = input.ItemId ?? throw new ProtonToolInputException("Which blocked change? Give its id from the notification.");
                return (await blockedChanges.GetAsync(change, cancellationToken)).ProjectId == project!.Id
                    ? change
                    : throw new Exceptions.Base.NotFoundException("Not found.");
            case ProtonSurface.ViewInvoice or ProtonSurface.SendInvoice or ProtonSurface.RecordPayment:
                await context.RequireAsync(BillingRead);
                if (input.ItemId is not { } invoice)
                {
                    return input.Surface == ProtonSurface.RecordPayment ? null : throw new ProtonToolInputException("Which invoice? Give its id.");
                }

                return (await invoices.GetAsync(invoice, cancellationToken)).Project.Id == project!.Id
                    ? invoice
                    : throw new Exceptions.Base.NotFoundException("Not found.");
            case ProtonSurface.AutoInvoice:
                await context.RequireAsync(BillingRead);
                var billed = await projects.GetAsync(project!.Id, cancellationToken);
                return billed.BillingType == BillingType.Client && billed.Client is not null
                    ? null
                    : throw new ProtonToolInputException("Auto invoice is only for a project with a client.");
            case ProtonSurface.ViewReceipt:
                await context.RequireAsync(BillingRead);
                var payment = input.ItemId ?? throw new ProtonToolInputException("Which payment? Give its id.");
                return (await payments.GetAsync(payment, cancellationToken)).Project.Id == project!.Id
                    ? payment
                    : throw new Exceptions.Base.NotFoundException("Not found.");
            case ProtonSurface.MessageGroup:
                var group = input.ItemId ?? throw new ProtonToolInputException("Which chat group? Give its id from find_recipient.");
                return (await messaging.ConversationsAsync(cancellationToken)).Any(c => c.Group?.Id == group)
                    ? group
                    : throw new Exceptions.Base.NotFoundException("Not found.");
            case ProtonSurface.NewSocialPost when input.ItemId is { } campaign:
                await context.RequireAsync(CampaignRead);
                return (await campaigns.GetAsync(campaign, cancellationToken)).Id;
            default:
                return await MoneyWindowItemAsync(input, project, context, cancellationToken);
        }
    }

    /// <summary>
    /// A project's money windows, as its page offers them: a budget is set with financial:write on Design and
    /// project:pricing_manage on a site; variation orders are a Design client project's; supervision a client site's;
    /// a variation order to send is one of the project's, not cancelled.
    /// </summary>
    private async Task<long?> MoneyWindowItemAsync(OpenSurfaceInput input, ProtonRef? project, ProtonToolContext context, CancellationToken cancellationToken)
    {
        switch (input.Surface)
        {
            case ProtonSurface.ProjectBudget:
                await context.RequireAsync(BudgetRead);
                var sets = project!.Domain == DomainCodes.Execution ? PermissionCodes.ProjectPricingManage : PermissionCodes.FinancialWrite;
                return context.Access.Has(sets) ? null : throw new Exceptions.Base.ForbiddenException(ErrorCodes.Forbidden, "This user isn't allowed to see that.");
            case ProtonSurface.NewDesignVo or ProtonSurface.SendDesignVo:
                await context.RequireAsync(VoRead);
                if ((await projects.GetAsync(project!.Id, cancellationToken)).BillingType != BillingType.Client)
                {
                    throw new ProtonToolInputException("Variation orders are only on a Design client project.");
                }

                if (input.Surface == ProtonSurface.NewDesignVo)
                {
                    return null;
                }

                var vo = input.ItemId ?? throw new ProtonToolInputException("Which variation order? Give its id.");
                return (await vos.ListAsync(project.Id, cancellationToken)).Any(v => v.Id == vo && v.Status != DesignVoStatus.Cancelled)
                    ? vo
                    : throw new Exceptions.Base.NotFoundException("Not found.");
            case ProtonSurface.SupervisionTaken:
                await context.RequireAsync(SupervisionRead);
                return (await projects.GetAsync(project!.Id, cancellationToken)).BillingType == BillingType.Client
                    ? null
                    : throw new ProtonToolInputException("Supervision is only taken on a client site.");
            default:
                return null;
        }
    }
}

public sealed record SetPreferenceInput
{
    [Description("Light or dark.")]
    public ProtonTheme? Theme { get; init; }

    [Description("Message sounds on (true) or off (false): only when the user asked in their own words.")]
    public bool? Sounds { get; init; }
}

/// <summary>Changes one of the person's own display choices in this browser: the theme, or message sounds when they asked.</summary>
public sealed class SetPreferenceTool : ProtonTool<SetPreferenceInput>
{
    public override string Name => "set_preference";

    public override string Description => "Switch the app to light or dark, or turn message sounds on or off, when the user asks.";

    // anyone who uses Proton, social media staff included (they see no projects): each page or window checks its own permission
    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.OfRuleBased<NotificationsController>(nameof(NotificationsController.List));

    protected override Task<ProtonToolOutput> RunAsync(SetPreferenceInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        if (input.Theme is null == input.Sounds is null)
        {
            throw new ProtonToolInputException("Change one thing: the theme or the sounds.");
        }

        // a muted chat can hide a message someone sent: only the person's own words turn the sounds off
        if (input.Sounds is not null && !context.OwnWords)
        {
            throw new ProtonToolInputException("Sounds change only when the user asks for it in their own words.");
        }

        var command = input.Theme is { } theme
            ? new ProtonUiCommand(ProtonUiCommandType.SetPreference, theme == ProtonTheme.Dark ? "dark mode" : "light mode", Theme: theme)
            : new ProtonUiCommand(ProtonUiCommandType.SetPreference, input.Sounds == true ? "message sounds on" : "message sounds off", Sounds: input.Sounds);
        return Task.FromResult(new ProtonToolOutput(new UiOutcome(command.Label, "The app changes it when your answer is shown. Say so in a few words."), [])
        {
            UiCommand = command,
        });
    }
}

public sealed record FillFormInput
{
    public required ProtonForm Form { get; init; }

    [Description("The record the form is for: the project for edit_project, report_options, portal_intro, portal_message, materials, " +
                 "payment, project_expense and labour_week; the client, requirement, department, invoice, company expense, website project, " +
                 "service, office or social link being edited; the work entry for work_entry_comment; the file's item id for " +
                 "file_rename and file_comment; the person for schedule and hour_excuse. Leave out for something new.")]
    public long? Id { get; init; }

    public ClientFill? Client { get; init; }

    public MeetingFill? Meeting { get; init; }

    public NewProjectFill? NewProject { get; init; }

    public EditProjectFill? EditProject { get; init; }

    public ReportBugFill? ReportBug { get; init; }

    public InviteFill? Invite { get; init; }

    [Description("The draft for a chat: give person_id or team_id (from find_recipient) and the body.")]
    public MessageDraft? Message { get; init; }

    [Description("The user's own work for the log form.")]
    public LogWorkFill? LogWork { get; init; }

    public RequirementFill? Requirement { get; init; }

    public WorkEntryCommentFill? WorkEntryComment { get; init; }

    public ReportOptionsFill? ReportOptions { get; init; }

    public TeamFill? Team { get; init; }

    public ProfileFill? Profile { get; init; }

    public FileRenameFill? FileRename { get; init; }

    public FileCommentFill? FileComment { get; init; }

    public PortalIntroFill? PortalIntro { get; init; }

    public PortalMessageFill? PortalMessage { get; init; }

    public WebsiteProjectFill? WebsiteProject { get; init; }

    public WebsiteServiceFill? WebsiteService { get; init; }

    public WebsiteLocationFill? WebsiteLocation { get; init; }

    public WebsiteSocialLinkFill? WebsiteSocialLink { get; init; }

    public CompanyDetailsFill? CompanyDetails { get; init; }

    public CompanyExpenseFill? CompanyExpense { get; init; }

    public MaterialsFill? Materials { get; init; }

    public InvoiceFill? Invoice { get; init; }

    public PaymentFill? Payment { get; init; }

    public ProjectExpenseFill? ProjectExpense { get; init; }

    public LabourWeekFill? LabourWeek { get; init; }

    public ScheduleFill? Schedule { get; init; }

    public HourExcuseFill? HourExcuse { get; init; }
}

public sealed record MessageDraft
{
    public long? PersonId { get; init; }

    public long? TeamId { get; init; }

    [Description("The message, in the user's voice, from what the user said.")]
    public required string Body { get; init; }
}

/// <summary>What filling a form needs: the endpoint it saves through (new and edited), the user's own words, a family switched on.</summary>
/// <param name="TypedOnly">It sends something in the user's name, reaches clients or the public website: only on a turn they typed.</param>
/// <param name="Family">The whole form is about pay (or money): only while that family of Proton's actions is switched on.</param>
public sealed record ProtonFormSpec(string Label, ProtonEndpoint? New, ProtonEndpoint? Edit = null, bool TypedOnly = false, ProtonFamily? Family = null);

/// <summary>Every form Proton can fill and what filling it needs; a test checks every <see cref="ProtonForm"/> is here.</summary>
public static class ProtonFormSpecs
{
    private static ProtonEndpoint W<T>(string action) where T : Microsoft.AspNetCore.Mvc.ControllerBase => ProtonEndpoint.OfWrite<T>(action);

    public static readonly IReadOnlyDictionary<ProtonForm, ProtonFormSpec> All = new Dictionary<ProtonForm, ProtonFormSpec>
    {
        [ProtonForm.Client] = new("the client form", W<ClientsController>(nameof(ClientsController.Create)), W<ClientsController>(nameof(ClientsController.Update))),
        [ProtonForm.Meeting] = new("the meeting form", W<MeetingsController>(nameof(MeetingsController.Create))),
        [ProtonForm.NewProject] = new("the new project form", W<ProjectsController>(nameof(ProjectsController.Create))),
        [ProtonForm.EditProject] = new("the project details form", W<ProjectsController>(nameof(ProjectsController.Update))),
        [ProtonForm.ReportBug] = new("the Contact the developer form", null, TypedOnly: true),
        [ProtonForm.Invite] = new("the invite form", W<InvitationsController>(nameof(InvitationsController.Create)), TypedOnly: true),
        [ProtonForm.Message] = new("a draft", null, TypedOnly: true),
        [ProtonForm.LogWork] = new("the log work form", W<WorkEntriesController>(nameof(WorkEntriesController.Create))),
        [ProtonForm.Requirement] = new("the requirement form", W<RequirementsController>(nameof(RequirementsController.Create)), W<RequirementsController>(nameof(RequirementsController.Update))),
        [ProtonForm.WorkEntryComment] = new("the work entry's comment", W<WorkEntriesController>(nameof(WorkEntriesController.AddComment)), TypedOnly: true),
        [ProtonForm.ReportOptions] = new("the report's options", ProtonEndpoint.Of<ProjectsController>(nameof(ProjectsController.Report))),
        [ProtonForm.Team] = new("the team's name", W<TeamsController>(nameof(TeamsController.Create)), W<TeamsController>(nameof(TeamsController.Rename))),
        [ProtonForm.Profile] = new("your profile form", ProtonEndpoint.OfRuleBasedWrite<ProfileController>(nameof(ProfileController.UpdateProfile))),
        [ProtonForm.FileRename] = new("the file's rename form", W<ProjectFilesController>(nameof(ProjectFilesController.Update))),
        [ProtonForm.FileComment] = new("the file's comment", W<ProjectFilesController>(nameof(ProjectFilesController.Comment)), TypedOnly: true),
        [ProtonForm.PortalIntro] = new("the client portal's introduction", W<ProjectPortalContentController>(nameof(ProjectPortalContentController.SetSummary)), TypedOnly: true),
        [ProtonForm.PortalMessage] = new("a draft to the client", null, TypedOnly: true),
        [ProtonForm.WebsiteProject] = new("the website project form", W<WebsiteController>(nameof(WebsiteController.CreateProject)), W<WebsiteController>(nameof(WebsiteController.UpdateProject)), TypedOnly: true),
        [ProtonForm.WebsiteService] = new("the website service form", W<WebsiteController>(nameof(WebsiteController.AddService)), W<WebsiteController>(nameof(WebsiteController.UpdateService)), TypedOnly: true),
        [ProtonForm.WebsiteLocation] = new("the website office form", W<WebsiteController>(nameof(WebsiteController.AddLocation)), W<WebsiteController>(nameof(WebsiteController.UpdateLocation)), TypedOnly: true),
        [ProtonForm.WebsiteSocialLink] = new("the website link form", W<WebsiteController>(nameof(WebsiteController.AddSocialLink)), W<WebsiteController>(nameof(WebsiteController.UpdateSocialLink)), TypedOnly: true),
        [ProtonForm.CompanyDetails] = new("the company details form", W<CompanyController>(nameof(CompanyController.UpdateSettings))),
        [ProtonForm.CompanyExpense] = new("the company expense form", W<OverheadController>(nameof(OverheadController.Create)), W<OverheadController>(nameof(OverheadController.Update))),
        [ProtonForm.Materials] = new("the site expenses sheet", W<SiteExpensesController>(nameof(SiteExpensesController.Add))),
        [ProtonForm.Invoice] = new("the invoice form", W<InvoicesController>(nameof(InvoicesController.Create)), W<InvoicesController>(nameof(InvoicesController.Update))),
        [ProtonForm.Payment] = new("the record payment form", W<PaymentsController>(nameof(PaymentsController.Record)), Family: ProtonFamily.Money),
        [ProtonForm.ProjectExpense] = new("the project expense form", W<ExpensesController>(nameof(ExpensesController.Create))),
        [ProtonForm.LabourWeek] = new("the labour week", W<LabourController>(nameof(LabourController.SubmitWeek))),
        [ProtonForm.Schedule] = new("the person's schedule", W<SchedulesController>(nameof(SchedulesController.Set)), Family: ProtonFamily.PayRules),
        [ProtonForm.HourExcuse] = new("the excuse hours form", W<HourExcusesController>(nameof(HourExcusesController.Add)), Family: ProtonFamily.PayRules),
    };

    /// <summary>The forms whose fill id names the record being edited (others name the project or person the form is on).</summary>
    public static readonly IReadOnlySet<ProtonForm> IdEdits = new HashSet<ProtonForm>
    {
        ProtonForm.Client, ProtonForm.Requirement, ProtonForm.Team, ProtonForm.WebsiteProject, ProtonForm.WebsiteService,
        ProtonForm.WebsiteLocation, ProtonForm.WebsiteSocialLink, ProtonForm.CompanyExpense, ProtonForm.Invoice,
    };
}

/// <summary>
/// Fills a form for the user to review and save themselves: the form opened with open_surface (in the same answer or
/// before), its values typed per form, checked here first. The app fills empty, visible fields only, marks them, and
/// never submits; Enter in a filled form waits until the user has touched it. Passwords, permissions, roles, bank
/// details and uploads can't be expressed. Money values only while money actions are on and only amounts the user
/// gave; the pay forms only while pay-rule actions are on. What reaches clients, the public website or someone's
/// inbox needs the user's own words.
/// </summary>
public sealed class FillFormTool(
    ProtonRecords records, IMessagingService messaging, ProtonPortalTab portal, IServiceProvider services, IOptions<ProtonOptions> options)
    : ProtonTool<FillFormInput>
{
    public override string Name => "fill_form";

    public override string Description =>
        "Fill a form for the user to check and save: the form opens itself when it isn't open (the record's page, then " +
        "the form). Give only the values for that form, from what the user said or a tool returned; leave out anything you " +
        "don't know. The user presses Save or Send themselves. Money amounts only when the user gave them. For changes " +
        "you can propose on a card, propose instead unless the user asked for the form.";

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.Of<ProjectsController>(nameof(ProjectsController.List));

    protected override async Task<ProtonToolOutput> RunAsync(FillFormInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var fill = new ProtonFormFill(
            input.Form, input.Id, input.Client, input.Meeting, input.NewProject, input.EditProject, input.ReportBug, input.Invite,
            input.Message is { } m ? new MessageFill { Body = m.Body } : null, input.LogWork, input.Requirement, input.WorkEntryComment,
            input.ReportOptions, input.Team, input.Profile, input.FileRename, input.FileComment, input.PortalIntro, input.PortalMessage,
            input.WebsiteProject, input.WebsiteService, input.WebsiteLocation, input.WebsiteSocialLink, input.CompanyDetails,
            input.CompanyExpense, input.Materials, input.Invoice, input.Payment, input.ProjectExpense, input.LabourWeek, input.Schedule,
            input.HourExcuse);
        try
        {
            _ = fill.Values;
        }
        catch (InvalidOperationException)
        {
            throw new ProtonToolInputException($"Give the values of the {input.Form} form, and only those.");
        }

        var problems = ProtonFormRules.Problems(fill);
        if (problems.Count > 0)
        {
            throw new ProtonToolInputException(string.Join(" ", problems));
        }

        // what the form saves through: a new record's endpoint, or an edited one's
        var spec = ProtonFormSpecs.All[input.Form];
        var editing = input.Id is not null && ProtonFormSpecs.IdEdits.Contains(input.Form);
        if ((editing ? spec.Edit ?? spec.New : spec.New) is { } endpoint)
        {
            await context.RequireAsync(endpoint);
        }

        if (spec.TypedOnly && !context.OwnWords)
        {
            throw new ProtonToolInputException("This form sends something in the user's name or shows it to people outside the company, so it is filled only when they ask in their own words.");
        }

        if (spec.Family is { } family && !options.Value.Actions.IsOn(family))
        {
            throw new ProtonToolInputException("This form is about pay or money, which isn't switched on for Proton: the user fills it in themselves. Offer to open it.");
        }

        CheckMoney(fill, context);

        var label = spec.Label;
        ProtonRef? record = null;
        switch (input.Form)
        {
            case ProtonForm.EditProject:
                record = await ProjectAsync(input.Id, context, cancellationToken);
                break;
            case ProtonForm.Client:
                if (input.Client!.Email is { } clientEmail)
                {
                    Given(clientEmail, context, "an email address");
                }

                if (input.Id is { } clientId)
                {
                    record = await Visible(ProtonRefType.Client, clientId, context, cancellationToken);
                }

                break;
            case ProtonForm.Meeting when OpenPageTool.EmployeeOutsideDesign(context, OpenPageTool.HomeDomain(context)):
                throw new ProtonToolInputException(OpenSurfaceTool.MeetingOnSite);
            case ProtonForm.Meeting when input.Meeting!.ProjectId is { } meetingProject:
                _ = await ProjectAsync(meetingProject, context, cancellationToken);
                break;
            case ProtonForm.LogWork when input.LogWork!.ProjectId is { } workProject:
                _ = await ProjectAsync(workProject, context, cancellationToken);
                break;
            case ProtonForm.NewProject when input.NewProject!.ClientId is { } newClient:
                _ = await Visible(ProtonRefType.Client, newClient, context, cancellationToken);
                break;
            case ProtonForm.Invite when input.Invite!.Email is { } email:
                Given(email, context, "an email address");
                break;
            case ProtonForm.Message:
                (record, label) = await RecipientAsync(input.Message!, context, cancellationToken);
                fill = fill with { Id = record.Id };
                break;
            default:
                record = await CheckNewFormAsync(fill, context, cancellationToken);
                break;
        }

        if (record is not null && input.Form != ProtonForm.Message)
        {
            label = $"{label} for {record.Name}";
        }

        var chat = record?.Type == ProtonRefType.Team ? ProtonSurface.MessageTeam : ProtonSurface.MessagePerson;
        var command = new ProtonUiCommand(ProtonUiCommandType.FillForm, label, record?.Id, record?.Domain, Fill: fill,
            Surface: input.Form == ProtonForm.Message ? chat : null);
        return new ProtonToolOutput(
            new UiOutcome(label, "The app fills the empty fields when your answer is shown; the user checks and saves it. Say so, and say what you left out."),
            record is null ? [] : [record]) { UiCommand = command };
    }

    /// <summary>
    /// Money values only while the Money family is on, on a turn in the user's own words, and each an amount the user gave: a figure in
    /// the data (an invoice, a message, a file) never becomes an amount in a form.
    /// </summary>
    private void CheckMoney(ProtonFormFill fill, ProtonToolContext context)
    {
        var money = ProtonFormRules.MoneyIn(fill.Values);
        if (money.Count == 0)
        {
            return;
        }

        if (!options.Value.Actions.IsOn(ProtonFamily.Money))
        {
            throw new ProtonToolInputException("Amounts can't be filled: money isn't switched on for Proton. Fill the rest and leave the amounts to the user.");
        }

        if (!context.OwnWords)
        {
            throw new ProtonToolInputException("Amounts are filled only when the user gives them in their own words.");
        }

        // the same reading of the user's figures as a money card ("1,500", "1.5k", "$900"), so a form and a card agree
        var given = Actions.MoneyText.FiguresIn(context.UserWords);
        if (money.FirstOrDefault(m => !context.FromUser(given.Contains(m.Value), Actions.MoneyText.Phrase(m.Value))) is { Field: not null } missing)
        {
            throw new ProtonToolInputException($"{missing.Field}: use only an amount the user gave in this conversation; leave it out otherwise.");
        }
    }

    /// <summary>The records the newer forms name, each read as its own page reads it: not found when the user can't see it.</summary>
    private async Task<ProtonRef?> CheckNewFormAsync(ProtonFormFill fill, ProtonToolContext context, CancellationToken cancellationToken)
    {
        T Service<T>() where T : notnull => services.GetRequiredService<T>();
        switch (fill.Form)
        {
            case ProtonForm.Requirement:
            {
                var r = fill.Requirement!;
                var project = await ProjectAsync(r.ProjectId ?? (fill.Id is null ? null : throw new ProtonToolInputException("Give project_id too.")), context, cancellationToken);
                if (fill.Id is { } requirementId)
                {
                    await Actions.RequirementText.FindAsync(Service<Services.Requirements.Abstraction.IRequirementService>(), project.Id, requirementId, cancellationToken);
                }

                foreach (var person in r.AssigneeIds ?? [])
                {
                    _ = await Visible(ProtonRefType.Person, person, context, cancellationToken);
                }

                return project;
            }
            case ProtonForm.WorkEntryComment:
            {
                // the entry opens on its person's page: the command names them, so the app knows where
                var entry = (await Service<Services.WorkEntries.Abstraction.IWorkEntryQueryService>().GetAsync(fill.Id!.Value, cancellationToken)).Entry;
                return new ProtonRef(ProtonRefType.Person, entry.Person.Id, entry.Person.Name, DomainCodes.Design);
            }
            case ProtonForm.ReportOptions:
                return await ProjectAsync(fill.Id, context, cancellationToken, DomainCodes.Design);
            case ProtonForm.Team when fill.Id is { } teamId:
                var team = (await Service<Services.Teams.Abstraction.ITeamService>().ListAsync(cancellationToken)).FirstOrDefault(t => t.Id == teamId)
                    ?? throw new Exceptions.Base.NotFoundException("Not found.");
                return new ProtonRef(ProtonRefType.Team, team.Id, team.Name);
            case ProtonForm.FileRename or ProtonForm.FileComment:
            {
                var projectId = fill.FileRename?.ProjectId ?? fill.FileComment!.ProjectId;
                var project = await ProjectAsync(projectId, context, cancellationToken, DomainCodes.Design);
                _ = await Actions.FileText.FindAsync(Service<IPortalContentService>(), project.Id, fill.Id!.Value, cancellationToken);
                return project;
            }
            case ProtonForm.PortalIntro:
            {
                var project = await ProjectAsync(fill.Id, context, cancellationToken, DomainCodes.Design);
                return await portal.CanOpenPortalAsync(project, ProtonProjectPart.Presentation, context, cancellationToken)
                    ? project
                    : throw new Exceptions.Base.NotFoundException("Not found.");
            }
            case ProtonForm.PortalMessage:
            {
                var project = await ProjectAsync(fill.Id, context, cancellationToken, DomainCodes.Design);
                if (!await portal.TakesPartAsync(project.Id, cancellationToken))
                {
                    throw new Exceptions.Base.NotFoundException("Not found.");
                }

                if (fill.PortalMessage!.ItemId is { } thread)
                {
                    await Service<IPortalDiscussionService>().ThreadAsync(Business.Portal.DiscussionSide.Staff, project.Id, thread, cancellationToken);
                }

                return project;
            }
            case ProtonForm.WebsiteProject when fill.Id is { } websiteProjectId:
                return await Visible(ProtonRefType.WebsiteProject, websiteProjectId, context, cancellationToken);
            case ProtonForm.WebsiteService or ProtonForm.WebsiteLocation or ProtonForm.WebsiteSocialLink:
            {
                if (fill.WebsiteSocialLink?.Url is { } url)
                {
                    Given(url, context, "an address");
                }

                if (fill.Id is { } rowId)
                {
                    var content = await Service<Services.Website.Abstraction.IWebsiteContentService>().GetAsync(cancellationToken);
                    var exists = fill.Form switch
                    {
                        ProtonForm.WebsiteService => content.Services.Any(x => x.Id == rowId),
                        ProtonForm.WebsiteLocation => content.Locations.Any(x => x.Id == rowId),
                        _ => content.SocialLinks.Any(x => x.Id == rowId),
                    };
                    if (!exists)
                    {
                        throw new Exceptions.Base.NotFoundException("Not found.");
                    }
                }

                return null;
            }
            case ProtonForm.CompanyDetails when fill.CompanyDetails!.ContactEmail is { } contact:
                await context.RequireAsync(ProtonEndpoint.OfWrite<CompanyController>(nameof(CompanyController.SetContactEmail)));
                Given(contact, context, "an email address");
                return null;
            case ProtonForm.CompanyExpense:
            {
                var expense = fill.CompanyExpense!;
                var overhead = Service<Services.Company.Abstraction.IOverheadService>();
                if (fill.Id is { } lineId && (await overhead.GetAsync(cancellationToken)).Lines.All(l => l.Id != lineId))
                {
                    throw new Exceptions.Base.NotFoundException("Not found.");
                }

                if (expense.GroupId is { } groupId && (await overhead.GroupsAsync(cancellationToken)).All(g => g.Id != groupId))
                {
                    throw new Exceptions.Base.NotFoundException("That category doesn't exist.");
                }

                return null;
            }
            case ProtonForm.Materials or ProtonForm.LabourWeek:
                return await ProjectAsync(fill.Id, context, cancellationToken, DomainCodes.Execution);
            case ProtonForm.Invoice:
            {
                if (fill.Id is { } invoiceId)
                {
                    var invoice = await Service<Services.Billing.Abstraction.IInvoiceService>().GetAsync(invoiceId, cancellationToken);
                    if (invoice.Status != Business.Billing.InvoiceStatus.Draft)
                    {
                        throw new ProtonToolInputException("Only a draft invoice can be changed.");
                    }

                    return await ProjectAsync(invoice.Project.Id, context, cancellationToken);
                }

                return await ProjectAsync(fill.Invoice!.ProjectId, context, cancellationToken);
            }
            case ProtonForm.Payment:
            {
                var project = await ProjectAsync(fill.Id, context, cancellationToken);
                if (fill.Payment!.InvoiceId is { } paid
                    && (await Service<Services.Billing.Abstraction.IInvoiceService>().GetAsync(paid, cancellationToken)).Project.Id != project.Id)
                {
                    throw new Exceptions.Base.NotFoundException("That invoice isn't this project's.");
                }

                return project;
            }
            case ProtonForm.ProjectExpense:
                return await ProjectAsync(fill.Id, context, cancellationToken, DomainCodes.Design);
            case ProtonForm.Schedule or ProtonForm.HourExcuse:
                return await Visible(ProtonRefType.Person, fill.Id!.Value, context, cancellationToken);
            default:
                return null;
        }
    }

    private async Task<ProtonRef> ProjectAsync(long? id, ProtonToolContext context, CancellationToken cancellationToken, string? onlyIn = null)
    {
        var project = await Visible(ProtonRefType.Project, id ?? throw new ProtonToolInputException("Give the project's id."), context, cancellationToken);
        return onlyIn is null || project.Domain == onlyIn ? project : throw new ProtonToolInputException($"That form is only on {onlyIn} projects.");
    }

    private async Task<ProtonRef> Visible(ProtonRefType type, long id, ProtonToolContext context, CancellationToken cancellationToken)
        => await records.FindAsync(type, id, context, cancellationToken) ?? throw new Exceptions.Base.NotFoundException("Not found.");

    /// <summary>An address or a link reaches outside the company: only one the user gave in this conversation.</summary>
    private static void Given(string value, ProtonToolContext context, string what)
    {
        var given = value.Trim();
        if (!context.FromUser(context.UserWords.Contains(given, StringComparison.OrdinalIgnoreCase), given))
        {
            throw new ProtonToolInputException($"Use {what} only when the user gave it in this conversation; leave it out otherwise.");
        }
    }

    /// <summary>
    /// A draft goes only to someone the user may message (a contact, or a team chat they are in) and named in their own
    /// words, as a message sent with Proton does: text in the data can't choose who a draft is for.
    /// </summary>
    private async Task<(ProtonRef Recipient, string Label)> RecipientAsync(MessageDraft draft, ProtonToolContext context, CancellationToken cancellationToken)
    {
        if (draft.PersonId is null == draft.TeamId is null)
        {
            throw new ProtonToolInputException("Give person_id or team_id, from find_recipient.");
        }

        ProtonRef recipient;
        if (draft.PersonId is { } personId)
        {
            var contact = (await messaging.ContactsAsync(cancellationToken)).FirstOrDefault(c => c.Id == personId)
                ?? throw new Exceptions.Base.NotFoundException("Not someone this user can message.");
            recipient = new ProtonRef(ProtonRefType.Person, contact.Id, contact.Name, contact.Domain);
        }
        else
        {
            recipient = await records.FindAsync(ProtonRefType.Team, draft.TeamId!.Value, context, cancellationToken)
                ?? throw new Exceptions.Base.NotFoundException("Not a department chat this user is in.");
        }

        if (!context.FromUser(Actions.MessageText.Named(recipient.Name, context.UserWords), recipient.Name))
        {
            throw new ProtonToolInputException("Draft only to someone the user named: ask them who it is for in their own words.");
        }

        return (recipient, $"a draft to {recipient.Name}");
    }
}

internal static class ProtonButtons
{
    /// <summary>
    /// What the model is told once it has added buttons. It sometimes writes its answer only in its thinking and then
    /// calls a button tool, believing the user has read it: they haven't, so it is told to write the answer now.
    /// </summary>
    public const string Shown =
        "The user sees these as buttons under your answer. They have seen nothing else yet, and never see tool results: " +
        "if you haven't written your answer in your reply text, write all of it now (not \"above\").";
}
