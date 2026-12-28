using ID_Indetails.api.Constants;
using ID_Indetails.api.Proton.Tools;

namespace ID_Indetails.api.Proton.Agent;

/// <summary>
/// The names of the tools the model has but isn't told in full, by the part of the app they are about: it can only look
/// for what it knows exists. Made from the person's own tools, so it names nothing they may not use, and the same for
/// everyone with the same tools, so it stays in the cached prefix.
/// </summary>
public static class ProtonToolList
{
    /// <summary>A part of the app, with the controllers whose endpoints its tools stand in for (<see cref="ProtonEndpoint.Name"/>).</summary>
    /// <param name="Domain">The one business or service area it is about: left out of the list when the app doesn't show it.</param>
    private sealed record Area(string Title, string Controllers, string? Domain = null);

    private static readonly Area[] Areas =
    [
        new("Projects", "Projects ProjectDepartments ProjectTypes DesignVos Requirements ProjectFiles ProjectPortal ProjectPortalContent ProjectPortalDiscussion Boa Meetings"),
        new("Clients", "Clients"),
        new("Projects' money", "Finance FinanceInsights Invoices Payments ProjectBudgets Expenses ExpenseCategories BlockedChanges BillingSettings AccountLabels"),
        new("The whole company's money", "CompanyOverview CompanyCash Overhead"),
        new("People, hours and time off", "Employees EmployeeWork Salaries HourExcuses WorkEntries WorkInsights Reports MyWork TimeOff MeTimeOff Holidays Schedules CompanyCalendar ReopenedMonths Teams Invitations Permissions"),
        new("Execution sites", "Boqs Labour Pocket SiteExpenses SiteLogs SiteMoney SiteRecords SupervisionWithdrawals AccountFigures", DomainCodes.Execution),
        new("Company settings and activity", "Company DomainSettings Activity Dashboard"),
        new("The user's own app, chats and notifications", "Profile Devices NotificationSettings Notifications Messages BoardLayouts BugReports"),
        new("The public website", "Website WebsiteAnalytics", DomainCodes.Website),
        new("Social media", "Social SocialAds SocialAnalytics SocialAssets SocialCampaigns SocialEnquiries SocialGenerations SocialLeads SocialLinks SocialPlanRuns SocialPosts", DomainCodes.Social),
        new("New business (opportunities, Lead Search)", "Opportunities Leads LeadSearches LeadSearchSetup", DomainCodes.Leads),
        new("Hiring", "Talent", DomainCodes.Talent),
        new("Proton itself", "Proton"),
    ];

    private static readonly Dictionary<string, Area> AreaOfController = Areas
        .SelectMany(a => a.Controllers.Split(' ').Select(c => (Controller: c, Area: a)))
        .ToDictionary(c => c.Controller, c => c.Area, StringComparer.Ordinal);

