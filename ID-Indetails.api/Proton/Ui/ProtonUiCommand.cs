using ID_Indetails.api.Proton.Tools;

namespace ID_Indetails.api.Proton.Ui;

/// <summary>What Proton may ask the app to do on screen. The app decides how (its own routes) and whether (its own access rules).</summary>
public enum ProtonUiCommandType
{
    OpenProject,
    OpenClient,
    OpenPerson,
    OpenPage,
    /// <summary>Open a form, dialog or drawer, on the page it belongs to.</summary>
    OpenSurface,
    /// <summary>Fill a form already open (or opened just before) for the person to review and save: never submitted.</summary>
    FillForm,
    /// <summary>Change one of the person's own display choices in this browser (theme, message sounds).</summary>
    SetPreference,
    /// <summary>Fetch the current page's data again.</summary>
    Refresh,
    /// <summary>Open one record of a kind that has no command of its own (a post, a campaign, a meeting): <c>Kind</c>, <c>Id</c>, <c>ParentId</c>.</summary>
    OpenRecord,
    /// <summary>Scroll to a part of the page the person is on (<c>Spot</c>, and <c>Row</c> for one row of it), without moving them.</summary>
    ShowSpot,
}

/// <summary>A switch a page or window opens with, when the target takes it.</summary>
public enum ProtonOpenOption
{
    /// <summary>log_work: the overtime window, after the working day.</summary>
    Overtime,
    /// <summary>to_pocket: with the site's round-off filled in.</summary>
    RoundOff,
    /// <summary>financials on its billing tab: only the overdue invoices.</summary>
    Overdue,
    /// <summary>social_analytics: Facebook's figures only.</summary>
    Facebook,
    /// <summary>social_analytics: Instagram's figures only.</summary>
    Instagram,
}

/// <summary>
/// The pages Proton can open, by meaning rather than address. Salaries, project pay and the Proton budget open for
/// those who may see them, but Proton never reads their figures.
/// </summary>
public enum ProtonPage
{
    Dashboard,
    Projects,
    Clients,
    People,
    Financials,
    Meetings,
    Activity,
    Reports,
    CompanyOverview,
    CompanyExpenses,
    Settings,
    Notifications,
    Messages,
    Help,
    Schedules,
    Salaries,
    ProjectPay,
    ProtonBudget,
    CompanySettings,
    CompanyProfile,
    Launcher,
    MyWork,
    MyProfile,
    // Execution's own pages: the pocket money and everyone's daily logs (admins), a site staff member's daily log and sites
    Pocket,
    SiteLogs,
    DailyLog,
    MySites,
    // the Website area: the company's public website, for those who may see it
    WebsiteProjects,
    WebsiteAnalytics,
    WebsiteServices,
    WebsiteLocations,
    WebsiteContact,
    WebsiteSite,
    WebsiteStaff,
    // the Social media area: the company's posts on its own platforms, for those who may see it
    SocialCalendar,
    SocialPosts,
    SocialLibrary,
    SocialCampaigns,
    SocialAccounts,
    SocialAnalytics,
    SocialAds,
    SocialLeads,
    SocialEnquiries,
    // the Leads area: Lead Search's leads (or one lead, by its id), its searches and their cost, and its setup
    LeadSearchLeads,
    LeadSearchSearches,
    LeadSearchSetup,
    /// <summary>The Leads area's opportunity board: the work the company is trying to win.</summary>
    Opportunities,
    // the Talent area: the company's job openings and the people who applied, for those who may see it
    TalentJobs,
    TalentApplicants,
    // an employee's own month of meetings
    Calendar,
    /// <summary>Design: the employees who have logged nothing this week (report:view).</summary>
    NotLogging,
    /// <summary>Design or Execution: who is overloaded and who has room, by stated rules (report:view).</summary>
    Workload,
    /// <summary>Design or Execution: the work the person handed out and where it stands (requirement:manage).</summary>
    HandedOut,

