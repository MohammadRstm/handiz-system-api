using System.ComponentModel;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Configuration.Options;
using ID_Indetails.api.Controllers;
using ID_Indetails.api.DTO.Request.Notifications;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Proton.Actions;
using ID_Indetails.api.Proton.Ui;
using ID_Indetails.api.Proton.Ui.Targets;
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
    [Description("The kind of record (each kind in the list says where its id comes from).")]
    public required ProtonRefType Type { get; init; }

    [Description("The id from find or another tool. Never guess one.")]
    public required long Id { get; init; }

    [Description("Projects only: the tab to open. Leave out for the project's first tab for this user.")]
    public ProtonProjectSection? Section { get; init; }

    [Description("With the files or portal tab: presentation, model or drawing (a section of the files), and on the portal tab also access (who of the client can see it) or discussion (the chat with the client). With an Execution site's financials tab: overview (its money), payments (the client's payments), accounts, boqs (its BOQs and VOs), supervision (supervision taken), expenses, labour (ground labour) or staff (its staff and their daily logs).")]
    public ProtonProjectPart? Part { get; init; }

    [Description(SpotWords.Spot)]
    public ProtonSpot? Spot { get; init; }

    [Description(SpotWords.Row)]
    public long? RowId { get; init; }
}

/// <summary>
/// Opens one record in the app: a project (optionally on a tab), a client, a person, a website project, or any kind in
/// the catalog (a post, a campaign, an invoice, a meeting). The record is read first exactly as its own page would read
/// it, so an id the user can't see is "not found" and nothing opens.
/// </summary>
public sealed class OpenRecordTool(ProtonRecords records, ProtonPortalTab portal, IProjectService projects) : ProtonTool<OpenRecordInput>
{
    public const string ToolName = "open_record";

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

    /// <summary>Built once from the catalog, so it stays the same for every turn (it is sent with each one, cached).</summary>
    private static readonly string Described =
        "Open one record in the app for the user (\"take me to…\", \"open…\", \"show me the post about the villa\", \"open the " +
        "Summer campaign\"). Use the id from find (with the type named below) or from the read tool named. Projects can open on a " +
        "tab: requirements, meetings or financials (on a Design project its money; on an Execution site everything about the site, " +
        "its expenses, labour, BOQs, payments, supervision and staff, for whoever sees the site), on a Design client project " +
        "payments (the client's payments) and vos (its variation orders) for those who see its money, insights (its profitability, " +
        "where its profit comes from and what-if simulations) on a Design client project or a site for those who see its money, and " +
        "on Design projects analytics (charts of its work), contributors (who worked on it and how much), timeline (its history as " +
        "a calendar), files (the project's files, optionally one section), portal (what its client sees in the client portal, who " +
        "of them has access, and the discussion with them) or boa (a Design project's dated record for the client of requests, " +
        "submissions, meetings and comments). Opening needs no other lookup; only read data too if the user also asked a question " +
        "about it. A project's tab or a record's page can open on one part of it (spot), as show_spot lists them. A list of " +
        "them is open_page; a form to make a new one is open_surface. The kinds, by area:" +
        ProtonTargets.RecordGlossary();

    /// <summary>Every part a tab can open on: a part no tab has would never open.</summary>
    public static IEnumerable<ProtonProjectPart> KnownParts => PortalParts.Concat(SiteParts).Distinct();

    public override string Name => ToolName;

    public override string Description => Described;

    // anyone who uses Proton, service staff included (they see no projects): each kind checks its own page's endpoint
    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.OfRuleBased<NotificationsController>(nameof(NotificationsController.List));

