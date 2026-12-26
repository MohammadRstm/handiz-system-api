using System.Text;
using ID_Indetails.api.Business.Auth;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Proton.Ui.Targets;

namespace ID_Indetails.api.Proton.Ui;

/// <summary>
/// A named part of a page Proton can scroll to (22 December 2026): the list under a page's figures, a tab's charts, a
/// panel further down. Named, never a position: the app finds the part by its name (<c>data-proton-spot</c>), scrolls
/// it into view and lights it up for a moment. Each spot's page, words and permission are in <see cref="ProtonSpots.All"/>.
/// </summary>
public enum ProtonSpot
{
    // Design and Execution: the clients page, the projects page
    ClientsFigures,
    ClientsCharts,
    ClientsList,
    ProjectsTotals,
    ProjectsList,

    // a project's tabs (a Design project's, but meetings, requirements and insights are on sites too)
    ProjectProfit,
    ProjectDepartments,
    ProjectBudget,
    ProjectBreakdown,
    ProjectInvoices,
    ProjectPaymentsReceived,
    ProjectVos,
    ProjectInsightDepartments,
    ProjectWhatIf,
    ProjectRecentWork,
    ProjectWorkCharts,
    ProjectCostCharts,
    ProjectContributors,
    ProjectRequirements,
    ProjectTimelineCalendar,
    ProjectMeetings,

    // an Execution site's financials parts
    SiteMoney,
    SiteBudget,
    SiteInvoices,
    SitePaymentsReceived,
    SiteSpending,
    SiteAccountLabels,
    SiteBoqProgress,
    SiteSupervisionTaken,
    SiteLabourWeeks,
    SiteStaff,
    SiteDailyLogs,

    // the Financials page
    FinancialsFigures,
    FinancialsTrend,
    FinancialsProjectProfit,
    FinancialsCostComposition,
    FinancialsProjectsTable,
    FinancialsClientsLedger,
    FinancialsBillingTrend,
    FinancialsWhoOwes,
    FinancialsInvoices,
    FinancialsPayments,
    FinancialsCostCharts,
    FinancialsBiggestCosts,
    FinancialsRisks,
    FinancialsSpending,
    FinancialsUnusualSpending,
    FinancialsLabour,

    // the company overview
    CompanyKeeps,
    CompanyAcross,
    CompanyDesign,
    CompanyExecution,

    // Social media: posts and campaigns
    PostsList,
    CampaignsList,
    CampaignBrief,
    CampaignPosts,

    // Design and Execution: the dashboard (the app's Overview)
    DashboardHours,
    DashboardNeedsAttention,
    DashboardTimeByProject,
    DashboardProjectsByStatus,
    DashboardRevenueCost,
    DashboardProfitByProject,
    DashboardInvoicedCollected,
    DashboardMoneyOwed,
    DashboardTopClients,

    // a client's page
    ClientProfit,
    ClientBilling,
    ClientProjects,
    ClientWorkPerMonth,
    ClientPeople,

    // people, a person's page and an employee's own profile
    PeopleCharts,
    PeopleList,
    PersonOvertime,
    PersonHoursBalance,
    PersonCost,
    PersonActivity,
    PersonHoursCharts,
    PersonRecentWork,
    PersonProjects,
    PersonSiteActivity,
    PersonSiteProjects,
    PersonDailyLogs,
    ProfileHoursBalance,
    ProfileActivity,
    ProfileCharts,
    ProfileRecentWork,
    ProfileProjects,

    // meetings, activity and reports
    MeetingsUpcoming,
    MeetingsEarlier,
    ActivityFeed,
    ActivityToday,
    ActivityOnline,
    ReportsHoursPerWeek,
    ReportsBreakdown,
    ReportsCompleted,
    ReportsUtilizationDepartments,
    ReportsUtilizationPeople,
    ReportsMoneyCharts,
    ReportsProfitAndLabour,

    // workload, handed-out work, an employee's own work
    WorkloadPeople,
    HandedOutLate,
    HandedOutDueSoon,
    HandedOutOpen,
    HandedOutDone,
    MyWorkActivity,
    MyWorkEntries,
    LogHoursShortDays,
    LogHoursRequirements,

    // Execution: the pocket money, a site staff member's daily log
    PocketContributions,
    PocketRequests,
    DailyLogLogs,

    // the company area
    ExpensesCharts,
    ExpensesRecurring,
    ExpensesOneOff,
    SalariesEmployees,
    SalariesAdvancesWaiting,
    SalariesAdvancesRepaying,
    SalariesAdvancesClosed,
    ProjectPayProjects,
    ProtonBudgetByPerson,
    ProtonBudgetByDay,
    ProtonBudgetByTool,
    ProtonBudgetConversations,
    ProtonBudgetChanges,
    ProtonBudgetTopUp,
    HiggsfieldMaking,
    HiggsfieldByPerson,
    HiggsfieldPlanRuns,
    HiggsfieldMonths,
    HiggsfieldCaps,

    // the Website area
    WebsiteStrip,
    WebsiteTraffic,
    WebsiteLiveVisitors,
    WebsiteSources,
    WebsiteTopPages,
    WebsiteRegions,
    WebsiteAudience,
    WebsiteKeyActions,
    WebsiteSocialLinks,
    WebsiteFavicon,
    WebsitePictureCheck,

    // the Social media area: accounts, analytics, ads, one post
    SocialPlatformData,
    SocialFindings,
    SocialBestAndWeakest,
    SocialPostResults,
    SocialDiscovery,
    SocialConsistency,
    SocialCampaignPosts,
    SocialOutcomes,
    SocialAdGoals,
    SocialAdCampaigns,
    SocialAdSplits,
    SocialBoostedPosts,
    AdsWorthBoosting,
    AdsCampaigns,
    AdsCaps,
    PostPreview,
    PostChecks,
    PostOutcome,
    PostFigures,
    PostBoosts,

    // the Leads and Talent areas
    SearchesList,
    SetupObjectives,
    LeadDeeperLook,
    LeadDetails,
    LeadNote,
    JobsList,
    JobApplicants,
    JobCareersPage,

    // the strips of figures at the top of a page or tab (26 December 2026); financials_figures, clients_figures and
    // projects_totals above are strips too
    DashboardFigures,
    DashboardActivity,
    FinancialsBillingFigures,
    ClientFigures,
    ClientActivity,
    ReportsFigures,
    ReportsUtilizationFigures,
    ReportsMoneyFigures,
    ProjectFigures,
    PeopleFigures,
    PersonFigures,
    ProfileFigures,
    WorkloadFigures,
    HandedOutFigures,
    MyWorkFigures,
    ExpensesFigures,
    SocialFigures,
    SocialPublishingFigures,
    SocialAdFigures,
    AdsFigures,
    WebsiteFigures,
    SearchesFigures,
}