    /// <summary>What a tool is for, where its name doesn't say it.</summary>
    public static readonly IReadOnlyDictionary<string, string> Hints = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["get_payment_history"] = "how a project's agreed price changed: when, by whom and why",
        ["list_design_vos"] = "variation orders, of one project or of all, the ones waiting included",
        ["get_project_work"] = "what was done lately and what is open",
        ["get_project_boa"] = "the day-by-day record with the client",
        ["read_discussion"] = "the chat with a project's client",
        ["simulate_project_financial_scenario"] = "what if, on one project",
        ["simulate_business_scenario"] = "what if, over all projects: costs or prices up or down, without a client",
        ["analyze_hours"] = "hours by project, person, client or department, over time",
        ["analyze_money"] = "money received, cost and cash profit by client, project or type, over time",
        ["compare_projects"] = "projects side by side or against similar ones: margin, price per hour or m², when done",
        ["find_unusual_hours"] = "long days, work on days off, gaps, weeks far from the average",
        ["forecast_team_capacity"] = "hours there are to log in the months ahead",
        ["detect_project_financial_risks"] = "which projects may lose money",
        ["analyze_expense_trends"] = "spending by month, and what is unusual in it",
        ["list_domain_expenses"] = "single expenses across all projects",
        ["get_budget_overview"] = "every project's budget against its cost, and where it is heading",
        ["get_money_attention"] = "what is overdue, unpaid or without a price",
        ["get_billing_overview"] = "what clients owe, by age",
        ["get_blocked_change"] = "a change refused because it would end a project's profit",
        ["read_pipeline"] = "from leads to money owed",
        ["get_opportunities"] = "the work the company is trying to win, by stage, with owners and next steps",
        ["list_exchange_rates"] = "the Lebanese pound against the dollar",
        ["list_overhead"] = "rent, software and the company's other running costs",
        ["analyze_employee_utilization"] = "hours logged against hours expected, person by person",
        ["analyze_team_workload"] = "who is overloaded, who has room",
        ["get_work_overview"] = "the studio at a glance",
        ["read_handed_out_work"] = "what the user asked others to do",
        ["list_hour_excuses"] = "hours excused in someone's month",
        ["get_permissions"] = "who may do what",
        ["get_my_permissions"] = "what the user's own access includes",
        ["list_schedules"] = "each person's working hours",
        ["get_domain_settings"] = "the rules for logging work",
        ["get_my_notification_settings"] = "their quiet hours and muted kinds",
        ["get_my_board_layout"] = "the order of a dashboard's cards",
        ["set_preference"] = "light or dark, message sounds",
        ["fill_form"] = "fills a form in for the user to save",
        ["get_site_money_timeline"] = "a site's cash week by week",
        ["get_social_outcomes"] = "the visits, messages and leads it led to",
        ["get_social_metric_checks"] = "which figures the platforms give",
    };

    /// <summary>The list, in the areas' order; the changes of each area after its lookups.</summary>
    /// <param name="hidden">The businesses this app doesn't show (<c>Proton:HiddenDomains</c>).</param>
    public static string Write(IEnumerable<IProtonTool> tools, IReadOnlyCollection<string> hidden)
    {
        var byArea = tools.OrderBy(t => t.Name, StringComparer.Ordinal).ToLookup(AreaOf);
        return string.Join("\n", Areas.Where(a => byArea.Contains(a) && !(a.Domain is { } domain && hidden.Contains(domain))).Select(area =>
        {
            var changes = byArea[area].Where(IsChange).Select(t => t.Name[ProtonToolIndex.ChangePrefix.Length..]).ToList();
            var others = byArea[area].Where(t => !IsChange(t)).Select(t => Hints.TryGetValue(t.Name, out var hint) ? $"{t.Name} ({hint})" : t.Name).ToList();
            return $"- **{area.Title}.** "
                + (others.Count > 0 ? string.Join(", ", others) + "." : "")
                + (others.Count > 0 && changes.Count > 0 ? " " : "")
                + (changes.Count > 0 ? $"Changes: {string.Join(", ", changes)}." : "");
        }));
    }

    /// <summary>The parts of the app with tools, none of which this person has.</summary>
    public static IReadOnlyList<string> WhollyClosed(IEnumerable<IProtonTool> open, IEnumerable<IProtonTool> closed)
    {
        var has = open.Select(AreaOf).ToHashSet();
        var lacks = closed.Select(AreaOf).ToHashSet();
        return Areas.Where(a => lacks.Contains(a) && !has.Contains(a)).Select(a => a.Title).ToList();
    }

    /// <summary>The business or service area a tool is about, when it is one's alone.</summary>
    public static string? DomainOf(IProtonTool tool) => tool.OnlyInDomain ?? AreaOfController.GetValueOrDefault(ControllerOf(tool))?.Domain;

    /// <summary>Where the list puts a tool; null for a controller no area names yet.</summary>
    public static string? TitleOf(IProtonTool tool) => AreaOfController.GetValueOrDefault(ControllerOf(tool))?.Title;

    private static Area AreaOf(IProtonTool tool)
        // a new controller is still listed, under the company, until it is given its area (a unit test asks for one)
        => AreaOfController.GetValueOrDefault(ControllerOf(tool)) ?? AreaOfController["Company"];

    private static string ControllerOf(IProtonTool tool) => tool.Endpoint.Name.Split('.')[0];

    private static bool IsChange(IProtonTool tool) => tool.Name.StartsWith(ProtonToolIndex.ChangePrefix, StringComparison.Ordinal);
}
