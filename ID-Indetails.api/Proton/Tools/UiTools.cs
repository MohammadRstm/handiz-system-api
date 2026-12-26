using System.ComponentModel;
using System.Text.Json.Nodes;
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

    /// <summary>Described for each person, with the parts open to them (<see cref="OpenRecordTool"/>).</summary>
    public ProtonProjectPart? Part { get; init; }

    [Description(SpotWords.Spot)]
    public ProtonSpot? Spot { get; init; }

    [Description(SpotWords.Row)]
    public long? RowId { get; init; }

    [Description(SpotWords.Figure)]
    public ProtonSpotFigure? Figure { get; init; }

    [Description("A Design project's contributors and timeline tabs only: the first day they show, with to.")]
    public DateOnly? From { get; init; }

    [Description("With from: the last day; leave out for today.")]
    public DateOnly? To { get; init; }
}

/// <summary>
/// Opens one record in the app: a project (optionally on a tab), a client, a person, a website project, or any kind in
/// the catalog (a post, a campaign, an invoice, a meeting). The record is read first exactly as its own page would read
/// it, so an id the user can't see is "not found" and nothing opens.
/// </summary>
public sealed class OpenRecordTool(ProtonRecords records, ProtonPortalTab portal, IProjectService projects) : ProtonPlacesTool<OpenRecordInput>
{
    public const string ToolName = "open_record";

    internal static readonly IReadOnlySet<ProtonProjectPart> FileParts = new HashSet<ProtonProjectPart>
    {
        ProtonProjectPart.Presentation, ProtonProjectPart.Model, ProtonProjectPart.Drawing,
    };

    internal static readonly IReadOnlySet<ProtonProjectPart> PortalParts = new HashSet<ProtonProjectPart>(FileParts)
    {
        ProtonProjectPart.Access, ProtonProjectPart.Discussion,
    };

    internal static readonly IReadOnlySet<ProtonProjectPart> SiteParts = new HashSet<ProtonProjectPart>
    {
        ProtonProjectPart.Overview, ProtonProjectPart.Payments, ProtonProjectPart.Accounts, ProtonProjectPart.Boqs,
        ProtonProjectPart.Supervision, ProtonProjectPart.Expenses, ProtonProjectPart.Labour, ProtonProjectPart.Staff,
    };

    /// <summary>The project tabs that open on days, as their own pickers take them.</summary>
    internal static readonly IReadOnlyDictionary<ProtonProjectSection, ProtonPageDays> SectionDays = new Dictionary<ProtonProjectSection, ProtonPageDays>
    {
        [ProtonProjectSection.Contributors] = new(),
        [ProtonProjectSection.Timeline] = new(),
    };

    /// <summary>
    /// Whether a project's tab can open on these days, by the check opening it makes: asked before the model is told of
    /// it as a place (<see cref="ProtonShownNote"/>).
    /// </summary>
    internal static bool OpensOn(OpenRecordInput input, ProtonToolContext context)
        => ProtonToolInputException.Passes(() => input.Section is { } section && SectionDays.TryGetValue(section, out var days)
            ? days.Resolve(null, null, input.From, input.To, context.Today)
            : null);

    /// <summary>What each tab of a project holds, for the tool's description; the financials tab's words are built with the businesses it opens in.</summary>
    private static readonly IReadOnlyDictionary<ProtonProjectSection, string> SectionWords = new Dictionary<ProtonProjectSection, string>
    {
        [ProtonProjectSection.Payments] = "a Design client project's payments",
        [ProtonProjectSection.Vos] = "its variation orders",
        [ProtonProjectSection.Insights] = "the profitability of a client project or a site, where its profit comes from and what-if simulations",
        [ProtonProjectSection.Overview] = "the user's own work on a Design project",
        [ProtonProjectSection.Analytics] = "charts of a Design project's work",
        [ProtonProjectSection.Contributors] = "who worked on a Design project and how much",
        [ProtonProjectSection.Requirements] = "any project's requirements",
        [ProtonProjectSection.Timeline] = "a Design project's history as a calendar",
        [ProtonProjectSection.Meetings] = "any project's meetings",
        [ProtonProjectSection.Files] = "a Design project's files, optionally one section",
        [ProtonProjectSection.Portal] = "what a Design project's client sees in the client portal, who of them has access, and the discussion with them",
        [ProtonProjectSection.Boa] = "a Design project's dated record for the client of requests, submissions, meetings and comments",
    };