/// <summary>
/// One figure of a strip of figures, by what it means rather than its label (26 December 2026): the same name on every
/// page that shows it, so "the profit" is <c>profit</c> on the dashboard, on Financials and on a client. Which strips
/// have which is on each strip's row (<see cref="ProtonSpotSpec.Figures"/>).
/// </summary>
public enum ProtonSpotFigure
{
    // money
    Revenue,
    ExpectedRevenue,
    Cost,
    Labour,
    Expenses,
    InternalCost,
    Profit,
    Margin,
    Outstanding,
    ProjectValue,
    Invoiced,
    Collected,
    Uninvoiced,
    Overdue,
    // work
    ActiveProjects,
    Projects,
    Clients,
    People,
    Hours,
    ExpectedHours,
    Overtime,
    Utilization,
    Entries,
    LoggingThisWeek,
    // the workload's four levels
    Overloaded,
    Busy,
    Steady,
    HasRoom,
    // social media and its ads
    Followers,
    Reach,
    Views,
    Interactions,
    InteractionRate,
    Posts,
    Spend,
    Messages,
    Leads,
    // the website
    Visitors,
    Sessions,
    PageViews,
    ContactRequests,
    EngagementRate,
}

/// <summary>
/// Where a spot is and what it needs: a page of <see cref="ProtonTargets.Pages"/> (optionally one of its tabs) or the
/// page of a kind of record (a project on one of its tabs, a client, a campaign).
/// </summary>
/// <param name="Label">What it is called when shown ("the list of clients"): said back to the user, and by the app when it can't find it.</param>
/// <param name="Words">The model's gloss, at most about 10 words: what it is and the words people use for it.</param>
/// <param name="Permission">The permission the part shows only with, beyond its page's or tab's own; null when everyone who opens the page sees it.</param>
public sealed record ProtonSpotSpec(string Label, string Words, string? Permission = null)
{
    /// <summary>The page it is on (open_page); null when it is on a record's page.</summary>
    public ProtonPage? Page { get; init; }

    /// <summary>With <see cref="Page"/>: the tab it is on, which the page opens on with it.</summary>
    public ProtonPageTab? Tab { get; init; }

    /// <summary>The kind of record whose page it is on (open_record).</summary>
    public ProtonRefType? Record { get; init; }

    /// <summary>On an Execution site's financials tab: the part it is in, which the site opens on with it.</summary>
    public ProtonProjectPart? Part { get; init; }

    /// <summary>On a project's page: the tab it is on, which the project opens on with it.</summary>
    public ProtonProjectSection? Section { get; init; }

    /// <summary>The one business it is in, if only one (a site's part is Execution's).</summary>
    public string? OnlyIn { get; init; }

    /// <summary>It is a list of these records: one of its rows can be pointed at (row_id), or opened when it isn't loaded.</summary>
    public ProtonRefType? Rows { get; init; }

    /// <summary>It is a strip of figures: the ones that can be pointed at by name (figure); empty for any other part.</summary>
    public IReadOnlyList<ProtonSpotFigure> Figures { get; init; } = [];
}

/// <summary>
/// Every spot Proton can scroll to, and the checks open_page, open_record and show_spot make before naming one: the
/// spot must be on the page asked for (a wrong one is refused with that page's list), in the business it lives in, and
/// shown to this user. The page itself is checked by its own tool, as before.
/// </summary>
public static class ProtonSpots
{
    private const string Design = DomainCodes.Design;
    private const string Execution = DomainCodes.Execution;
    private const string Money = PermissionCodes.FinancialView;
    private const string AllWork = PermissionCodes.WorkEntryViewAll;