    /// <summary>What Proton changed for the person, with Undo where a card can put a change back (proton:use).</summary>
    ProtonChanges,
    /// <summary>The company area: everyone's time off, for those who decide it.</summary>
    TimeOff,
    /// <summary>A Design employee's own time off.</summary>
    MyTimeOff,
    /// <summary>The company area: the monthly and annual reports, as the PDFs they print as.</summary>
    CompanyReports,
    /// <summary>The company area: a year of Design hours, the holidays and time off, by year, month or day.</summary>
    CompanyCalendar,
    /// <summary>The person's own salary advances: the page only, whose figures Proton never reads.</summary>
    MyAdvances,
    /// <summary>Where the person changes their own password.</summary>
    ChangePassword,
    /// <summary>Proton's own page: the person's saved chats.</summary>
    Assistant,
    WebsiteSettings,
    TalentSettings,
    TalentStaff,
    /// <summary>The company area: what Higgsfield spends making media for social posts, and its monthly cap.</summary>
    HiggsfieldBudget,
    /// <summary>The Social media area's staff.</summary>
    SocialStaff,
    /// <summary>The Social media area's settings page.</summary>
    SocialSettings,
    /// <summary>A Design employee's start page: this week, today, overtime.</summary>
    LogHours,
    /// <summary>The requirements assigned to a Design employee, across projects.</summary>
    Requirements,
    /// <summary>A BOQ author's own list of sites.</summary>
    BoqSites,
    /// <summary>What Proton keeps track of for the person: promises, waits, reminders, set changes.</summary>
    ProtonFollowUps,
}

/// <summary>
/// The forms, dialogs and drawers Proton can open, by meaning. One-click confirm dialogs (complete a project,
/// deactivate someone, void, delete, top-up, publish to the client) are deliberately absent: those are proposed on a
/// card instead.
/// </summary>
public enum ProtonSurface
{
    NewProject,
    NewClient,
    InvitePerson,
    EditProject,
    EditClient,
    ProjectReport,
    ProjectPaymentTerms,
    AddProjectExpense,
    SitePricing,
    NewInvoice,
    RecordPayment,
    NewMeeting,
    AddCompanyExpense,
    MessagePerson,
    MessageTeam,
    LogWork,
    ReportBug,
    SettingsSection,
    CompanyOverviewTab,
    /// <summary>The website project form, empty, on the Website's projects page.</summary>
    NewWebsiteProject,
    /// <summary>A website project's form (the record: a website project).</summary>
    EditWebsiteProject,
    /// <summary>The comments on one of a project's files, beside its Files tab (the record: the project, with the file's item id).</summary>
    FileComments,
    /// <summary>A project's discussion with its client, on its client portal tab, optionally on one file's thread.</summary>
    PortalDiscussion,
    /// <summary>The project's client portal draft as the client would see it, in a new browser tab.</summary>
    PortalPreview,
    /// <summary>The invite form on the Website's staff page.</summary>
    InviteWebsiteStaff,
    /// <summary>A project file opened to look at, on the project's files tab (its item id in <c>ItemId</c>).</summary>
    ViewProjectFile,
    /// <summary>A BOQ or variation order opened in its editor, on its site (its id in <c>ItemId</c>).</summary>
    ViewBoq,
    /// <summary>The window that moves some of a site's money into the pocket money.</summary>
    ToPocket,
    /// <summary>The window that asks the pocket money for money for a site.</summary>
    AskPocket,
    /// <summary>A Design client project's departments window: which departments work on it.</summary>
    ProjectDepartments,
    /// <summary>The company calendar, where super admins add, change and remove company holidays.</summary>
    Holidays,
    /// <summary>A project's progress window, while the project is open.</summary>
    ProjectProgress,
    /// <summary>A project's payment history: every change to what the client pays (a site, or a Design client project).</summary>
    PaymentHistory,
    /// <summary>A Design project's client and type window.</summary>
    ProjectClient,
    /// <summary>A change the profit floor refused, waiting for a decision (its id in <c>ItemId</c>).</summary>
    BlockedChange,
    /// <summary>A project's details and photo, laid out.</summary>
    ProjectAbout,
    /// <summary>One of a project's invoices (its id in <c>ItemId</c>).</summary>
    ViewInvoice,
    /// <summary>The window that emails one of a project's invoices to its client (its id in <c>ItemId</c>).</summary>
    SendInvoice,
    /// <summary>Auto invoice: a plan of invoices issued and emailed to the client on their days.</summary>
    AutoInvoice,
    /// <summary>A payment's receipt, to download or email (the payment's id in <c>ItemId</c>).</summary>
    ViewReceipt,
    /// <summary>A chat group the user is in (its id in <c>ItemId</c>).</summary>
    MessageGroup,
    /// <summary>The company's announcements.</summary>
    Announcements,
    /// <summary>The new social media post form, optionally on a day and in a campaign (its id in <c>ItemId</c>).</summary>
    NewSocialPost,
    /// <summary>Setting or revising a project's cost budget.</summary>
    ProjectBudget,
    /// <summary>A project's cost budget's versions, each with its reason.</summary>
    BudgetHistory,
    /// <summary>A new variation order on a Design client project.</summary>
    NewDesignVo,
    /// <summary>The window that emails a variation order to the client (its id in <c>ItemId</c>).</summary>
    SendDesignVo,
    /// <summary>Recording what the company takes of a client site's supervision.</summary>
    SupervisionTaken,
    /// <summary>The user's own permissions, each explained.</summary>
    MyAccess,