    /// <summary>The parts whose name doesn't say enough.</summary>
    private static readonly IReadOnlyDictionary<ProtonProjectPart, string> PartWords = new Dictionary<ProtonProjectPart, string>
    {
        [ProtonProjectPart.Access] = "who of the client can see it",
        [ProtonProjectPart.Discussion] = "the chat with the client",
        [ProtonProjectPart.Overview] = "its money",
        [ProtonProjectPart.Payments] = "the client's payments",
        [ProtonProjectPart.Boqs] = "its BOQs and VOs",
        [ProtonProjectPart.Supervision] = "supervision taken",
        [ProtonProjectPart.Labour] = "ground labour",
        [ProtonProjectPart.Staff] = "its staff and their daily logs",
    };

    /// <summary>Every part a tab can open on: a part no tab has would never open.</summary>
    public static IEnumerable<ProtonProjectPart> KnownParts => PortalParts.Concat(SiteParts).Distinct();

    public override string Name => ToolName;

    public override string DescriptionFor(ProtonReach reach)
        => "Open one record in the app for the user (\"take me to…\", \"open…\", \"show me the one about the villa\"). Use the id from " +
           "find (with the type named below) or from the read tool named. Opening needs no other lookup; only read data too if the " +
           "user also asked a question about it. A record's page can open on one part of it (spot), as show_spot lists them. A list " +
           "of them is open_page; a form to make a new one is open_surface. These are the kinds this user can open, by area:" +
           ProtonTargets.RecordGlossary(reach) +
           (reach.Sections.Count == 0 ? "" : $"\nA project can open on a tab (section): {string.Join("; ", reach.Sections.Select(s => $"{ProtonTargets.Name(s.Key)} ({WordsOf(s.Key, s.Value)})"))}.");

    protected override void Narrow(JsonObject schema, ProtonReach reach)
    {
        schema.Keep("type", Names(reach.Records))
            .Keep("section", Names(reach.Sections.Keys))
            .Keep("part", Names(reach.Parts))
            .Keep("spot", Names(reach.Spots.Where(s => ProtonSpots.All[s].Record is not null)))
            .Drop("row_id", !reach.Spots.Any(s => ProtonSpots.All[s] is { Record: not null, Rows: not null }))
            .Keep("figure", Names(reach.Spots.Where(s => ProtonSpots.All[s].Record is not null).SelectMany(s => ProtonSpots.All[s].Figures).Distinct()))
            .Drop("from", !reach.Sections.Keys.Any(SectionDays.ContainsKey))
            .Drop("to", !reach.Sections.Keys.Any(SectionDays.ContainsKey))
            .Describe("part", PartsFor(reach));
    }

    private static string WordsOf(ProtonProjectSection section, IReadOnlyList<string> businesses)
        => section != ProtonProjectSection.Financials ? SectionWords[section]
            : string.Join("; ", new[]
            {
                businesses.Contains(DomainCodes.Design) ? "a Design project's money" : null,
                businesses.Contains(DomainCodes.Execution) ? "everything about an Execution site, its expenses, labour, BOQs, payments, supervision and staff" : null,
            }.OfType<string>());

    private static string PartsFor(ProtonReach reach)
    {
        var words = new List<string>();
        Add("With the files or portal tab", reach.Parts.Where(FileParts.Contains));
        Add("With the portal tab", reach.Parts.Where(p => PortalParts.Contains(p) && !FileParts.Contains(p)));
        Add("With an Execution site's financials tab", reach.Parts.Where(SiteParts.Contains));
        return string.Join(" ", words);

        void Add(string where, IEnumerable<ProtonProjectPart> parts)
        {
            var listed = parts.Select(p => PartWords.TryGetValue(p, out var says) ? $"{ProtonTargets.Name(p)} ({says})" : ProtonTargets.Name(p)).ToList();
            if (listed.Count > 0)
            {
                words.Add($"{where}: {string.Join(", ", listed)}.");
            }
        }
    }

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

        var figure = ProtonSpots.Figure(spot, input.Figure);
        var asksDays = input.From is not null || input.To is not null;
        if (asksDays && (input.Type != ProtonRefType.Project || (input.Section ?? spot?.Section) is not { } dated || !SectionDays.ContainsKey(dated)))
        {
            throw new ProtonToolInputException("Only a project's contributors and timeline tabs open on days: open one of them, or leave from and to out.");
        }

        // a kind their access leaves out is said to be so; one record they can't see stays "not found", as everywhere
        if (await ProtonPlaces.RecordAsync(input.Type, context) is { } closed)
        {
            throw closed.Refusal();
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

            var shown = SpotRows.On(opened.Command, input.Spot, spot, row?.Row, figure, record);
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
        if (section is { } asked && await ClosedAsync(asked, site ? null : part, record, context, cancellationToken) is { } reason)
        {
            note = $"{reason} The project opens on its first tab instead. Say so.";
            section = null;
            part = null;
            spotOpens = false;
        }
        else if (site && part is { } sitePart && await ClosedPartAsync(sitePart, record, context, cancellationToken) is { } partReason)
        {
            note = $"{partReason} The site's financials tab opens on its first part instead. Say so.";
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
            command = SpotRows.On(command, input.Spot, spot, row?.Row, figure, record);
        }

        // the days go with the tab they were asked for: a closed one opens the project's first, which shows its own
        if (asksDays && section is { } shows && SectionDays[shows].Resolve(null, null, input.From, input.To, context.Today) is { } days)
        {
            command = command with { From = days.From, To = days.To };
            note = SpotRows.Note(spot, days);
        }

        return new ProtonToolOutput(new UiOutcome(Describe(command), note), refs) { UiCommand = command };
    }

