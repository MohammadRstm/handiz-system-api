using ID_Indetails.api.Enums;
using static ID_Indetails.api.Enums.PermissionSensitivity;
using P = ID_Indetails.api.Constants.PermissionCodes;

namespace ID_Indetails.api.Constants;

/// <summary>
/// The single source for which permissions exist and which role holds them. The initial
/// migration seeds <c>permissions</c> and <c>role_permissions</c> from this class.
/// Changing it changes seed data, so it needs approval like any database change.
/// </summary>
public static class PermissionCatalog
{
    /// <param name="DomainCode">
    /// Null when the permission applies in either business. Otherwise it is a default only for users of that domain, and
    /// holding it opens that domain to anyone else.
    /// </param>
    /// <param name="Sensitivity">What harm its actions could do (Proton confirms those strongly). Code only: not seeded.</param>
    public sealed record Definition(string Code, string Description, string? DomainCode = null, PermissionSensitivity Sensitivity = PermissionSensitivity.None);

    public static readonly IReadOnlyList<Definition> Definitions =
    [
        new(P.ProjectView, "View projects"),
        new(P.ProjectCreate, "Create projects"),
        new(P.ProjectEdit, "Edit project details, owner, client and revenue"),
        new(P.ProjectChangeStatus, "Put projects on hold, complete, reopen or archive them"),
        new(P.ProjectDelete, "Delete an archived project made by mistake, with everything on it"),
        new(P.ProjectPricingManage, "Set the project fee, default material markup and material client prices", DomainCodes.Execution, Sensitivity: Money),
        new(P.BoqCreate, "Write internal draft BOQs for Execution's active sites and submit them, from either business", Sensitivity: Money),
        new(P.RequirementView, "View project requirements"),
        new(P.RequirementManage, "Add, edit, assign, tick and remove requirements"),
        new(P.RequirementCompleteOwn, "Tick requirements assigned to you, and untick the ones you ticked"),
        new(P.MeetingManage, "Record and remove project meetings"),
        new(P.MeetingCreate, "Set project meetings, and move or remove the ones you set"),
        new(P.ExpenseManage, "Add and remove project expenses", Sensitivity: Money),

        new(P.WorkEntryCreate, "Log, edit and delete own work entries", DomainCodes.Design),
        new(P.WorkEntryViewOwn, "View own work entries", DomainCodes.Design),
        new(P.WorkEntryViewAll, "View everyone's work entries", DomainCodes.Design),
        new(P.WorkEntryComment, "Comment on work entries", DomainCodes.Design),

        new(P.MaterialCreate, "Record materials on a site project", DomainCodes.Execution, Sensitivity: Money),
        new(P.MaterialManage, "Edit or remove anyone's material records", DomainCodes.Execution, Sensitivity: Money),
        new(P.LabourReportCreate, "Submit weekly ground-labour reports", DomainCodes.Execution, Sensitivity: Money),
        new(P.LabourReportManage, "Edit anyone's labour reports and labour defaults", DomainCodes.Execution, Sensitivity: Money),
        new(P.SiteLogCreate, "Write the daily logs of the sites one oversees", DomainCodes.Execution),
        new(P.SiteLogViewAll, "Read every site's daily logs", DomainCodes.Execution),

        new(P.ClientView, "View clients"),
        new(P.ClientCreate, "Add clients"),
        new(P.ClientManage, "Edit, archive, restore and delete clients"),
        new(P.ProjectFilesManage, "Manage anyone's project files and start comments on them", DomainCodes.Design),
        new(P.ClientAccessManage, "Invite clients to a project's client portal and end their access", DomainCodes.Design, Sensitivity: Access),
        new(P.ClientPortalManage, "Choose which project files a client sees, and publish the client portal", DomainCodes.Design),
        new(P.BoaManage, "Keep Design projects' BOA: what the client asked for, what was issued, meetings and comments, and download it", DomainCodes.Design),

        new(P.FinancialView, "See revenue, cost, profit, margin and rates", Sensitivity: Money),
        new(P.FinancialWrite, "Set a Design project's price, its departments' shares and its variation orders", DomainCodes.Design, Sensitivity: Money),
        new(P.InvoiceCreate, "Create and edit draft invoices", Sensitivity: Money),
        new(P.InvoiceSend, "Issue and resend invoices", Sensitivity: Money),
        new(P.InvoiceVoid, "Void issued invoices", Sensitivity: Money),
        new(P.PaymentRecord, "Record client payments", Sensitivity: Money),
        new(P.PaymentVoid, "Void recorded payments", Sensitivity: Money),
        new(P.BillingSettingsManage, "Edit invoice prefix, terms and bank details", Sensitivity: Money),
        new(P.ExchangeRateManage, "Set the company-wide exchange rates used for payments", Sensitivity: Money),

        new(P.EmployeeView, "View employees and their work"),
        new(P.EmployeeManage, "Edit employee profiles, departments and status", Sensitivity: Access),
        new(P.EmployeeInvite, "Invite new people", Sensitivity: Access),
        new(P.EmployeePayManage, "Set and change employee pay", Sensitivity: Pay),
        new(P.EmployeeInviteSuperAdmin, "Invite super admins", Sensitivity: Access),
        new(P.EmployeeChangeEmail, "Change sign-in addresses", Sensitivity: Access),
        new(P.SessionManage, "End people's sessions and restore their sign-in", Sensitivity: Access),
        new(P.PermissionManage, "Grant and revoke other people's permissions", Sensitivity: Access),
        new(P.TeamManage, "Create, rename and delete departments"),

        new(P.ActivityView, "View the domain activity feed"),
        new(P.ReportView, "View domain reports"),
        new(P.DomainSettingsManage, "Edit the domain's time-tracking and notification settings", Sensitivity: CompanyRules),

        new(P.CompanyView, "View the company overview across both domains"),
        new(P.OverheadManage, "Manage company overhead", Sensitivity: Money),
        new(P.OverheadCategoryManage, "Add, rename and remove company expense categories", Sensitivity: Money),
        new(P.SalaryView, "View what each employee is owed", Sensitivity: Pay),
        new(P.CompanySettingsManage, "Edit company-wide settings", Sensitivity: CompanyRules),
        new(P.WorkingTimeManage, "Set the company working week, break and overtime multiplier", Sensitivity: Pay),
        new(P.ScheduleManage, "Set personal work schedules", Sensitivity: Pay),
        new(P.HoursExcuse, "Excuse hours and days off in the hours ledger", Sensitivity: Pay),
        new(P.TimeOffRequest, "Ask for time off", DomainCodes.Design),
        new(P.TimeOffDecide, "Approve time off, with pay or without, decline it, or take approved time off back", Sensitivity: Pay),
        new(P.SalaryAdvanceManage, "Give salary advances, decide people's requests for one, and settle what is left of them", Sensitivity: Pay),

        new(P.MessageAnnounce, "Write in Announcements, the chat everyone reads"),
        new(P.MessageManageGroups, "Create chat groups of any staff, rename them, change who is in them and delete them"),

        // the website's own: its staff hold them, and anyone given one reaches the Website area
        new(P.WebsiteView, "View the company website's content", DomainCodes.Website),
        new(P.WebsiteManage, "Edit the company website: projects, services, locations, contact details and favicon", DomainCodes.Website),
        new(P.WebsiteAnalyticsView, "See the company website's visitor statistics from Google Analytics", DomainCodes.Website),

        // social media's own: its staff view and draft, and anyone given one reaches the Social media area
        new(P.SocialView, "View the company's social media posts, library and calendar", DomainCodes.Social),
        new(P.SocialManage, "Add media to the social media library, write draft posts and send them for approval", DomainCodes.Social),
        new(P.SocialPublish, "Approve, schedule and publish social media posts, and change the social media settings", DomainCodes.Social),
        new(P.SocialAnalyticsView, "See how the company's social media posts and accounts perform", DomainCodes.Social),
        new(P.SocialAdsManage, "See the company's Facebook and Instagram ads and what they spend, boost posts, stop ads and set the spending caps", DomainCodes.Social, Sensitivity: Money),
        new(P.SocialLeadsView, "See the people who filled in the company's ad forms (leads) and mark how each was handled", DomainCodes.Social),
        new(P.SocialEnquiriesView, "See the messages sent through the website's contact form (enquiries) and mark how each was handled", DomainCodes.Social),
        // a company permission: what Higgsfield spends making media for social posts, and its monthly cap (15 Dec 2026)
        new(P.HiggsfieldBudgetManage, "See what Higgsfield spends making media for social posts, and set its monthly cap", Sensitivity: Money),

        // Lead Search's own: super admins only by default, given to anyone else by hand
        new(P.LeadSearchView, "See the leads Lead Search found, their quotes, the searches and what they cost", DomainCodes.Leads),
        new(P.LeadSearchRun, "Start lead searches and deeper looks, which spend money; edit the search profile and objectives; decide on leads",
            DomainCodes.Leads, PermissionSensitivity.Money),
        // the opportunity board: apart from lead_search:run on purpose, since that one spends money
        new(P.OpportunityView, "See the opportunity board: the work the company is trying to win, its contacts and history", DomainCodes.Leads),
        new(P.OpportunityManage, "Add, change, move, win, lose and delete opportunities", DomainCodes.Leads),
        // talent's own: its staff post job openings and review applicants, and anyone given one reaches the Talent area
        new(P.TalentView, "View the company's job openings, the people who applied and their CVs", DomainCodes.Talent),
        new(P.TalentManage, "Post and close job openings, and move applicants through hiring", DomainCodes.Talent),

        // Admins and super admins only: employees don't get Proton yet.
        new(P.ProtonUse, "Ask Proton, the company assistant, which proposes changes only for the person to confirm"),
        new(P.ProtonBudgetManage, "See Proton's costs and usage, and top up its monthly budget"),
        new(P.ProtonMemoryUse, "Have Proton keep a memory file about them: notes it takes from what they tell it, to use in later chats"),
    ];