    // Added 16 December 2026 ("Proton opens everything"); described in each area's catalog (Proton/Ui/Targets).
    // Everywhere
    EditMyProfile,
    NewChatGroup,
    AllChatGroups,
    ManageChatGroup,
    RenameProjectFile,
    // Design
    RequestTimeOff,
    DepartmentShares,
    DepartmentsHistory,
    PlanHours,
    DepartmentCost,
    ProjectContributor,
    BoaEntry,
    // Execution
    NewSiteExpense,
    LabourWeek,
    SiteStaff,
    NewBoqDraft,
    NewClientBoq,
    NewSiteVo,
    SendBoq,
    // the company area and billing
    EditInvoice,
    AddSupportStaff,
    RecordStaffTimeOff,
    GiveSalaryAdvance,
    AddCompanyOneOffExpense,
    // Website
    NewWebsiteService,
    NewWebsiteLocation,
    NewWebsiteSocialLink,
    // Social media
    NewSocialCampaign,
    EditSocialCampaign,
    PlanSocialPosts,
    BoostSocialPost,
    SocialAdCaps,
    SocialTaggedLinks,
    SocialConsentLetter,
    BringWebsitePictures,
    AddProjectPictures,
    MakeSocialMedia,
    InviteSocialStaff,
    // Talent
    NewTalentJob,
    EditTalentJob,
    /// <summary>An applicant's CV in its own window; the application is its record.</summary>
    TalentCv,
    AddTalentApplicant,
    InviteTalentStaff,
    // Lead Search
    StartLeadSearch,
    LeadDeeperLook,
    EditLeadProfile,
    NewLeadSearchObjective,
}

public enum ProtonSettingsSection
{
    General,
    Time,
    Finance,
    Projects,
    Notifications,
    Teams,
    Admins,
    Data,
    /// <summary>The account labels payments and site expenses are filed under.</summary>
    Labels,
    /// <summary>Contact the developer: everyone signed in has it.</summary>
    Contact,
    /// <summary>The project types (company-wide).</summary>
    Types,
    /// <summary>Where the Social media area's pictures and videos are stored, and its branding: that area's own.</summary>
    Media,
}

public enum ProtonCompanyTab
{
    Overview,
    People,
    Teams,
    /// <summary>Everyone's meetings, for those who manage them.</summary>
    Meetings,
    /// <summary>The company's cash ahead in three cases, for those who see the money.</summary>
    Forecast,
    /// <summary>The pipeline: leads, prices sent, agreed work to bill and invoices owed, for those who see the money.</summary>
    Pipeline,
}

/// <summary>The topics of Help, as the app lists them.</summary>
public enum ProtonHelpTopic
{
    Start,
    Work,
    Projects,
    Clients,
    Billing,
    People,
    Company,
    Website,
    Social,
    Talent,
    Settings,
    Pay,
    Money,
}

public enum ProtonTheme
{
    Light,
    Dark,
}