    /// <summary>
    /// Why this project's page doesn't open on the tab for this user, null when it does: their access first
    /// (<see cref="ProtonPlaces.SectionAsync"/>), then what the project itself has.
    /// </summary>
    private async Task<string?> ClosedAsync(
        ProtonProjectSection section, ProtonProjectPart? part, ProtonRef project, ProtonToolContext context, CancellationToken cancellationToken)
    {
        if (await ProtonPlaces.SectionAsync(section, project.Domain, context) is { } closed)
        {
            return closed.Reason;
        }

        var design = project.Domain == DomainCodes.Design;
        var name = ProtonTargets.Name(section);
        switch (section)
        {
            case ProtonProjectSection.Payments or ProtonProjectSection.Vos:
            case ProtonProjectSection.Insights when design:
                return (await projects.GetAsync(project.Id, cancellationToken)).BillingType == BillingType.Client
                    ? null
                    : $"This project has no {name} tab: only a client project does.";
            case ProtonProjectSection.Files:
                return await portal.CanOpenFilesAsync(project, part, context) ? null : "The files tab has no such part.";
            case ProtonProjectSection.Portal:
                return await portal.CanOpenPortalAsync(project, part, context, cancellationToken)
                    ? null
                    : $"The portal tab{(part is { } p ? $" ({ProtonTargets.Name(p)})" : "")} isn't available to this user here: the project has no client, or they neither manage what its client sees nor take part in the discussion.";
            default:
                return null;
        }
    }