    private static readonly string[] CompanyOnly =
    [
        P.CompanyView, P.OverheadManage, P.SalaryView, P.CompanySettingsManage,
        P.WorkingTimeManage, P.ScheduleManage, P.HoursExcuse, P.TimeOffDecide, P.SalaryAdvanceManage,
        P.EmployeeInviteSuperAdmin, P.PermissionManage, P.ExchangeRateManage,
        P.OverheadCategoryManage, P.SessionManage, P.EmployeeChangeEmail,
        P.ProtonBudgetManage, P.HiggsfieldBudgetManage,
    ];

    /// <summary>
    /// Money and hiring are the super admins' alone: admins see no revenue, cost, profit, invoices, payments, pricing,
    /// BOQs or pay, and invite no one. So is writing to everyone in Announcements, and making chat groups.
    /// </summary>
    private static readonly string[] SuperAdminOnly =
    [
        P.FinancialView, P.FinancialWrite, P.InvoiceCreate, P.InvoiceSend, P.InvoiceVoid, P.PaymentRecord, P.PaymentVoid,
        P.BillingSettingsManage, P.ExpenseManage, P.ProjectPricingManage, P.BoqCreate,
        P.EmployeeInvite, P.EmployeePayManage, P.MessageAnnounce, P.MessageManageGroups, P.ProjectDelete,
        // the BOA is the CEO's own record for the client (1 Dec 2026)
        P.BoaManage,
        // ads spend the company's money, and leads are people's details (8 Dec 2026)
        P.SocialAdsManage, P.SocialLeadsView,
        // Proton keeps a memory file for the people who run the company first (14 Dec 2026)
        P.ProtonMemoryUse,
    ];