    public static readonly IReadOnlyDictionary<ProtonSpot, ProtonSpotSpec> All = new Dictionary<ProtonSpot, ProtonSpotSpec>
    {
        // the clients page: the counts, two charts, then the list
        [ProtonSpot.ClientsFigures] = new("the client figures", "the counts at the top: clients, revenue, outstanding")
        {
            Page = ProtonPage.Clients, Figures = [ProtonSpotFigure.Clients, ProtonSpotFigure.Revenue, ProtonSpotFigure.Profit, ProtonSpotFigure.Outstanding],
        },
        [ProtonSpot.ClientsCharts] = new("the client charts", "client growth and revenue by client") { Page = ProtonPage.Clients },
        [ProtonSpot.ClientsList] = new("the list of clients", "the clients table, all clients") { Page = ProtonPage.Clients, Rows = ProtonRefType.Client },

        // the projects page: the money totals, then the list
        [ProtonSpot.ProjectsTotals] = new("the projects' money totals", "revenue, cost and profit of all projects", Money)
        {
            Page = ProtonPage.Projects, Figures = [ProtonSpotFigure.Revenue, ProtonSpotFigure.Cost, ProtonSpotFigure.Profit, ProtonSpotFigure.InternalCost],
        },
        [ProtonSpot.ProjectsList] = new("the list of projects", "the projects table, all projects") { Page = ProtonPage.Projects, Rows = ProtonRefType.Project },

        // a project's tabs
        [ProtonSpot.ProjectProfit] = Project("the profit", "profit, margin, where the cost sits", ProtonProjectSection.Financials, Design),
        [ProtonSpot.ProjectDepartments] = Project("the departments", "each department's share, hours against plan", ProtonProjectSection.Financials, Design),
        [ProtonSpot.ProjectBudget] = Project("the budget", "the cost budget and its lines", ProtonProjectSection.Financials, Design),
        [ProtonSpot.ProjectBreakdown] = Project("the cost breakdown", "labour and expenses, the cost summary", ProtonProjectSection.Financials, Design),
        [ProtonSpot.ProjectInvoices] = Project("the invoices", "the project's invoices, what is owed", ProtonProjectSection.Payments, Design) with { Rows = ProtonRefType.Invoice },
        [ProtonSpot.ProjectPaymentsReceived] = Project("the payments received", "the client's payments recorded", ProtonProjectSection.Payments, Design) with { Rows = ProtonRefType.Payment },
        [ProtonSpot.ProjectVos] = Project("the variation orders", "the project's VOs", ProtonProjectSection.Vos, Design) with { Rows = ProtonRefType.DesignVo },
        [ProtonSpot.ProjectInsightDepartments] = Project("the departments' profitability", "profit by department", ProtonProjectSection.Insights, Design),
        [ProtonSpot.ProjectWhatIf] = Project("the what-if simulator", "what-if scenarios, simulations", ProtonProjectSection.Insights),
        [ProtonSpot.ProjectRecentWork] = Project("the recent work", "the latest work entries on it", ProtonProjectSection.Overview, Design),
        [ProtonSpot.ProjectWorkCharts] = Project("the work charts", "hours per week, who contributed", ProtonProjectSection.Analytics, Design),
        [ProtonSpot.ProjectCostCharts] = Project("the cost charts", "cost over time and its make-up", ProtonProjectSection.Analytics, Design) with { Permission = Money },
        [ProtonSpot.ProjectContributors] = Project("the contributors", "who worked on it, their hours", ProtonProjectSection.Contributors, Design) with { Rows = ProtonRefType.Person },
        [ProtonSpot.ProjectRequirements] = Project("the requirements", "the project's requirements, open and done", ProtonProjectSection.Requirements) with { Rows = ProtonRefType.Requirement },
        [ProtonSpot.ProjectTimelineCalendar] = Project("the timeline calendar", "its history day by day", ProtonProjectSection.Timeline, Design),
        [ProtonSpot.ProjectMeetings] = Project("the meetings", "the project's meetings", ProtonProjectSection.Meetings) with { Rows = ProtonRefType.Meeting },

        // an Execution site's financials parts
        [ProtonSpot.SiteMoney] = Site("the site's money", "received against spent, profit so far", ProtonProjectPart.Overview) with { Permission = Money },
        [ProtonSpot.SiteBudget] = Site("the site's budget", "the cost budget and its lines", ProtonProjectPart.Overview) with { Permission = Money },
        [ProtonSpot.SiteInvoices] = Site("the site's invoices", "invoices, what the client owes", ProtonProjectPart.Payments) with { Rows = ProtonRefType.Invoice },
        [ProtonSpot.SitePaymentsReceived] = Site("the payments received", "the client's payments recorded", ProtonProjectPart.Payments) with { Rows = ProtonRefType.Payment },
        [ProtonSpot.SiteSpending] = Site("the site's spending", "spending by category and payee", ProtonProjectPart.Accounts),
        [ProtonSpot.SiteAccountLabels] = Site("the rest by account label", "what is left under each account label", ProtonProjectPart.Accounts),
        [ProtonSpot.SiteBoqProgress] = Site("the progress by value", "work done by BOQ value", ProtonProjectPart.Boqs),
        [ProtonSpot.SiteSupervisionTaken] = Site("the supervision taken", "the supervision fee withdrawn, each time", ProtonProjectPart.Supervision),
        [ProtonSpot.SiteLabourWeeks] = Site("the weekly ground labour", "labour weeks, workers paid", ProtonProjectPart.Labour),
        [ProtonSpot.SiteStaff] = Site("the site staff", "who is on the site", ProtonProjectPart.Staff) with { Rows = ProtonRefType.Person },
        [ProtonSpot.SiteDailyLogs] = Site("the site's daily logs", "staff logs, photos, voice notes", ProtonProjectPart.Staff),

        // the Financials page: its figures above every tab, then each tab's parts
        [ProtonSpot.FinancialsFigures] = new("the money figures", "revenue, cost, profit, margin at the top")
        {
            Page = ProtonPage.Financials,
            Figures = [ProtonSpotFigure.Revenue, ProtonSpotFigure.Labour, ProtonSpotFigure.Expenses, ProtonSpotFigure.Profit, ProtonSpotFigure.Margin],
        },
        [ProtonSpot.FinancialsTrend] = Tab(ProtonPage.Financials, ProtonPageTab.Overview, "revenue against cost", "monthly revenue and cost, net profit"),
        [ProtonSpot.FinancialsProjectProfit] = Tab(ProtonPage.Financials, ProtonPageTab.Overview, "profit by project", "profit by client project, internal investment"),
        [ProtonSpot.FinancialsCostComposition] = Tab(ProtonPage.Financials, ProtonPageTab.Overview, "what the cost is made of", "cost composition"),
        [ProtonSpot.FinancialsProjectsTable] = Tab(ProtonPage.Financials, ProtonPageTab.Projects, "the projects' money", "each project's revenue, cost, profit") with { Rows = ProtonRefType.Project },
        [ProtonSpot.FinancialsClientsLedger] = Tab(ProtonPage.Financials, ProtonPageTab.Clients, "the clients ledger", "each client's revenue and balance") with { Rows = ProtonRefType.Client },
        [ProtonSpot.FinancialsBillingTrend] = Tab(ProtonPage.Financials, ProtonPageTab.Billing, "invoiced against collected", "billing over time, age of debts"),
        [ProtonSpot.FinancialsWhoOwes] = Tab(ProtonPage.Financials, ProtonPageTab.Billing, "who owes us", "outstanding by client, how clients pay"),
        [ProtonSpot.FinancialsInvoices] = Tab(ProtonPage.Financials, ProtonPageTab.Billing, "the invoice register", "all invoices, overdue ones") with { Rows = ProtonRefType.Invoice },
        [ProtonSpot.FinancialsPayments] = Tab(ProtonPage.Financials, ProtonPageTab.Billing, "the latest payments", "payments received") with { Rows = ProtonRefType.Payment },
        [ProtonSpot.FinancialsCostCharts] = Tab(ProtonPage.Financials, ProtonPageTab.Costs, "the cost charts", "labour or site cost, expenses by category"),
        [ProtonSpot.FinancialsBiggestCosts] = Tab(ProtonPage.Financials, ProtonPageTab.Costs, "the biggest expenses", "largest costs"),
        [ProtonSpot.FinancialsRisks] = Tab(ProtonPage.Financials, ProtonPageTab.Insights, "the projects at risk", "financial risks by project") with { Rows = ProtonRefType.Project },
        [ProtonSpot.FinancialsSpending] = Tab(ProtonPage.Financials, ProtonPageTab.Insights, "the spending trend", "spending over 3, 6 or 12 months"),
        [ProtonSpot.FinancialsUnusualSpending] = Tab(ProtonPage.Financials, ProtonPageTab.Insights, "the unusual spending", "spending anomalies"),
        [ProtonSpot.FinancialsLabour] = Tab(ProtonPage.Financials, ProtonPageTab.Insights, "the labour cost", "labour by department and project") with { OnlyIn = Design },

        // the company overview's cards
        [ProtonSpot.CompanyKeeps] = new("what the company keeps", "net profit after salaries and overhead") { Page = ProtonPage.CompanyOverview },
        [ProtonSpot.CompanyAcross] = new("across the businesses", "totals across Design and Execution") { Page = ProtonPage.CompanyOverview },
        [ProtonSpot.CompanyDesign] = new("the Design business", "Design's revenue, cost, profit") { Page = ProtonPage.CompanyOverview },
        [ProtonSpot.CompanyExecution] = new("the Execution business", "Execution's revenue, cost, profit") { Page = ProtonPage.CompanyOverview },

        // Social media: the posts, the campaigns, one campaign
        [ProtonSpot.PostsList] = new("the posts", "all posts, drafts, waiting for approval") { Page = ProtonPage.SocialPosts, Rows = ProtonRefType.SocialPost },
        [ProtonSpot.CampaignsList] = new("the campaigns", "all campaigns") { Page = ProtonPage.SocialCampaigns, Rows = ProtonRefType.SocialCampaign },
        [ProtonSpot.CampaignBrief] = new("the brief", "the campaign's brief, its aim") { Record = ProtonRefType.SocialCampaign },
        [ProtonSpot.CampaignPosts] = new("the campaign's posts", "the posts of this campaign") { Record = ProtonRefType.SocialCampaign, Rows = ProtonRefType.SocialPost },

        // the dashboard's cards (Design has them all, Execution the status and money ones)
        [ProtonSpot.DashboardHours] = new("the hours per week", "weekly hours logged chart") { Page = ProtonPage.Dashboard, OnlyIn = Design },
        [ProtonSpot.DashboardNeedsAttention] = new("needs attention", "follow-ups, alerts, upcoming deadlines") { Page = ProtonPage.Dashboard, OnlyIn = Design },
        [ProtonSpot.DashboardTimeByProject] = new("where the time went", "hours by project") { Page = ProtonPage.Dashboard, OnlyIn = Design },
        [ProtonSpot.DashboardProjectsByStatus] = new("projects by status", "active, on hold, completed") { Page = ProtonPage.Dashboard },
        [ProtonSpot.DashboardRevenueCost] = new("revenue against cost", "revenue and cost by month", Money) { Page = ProtonPage.Dashboard },
        [ProtonSpot.DashboardProfitByProject] = new("profit by project", "project margins", Money) { Page = ProtonPage.Dashboard },
        [ProtonSpot.DashboardInvoicedCollected] = new("invoiced against collected", "billing chart", Money) { Page = ProtonPage.Dashboard },
        [ProtonSpot.DashboardMoneyOwed] = new("the money owed", "outstanding balances, unpaid invoices", Money) { Page = ProtonPage.Dashboard },
        [ProtonSpot.DashboardTopClients] = new("the top clients", "biggest clients by revenue", Money) { Page = ProtonPage.Dashboard },

        // a client's page
        [ProtonSpot.ClientProfit] = new("the profit from this client", "profit, cost make-up", Money) { Record = ProtonRefType.Client },
        [ProtonSpot.ClientBilling] = new("the client's invoices and payments", "billing, outstanding", Money) { Record = ProtonRefType.Client },
        [ProtonSpot.ClientProjects] = new("the client's projects", "what we did for them") { Record = ProtonRefType.Client, Rows = ProtonRefType.Project },
        [ProtonSpot.ClientWorkPerMonth] = new("the work per month", "hours per month for them") { Record = ProtonRefType.Client },
        [ProtonSpot.ClientPeople] = new("who worked for them", "hours per person") { Record = ProtonRefType.Client },

        // the people page, a person's page, an employee's own profile
        [ProtonSpot.PeopleCharts] = new("the workload charts", "workload, department activity", AllWork) { Page = ProtonPage.People },
        [ProtonSpot.PeopleList] = new("the list of employees", "the people table, the team") { Page = ProtonPage.People, Rows = ProtonRefType.Person },
        [ProtonSpot.PersonOvertime] = Person("their overtime", "off-hours work", Design, AllWork),
        [ProtonSpot.PersonHoursBalance] = Person("their hours balance", "hours owed month by month", Design, PermissionCodes.SalaryView),
        [ProtonSpot.PersonCost] = Person("their cost to the company", "labour cost by project", Design, Money),
        [ProtonSpot.PersonActivity] = Person("their activity", "days worked in the last year", Design, AllWork),
        [ProtonSpot.PersonHoursCharts] = Person("their hours charts", "hours per week, project split", Design, AllWork),
        [ProtonSpot.PersonRecentWork] = Person("their recent work", "latest work entries", Design, AllWork) with { Rows = ProtonRefType.WorkEntry },
        [ProtonSpot.PersonProjects] = Person("their projects", "projects they worked on", Design, AllWork) with { Rows = ProtonRefType.Project },
        [ProtonSpot.PersonSiteActivity] = Person("their recent activity", "expenses and labour they recorded", Execution),
        [ProtonSpot.PersonSiteProjects] = Person("their sites", "sites they work on", Execution) with { Rows = ProtonRefType.Project },
        [ProtonSpot.PersonDailyLogs] = Person("their daily logs", "logs they wrote", Execution, PermissionCodes.SiteLogViewAll),
        [ProtonSpot.ProfileHoursBalance] = new("your hours balance", "hours owed month by month") { Page = ProtonPage.MyProfile, OnlyIn = Design },
        [ProtonSpot.ProfileActivity] = new("your activity", "days worked in the last year") { Page = ProtonPage.MyProfile, OnlyIn = Design },
        [ProtonSpot.ProfileCharts] = new("your hours charts", "hours per week, project split") { Page = ProtonPage.MyProfile, OnlyIn = Design },
        [ProtonSpot.ProfileRecentWork] = new("your recent work", "your latest work entries") { Page = ProtonPage.MyProfile, OnlyIn = Design, Rows = ProtonRefType.WorkEntry },
        [ProtonSpot.ProfileProjects] = new("your projects", "projects you worked on") { Page = ProtonPage.MyProfile, OnlyIn = Design },

        // meetings, activity, reports
        [ProtonSpot.MeetingsUpcoming] = new("the upcoming meetings", "next meetings") { Page = ProtonPage.Meetings },
        [ProtonSpot.MeetingsEarlier] = new("the earlier meetings", "past meetings") { Page = ProtonPage.Meetings },
        [ProtonSpot.ActivityFeed] = new("the activity feed", "what happened, recent events") { Page = ProtonPage.Activity },
        [ProtonSpot.ActivityToday] = new("today at a glance", "today's hours", AllWork) { Page = ProtonPage.Activity },
        [ProtonSpot.ActivityOnline] = new("who is online", "people online now", AllWork) { Page = ProtonPage.Activity },
        [ProtonSpot.ReportsHoursPerWeek] = Tab(ProtonPage.Reports, ProtonPageTab.Overview, "the hours per week", "weekly hours, quarter compared"),
        [ProtonSpot.ReportsBreakdown] = Tab(ProtonPage.Reports, ProtonPageTab.Overview, "the hours breakdown", "hours by project, client, employee"),
        [ProtonSpot.ReportsCompleted] = Tab(ProtonPage.Reports, ProtonPageTab.Overview, "the completed projects", "projects completed in the period"),
        [ProtonSpot.ReportsUtilizationDepartments] = Tab(ProtonPage.Reports, ProtonPageTab.Utilization, "utilization by department", "departments' logged against expected"),
        [ProtonSpot.ReportsUtilizationPeople] = Tab(ProtonPage.Reports, ProtonPageTab.Utilization, "utilization by person", "each person's logged against expected") with { Rows = ProtonRefType.Person },
        [ProtonSpot.ReportsMoneyCharts] = Tab(ProtonPage.Reports, ProtonPageTab.Money, "the money charts", "revenue against cost, cost make-up"),
        [ProtonSpot.ReportsProfitAndLabour] = Tab(ProtonPage.Reports, ProtonPageTab.Money, "profit and labour", "profit by project, labour by employee"),

        // workload, handed-out work, an employee's own work
        [ProtonSpot.WorkloadPeople] = new("everyone's workload", "each person's load") { Page = ProtonPage.Workload, Rows = ProtonRefType.Person },
        [ProtonSpot.HandedOutLate] = new("the late requirements", "overdue handed-out work") { Page = ProtonPage.HandedOut },
        [ProtonSpot.HandedOutDueSoon] = new("the requirements due soon", "deadlines coming up") { Page = ProtonPage.HandedOut },
        [ProtonSpot.HandedOutOpen] = new("the open requirements", "handed out, not done") { Page = ProtonPage.HandedOut },
        [ProtonSpot.HandedOutDone] = new("the done requirements", "recently finished") { Page = ProtonPage.HandedOut },
        [ProtonSpot.MyWorkActivity] = new("your activity", "six months of days worked") { Page = ProtonPage.MyWork },
        [ProtonSpot.MyWorkEntries] = new("your entries", "your logged work by day") { Page = ProtonPage.MyWork, Rows = ProtonRefType.WorkEntry },
        [ProtonSpot.LogHoursShortDays] = new("your missing hours", "short days, hours owed or made up") { Page = ProtonPage.LogHours },
        [ProtonSpot.LogHoursRequirements] = new("your requirements", "assigned work, your deadlines", PermissionCodes.RequirementView) { Page = ProtonPage.LogHours, Rows = ProtonRefType.Requirement },

        // Execution: the pocket money, a site staff member's daily log
        [ProtonSpot.PocketContributions] = Tab(ProtonPage.Pocket, ProtonPageTab.Overview, "the contributions", "money moved into the pocket"),
        [ProtonSpot.PocketRequests] = Tab(ProtonPage.Pocket, ProtonPageTab.Overview, "the requests waiting", "sites asking the pocket for money"),
        [ProtonSpot.DailyLogLogs] = new("your logs", "the daily logs you wrote") { Page = ProtonPage.DailyLog },

        // the company area
        [ProtonSpot.ExpensesCharts] = new("the expense charts", "profit and expenses per month, make-up") { Page = ProtonPage.CompanyExpenses },
        [ProtonSpot.ExpensesRecurring] = new("the recurring expenses", "monthly running costs, subscriptions") { Page = ProtonPage.CompanyExpenses, Rows = ProtonRefType.CompanyExpense },
        [ProtonSpot.ExpensesOneOff] = new("the one-off expenses", "single payments this month") { Page = ProtonPage.CompanyExpenses, Rows = ProtonRefType.CompanyOneOffExpense },
        [ProtonSpot.SalariesEmployees] = Tab(ProtonPage.Salaries, ProtonPageTab.Monthly, "the employees' pay", "the month's pay table"),
        [ProtonSpot.SalariesAdvancesWaiting] = Tab(ProtonPage.Salaries, ProtonPageTab.Advances, "the advances waiting", "advance requests to decide") with { Permission = PermissionCodes.SalaryAdvanceManage },
        [ProtonSpot.SalariesAdvancesRepaying] = Tab(ProtonPage.Salaries, ProtonPageTab.Advances, "the advances being paid back", "open advances") with { Permission = PermissionCodes.SalaryAdvanceManage },
        [ProtonSpot.SalariesAdvancesClosed] = Tab(ProtonPage.Salaries, ProtonPageTab.Advances, "the closed advances", "past and declined advances") with { Permission = PermissionCodes.SalaryAdvanceManage },
        [ProtonSpot.ProjectPayProjects] = new("the pay by project", "who earned what on each project") { Page = ProtonPage.ProjectPay },
        [ProtonSpot.ProtonBudgetByPerson] = new("the cost by person", "Proton spend per person") { Page = ProtonPage.ProtonBudget },
        [ProtonSpot.ProtonBudgetByDay] = new("the cost by day", "Proton spend per day") { Page = ProtonPage.ProtonBudget },
        [ProtonSpot.ProtonBudgetByTool] = new("the tool usage", "tools Proton used") { Page = ProtonPage.ProtonBudget },
        [ProtonSpot.ProtonBudgetConversations] = new("the costliest conversations", "most expensive chats") { Page = ProtonPage.ProtonBudget },
        [ProtonSpot.ProtonBudgetChanges] = new("the changes Proton proposed", "cards proposed, the last 50") { Page = ProtonPage.ProtonBudget },
        [ProtonSpot.ProtonBudgetTopUp] = new("the top-up form", "add to this month's budget") { Page = ProtonPage.ProtonBudget },
        [ProtonSpot.HiggsfieldMaking] = new("the jobs being made", "pictures and videos in progress") { Page = ProtonPage.HiggsfieldBudget },
        [ProtonSpot.HiggsfieldByPerson] = new("the spend by person", "Higgsfield cost per person") { Page = ProtonPage.HiggsfieldBudget },
        [ProtonSpot.HiggsfieldPlanRuns] = new("the Plan with Proton runs", "planning runs and their cost") { Page = ProtonPage.HiggsfieldBudget },
        [ProtonSpot.HiggsfieldMonths] = new("month by month", "spend per month") { Page = ProtonPage.HiggsfieldBudget },
        [ProtonSpot.HiggsfieldCaps] = new("the caps set", "monthly caps history") { Page = ProtonPage.HiggsfieldBudget },

        // the Website area
        [ProtonSpot.WebsiteStrip] = new("the moving strip", "the home page's project strip") { Page = ProtonPage.WebsiteProjects },
        [ProtonSpot.WebsiteTraffic] = new("the traffic chart", "visits and sessions over time") { Page = ProtonPage.WebsiteAnalytics },
        [ProtonSpot.WebsiteLiveVisitors] = new("the live visitors", "visitors right now") { Page = ProtonPage.WebsiteAnalytics },
        [ProtonSpot.WebsiteSources] = new("where visitors come from", "channels, sources, campaigns") { Page = ProtonPage.WebsiteAnalytics },
        [ProtonSpot.WebsiteTopPages] = new("the top pages", "most visited pages") { Page = ProtonPage.WebsiteAnalytics },
        [ProtonSpot.WebsiteRegions] = new("the projects by region", "interest in projects by region") { Page = ProtonPage.WebsiteAnalytics },
        [ProtonSpot.WebsiteAudience] = new("the audience", "countries, devices, new and returning") { Page = ProtonPage.WebsiteAnalytics },
        [ProtonSpot.WebsiteKeyActions] = new("the key actions", "contact form, conversions") { Page = ProtonPage.WebsiteAnalytics },
        [ProtonSpot.WebsiteSocialLinks] = new("the social links", "footer links to the platforms") { Page = ProtonPage.WebsiteContact, Rows = ProtonRefType.WebsiteSocialLink },
        [ProtonSpot.WebsiteFavicon] = new("the favicon", "the site's tab icon") { Page = ProtonPage.WebsiteSite },
        [ProtonSpot.WebsitePictureCheck] = new("the picture check", "is a picture ours, its watermark", PermissionCodes.WebsiteManage) { Page = ProtonPage.WebsiteSite },

        // the Social media area: accounts, analytics, ads, one post
        [ProtonSpot.SocialPlatformData] = new("what the platforms give", "metric checks per platform", PermissionCodes.SocialAnalyticsView) { Page = ProtonPage.SocialAccounts },
        [ProtonSpot.SocialFindings] = Tab(ProtonPage.SocialAnalytics, ProtonPageTab.Overview, "what the figures say", "findings, recommendations"),
        [ProtonSpot.SocialBestAndWeakest] = Tab(ProtonPage.SocialAnalytics, ProtonPageTab.Overview, "the best and weakest post", "top and bottom post"),
        [ProtonSpot.SocialPostResults] = Tab(ProtonPage.SocialAnalytics, ProtonPageTab.Content, "the posts' results", "each post's performance"),
        [ProtonSpot.SocialDiscovery] = Tab(ProtonPage.SocialAnalytics, ProtonPageTab.Audience, "the discovery", "followers against non-followers reached"),
        [ProtonSpot.SocialConsistency] = Tab(ProtonPage.SocialAnalytics, ProtonPageTab.Publishing, "the posting consistency", "posts a week, longest gap"),
        [ProtonSpot.SocialCampaignPosts] = Tab(ProtonPage.SocialAnalytics, ProtonPageTab.Campaigns, "the opened campaign's posts", "one campaign's results"),
        [ProtonSpot.SocialOutcomes] = Tab(ProtonPage.SocialAnalytics, ProtonPageTab.Campaigns, "what the campaigns led to", "enquiries, clients from campaigns"),
        [ProtonSpot.SocialAdGoals] = Tab(ProtonPage.SocialAnalytics, ProtonPageTab.Paid, "the results by goal", "ad results per goal"),
        [ProtonSpot.SocialAdCampaigns] = Tab(ProtonPage.SocialAnalytics, ProtonPageTab.Paid, "the ad campaigns' results", "each boost's results") with { Rows = ProtonRefType.SocialAd },
        [ProtonSpot.SocialAdSplits] = Tab(ProtonPage.SocialAnalytics, ProtonPageTab.Paid, "where the ad money went", "countries, placements, audiences"),
        [ProtonSpot.SocialBoostedPosts] = Tab(ProtonPage.SocialAnalytics, ProtonPageTab.Paid, "the boosted posts", "posts that were boosted"),
        [ProtonSpot.AdsWorthBoosting] = new("the posts worth boosting", "boost suggestions") { Page = ProtonPage.SocialAds },
        [ProtonSpot.AdsCampaigns] = new("the ad campaigns", "all boosts") { Page = ProtonPage.SocialAds, Rows = ProtonRefType.SocialAd },
        [ProtonSpot.AdsCaps] = new("the spending caps", "per-boost and monthly caps") { Page = ProtonPage.SocialAds },
        [ProtonSpot.PostPreview] = new("the preview", "how the post will look") { Record = ProtonRefType.SocialPost },
        [ProtonSpot.PostChecks] = new("the checks", "problems before it can go out") { Record = ProtonRefType.SocialPost },
        [ProtonSpot.PostOutcome] = new("where it went", "publishing result per platform") { Record = ProtonRefType.SocialPost },
        [ProtonSpot.PostFigures] = new("the post's figures", "reach and engagement", PermissionCodes.SocialAnalyticsView) { Record = ProtonRefType.SocialPost },
        [ProtonSpot.PostBoosts] = new("the post's boosts", "ads for this post", PermissionCodes.SocialAdsManage) { Record = ProtonRefType.SocialPost },

        // the Leads and Talent areas
        [ProtonSpot.SearchesList] = new("all searches", "search history, deeper looks") { Page = ProtonPage.LeadSearchSearches, Rows = ProtonRefType.LeadSearchRun },
        [ProtonSpot.SetupObjectives] = new("the objectives", "what Lead Search looks for") { Page = ProtonPage.LeadSearchSetup, Rows = ProtonRefType.LeadSearchObjective },
        [ProtonSpot.LeadDeeperLook] = new("the deeper look", "further research on the lead") { Record = ProtonRefType.LeadSearchLead },
        [ProtonSpot.LeadDetails] = new("the lead's details", "who, where, status") { Record = ProtonRefType.LeadSearchLead },
        [ProtonSpot.LeadNote] = new("the note", "the note on the lead") { Record = ProtonRefType.LeadSearchLead },
        [ProtonSpot.JobsList] = new("the job openings", "open, draft and closed jobs") { Page = ProtonPage.TalentJobs, Rows = ProtonRefType.TalentJob },
        [ProtonSpot.JobApplicants] = new("the people who applied", "this job's applicants") { Record = ProtonRefType.TalentJob, Rows = ProtonRefType.TalentApplication },
        [ProtonSpot.JobCareersPage] = new("what the careers page shows", "the job's description, requirements, pay") { Record = ProtonRefType.TalentJob },

        // the strips of figures at the top: the money and the activity of the dashboard and of a client are two tabs of one card
        [ProtonSpot.DashboardFigures] = new("the money figures", "the business's revenue, cost, profit at the top", Money)
        {
            Page = ProtonPage.Dashboard,
            Figures = [ProtonSpotFigure.Revenue, ProtonSpotFigure.ExpectedRevenue, ProtonSpotFigure.Cost, ProtonSpotFigure.Profit, ProtonSpotFigure.Margin, ProtonSpotFigure.Outstanding],
        },
        [ProtonSpot.DashboardActivity] = new("the activity figures", "active projects, clients, hours logged at the top")
        {
            Page = ProtonPage.Dashboard,
            Figures = [ProtonSpotFigure.ActiveProjects, ProtonSpotFigure.Clients, ProtonSpotFigure.Hours, ProtonSpotFigure.Entries, ProtonSpotFigure.LoggingThisWeek],
        },
        [ProtonSpot.FinancialsBillingFigures] = Tab(ProtonPage.Financials, ProtonPageTab.Billing, "the billing figures", "invoiced, collected, outstanding, overdue") with
        {
            Figures = [ProtonSpotFigure.ProjectValue, ProtonSpotFigure.Invoiced, ProtonSpotFigure.Collected, ProtonSpotFigure.Outstanding, ProtonSpotFigure.Uninvoiced, ProtonSpotFigure.Overdue],
        },
        [ProtonSpot.ClientFigures] = new("the client's money figures", "revenue, cost, profit, margin at the top", Money)
        {
            Record = ProtonRefType.Client, Figures = [ProtonSpotFigure.Revenue, ProtonSpotFigure.Cost, ProtonSpotFigure.Profit, ProtonSpotFigure.Margin],
        },
        [ProtonSpot.ClientActivity] = new("the client's activity figures", "projects and hours at the top")
        {
            Record = ProtonRefType.Client, Figures = [ProtonSpotFigure.Projects, ProtonSpotFigure.Hours],
        },
        [ProtonSpot.ReportsFigures] = new("the report's figures", "hours, entries, projects, people at the top")
        {
            Page = ProtonPage.Reports, Figures = [ProtonSpotFigure.Hours, ProtonSpotFigure.Entries, ProtonSpotFigure.Projects, ProtonSpotFigure.People],
        },
        [ProtonSpot.ReportsUtilizationFigures] = Tab(ProtonPage.Reports, ProtonPageTab.Utilization, "the utilization figures", "logged, expected, overtime, utilization") with
        {
            Figures = [ProtonSpotFigure.Hours, ProtonSpotFigure.ExpectedHours, ProtonSpotFigure.Overtime, ProtonSpotFigure.Utilization],
        },
        [ProtonSpot.ReportsMoneyFigures] = Tab(ProtonPage.Reports, ProtonPageTab.Money, "the report's money figures", "labour cost, expenses, total, client profit") with
        {
            Figures = [ProtonSpotFigure.Labour, ProtonSpotFigure.Expenses, ProtonSpotFigure.Cost, ProtonSpotFigure.Profit],
        },
        [ProtonSpot.ProjectFigures] = Project("the project's work figures", "total hours, entries, contributors, pace", ProtonProjectSection.Analytics, Design) with
        {
            Figures = [ProtonSpotFigure.Hours, ProtonSpotFigure.Entries, ProtonSpotFigure.People],
        },
        [ProtonSpot.PeopleFigures] = new("the team's figures", "employees, online, hours this week") { Page = ProtonPage.People },
        [ProtonSpot.PersonFigures] = Person("their figures", "total hours, overtime, average week", Design, AllWork),
        [ProtonSpot.ProfileFigures] = new("your figures", "your total hours, overtime, average week") { Page = ProtonPage.MyProfile, OnlyIn = Design },
        [ProtonSpot.WorkloadFigures] = new("the workload figures", "how many are overloaded, busy, steady, free")
        {
            Page = ProtonPage.Workload, Figures = [ProtonSpotFigure.Overloaded, ProtonSpotFigure.Busy, ProtonSpotFigure.Steady, ProtonSpotFigure.HasRoom],
        },
        [ProtonSpot.HandedOutFigures] = new("the counts at the top", "handed-out work: late, due soon, open, done") { Page = ProtonPage.HandedOut },
        [ProtonSpot.MyWorkFigures] = new("your work's figures", "your hours this week, month, quarter") { Page = ProtonPage.MyWork },
        [ProtonSpot.ExpensesFigures] = new("the expenses' figures", "company expenses a month and a year") { Page = ProtonPage.CompanyExpenses },
        [ProtonSpot.SocialFigures] = Tab(ProtonPage.SocialAnalytics, ProtonPageTab.Overview, "the accounts' figures", "followers, reach, views, interactions, posts") with
        {
            Figures = [ProtonSpotFigure.Followers, ProtonSpotFigure.Reach, ProtonSpotFigure.Views, ProtonSpotFigure.Interactions, ProtonSpotFigure.InteractionRate, ProtonSpotFigure.Posts],
        },
        [ProtonSpot.SocialPublishingFigures] = Tab(ProtonPage.SocialAnalytics, ProtonPageTab.Publishing, "the publishing figures", "posts out, posts a week, longest gap"),
        [ProtonSpot.SocialAdFigures] = Tab(ProtonPage.SocialAnalytics, ProtonPageTab.Paid, "the ads' figures", "spend, impressions, clicks"),
        [ProtonSpot.AdsFigures] = new("the ads' figures", "spend, messages, leads, reach at the top")
        {
            Page = ProtonPage.SocialAds, Figures = [ProtonSpotFigure.Spend, ProtonSpotFigure.Messages, ProtonSpotFigure.Leads, ProtonSpotFigure.Reach],
        },
        [ProtonSpot.WebsiteFigures] = new("the website's figures", "visitors, sessions, page views, contact requests")
        {
            Page = ProtonPage.WebsiteAnalytics,
            Figures = [ProtonSpotFigure.Visitors, ProtonSpotFigure.Sessions, ProtonSpotFigure.PageViews, ProtonSpotFigure.ContactRequests, ProtonSpotFigure.EngagementRate],
        },
        [ProtonSpot.SearchesFigures] = new("the searches' cost", "Lead Search spend and cap this month") { Page = ProtonPage.LeadSearchSearches },
    };