    /// <summary>
    /// The site page's own rules for the parts of its financials tab (the client's siteParts): everyone who sees the
    /// site has its expenses, labour and staff; its money's overview needs financial:view; payments, accounts and
    /// supervision financial:view on a client site; the BOQs, on a client site, whoever writes drafts, sees money or
    /// manages the pricing, and the site's owner (as the BOQ service lets them read its submitted drafts).
    /// </summary>
    private async Task<string?> ClosedPartAsync(ProtonProjectPart part, ProtonRef site, ProtonToolContext context, CancellationToken cancellationToken)
    {
        if (await ProtonPlaces.PartAsync(part, context) is { } closed)
        {
            return closed.Reason;
        }

        if (part is ProtonProjectPart.Expenses or ProtonProjectPart.Labour or ProtonProjectPart.Staff or ProtonProjectPart.Overview)
        {
            return null;
        }

        var project = await projects.GetAsync(site.Id, cancellationToken);
        if (project.BillingType != BillingType.Client || project.Client is null)
        {
            return $"This site has no {ProtonTargets.Name(part)} part: only a site with a client does.";
        }

        var access = context.Access;
        return part != ProtonProjectPart.Boqs || access.Has(PermissionCodes.FinancialView) || access.Has(PermissionCodes.BoqCreate)
            || access.Has(PermissionCodes.ProjectPricingManage) || project.Owner.Id == access.UserId
            ? null
            : ProtonPlaces.Closed("the site's BOQs").Reason;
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

    /// <summary>Described for each person, with the tabs open to them, as the other fields only some pages take (<see cref="OpenPageTool"/>).</summary>
    public ProtonPageTab? Tab { get; init; }

    [Description("lead_search_leads only: open this lead (id from get_leads).")]
    public long? LeadId { get; init; }

    [Description("talent_jobs: open this job opening; talent_applicants: only this job's applicants (id from get_job_openings).")]
    public long? JobId { get; init; }

    public long? ProjectId { get; init; }

    /// <summary>Described with the pages that take it, for those who may see one person's part.</summary>
    public long? PersonId { get; init; }

    public int? Year { get; init; }

    public int? Month { get; init; }

    [Description("The first day of the page's figures, for a period that isn't a whole month or year. Only pages whose entry says they take a period.")]
    public DateOnly? From { get; init; }

    [Description("With from: the last day; leave out for today.")]
    public DateOnly? To { get; init; }

    [Description("company_calendar only: the day to open, instead of a year or month.")]
    public DateOnly? Day { get; init; }

    [Description("help only: the topic to list.")]
    public ProtonHelpTopic? Topic { get; init; }

    /// <summary>Described with the open pages that take one (<see cref="OpenPageTool"/>).</summary>
    public ProtonOpenOption? Option { get; init; }

    [Description("notifications only: open what this notification is about, as clicking it would (its id from get_my_notifications).")]
    public long? NotificationId { get; init; }

    [Description(SpotWords.Spot)]
    public ProtonSpot? Spot { get; init; }

    [Description(SpotWords.Row)]
    public long? RowId { get; init; }

    [Description(SpotWords.Figure)]
    public ProtonSpotFigure? Figure { get; init; }
}

/// <summary>Opens one of a fixed set of pages, if the user may open it: each page needs what its own endpoint needs.</summary>
public sealed class OpenPageTool(ProtonRecords records, ILeadService leads, ITalentJobService jobs, INotificationService notifications)
    : ProtonPlacesTool<OpenPageInput>
{
    public const string ToolName = "open_page";

    /// <summary>How far back a notification is looked for: get_my_notifications shows the newest 15.</summary>
    private const int RecentNotifications = 100;

    /// <summary>The first year the company's reports and calendar go back to (MonthlyReportService.MinYear).</summary>
    private const int FirstYear = 2000;

    /// <summary>The company's own reports and calendars, and the user's calendar, which open on a year and month; the pages of figures take days (<see cref="ProtonPageSpec.Days"/>).</summary>
    private static readonly IReadOnlyList<ProtonPage> OnPeriod = [ProtonPage.CompanyReports, ProtonPage.Salaries, ProtonPage.CompanyCalendar, ProtonPage.Calendar];

    /// <summary>What each page's switches do.</summary>
    private static readonly IReadOnlyDictionary<ProtonPage, string> Switches = new Dictionary<ProtonPage, string>
    {
        [ProtonPage.Financials] = "overdue (only the overdue invoices on its billing tab)",
        [ProtonPage.SocialAnalytics] = "facebook or instagram (that platform's figures only)",
    };

    /// <summary>The tabs whose name doesn't say enough.</summary>
    private static readonly IReadOnlyList<(ProtonPage Page, ProtonPageTab Tab, string Words)> TabWords =
    [
        (ProtonPage.Financials, ProtonPageTab.Insights, "the business's Financial Intelligence: its projects' financial risks, its spending's trends and anomalies, and in Design its labour cost"),
        (ProtonPage.Reports, ProtonPageTab.Utilization, "each Design employee's logged against expected hours"),
        (ProtonPage.SocialAnalytics, ProtonPageTab.Paid, "the ads' money"),
    ];

    /// <summary>Every page this tool can open, and every tab one of them has: a value missing here would throw on a user's question.</summary>
    public static IEnumerable<ProtonPage> KnownPages => ProtonTargets.Pages.Keys;

    public static IEnumerable<ProtonPageTab> KnownTabs => ProtonTargets.Pages.Values.SelectMany(p => p.Tabs.Keys).Distinct();

    public override string Name => ToolName;

    public override string DescriptionFor(ProtonReach reach)
        => "Open a page of the app for the user: a list, an overview or a report. One record (a post, a campaign, a project, an " +
           "invoice) is open_record; a form or window is open_surface. These are the only pages this user can open, and it can't " +
           "open an address. It never reads what a page shows. A page can open on one part of it (spot, listed with the page; " +
           "show_spot says what each is). A page whose entry says it takes a period opens on the days you talked about: year and month, a " +
           "year, or from and to; without one it opens on its own. The pages, by area:" + ProtonTargets.PageGlossary(reach);

    protected override void Narrow(JsonObject schema, ProtonReach reach)
    {
        bool Has(ProtonPage page) => reach.Pages.ContainsKey(page);
        var onPeriod = OnPeriod.Where(Has).ToList();
        var onDays = reach.Pages.Keys.Any(p => ProtonTargets.Pages[p].Days is not null);
        var periods = onDays ? [.. onPeriod.Select(ProtonTargets.Name), "the pages that take a period"] : onPeriod.Select(ProtonTargets.Name).ToList();
        var takingProject = reach.Pages.Keys.Where(p => ProtonTargets.Pages[p].TakesProject).ToList();
        var tabs = TabWords.Where(t => Has(t.Page) && reach.Pages[t.Page].Contains(t.Tab)).Select(t => $" {ProtonTargets.Name(t.Tab)} of {ProtonTargets.Name(t.Page)}: {t.Words}.");
        schema.Keep("page", Names(reach.Pages.Keys))
            .Keep("tab", Names(reach.Pages.Values.SelectMany(t => t)))
            .Keep("option", Names(reach.Pages.Keys.SelectMany(p => ProtonTargets.Pages[p].Options)))
            .Keep("spot", Names(reach.Spots.Where(s => ProtonSpots.All[s].Page is not null)))
            .Drop("row_id", !reach.Spots.Any(s => ProtonSpots.All[s] is { Page: not null, Rows: not null }))
            .Keep("figure", Names(reach.Spots.Where(s => ProtonSpots.All[s].Page is not null).SelectMany(s => ProtonSpots.All[s].Figures).Distinct()))
            .Drop("domain", reach.Businesses.Count < 2)
            .Drop("client_id", !Has(ProtonPage.Projects) || !reach.Records.Contains(ProtonRefType.Client))
            .Drop("lead_id", !Has(ProtonPage.LeadSearchLeads))
            .Drop("job_id", !Has(ProtonPage.TalentJobs))
            .Drop("project_id", takingProject.Count == 0)
            .Drop("person_id", reach.ByPerson.Count == 0)
            .Drop("year", periods.Count == 0)
            .Drop("month", periods.Count == 0)
            .Drop("from", !onDays)
            .Drop("to", !onDays)
            .Drop("day", !Has(ProtonPage.CompanyCalendar))
            .Describe("tab", $"One of the tabs the page's entry lists; no other page has one.{string.Concat(tabs)}")
            .Describe("project_id", $"{Listed(takingProject)} only: show this project's part (id from find).")
            .Describe("person_id", $"{Listed(reach.ByPerson)} only: show this person's part (id from find).")
            .Describe("option", $"A switch the page takes: {string.Join("; ", Switches.Where(s => reach.Pages.ContainsKey(s.Key)).Select(s => $"{ProtonTargets.Name(s.Key)} {s.Value}"))}.")
            .Describe("year", $"{string.Join(", ", periods)} only: the year to open on.")
            .Describe("month", "With year: the month to open on, 1 to 12.");
    }

    private static string Listed(IEnumerable<ProtonPage> pages) => string.Join(", ", Names(pages));

    // anyone who uses Proton, social media staff included (they see no projects): each page or window checks its own permission
    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.OfRuleBased<NotificationsController>(nameof(NotificationsController.List));

    protected override async Task<ProtonToolOutput> RunAsync(OpenPageInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var spec = ProtonTargets.Pages[input.Page];
        var label = spec.Label;
        if (await ProtonPlaces.PageAsync(input.Page, context) is { } closed)
        {
            throw closed.Refusal();
        }

        // a spot names its page's tab, which the page then opens on
        var spot = input.Spot is { } askedSpot ? ProtonSpots.OnPage(askedSpot, input.Page, label) : null;
        if (spot?.Tab is { } spotTab && input.Tab is { } askedTab && askedTab != spotTab)
        {
            throw new ProtonToolInputException($"{ProtonSpots.Name(input.Spot!.Value)} is on the {ProtonTargets.Name(spotTab)} tab: open that tab, or leave the spot out.");
        }

        var figure = ProtonSpots.Figure(spot, input.Figure);

        // a tab only on a page that has it; another page's tab is left out, as before
        ProtonPageTab? tab = null;
        if ((input.Tab ?? spot?.Tab) is { } asked && spec.Tabs.Count > 0)
        {
            if (!spec.Tabs.ContainsKey(asked))
            {
                throw new ProtonToolInputException($"{label} has no {asked.ToString().ToLowerInvariant()} tab.");
            }

            if (await ProtonPlaces.TabAsync(input.Page, asked, context) is { } closedTab)
            {
                throw closedTab.Refusal();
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

        var period = PeriodOf(input, spec, tab, context);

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

        var domain = spec.Company ? null : spec.OnlyIn ?? input.Domain?.Code() ?? await ProtonPlaces.WhereAsync(input.Page, context);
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

            EveryoneOn(tab, spec);
            project = await records.FindAsync(ProtonRefType.Project, projectId, context, cancellationToken)
                ?? throw new Exceptions.Base.NotFoundException("Not found.");
            if (spec.Days is not null && spec.OnlyIn is { } only && project.Domain != only)
            {
                throw new ProtonToolInputException($"{label} covers {only} projects only.");
            }

            label = $"{label} on {project.Name}";
            refs.Add(project);
        }

        ProtonRef? person = null;
        if (input.PersonId is { } personId)
        {
            if (spec.TakesPerson is not { } needs)
            {
                throw new ProtonToolInputException($"{label} doesn't show one person's part.");
            }

            EveryoneOn(tab, spec);
            if (!context.Access.Has(needs))
            {
                throw ProtonPlaces.Closed($"one person's part of {spec.Label}").Refusal();
            }

            person = await records.FindAsync(ProtonRefType.Person, personId, context, cancellationToken)
                ?? throw new Exceptions.Base.NotFoundException("Not found.");
            label = project is null ? $"{label} on {person.Name}" : $"{label}, for {person.Name}";
            refs.Add(person);
        }

        // in the business it opens in: the one asked for, or the client's
        if (await ProtonPlaces.PageAsync(input.Page, domain, context) is { } closedHere)
        {
            throw closedHere.Refusal();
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
            Tab: tab, ItemId: notificationId, Year: period.Year, Month: period.Month, Day: period.Day, HelpTopic: input.Topic,
            ParentId: project?.Id, Option: option, Spot: input.Spot, Row: row, Figure: figure,
            From: period.Days?.From, To: period.Days?.To, PersonId: person?.Id);
        return new ProtonToolOutput(new UiOutcome(label, SpotRows.Note(spot, period.Days)), refs) { UiCommand = command };
    }

    /// <summary>A tab of its own month (the Reports page's utilization) shows everyone: the page's project and person filters aren't on it.</summary>
    private static void EveryoneOn(ProtonPageTab? tab, ProtonPageSpec spec)
    {
        if (tab is { } shown && spec.Days?.ByMonth.Contains(shown) == true)
        {
            throw new ProtonToolInputException($"The {ProtonTargets.Name(shown)} tab shows everyone: open it without a project or a person.");
        }
    }

    /// <summary>
    /// Whether the page can open on the period in <paramref name="input"/>, by the check opening it makes: asked before
    /// the model is told of it as a place (<see cref="ProtonShownNote"/>).
    /// </summary>
    internal static bool OpensOn(OpenPageInput input, ProtonToolContext context)
        => ProtonToolInputException.Passes(() => PeriodOf(input, ProtonTargets.Pages[input.Page], input.Tab, context));

    /// <summary>What a page opens on: days for its figures, or a year, month or day of the company's reports and the calendars.</summary>
    private readonly record struct Period(int? Year = null, int? Month = null, DateOnly? Day = null, (DateOnly From, DateOnly To)? Days = null);

    /// <summary>
    /// The period a page opens on, checked as the page itself limits it: the days of a page of figures (its
    /// <see cref="ProtonPageDays"/>), or what the company's reports and the calendars take (<see cref="CalendarPeriodOf"/>).
    /// </summary>
    private static Period PeriodOf(OpenPageInput input, ProtonPageSpec spec, ProtonPageTab? tab, ProtonToolContext context)
    {
        if (input is { Year: null, Month: null, Day: null, From: null, To: null })
        {
            return default;
        }

        if (spec.Days is not { } days)
        {
            return input.From is null && input.To is null
                ? CalendarPeriodOf(input, tab, context)
                : throw new ProtonToolInputException($"{spec.Label} doesn't open on from and to.");
        }

        if (input.Day is not null)
        {
            throw new ProtonToolInputException("For one day, give it as both from and to.");
        }

        if (tab is { } standing && days.Standing.Contains(standing))
        {
            throw new ProtonToolInputException($"The {ProtonTargets.Name(standing)} tab shows how things stand today, not a period: open it without one, and say so.");
        }

        if (tab is { } monthly && days.ByMonth.Contains(monthly))
        {
            if (input is not { Year: { } year, Month: { } month, From: null, To: null })
            {
                throw new ProtonToolInputException($"The {ProtonTargets.Name(monthly)} tab shows one month: give its year and month.");
            }

            days.Resolve(year, month, null, null, context.Today);
            return new Period(year, month);
        }

        return new Period(Days: days.Resolve(input.Year, input.Month, input.From, input.To, context.Today));
    }

    /// <summary>
    /// The period the company's reports, salaries or calendar open on: a year, a month of a year, or (the calendar) a
    /// day; the person's own Calendar on a month. The reports and salaries go no further than this month; the calendars
    /// to the end of next year, as the pages do.
    /// </summary>
    private static Period CalendarPeriodOf(OpenPageInput input, ProtonPageTab? tab, ProtonToolContext context)
    {
        var reports = input.Page is ProtonPage.CompanyReports or ProtonPage.Salaries;
        if (!reports && input.Page != ProtonPage.CompanyCalendar && input.Page != ProtonPage.Calendar)
        {
            throw new ProtonToolInputException("This page doesn't open on a period: only the pages whose entry says so do.");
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
                    : new Period(Day: day);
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
            : new Period(year, input.Month);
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

    /// <summary>Described for each person, with the forms and windows open to them, as the day and the switch (<see cref="OpenSurfaceTool"/>).</summary>
    public long? ItemId { get; init; }

    public DateOnly? Day { get; init; }

    public ProtonOpenOption? Option { get; init; }

    [Description("Which business, for surfaces not tied to a record (new project, new client, invite, new meeting, settings). " +
                 "Leave out for the user's own.")]
    public ProtonDomain? Domain { get; init; }

    [Description("settings_section only. general is the company's own details for those who manage them and only the theme for anyone else, " +
                 "never the company settings page; media is the Social media area's; labels and types are company-wide; " +
                 "a service area (website, social media, talent, leads) has general and contact.")]
    public ProtonSettingsSection? Section { get; init; }

    [Description("company_overview_tab only.")]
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
    : ProtonPlacesTool<OpenSurfaceInput>
{
    public const string ToolName = "open_surface";

    /// <summary>A campaign's posts are read with the campaigns page's own permission.</summary>
    private static readonly ProtonEndpoint CampaignRead = ProtonEndpoint.Of<SocialCampaignsController>(nameof(SocialCampaignsController.Get));

    /// <summary>What item_id is for each window that takes one, and whether it needs it.</summary>
    private static readonly IReadOnlyList<(ProtonSurface Surface, bool Required, string Words)> Items =
    [
        (ProtonSurface.ViewProjectFile, true, "the project file's item_id, from get_project_files"),
        (ProtonSurface.FileComments, true, "the project file's item_id"),
        (ProtonSurface.PortalDiscussion, false, "a project file's item_id, to open its thread"),
        (ProtonSurface.RenameProjectFile, true, "the project file's item_id"),
        (ProtonSurface.ViewBoq, true, "the BOQ's id, from list_boqs"),
        (ProtonSurface.SendBoq, true, "the BOQ's id, from list_boqs"),
        (ProtonSurface.ViewInvoice, true, "the invoice's id"),
        (ProtonSurface.SendInvoice, true, "the invoice's id"),
        (ProtonSurface.RecordPayment, false, "an invoice's id, to pay that one"),
        (ProtonSurface.EditInvoice, true, "the draft invoice's id, from list_invoices"),
        (ProtonSurface.ViewReceipt, true, "the payment's id"),
        (ProtonSurface.BlockedChange, true, "the blocked change's id, from get_my_notifications"),
        (ProtonSurface.MessageGroup, true, "the chat group's id, from find_recipient"),
        (ProtonSurface.ManageChatGroup, true, "the chat group's id, from find_recipient"),
        (ProtonSurface.NewSocialPost, false, "a campaign's id"),
        (ProtonSurface.SendDesignVo, true, "the variation order's id"),
        (ProtonSurface.DepartmentCost, true, "the department's team id, from get_project_departments"),
        (ProtonSurface.ProjectContributor, true, "the person's user id, from get_project_work"),
        (ProtonSurface.BoaEntry, false, "a row's id, from get_project_boa, to edit it"),
    ];

    /// <summary>What the switches do.</summary>
    private static readonly IReadOnlyList<(ProtonSurface Surface, ProtonOpenOption Option, string Words)> Switches =
    [
        (ProtonSurface.LogWork, ProtonOpenOption.Overtime, "the overtime window"),
        (ProtonSurface.ToPocket, ProtonOpenOption.RoundOff, "the site's round-off filled in"),
    ];

    /// <summary>How people ask for one, given to those who have it.</summary>
    private static readonly IReadOnlyList<(ProtonSurface Surface, string Said)> Examples =
    [
        (ProtonSurface.NewProject, "open the new project form"),
        (ProtonSurface.EditClient, "let me edit Acme's details"),
        (ProtonSurface.SettingsSection, "take me to the settings"),
        (ProtonSurface.MessagePerson, "I want to message Sara"),
        (ProtonSurface.FileComments, "open the comments on the floor plan"),
        (ProtonSurface.PortalDiscussion, "show me the discussion with the client"),
        (ProtonSurface.ViewProjectFile, "show me the floor plan PDF"),
        (ProtonSurface.NewWebsiteProject, "open the website project form"),
        (ProtonSurface.ViewBoq, "open Mila 2's VO for the second bathroom"),
        (ProtonSurface.ToPocket, "I want to move money to the pocket money"),
        (ProtonSurface.ViewInvoice, "show me invoice 12"),
        (ProtonSurface.BlockedChange, "open the blocked change"),
        (ProtonSurface.NewSocialPost, "start a post for Friday"),
        (ProtonSurface.BoostSocialPost, "boost this post"),
    ];

    public override string Name => ToolName;

    public override string DescriptionFor(ProtonReach reach)
        => $"Open a form, window or PDF for the user ({string.Join(", ", Examples.Where(e => reach.Surfaces.Contains(e.Surface)).Select(e => $"\"{e.Said}\""))}). " +
           "It only opens it: the user fills it in and saves it themselves; opening never saves, sends, approves, publishes or spends. " +
           "Use the record's id from find when the surface is for one (id: its kind). Changes you can propose go on a card instead. " +
           "One existing record on its own page is open_record. These are the forms and windows this user can open, by area:" +
           ProtonTargets.SurfaceGlossary(reach);

    protected override void Narrow(JsonObject schema, ProtonReach reach)
    {
        bool Has(ProtonSurface surface) => reach.Surfaces.Contains(surface);
        var items = Items.Where(i => Has(i.Surface)).Select(i => $"{ProtonTargets.Name(i.Surface)}{(i.Required ? "" : " (optional)")}: {i.Words}.").ToList();
        var onDay = reach.Surfaces.Where(s => ProtonTargets.Surfaces[s].TakesDay).ToList();
        var switches = Switches.Where(s => Has(s.Surface)).ToList();
        schema.Keep("surface", Names(reach.Surfaces))
            .Keep("option", Names(switches.Select(s => s.Option)))
            .Keep("section", Names(reach.Settings))
            .Keep("tab", Names(reach.CompanyTabs))
            .Drop("domain", reach.Businesses.Count < 2)
            .Drop("item_id", items.Count == 0)
            .Drop("day", onDay.Count == 0)
            .Describe("item_id", string.Join(" ", items))
            .Describe("day", $"The day it opens on, for {string.Join(", ", Names(onDay))} (a new post: today or later; a labour week: any of its days).")
            .Describe("option", $"A switch the surface takes: {string.Join(", ", switches.Select(s => $"{ProtonTargets.Name(s.Surface)} {ProtonTargets.Name(s.Option)} ({s.Words})"))}.");
    }

    // anyone who uses Proton, social media staff included (they see no projects): each page or window checks its own permission
    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.OfRuleBased<NotificationsController>(nameof(NotificationsController.List));

    protected override async Task<ProtonToolOutput> RunAsync(OpenSurfaceInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var spec = ProtonSurfaces.All[input.Surface];
        if (await ProtonPlaces.SurfaceAsync(input.Surface, context) is { } closed)
        {
            throw closed.Refusal();
        }

        if (spec.EmailsSomeone && !context.OwnWords)
        {
            throw new ProtonToolInputException("This form emails someone, so it opens only when the user asks for it in their own words.");
        }

        var settings = input.Surface == ProtonSurface.SettingsSection ? input.Section ?? ProtonSettingsSection.General : (ProtonSettingsSection?)null;
        var companyTab = input.Surface == ProtonSurface.CompanyOverviewTab ? input.Tab ?? ProtonCompanyTab.Overview : (ProtonCompanyTab?)null;
        if ((settings is { } asks ? ProtonPlaces.Settings(asks, context) : companyTab is { } shows ? ProtonPlaces.CompanyTab(shows, context) : null) is { } closedPart)
        {
            throw closedPart.Refusal();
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
                : spec.OnlyIn ?? input.Domain?.Code() ?? await ProtonPlaces.WhereAsync(input.Surface, settings, context);
        }

        // in the business it opens in: the record's, or the one asked for
        if (await ProtonPlaces.SurfaceAsync(input.Surface, domain, context) is { } closedHere)
        {
            throw closedHere.Refusal();
        }

        if (spec.OnlyIn is { } only && domain != only)
        {
            throw new ProtonToolInputException(DomainCodes.IsBusiness(only) ? $"{spec.Label} is only for {only} projects." : $"{spec.Label} is in the {ProtonPlaces.ServiceAreas[only]} area.");
        }

        if (settings is { } section && domain is not null && ProtonPlaces.SettingsIn(domain, section) is { } none)
        {
            throw none.Refusal();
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
                if (input.ItemId is not { } invoice)
                {
                    return input.Surface == ProtonSurface.RecordPayment ? null : throw new ProtonToolInputException("Which invoice? Give its id.");
                }

                return (await invoices.GetAsync(invoice, cancellationToken)).Project.Id == project!.Id
                    ? invoice
                    : throw new Exceptions.Base.NotFoundException("Not found.");
            case ProtonSurface.AutoInvoice:
                var billed = await projects.GetAsync(project!.Id, cancellationToken);
                return billed.BillingType == BillingType.Client && billed.Client is not null
                    ? null
                    : throw new ProtonToolInputException("Auto invoice is only for a project with a client.");
            case ProtonSurface.ViewReceipt:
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
    /// A project's money windows, as its page offers them: variation orders are a Design client project's; supervision a client site's;
    /// a variation order to send is one of the project's, not cancelled.
    /// </summary>
    private async Task<long?> MoneyWindowItemAsync(OpenSurfaceInput input, ProtonRef? project, ProtonToolContext context, CancellationToken cancellationToken)
    {
        switch (input.Surface)
        {
            case ProtonSurface.NewDesignVo or ProtonSurface.SendDesignVo:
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
            case ProtonForm.Meeting when ProtonPlaces.EmployeeOutsideDesign(context, OpenPageTool.HomeDomain(context)):
                throw new ProtonToolInputException(ProtonPlaces.MeetingOnSite);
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