    /// <summary>
    /// What clients are shown is the super admins' to choose and publish, or whoever they grant it to. Admins still see
    /// the client portal through client access.
    /// </summary>
    private static readonly string[] ClientPublishing = [P.ClientPortalManage];

    /// <summary>
    /// What goes out on the company's social media is the super admins' to approve, or whoever they grant it to. Social
    /// media's own staff write the drafts.
    /// </summary>
    private static readonly string[] SocialPublishing = [P.SocialPublish];

    /// <summary>
    /// Lead Search spends money on outside providers and reads the web, so it is the super admins' alone until they grant
    /// it to someone (8 Dec 2026). Not even Lead Search's own admins hold it by default. So is the opportunity board, which
    /// holds people's contact details (28 Dec 2026).
    /// </summary>
    private static readonly string[] LeadSearchAccess = [P.LeadSearchView, P.LeadSearchRun, P.OpportunityView, P.OpportunityManage];

    /// <summary>
    /// What a service's own staff (its admins) hold by default besides the service's permissions. Social media's staff
    /// ask Proton, which drafts and schedules their posts (decided 7 Dec 2026); the website's hold nothing more.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> ServiceStaffExtras =
        new Dictionary<string, IReadOnlyList<string>> { [DomainCodes.Social] = [P.ProtonUse] };

    /// <summary>
    /// Whether <paramref name="code"/>, a permission of no one domain, is among a service's staff's defaults. Admins
    /// only: a service has no employees.
    /// </summary>
    public static bool ServiceStaffHold(string roleCode, string? domain, string code)
        => roleCode == RoleCodes.Admin && domain is not null && ServiceStaffExtras.TryGetValue(domain, out var codes) && codes.Contains(code);

    /// <summary>
    /// Logging one's own hours, and asking for time off from them: employees only. Admins and super admins are paid a
    /// fixed salary and log no hours.
    /// </summary>
    public static readonly IReadOnlyList<string> OwnWork = [P.WorkEntryCreate, P.WorkEntryViewOwn, P.TimeOffRequest];

    private static readonly string[] EmployeeGrants =
    [
        P.ProjectView,
        P.RequirementView,
        P.RequirementCompleteOwn,
        P.MeetingCreate,
        P.WorkEntryCreate,
        P.WorkEntryViewOwn,
        P.TimeOffRequest,
        P.LabourReportCreate,
        P.SiteLogCreate,
        P.ProtonUse,
    ];

    /// <summary>Permission codes held by each role.</summary>
    public static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> Grants =
        new Dictionary<string, IReadOnlyList<string>>
        {
            // Everything, in both domains and at company level, except logging their own hours.
            [RoleCodes.SuperAdmin] = Definitions.Select(d => d.Code).Except(OwnWork).ToList(),
            // Their own domain's work, without its money, hiring or publishing (to clients, or on social media), and without
            // Lead Search; nothing at company level, and no hours of their own. A service's admins hold only that service's
            // permissions and what ServiceStaffExtras adds (EffectivePermissions.RoleDefaults).
            [RoleCodes.Admin] = Definitions.Select(d => d.Code)
                .Except(CompanyOnly).Except(SuperAdminOnly).Except(ClientPublishing).Except(SocialPublishing).Except(LeadSearchAccess)
                .Except(OwnWork).ToList(),
            // Their own work only; never money.
            [RoleCodes.Employee] = EmployeeGrants,
        };
}