    /// <summary>A part of a project's tab; <paramref name="onlyIn"/> when only one business's projects have it.</summary>
    private static ProtonSpotSpec Project(string label, string words, ProtonProjectSection section, string? onlyIn = null)
        => new(label, words) { Record = ProtonRefType.Project, Section = section, OnlyIn = onlyIn };

    /// <summary>A part of an Execution site's financials tab, in one of its parts.</summary>
    private static ProtonSpotSpec Site(string label, string words, ProtonProjectPart part)
        => new(label, words) { Record = ProtonRefType.Project, Section = ProtonProjectSection.Financials, Part = part, OnlyIn = Execution };

    /// <summary>A part of one tab of a page.</summary>
    private static ProtonSpotSpec Tab(ProtonPage page, ProtonPageTab tab, string label, string words)
        => new(label, words) { Page = page, Tab = tab };

    /// <summary>A part of a person's page, which shows one business's work.</summary>
    private static ProtonSpotSpec Person(string label, string words, string business, string? permission = null)
        => new(label, words, permission) { Record = ProtonRefType.Person, OnlyIn = business };

    /// <summary>A spot as the model writes it: <c>clients_list</c>.</summary>
    public static string Name(ProtonSpot spot) => ProtonTargets.Name(spot);

    /// <summary>
    /// The command that opens the spot's place as open_page or open_record sends it, in the business the spot is in
    /// (Design when it is in both), on the record <paramref name="id"/> when it is on a record's page. The app's tests
    /// open every spot's place with it (the API document's x-proton-spots), so a part moved to another page or tab
    /// fails there until its row here moves with it.
    /// </summary>
    public static ProtonUiCommand Opens(ProtonSpot spot, long id)
    {
        var spec = All[spot];
        if (spec.Page is { } page)
        {
            var target = ProtonTargets.Pages[page];
            var domain = target.Company ? null : target.OnlyIn ?? spec.OnlyIn ?? Design;
            return new ProtonUiCommand(ProtonUiCommandType.OpenPage, spec.Label, Domain: domain, Page: page, Tab: spec.Tab, Spot: spot);
        }

        var type = spec.Record!.Value;
        var area = type is ProtonRefType.Project or ProtonRefType.Client or ProtonRefType.Person
            ? spec.OnlyIn ?? Design
            : ProtonTargets.Records[type].Area;
        return ProtonUiCommand.Open(new ProtonRef(type, id, spec.Label, area), spec.Section, spec.Part) with { Spot = spot };
    }