/// <summary>
/// A project page's tabs, in the page's order. Design projects: financials (money), overview (the person's own work),
/// analytics and contributors (everyone's work), timeline (the history calendar), files (the project's files) and
/// portal (what its client sees, and the discussion with them); a Design client project or a site also has insights
/// (its Financial Intelligence) for whoever sees its money; every project has requirements and meetings. The page
/// opens on the first one the person may open.
/// </summary>
public enum ProtonProjectSection
{
    Financials,
    /// <summary>A Design client project's client payments.</summary>
    Payments,
    /// <summary>A Design client project's variation orders.</summary>
    Vos,
    /// <summary>A Design client project's or a site's Financial Intelligence: its profitability, the bridge and simulations.</summary>
    Insights,
    Overview,
    Analytics,
    Contributors,
    Requirements,
    Timeline,
    Meetings,
    Files,
    Portal,
    /// <summary>A Design project's BOA: the dated record for the client of requests, submissions, meetings and comments (boa:manage).</summary>
    Boa,
}

/// <summary>
/// A part of a project's tab: on the files tab a section of the files (presentation, model, drawing), on the portal tab
/// also who has access and the discussion, and on an Execution site's financials tab one of its parts (its money's
/// overview, client payments, accounts, BOQs, supervision, expenses, ground labour, staff).
/// </summary>
public enum ProtonProjectPart
{
    Presentation,
    Model,
    Drawing,
    Access,
    Discussion,
    Overview,
    Payments,
    Accounts,
    Boqs,
    Supervision,
    Expenses,
    Labour,
    Staff,
}

/// <summary>
/// The tabs of a page open_page can open on. The Financials page's: a domain's overview, projects, clients, billing and
/// costs, and its insights (its Financial Intelligence), all for whoever sees the domain's money (financial:view). The
/// Design Reports page's: overview, projects, people, utilization (report:view), money (financial:view) and entries
/// (work_entry:view_all). The company reports': monthly and annual. Social media analytics': overview, content,
/// audience, publishing, campaigns and paid (social_ads:manage). The pocket money's: overview and transactions.
/// </summary>
public enum ProtonPageTab
{
    Overview,
    Projects,
    Clients,
    Billing,
    Costs,
    /// <summary>Financials: the domain's Financial Intelligence: its projects' financial risks, its spending's trends and anomalies, and Design's labour cost.</summary>
    Insights,
    /// <summary>Design Reports: each Design employee's logged against expected hours in a month, hours only.</summary>
    Utilization,
    /// <summary>Design Reports: the work by person.</summary>
    People,
    /// <summary>Design Reports: the work's money (financial:view).</summary>
    Money,
    /// <summary>Design Reports: every work entry (work_entry:view_all).</summary>
    Entries,
    /// <summary>The company's reports: a year's monthly reports.</summary>
    Monthly,
    /// <summary>The company's reports: the annual reports.</summary>
    Annual,
    /// <summary>Social media analytics: how each post did.</summary>
    Content,
    /// <summary>Social media analytics: who follows and sees the posts.</summary>
    Audience,
    /// <summary>Social media analytics: when and how often posts went out.</summary>
    Publishing,
    /// <summary>Social media analytics: each campaign's results.</summary>
    Campaigns,
    /// <summary>Social media analytics: what the ads spent and brought (social_ads:manage).</summary>
    Paid,
    /// <summary>Pocket money: every move in and out.</summary>
    Transactions,
    /// <summary>Salaries: the salary advances asked for and given.</summary>
    Advances,
}