    protected override async Task<ProtonToolOutput> RunAsync(OpenRecordInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var spot = input.Spot is { } askedSpot ? ProtonSpots.OnRecord(askedSpot, input.Type, $"a {ProtonTargets.Records[input.Type].Noun}'s page") : null;
        if (spot?.Section is { } spotSection && input.Section is { } askedSection && askedSection != spotSection)
        {
            throw new ProtonToolInputException($"{ProtonSpots.Name(input.Spot!.Value)} is on the {ProtonTargets.Name(spotSection)} tab: open that tab, or leave the spot out.");
        }

        if (spot?.Part is { } spotPart && input.Part is { } askedPart && askedPart != spotPart)
        {
            throw new ProtonToolInputException($"{ProtonSpots.Name(input.Spot!.Value)} is in the {ProtonTargets.Name(spotPart)} part: open that part, or leave the spot out.");
        }

        var opened = await records.OpenAsync(input.Type, input.Id, context, cancellationToken)
            ?? throw new Exceptions.Base.NotFoundException("Not found.");
        var record = opened.Record;
        if (spot is not null)
        {
            ProtonSpots.Check(spot, context.Access, record.Domain);
        }

        var row = await SpotRows.RowAsync(records, spot, input.RowId, record, context, cancellationToken);
        var refs = row is null ? new List<ProtonRef> { record } : [record, row.Value.Record];
        var note = SpotRows.Note(spot);
        if (input.Type != ProtonRefType.Project)
        {
            if (input.Section is not null || input.Part is not null)
            {
                note = "Only a project opens on a tab, so it opens as it is. Say what you opened.";
            }

            var shown = SpotRows.On(opened.Command, input.Spot, spot, row?.Row, record);
            return new ProtonToolOutput(new UiOutcome(Describe(shown), note), refs) { UiCommand = shown };
        }

        var section = input.Section ?? spot?.Section;
        var site = section == ProtonProjectSection.Financials && record.Domain == DomainCodes.Execution;
        var parts = section switch
        {
            ProtonProjectSection.Files => FileParts,
            ProtonProjectSection.Portal => PortalParts,
            _ => site ? SiteParts : new HashSet<ProtonProjectPart>(),
        };
        var asks = input.Part ?? spot?.Part;
        var part = asks is { } wanted && parts.Contains(wanted) ? wanted : (ProtonProjectPart?)null;
        var spotOpens = true;
        if (section is { } asked && !await CanOpenAsync(asked, site ? null : part, record, context, cancellationToken))
        {
            note = $"The {asked.ToString().ToLowerInvariant()} tab{(part is { } p ? $" ({p.ToString().ToLowerInvariant()})" : "")} isn't available to this user here, so the project opens on its first tab. Say so.";
            section = null;
            part = null;
            spotOpens = false;
        }
        else if (site && part is { } sitePart && !await CanOpenSitePartAsync(sitePart, record, context, cancellationToken))
        {
            note = $"The site's {sitePart.ToString().ToLowerInvariant()} isn't available to this user, so its financials tab opens on its first part. Say so.";
            part = null;
            spotOpens = spot?.Part is null;
        }
        else if (asks is { } ignored && part is null && section is not null)
        {
            note = $"The {section.ToString()!.ToLowerInvariant()} tab has no {ignored.ToString().ToLowerInvariant()} part, so it opens on its first. Say so.";
        }

        var command = ProtonUiCommand.Open(record, section, part);
        if (spotOpens)
        {
            command = SpotRows.On(command, input.Spot, spot, row?.Row, record);
        }

        return new ProtonToolOutput(new UiOutcome(Describe(command), note), refs) { UiCommand = command };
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
    /// manages the pricing, and the site's owner (as the BOQ service lets them read its submitted drafts).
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
            ? money || access.Has(PermissionCodes.BoqCreate) || access.Has(PermissionCodes.ProjectPricingManage) || project.Owner.Id == access.UserId
            : money);
    }

    internal static string Describe(ProtonUiCommand command)
        => command.Section is { } section && command.Spot is null
            ? $"{command.Label}: {section.ToString().ToLowerInvariant()}{(command.Part is { } part ? $", {part.ToString().ToLowerInvariant()}" : "")}"
            : command.Label;
}

public sealed record OpenPageInput
{
    public required ProtonPage Page { get; init; }

    [Description("Which business. Leave out for the user's own; company and service pages have none. People, activity and reports are Design only.")]
    public ProtonDomain? Domain { get; init; }

    [Description("projects page only: show this client's projects (id from find).")]
    public long? ClientId { get; init; }

    [Description("financials: overview, projects, clients, billing, costs or insights (the business's Financial Intelligence: its projects' financial risks, its spending's trends and anomalies, and in Design its labour cost). reports: overview, projects, people, utilization (each Design employee's logged against expected hours), money or entries. company_reports: monthly or annual. salaries: monthly, annual or advances. social_analytics: overview, content, audience, publishing, campaigns or paid (the ads' money). pocket: overview or transactions. No other page has a tab.")]
    public ProtonPageTab? Tab { get; init; }