    /// <summary>The spots of a page, in the table's order.</summary>
    public static IReadOnlyList<ProtonSpot> OfPage(ProtonPage page) => All.Where(s => s.Value.Page == page).Select(s => s.Key).ToList();

    /// <summary>The spots of a kind of record's page, all its tabs' for a project.</summary>
    public static IReadOnlyList<ProtonSpot> OfRecord(ProtonRefType type) => All.Where(s => s.Value.Record == type).Select(s => s.Key).ToList();

    /// <summary>
    /// The spot on <paramref name="page"/> (named <paramref name="label"/> in a refusal), or a refusal listing the
    /// page's own spots, so the model picks one that is there.
    /// </summary>
    public static ProtonSpotSpec OnPage(ProtonSpot spot, ProtonPage page, string label)
    {
        var spec = All[spot];
        return spec.Page == page ? spec : throw Refused(label, Name(spot), OfPage(page));
    }

    /// <summary>The spot on a record's page, as <see cref="OnPage"/>; a project's spot names the tab it is on.</summary>
    public static ProtonSpotSpec OnRecord(ProtonSpot spot, ProtonRefType type, string label)
    {
        var spec = All[spot];
        return spec.Record == type ? spec : throw Refused(label, Name(spot), OfRecord(type));
    }

    /// <summary>
    /// Whether this user sees the part where it opens: its business (<paramref name="domain"/>, the page's or the
    /// record's) and its permission. A part the app hides from them is refused, never scrolled to in vain.
    /// </summary>
    public static void Check(ProtonSpotSpec spec, UserAccess access, string? domain)
    {
        if (spec.OnlyIn is { } only && domain != only)
        {
            throw new ProtonToolInputException($"{Capital(spec.Label)} is only on {only} pages.");
        }

        if (spec.Permission is { } permission && !access.Has(permission))
        {
            throw new ProtonClosed($"{Capital(spec.Label)} isn't shown to this user: their access doesn't include it. The page opens without a spot.", true).Refusal();
        }
    }