/// <summary>
/// One semantic instruction for the app: enums and ids, never an address. Built only by Proton's UI tools and actions
/// from records the user may see; the app validates it again and maps it to its own route.
/// </summary>
/// <param name="Label">What is being opened, in words, from the record's own name ("Villa Mounir").</param>
/// <param name="Id">The record opened; on the leads page the one lead it opens on, on the jobs page the one job.</param>
/// <param name="Domain">The business the record or page belongs to; null for company pages and company-wide people.</param>
/// <param name="ClientId">Projects page only: show that client's projects.</param>
/// <param name="Tab">Financials: overview to insights; Design Reports: overview to entries; company reports: monthly or annual.</param>
/// <param name="Surface">For open_surface: what to open; <paramref name="Id"/> is the record it is for, when it needs one.</param>
/// <param name="Sounds">For set_preference: message sounds on or off.</param>
/// <param name="Part">With the files or portal tab: which part of it.</param>
/// <param name="ItemId">With file_comments or portal_discussion: the project file whose comments open.</param>
/// <param name="Year">The company reports and calendar, and the Design Reports page's utilization: the year they open on (with <paramref name="Month"/>, that month).</param>
/// <param name="Day">The company calendar: the day it opens on; the new social media post: the day it starts on.</param>
/// <param name="HelpTopic">Help: the topic it lists.</param>
/// <param name="Kind">open_record: the kind of record <paramref name="Id"/> is.</param>
/// <param name="ParentId">open_record: the record it lives in (an invoice's project, a work entry's person); my_work and requirements: the project they show.</param>
/// <param name="Option">A switch the page or window opens with (the overtime window, the round-off, overdue invoices only).</param>
/// <param name="Spot">The part of the page to scroll to once it is shown (show_spot: on the page the person is on).</param>
/// <param name="Row">With a spot that is a list: the one row to point at in it.</param>
/// <param name="Figure">With a spot that is a strip of figures: the one figure to point at in it.</param>
/// <param name="From">The first day the page's figures open on, with <paramref name="To"/>: only pages and project tabs that take days.</param>
/// <param name="To">The last day, never after today.</param>
/// <param name="PersonId">Design Reports only: show that person's work.</param>
public sealed record ProtonUiCommand(
    ProtonUiCommandType Type,
    string Label,
    long? Id = null,
    string? Domain = null,
    ProtonProjectSection? Section = null,
    ProtonPage? Page = null,
    long? ClientId = null,
    ProtonPageTab? Tab = null,
    ProtonSurface? Surface = null,
    ProtonSettingsSection? SettingsSection = null,
    ProtonCompanyTab? CompanyTab = null,
    ProtonTheme? Theme = null,
    bool? Sounds = null,
    ProtonFormFill? Fill = null,
    ProtonProjectPart? Part = null,
    long? ItemId = null,
    int? Year = null,
    int? Month = null,
    DateOnly? Day = null,
    ProtonHelpTopic? HelpTopic = null,
    ProtonRefType? Kind = null,
    long? ParentId = null,
    ProtonOpenOption? Option = null,
    ProtonSpot? Spot = null,
    ProtonRow? Row = null,
    ProtonSpotFigure? Figure = null,
    DateOnly? From = null,
    DateOnly? To = null,
    long? PersonId = null)
{
    /// <summary>
    /// How a record opens when its reader names nothing else: the first kinds by their own commands, every other kind
    /// by open_record, which the app maps to its own route.
    /// </summary>
    public static ProtonUiCommand Open(ProtonRef record, ProtonProjectSection? section = null, ProtonProjectPart? part = null) => record.Type switch
    {
        ProtonRefType.Project => new(ProtonUiCommandType.OpenProject, record.Name, record.Id, record.Domain,
            section is ProtonProjectSection.Overview ? null : section,
            Part: section is ProtonProjectSection.Files or ProtonProjectSection.Portal || (section is ProtonProjectSection.Financials && record.Domain == Constants.DomainCodes.Execution) ? part : null),
        ProtonRefType.Client => new(ProtonUiCommandType.OpenClient, record.Name, record.Id, record.Domain),
        ProtonRefType.Person => new(ProtonUiCommandType.OpenPerson, record.Name, record.Id, record.Domain),
        // a website project opens in its own form, on the Website's projects page
        ProtonRefType.WebsiteProject => new(ProtonUiCommandType.OpenSurface, record.Name, record.Id, record.Domain, Surface: ProtonSurface.EditWebsiteProject),
        // a team has no page of its own: its chat opens through open_surface
        ProtonRefType.Team => new(ProtonUiCommandType.OpenSurface, record.Name, record.Id, record.Domain, Surface: ProtonSurface.MessageTeam),
        _ => new(ProtonUiCommandType.OpenRecord, record.Name, record.Id, record.Domain, Kind: record.Type, ParentId: record.ParentId),
    };

    public static ProtonUiCommand Refresh { get; } = new(ProtonUiCommandType.Refresh, "this page");

    /// <summary>Takes the person to another page (opening a surface does too: it lives on its own page).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Navigates => Type is not (ProtonUiCommandType.Refresh or ProtonUiCommandType.SetPreference or ProtonUiCommandType.FillForm or ProtonUiCommandType.ShowSpot);
}