    [Description("lead_search_leads only: open this lead (id from get_leads).")]
    public long? LeadId { get; init; }

    [Description("talent_jobs: open this job opening; talent_applicants: only this job's applicants (id from get_job_openings).")]
    public long? JobId { get; init; }

    [Description("my_work and requirements only: show this project's part (id from find).")]
    public long? ProjectId { get; init; }

    [Description("company_reports, company_calendar, calendar and salaries only: the year to open on.")]
    public int? Year { get; init; }

    [Description("company_reports, company_calendar, calendar and salaries only, with year: the month to open on, 1 to 12.")]
    public int? Month { get; init; }

    [Description("company_calendar only: the day to open, instead of a year or month.")]
    public DateOnly? Day { get; init; }

    [Description("help only: the topic to list.")]
    public ProtonHelpTopic? Topic { get; init; }

    [Description("A switch the page takes (financials: overdue, only the overdue invoices on its billing tab).")]
    public ProtonOpenOption? Option { get; init; }

    [Description("notifications only: open what this notification is about, as clicking it would (its id from get_my_notifications).")]
    public long? NotificationId { get; init; }

    [Description(SpotWords.Spot)]
    public ProtonSpot? Spot { get; init; }

    [Description(SpotWords.Row)]
    public long? RowId { get; init; }
}