    /// <summary>
    /// The figure asked for, on a strip that has it; null when none was. Refused with the strip's own list, so the model
    /// picks one that is there, or shows the whole strip.
    /// </summary>
    public static ProtonSpotFigure? Figure(ProtonSpotSpec? spec, ProtonSpotFigure? asked)
    {
        if (asked is not { } figure)
        {
            return null;
        }

        if (spec is not { Figures.Count: > 0 })
        {
            throw new ProtonToolInputException("figure goes with a spot that is a strip of figures (its entry lists them).");
        }

        return spec.Figures.Contains(figure)
            ? figure
            : throw new ProtonToolInputException(
                $"{Capital(spec.Label)} have no {ProtonTargets.Name(figure)}: only {string.Join(", ", spec.Figures.Select(ProtonTargets.Name))}.");
    }

    /// <summary>The spots someone sees with their gloss, by page, for show_spot's description: the one place the words are given.</summary>
    public static string Glossary(Targets.ProtonReach reach)
    {
        var text = new StringBuilder();
        foreach (var place in All.Where(s => reach.Spots.Contains(s.Key)).GroupBy(s => PlaceOf(s.Value)))
        {
            text.Append($"\n{place.Key}: ");
            text.AppendJoin("; ", place.Select(s => $"{Name(s.Key)} ({string.Join("; ", [s.Value.Words, .. Where(s.Value)])})"));
            text.Append('.');
        }

        return text.ToString();
    }