/// <summary>
/// One row of a list a spot shows (22 December 2026): the record it is (its kind and id, which the app marks the row
/// with) and what opens that record instead when the row isn't on the page (on another page of the list, filtered
/// out). Built from a record the user's own read returned, never from the model's words.
/// </summary>
/// <param name="Opens">The record's own command, as open_record would send it.</param>
public sealed record ProtonRow(ProtonRefType Kind, long Id, ProtonUiCommand Opens);

/// <summary>An option the user can pick instead of typing; built from a record a tool returned, never from the model's words.</summary>
/// <param name="Detail">What tells it apart: kind and business ("Project · Design").</param>
public sealed record ProtonChoice(ProtonRefType Type, long Id, string Label, string? Detail, string? Domain);

/// <summary>An answer to Proton's own question that the app can offer as a button: a period, a business, or yes or no.</summary>
public enum ProtonQuickReply
{
    Yes,
    No,
    Design,
    Execution,
    Today,
    ThisWeek,
    LastWeek,
    ThisMonth,
    LastMonth,
    ThisQuarter,
    LastQuarter,
    ThisYear,
    LastYear,
}

/// <summary>A quick-reply button: the value, in the app's own words. The model never writes the label.</summary>
public sealed record ProtonQuickReplyOption(ProtonQuickReply Reply, string Label);

public static class ProtonUiRules
{
    public const int MinChoices = 2;
    public const int MaxChoices = 6;

    public const int MaxSuggestions = 3;
    public const int MaxSuggestionLength = 60;

    public static bool IsYesOrNo(ProtonQuickReply reply) => reply is ProtonQuickReply.Yes or ProtonQuickReply.No;

    public static ProtonQuickReplyOption Option(ProtonQuickReply reply) => new(reply, reply switch
    {
        ProtonQuickReply.ThisWeek => "This week",
        ProtonQuickReply.LastWeek => "Last week",
        ProtonQuickReply.ThisMonth => "This month",
        ProtonQuickReply.LastMonth => "Last month",
        ProtonQuickReply.ThisQuarter => "This quarter",
        ProtonQuickReply.LastQuarter => "Last quarter",
        ProtonQuickReply.ThisYear => "This year",
        ProtonQuickReply.LastYear => "Last year",
        _ => reply.ToString(),
    });

    /// <summary>
    /// What a reply asks the app to do, in the order the app runs it: one place to go (the last asked for, so a later
    /// "open X" replaces an earlier one; a surface brings its own page, so it wins over a plain page), or when nothing
    /// moves the page, one part of it to scroll to (the last); then one fill (the last), then the preferences asked for
    /// (the last of each kind). A refresh only when nothing else moves the page.
    /// </summary>
    public static IReadOnlyList<ProtonUiCommand> Pick(IEnumerable<ProtonUiCommand> commands)
    {
        var all = commands.ToList();
        var sequence = new List<ProtonUiCommand>();
        if ((all.LastOrDefault(c => c.Type == ProtonUiCommandType.OpenSurface) ?? all.LastOrDefault(c => c.Navigates)) is { } go)
        {
            sequence.Add(go);
        }
        else if (all.LastOrDefault(c => c.Type == ProtonUiCommandType.ShowSpot) is { } spot)
        {
            sequence.Add(spot);
        }

        if (all.LastOrDefault(c => c.Type == ProtonUiCommandType.FillForm) is { } fill)
        {
            sequence.Add(fill);
        }

        if (all.LastOrDefault(c => c.Theme is not null) is { } theme)
        {
            sequence.Add(theme);
        }

        if (all.LastOrDefault(c => c.Sounds is not null) is { } sounds)
        {
            sequence.Add(sounds);
        }

        if (sequence.Count == 0 && all.Any(c => c.Type == ProtonUiCommandType.Refresh))
        {
            sequence.Add(ProtonUiCommand.Refresh);
        }

        return sequence;
    }
}