/// <summary>Opens one of a fixed set of pages, if the user may open it: each page needs what its own endpoint needs.</summary>
public sealed class OpenPageTool(ProtonRecords records, ILeadService leads, ITalentJobService jobs, INotificationService notifications)
    : ProtonTool<OpenPageInput>
{
    public const string ToolName = "open_page";

    /// <summary>How far back a notification is looked for: get_my_notifications shows the newest 15.</summary>
    private const int RecentNotifications = 100;

    /// <summary>The first year the company's reports and calendar go back to (MonthlyReportService.MinYear).</summary>
    private const int FirstYear = 2000;

    /// <summary>Pages an employee has only in Design: site staff work from My sites and their daily log instead.</summary>
    private static readonly IReadOnlySet<ProtonPage> EmployeeDesignPages = new HashSet<ProtonPage> { ProtonPage.Projects, ProtonPage.Meetings, ProtonPage.MyWork };

    /// <summary>The service areas, as their refusals name them.</summary>
    internal static readonly IReadOnlyDictionary<string, string> ServiceAreas = new Dictionary<string, string>
    {
        [DomainCodes.Website] = "Website",
        [DomainCodes.Social] = "Social media",
        [DomainCodes.Talent] = "Talent",
        [DomainCodes.Leads] = "Leads",
    };

    /// <summary>Built once from the catalog, so it stays the same for every turn (it is sent with each one, cached).</summary>
    private static readonly string Described =
        "Open a page of the app for the user: a list, an overview or a report. One record (a post, a campaign, a project, an " +
        "invoice) is open_record; a form or window is open_surface. Only these pages exist for Proton; it can't open any " +
        "address. It never reads what salary or pay pages show. A page can open on one part of it (spot, listed with the page; " +
        "show_spot says what each is). The pages, by area:" + ProtonTargets.PageGlossary();

    /// <summary>Every page this tool can open, and every tab one of them has: a value missing here would throw on a user's question.</summary>
    public static IEnumerable<ProtonPage> KnownPages => ProtonTargets.Pages.Keys;

    public static IEnumerable<ProtonPageTab> KnownTabs => ProtonTargets.Pages.Values.SelectMany(p => p.Tabs.Keys).Distinct();

    /// <summary>The pages of the Website area: only for those who see the website, as its area is.</summary>
    internal static IReadOnlySet<ProtonPage> WebsiteArea => AreaPages(DomainCodes.Website);

    /// <summary>The pages of the Social media area: only for those who see it.</summary>
    internal static IReadOnlySet<ProtonPage> SocialArea => AreaPages(DomainCodes.Social);

    /// <summary>The pages of the Leads area (Lead Search): only for those who see it.</summary>
    internal static IReadOnlySet<ProtonPage> LeadsArea => AreaPages(DomainCodes.Leads);

    /// <summary>The pages of the Talent area: only for those who see it.</summary>
    internal static IReadOnlySet<ProtonPage> TalentArea => AreaPages(DomainCodes.Talent);

    public override string Name => ToolName;

    public override string Description => Described;

    // anyone who uses Proton, social media staff included (they see no projects): each page or window checks its own permission
    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.OfRuleBased<NotificationsController>(nameof(NotificationsController.List));

    protected override async Task<ProtonToolOutput> RunAsync(OpenPageInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var spec = ProtonTargets.Pages[input.Page];
        var label = spec.Label;
        if (spec.Endpoint is { } endpoint)
        {
            await context.RequireAsync(endpoint);
        }

        if (spec.Area is { } area && !context.Access.VisibleDomains.Contains(area))
        {
            throw new ProtonToolInputException($"This user doesn't have the {ServiceAreas[area]} area.");
        }

        if (spec.Refuses?.Invoke(context.Access) is { } refused)
        {
            throw new ProtonToolInputException(refused);
        }

        // a spot names its page's tab, which the page then opens on
        var spot = input.Spot is { } askedSpot ? ProtonSpots.OnPage(askedSpot, input.Page, label) : null;
        if (spot?.Tab is { } spotTab && input.Tab is { } askedTab && askedTab != spotTab)
        {
            throw new ProtonToolInputException($"{ProtonSpots.Name(input.Spot!.Value)} is on the {ProtonTargets.Name(spotTab)} tab: open that tab, or leave the spot out.");
        }

        // a tab only on a page that has it; another page's tab is left out, as before
        ProtonPageTab? tab = null;
        if ((input.Tab ?? spot?.Tab) is { } asked && spec.Tabs.Count > 0)
        {
            if (!spec.Tabs.TryGetValue(asked, out var tabEndpoint))
            {
                throw new ProtonToolInputException($"{label} has no {asked.ToString().ToLowerInvariant()} tab.");
            }

            if (tabEndpoint is not null)
            {
                await context.RequireAsync(tabEndpoint);
            }

            tab = asked;
        }

        if (input.Topic is not null && input.Page != ProtonPage.Help)
        {
            throw new ProtonToolInputException("Only help opens on a topic.");
        }

        var option = input.Option is { } wanted
            ? spec.Options.Contains(wanted) ? wanted : throw new ProtonToolInputException($"{label} doesn't open with {wanted.ToString().ToLowerInvariant()}.")
            : (ProtonOpenOption?)null;

        // the Reports page's own rules for its money and entries tabs
        if (input.Page == ProtonPage.Reports
            && ((tab == ProtonPageTab.Money && !context.Access.Has(PermissionCodes.FinancialView))
                || (tab == ProtonPageTab.Entries && !context.Access.Has(PermissionCodes.WorkEntryViewAll))))
        {
            throw new ProtonToolInputException($"The reports' {tab.ToString()!.ToLowerInvariant()} tab isn't available to this user.");
        }

        var (year, month, day) = PeriodOf(input, tab, context);

        long? recordId = null;
        if (input.LeadId is { } askedLead)
        {
            if (input.Page != ProtonPage.LeadSearchLeads)
            {
                throw new ProtonToolInputException("Only lead_search_leads opens on one lead.");
            }

            // the lead's own GET decides whether it exists for this user; its name comes from the record, never the model
            var lead = await leads.GetAsync(askedLead, cancellationToken);
            recordId = lead.Id;
            label = lead.PrivatePerson ? "a private person's request" : lead.Organisation ?? "the lead";
        }

        if (input.JobId is { } askedJob)
        {
            if (input.Page is not (ProtonPage.TalentJobs or ProtonPage.TalentApplicants) || recordId is not null)
            {
                throw new ProtonToolInputException("Only talent_jobs and talent_applicants open on one job.");
            }

            // the job's own GET (the jobs page's permission) decides whether it exists; its title comes from the record
            var job = (await jobs.GetAsync(askedJob, cancellationToken)).Summary;
            recordId = job.Id;
            label = input.Page == ProtonPage.TalentJobs ? job.Title : $"the people who applied to {job.Title}";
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
        if (spec.Everywhere)
        {
            domain = input.Domain?.Code() ?? HomeArea(context);
            if (domain is null || !context.Access.VisibleDomains.Contains(domain))
            {
                throw new ProtonToolInputException("This user can't see that business.");
            }
        }
        else if (!spec.Company)
        {
            domain = spec.OnlyIn ?? input.Domain?.Code() ?? HomeDomain(context);
            if (domain is null || !context.Access.VisibleDomains.Contains(domain))
            {
                throw new ProtonToolInputException(spec.OnlyIn is { } only ? $"{label} is only in {only}, which this user can't see." : "This user can't see that business.");
            }
        }

        var refs = new List<ProtonRef>();
        ProtonRef? client = null;
        if (input.ClientId is { } clientId && input.Page == ProtonPage.Projects)
        {
            client = await records.FindAsync(ProtonRefType.Client, clientId, context, cancellationToken)
                ?? throw new Exceptions.Base.NotFoundException("Not found.");
            domain = client.Domain;
            label = $"{client.Name}'s projects";
            refs.Add(client);
        }

        ProtonRef? project = null;
        if (input.ProjectId is { } projectId)
        {
            if (!spec.TakesProject)
            {
                throw new ProtonToolInputException($"{label} doesn't show one project's part.");
            }

            project = await records.FindAsync(ProtonRefType.Project, projectId, context, cancellationToken)
                ?? throw new Exceptions.Base.NotFoundException("Not found.");
            label = $"{label} on {project.Name}";
            refs.Add(project);
        }

        if (spec.EmployeeOnly && context.Access.Role != RoleCodes.Employee)
        {
            throw new ProtonToolInputException(
                $"{label} is an employee's page.{(input.Page == ProtonPage.MyProfile ? " An admin's own profile is company_profile." : "")}");
        }

        if (EmployeeDesignPages.Contains(input.Page) && EmployeeOutsideDesign(context, domain))
        {
            throw new ProtonToolInputException(
                $"Site staff don't have {label}: they work from my_sites and daily_log.");
        }

        ProtonRow? row = null;
        if (spot is null && input.RowId is not null)
        {
            throw new ProtonToolInputException("row_id goes with a spot that is a list (its entry says row_id).");
        }

        if (spot is not null)
        {
            var found = await SpotRows.RowAsync(records, spot, input.RowId, null, context, cancellationToken);
            // a business's list shows the row's own business: one of the other business's opens there
            if (found is { Record: { Domain: DomainCodes.Design or DomainCodes.Execution } shown } && domain is DomainCodes.Design or DomainCodes.Execution)
            {
                domain = shown.Domain;
            }

            ProtonSpots.Check(spot, context.Access, domain);
            if (found is { } each)
            {
                row = each.Row;
                refs.Add(each.Record);
            }

            label = label == spec.Label ? spot.Label : $"{spot.Label} ({label})";
        }

        var command = new ProtonUiCommand(
            ProtonUiCommandType.OpenPage, label, recordId, Domain: domain, Page: input.Page, ClientId: client?.Id,
            Tab: tab, ItemId: notificationId, Year: year, Month: month, Day: day, HelpTopic: input.Topic,
            ParentId: project?.Id, Option: option, Spot: input.Spot, Row: row);
        return new ProtonToolOutput(new UiOutcome(label, SpotRows.Note(spot)), refs) { UiCommand = command };
    }

    /// <summary>An employee outside Design (site staff), who has no projects or meetings page, no My work and no new meeting form.</summary>
    internal static bool EmployeeOutsideDesign(ProtonToolContext context, string? domain)
        => context.Access.Role == RoleCodes.Employee && domain != DomainCodes.Design;

    /// <summary>
    /// The period the company's reports, salaries or calendar open on: a year, a month of a year, or (the calendar) a
    /// day; the person's own Calendar on a month. The reports and salaries go no further than this month; the calendars
    /// to the end of next year, as the pages do.
    /// </summary>
    private static (int? Year, int? Month, DateOnly? Day) PeriodOf(OpenPageInput input, ProtonPageTab? tab, ProtonToolContext context)
    {
        if (input.Year is null && input.Month is null && input.Day is null)
        {
            return default;
        }

        var reports = input.Page is ProtonPage.CompanyReports or ProtonPage.Salaries;
        if (!reports && input.Page != ProtonPage.CompanyCalendar && input.Page != ProtonPage.Calendar)
        {
            throw new ProtonToolInputException("Only company_reports, salaries, company_calendar and calendar open on a period.");
        }

        if (input.Page == ProtonPage.Calendar && (input.Day is not null || input.Month is null))
        {
            throw new ProtonToolInputException("The calendar opens on a year and month.");
        }

        if (input.Page == ProtonPage.Salaries && tab == ProtonPageTab.Advances)
        {
            throw new ProtonToolInputException("The advances tab opens without a period.");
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

    private static IReadOnlySet<ProtonPage> AreaPages(string area)
        => ProtonTargets.Pages.Where(p => p.Value.Area == area).Select(p => p.Key).ToHashSet();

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

    /// <summary>
    /// Where a page or window every area has opens: the user's own area, a service area included (a social media admin's
    /// messages are the Social media area's), else their first business, else the first area they see.
    /// </summary>
    internal static string? HomeArea(ProtonToolContext context)
        => context.Access.Domain is { } home && context.Access.VisibleDomains.Contains(home)
            ? home
            : HomeDomain(context) ?? context.Access.VisibleDomains.FirstOrDefault();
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

    // anyone who uses Proton, service staff included: only records the user's own tools found can be offered
    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.OfRuleBased<NotificationsController>(nameof(NotificationsController.List));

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
        var kind = record.Type switch
        {
            ProtonRefType.Project => "Project",
            ProtonRefType.Client => "Client",
            ProtonRefType.Person => "Person",
            ProtonRefType.Team => "Department chat",
            ProtonRefType.WebsiteProject => "Website project",
            _ => Capitalized(ProtonTargets.Records[record.Type].Noun),
        };
        return record.Domain is { } domain ? $"{kind} · {Capitalized(domain)}" : kind;
    }

    private static string Capitalized(string text) => $"{char.ToUpperInvariant(text[0])}{text[1..]}";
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

    [Description("The record it is for, from find or another tool, where its entry above says \"id: <kind>\" (a project, " +
                 "client, person, campaign, post, library item, job, application, lead, website project); optional where it says so. " +
                 "Leave out for the others.")]
    public long? Id { get; init; }

    [Description("view_project_file and file_comments (required), portal_discussion (optional, to open one file's thread): the project file's item_id, from get_project_files. view_boq (required): the BOQ's id, from list_boqs. " +
                 "view_invoice and send_invoice (required), record_payment (optional, to pay one invoice): the invoice's id. view_receipt: the payment's id. " +
                 "blocked_change: the blocked change's id (from get_my_notifications). message_group: the chat group's id (from find_recipient). " +
                 "new_social_post (optional): the campaign's id. send_design_vo (required): the variation order's id. " +
                 "send_boq (required): the BOQ's id, from list_boqs. edit_invoice (required): the draft invoice's id, from list_invoices. " +
                 "manage_chat_group (required): the chat group's id (from find_recipient). rename_project_file (required): the file's item_id, from get_project_files. " +
                 "department_cost (required): the department's team id, from get_project_departments. project_contributor (required): the person's user id, from get_project_work. " +
                 "boa_entry (optional, to edit one row): the row's id, from get_project_boa.")]
    public long? ItemId { get; init; }

    [Description("The day it opens on, where the surface takes one: new_social_post (today or later), log_work, labour_week (any day of the week).")]
    public DateOnly? Day { get; init; }

    [Description("A switch the surface takes: log_work overtime (the overtime window), to_pocket round_off (the site's round-off filled in).")]
    public ProtonOpenOption? Option { get; init; }

    [Description("Which business, for surfaces not tied to a record (new project, new client, invite, new meeting, settings). " +
                 "Leave out for the user's own.")]
    public ProtonDomain? Domain { get; init; }

    [Description("settings_section only. general is the company's own details for those who manage them and only the theme for anyone else, " +
                 "never the company settings page; media is the Social media area's; labels and types are company-wide; " +
                 "a service area (website, social media, talent, leads) has general and contact.")]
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
    IMessagingService messaging, ISocialCampaignService campaigns, IDesignVoService vos, IEnumerable<IProtonSurfaceRules> rules)
    : ProtonTool<OpenSurfaceInput>
{
    public const string ToolName = "open_surface";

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

    /// <summary>The settings sections a service area's Settings page has (the media section is the Social media area's own).</summary>
    private static readonly IReadOnlySet<ProtonSettingsSection> ServiceSections = new HashSet<ProtonSettingsSection>
    {
        ProtonSettingsSection.General, ProtonSettingsSection.Contact, ProtonSettingsSection.Media,
    };

    /// <summary>Built once from the catalog, so it stays the same for every turn (it is sent with each one, cached).</summary>
    private static readonly string Described =
        "Open a form, window or PDF for the user (\"open the new project form\", \"let me edit Acme's details\", \"take me " +
        "to the finance settings\", \"I want to message Sara\", \"open the comments on the floor plan\", \"show me the " +
        "discussion with the client\", \"show me the floor plan PDF\", \"open the website project form\", \"open Mila 2's VO for the " +
        "second bathroom\", \"I want to move money to the pocket money\", \"show me invoice 12\", \"open the blocked change\", \"start a " +
        "post for Friday\", \"boost this post\"). It only opens it: the user fills it in and saves it themselves; opening never saves, " +
        "sends, approves, publishes or spends. Use the record's id from find when the surface is for one (id: its kind). Changes you " +
        "can propose go on a card instead. One existing record on its own page is open_record. The forms and windows, by area:" +
        ProtonTargets.SurfaceGlossary();

    public override string Name => ToolName;

    public override string Description => Described;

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
        if (spec.Record is { } kind && (input.Id is not null || !spec.RecordOptional))
        {
            record = input.Id is { } id ? await records.FindAsync(kind, id, context, cancellationToken) ?? throw new Exceptions.Base.NotFoundException("Not found.")
                : throw new ProtonToolInputException($"Which {ProtonTargets.Name(kind)}? Give its id from find.");
            domain = record.Domain;
        }
        else if (!spec.Company)
        {
            // the media section is the Social media area's Settings, not a business's; what every area has opens in the user's own
            domain = settings == ProtonSettingsSection.Media ? DomainCodes.Social
                : spec.OnlyIn ?? input.Domain?.Code() ?? (spec.Everywhere ? OpenPageTool.HomeArea(context) : OpenPageTool.HomeDomain(context));
        }

        if (!spec.Company && (domain is null || !context.Access.VisibleDomains.Contains(domain)))
        {
            throw new ProtonToolInputException("This user can't see that business.");
        }

        if (spec.OnlyIn is { } only && domain != only)
        {
            throw new ProtonToolInputException(DomainCodes.IsBusiness(only) ? $"{spec.Label} is only for {only} projects." : $"{spec.Label} is in the {OpenPageTool.ServiceAreas[only]} area.");
        }

        if (settings is { } section && domain is not null && !DomainCodes.IsBusiness(domain)
            && (!ServiceSections.Contains(section) || (section == ProtonSettingsSection.Media && domain != DomainCodes.Social)))
        {
            throw new ProtonToolInputException($"The {OpenPageTool.ServiceAreas[domain]} area's settings have general and contact only{(domain == DomainCodes.Social ? ", and media" : "")}.");
        }

        if (input.Surface == ProtonSurface.NewMeeting && OpenPageTool.EmployeeOutsideDesign(context, domain))
        {
            throw new ProtonToolInputException(MeetingOnSite);
        }

        var day = input.Day is { } asked
            ? !spec.TakesDay ? throw new ProtonToolInputException($"{spec.Label} doesn't open on a day.")
                : input.Surface == ProtonSurface.NewSocialPost && asked < context.Today ? throw new ProtonToolInputException("A new post starts today or later.") : asked
            : (DateOnly?)null;
        var option = input.Option is { } wanted
            ? spec.Options.Contains(wanted) ? wanted : throw new ProtonToolInputException($"{spec.Label} doesn't open with {ProtonTargets.Name(wanted)}.")
            : (ProtonOpenOption?)null;

        var itemId = await ItemOfAsync(input, record, context, cancellationToken);
        var label = record is null ? spec.Label : $"{spec.Label} for {record.Name}";
        var command = new ProtonUiCommand(
            ProtonUiCommandType.OpenSurface, label, record?.Id, domain, Surface: input.Surface,
            SettingsSection: settings,
            CompanyTab: companyTab,
            ItemId: itemId, Day: day, Option: option);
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
                // the areas' own windows (since 16 December 2026), each checked by its area's rules
                return rules.FirstOrDefault(r => r.Checks(input.Surface)) is { } area
                    ? await area.ItemAsync(input, project, context, cancellationToken)
                    : null;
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