    /// <summary>A page's or record's spots as their tool's description lists them: names only.</summary>
    public static string Names(IEnumerable<ProtonSpot> spots) => string.Join('/', spots.Select(Name));

    private static string PlaceOf(ProtonSpotSpec spec)
        => spec.Page is { } page ? ProtonTargets.Name(page)
            : spec.Record == ProtonRefType.Project ? "a project (open_record)"
            : $"a {ProtonTargets.Name(spec.Record!.Value)} (open_record)";

    /// <summary>What else a spot takes or needs, as its tool's description says it: its tab, its business, a row.</summary>
    private static IReadOnlyList<string> Where(ProtonSpotSpec spec)
    {
        var where = new List<string>();
        if (spec.Tab is { } tab)
        {
            where.Add($"tab {ProtonTargets.Name(tab)}");
        }

        if (spec.Section is { } section)
        {
            where.Add(spec.Part is { } part ? $"{ProtonTargets.Name(section)} tab, part {ProtonTargets.Name(part)}" : $"{ProtonTargets.Name(section)} tab");
        }

        if (spec.OnlyIn is { } only)
        {
            where.Add($"{only} only");
        }

        if (spec.Rows is not null)
        {
            where.Add("row_id");
        }

        if (spec.Figures.Count > 0)
        {
            where.Add($"figure {string.Join('/', spec.Figures.Select(ProtonTargets.Name))}");
        }

        return where;
    }

    /// <summary>A spot in a refusal's list: its name, and where it is when that isn't the page's top.</summary>
    private static string Listed(ProtonSpot spot) => Where(All[spot]) is { Count: > 0 } where ? $"{Name(spot)} ({string.Join(", ", where)})" : Name(spot);

    private static ProtonToolInputException Refused(string label, string asked, IReadOnlyList<ProtonSpot> spots)
        => new(spots.Count == 0
            ? $"{Capital(label)} has no spot {asked}: open it without one."
            : $"{Capital(label)} has no spot {asked}. Its spots: {string.Join(", ", spots.Select(Listed))}.");

    private static string Capital(string text) => text.Length == 0 ? text : $"{char.ToUpperInvariant(text[0])}{text[1..]}";
}
