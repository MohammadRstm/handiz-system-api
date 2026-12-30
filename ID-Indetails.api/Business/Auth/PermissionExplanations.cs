using ID_Indetails.api.Constants;

namespace ID_Indetails.api.Business.Auth;

/// <summary>
/// What each permission lets someone do, in a sentence or two, for the permission lists people read. The catalog's
/// own description is the short name; this says what it opens and what it doesn't.
/// </summary>
public static class PermissionExplanations
{
    public static string Of(string code) => All.GetValueOrDefault(code, string.Empty);

    public static readonly IReadOnlyDictionary<string, string> All = new Dictionary<string, string>
    {
        // Projects
        [PermissionCodes.ProjectView] = "Open the business's projects: their details, timeline, meetings and, on sites, the labour weeks. Money on them needs \"See revenue, cost, profit, margin and rates\" too.",
        [PermissionCodes.ProjectCreate] = "Start new projects in the business, for a client or internal.",
        [PermissionCodes.ProjectEdit] = "Change a project's name, description, dates, owner, client and the amount the client pays.",
        [PermissionCodes.ProjectChangeStatus] = "Put a project on hold, resume it, mark it completed, reopen it or archive it.",
        [PermissionCodes.ProjectDelete] = "Delete an archived project that was made by mistake, with everything on it. A project that was invoiced, paid or had hours logged can't be deleted.",
        [PermissionCodes.ProjectPricingManage] = "On sites: write, send, agree and withdraw the client BOQs and variation orders that set the work price, see every internal draft BOQ, and set the supervision and TVA rates.",

        // Requirements and meetings
        [PermissionCodes.RequirementView] = "See the list of requirements on each project: what has to be done, by whom and by when.",
        [PermissionCodes.RequirementManage] = "Add, edit, assign and remove requirements, and tick or untick anyone's.",
        [PermissionCodes.RequirementCompleteOwn] = "Tick the requirements assigned to you when they are done, and untick the ones you ticked.",
        [PermissionCodes.MeetingCreate] = "Set meetings on projects, and move or remove the meetings you set.",
        [PermissionCodes.MeetingManage] = "Record, move and remove anyone's project meetings.",

        // Work
        [PermissionCodes.WorkEntryCreate] = "Log the hours you work on projects, and edit or delete your own entries.",
        [PermissionCodes.WorkEntryViewOwn] = "See your own work entries, totals and hours balance.",
        [PermissionCodes.WorkEntryViewAll] = "See everyone's work entries and totals, today's activity, overtime, and export timesheets.",
        [PermissionCodes.WorkEntryComment] = "Leave comments on people's work entries.",
        [PermissionCodes.ExpenseManage] = "Add and remove the expenses charged to a project, such as printing or travel.",

        // Sites
        [PermissionCodes.MaterialCreate] = "Record the site expenses of a site (materials, contractors, equipment, fees), with who was paid and what it cost.",
        [PermissionCodes.MaterialManage] = "Edit or remove site expenses, including ones other people added.",
        [PermissionCodes.LabourReportCreate] = "Submit the weekly report of ground labour on a site: who worked and for how many days.",
        [PermissionCodes.LabourReportManage] = "Edit anyone's labour reports and change the labour defaults.",
        [PermissionCodes.SiteLogCreate] = "Write the daily logs of the sites you oversee: what arrived, what was missing, what held the work up.",
        [PermissionCodes.SiteLogViewAll] = "Read every site's daily logs, by person, site and day.",
        [PermissionCodes.BoqCreate] = "Write your own internal draft BOQs for Execution's active client sites, from either business, on the BOQs page. A draft is yours alone until you submit it; then the site's pricing managers and owner see and edit it, and you're told when they change it. It is never sent to the client.",

        // Clients
        [PermissionCodes.ClientView] = "See the business's clients and their contact details.",
        [PermissionCodes.ClientCreate] = "Add new clients, with their contact details, so projects can be made for them.",
        [PermissionCodes.ClientManage] = "Edit clients' details and contacts, archive or restore them, and delete clients with no projects.",
        [PermissionCodes.ProjectFilesManage] = "On Design projects: rename, move, replace, delete and reorder anyone's project files, start the comments on a file and mark comments fixed. Without it, people add files and change only their own.",
        [PermissionCodes.ClientAccessManage] = "On Design projects: invite the client's contacts to the client portal by email, resend or cancel invitations, and end a client's access to the project. It also shows the client portal and its preview.",
        [PermissionCodes.BoaManage] = "On Design projects: keep the BOA tab, the dated record for the client of what they asked for, what the studio issued, meetings and their comments, marking what goes beyond the agreed scope, and download it as Excel or PDF.",
        [PermissionCodes.ClientPortalManage] = "On Design client projects: choose which project files the client sees, set the hero image and introduction, and publish the client portal or go back to what the client sees.",

        // Money
        [PermissionCodes.FinancialWrite] = "Set a Design project's price when it is created and correct it, divide it between the project's departments, and add its variation orders.",
        [PermissionCodes.FinancialView] = "See the money: projects' revenue, cost, profit and margin, people's cost rates, invoices and payments. Without it, these are hidden everywhere.",
        [PermissionCodes.InvoiceCreate] = "Write draft invoices for client projects and edit or discard them before they are sent.",
        [PermissionCodes.InvoiceSend] = "Issue invoices, which numbers them and starts the payment clock, send them to clients, and schedule them to go out on their own.",
        [PermissionCodes.InvoiceVoid] = "Cancel an issued invoice with a reason, while no payment is attached. Its number is kept.",
        [PermissionCodes.PaymentRecord] = "Record the money clients pay, against an invoice or on account.",
        [PermissionCodes.PaymentVoid] = "Cancel a recorded payment with a reason, for one recorded by mistake or a cheque that bounced.",
        [PermissionCodes.BillingSettingsManage] = "Set up invoicing for the business: the invoice number prefix, default payment terms and the bank details printed on invoices.",
        [PermissionCodes.ExchangeRateManage] = "Set the dollar exchange rates used to value payments in other currencies, for the whole company.",

        // People
        [PermissionCodes.EmployeeView] = "See the people in the business, their profiles and their work.",
        [PermissionCodes.EmployeeInvite] = "Invite new admins and employees to the business, and resend their invitations.",
        [PermissionCodes.EmployeeInviteSuperAdmin] = "Invite super admins, and change super admins' accounts.",
        [PermissionCodes.EmployeeChangeEmail] = "Change the address people sign in with, their own included (with their password). It ends their sessions; a super admin's also needs \"Invite super admins\".",
        [PermissionCodes.SessionManage] = "Sign someone out everywhere at once and block their sign-in until it is restored, then restore it. Never your own; a super admin's also needs \"Invite super admins\".",
        [PermissionCodes.EmployeeManage] = "Edit people's profiles, departments and positions, change their role or business, and deactivate or reactivate their accounts.",
        [PermissionCodes.EmployeePayManage] = "See and change what people are paid, from a date onwards.",
        [PermissionCodes.PermissionManage] = "Give people permissions beyond their role or take some away. Anyone but a super admin can only hand out permissions they hold.",
        [PermissionCodes.TeamManage] = "Create, rename and delete the business's departments.",

        // The business
        [PermissionCodes.ActivityView] = "See the business's activity feed: who did what, and when.",
        [PermissionCodes.ReportView] = "Open the dashboard and the reports: work by project, person and client, and upcoming deadlines.",
        [PermissionCodes.DomainSettingsManage] = "Change the business's settings: time tracking, notifications and when finished projects are archived.",

        // The company
        [PermissionCodes.CompanyView] = "See the company area: the overview and finances of both businesses together.",
        [PermissionCodes.OverheadManage] = "Manage the company's own expenses, such as rent and software.",
        [PermissionCodes.OverheadCategoryManage] = "Add, rename and remove the categories the company's expenses are sorted into. A category still in use can't be removed.",
        [PermissionCodes.SalaryView] = "See what each person is owed each month, from their pay and hours.",
        [PermissionCodes.CompanySettingsManage] = "Change the company's name, logo, address and other company-wide settings.",
        [PermissionCodes.WorkingTimeManage] = "Set the company's working week, daily break and overtime rate.",
        [PermissionCodes.ScheduleManage] = "Set people's personal work schedules, when they differ from the company's working week.",
        [PermissionCodes.HoursExcuse] = "Excuse hours or days off in people's hours balance, so they don't count as missing.",
        [PermissionCodes.TimeOffRequest] = "Ask for whole days off ahead of time, and take the request back while it waits for a decision.",
        [PermissionCodes.TimeOffDecide] = "Approve time off with pay or without, decline it, and take approved time off back until its last day. You're told when someone on time off logs hours or uses the app.",
        [PermissionCodes.SalaryAdvanceManage] = "Give people part of their pay early, approve or decline their requests for an advance, set the months it comes off their pay, and close what is left by cash or a write-off. You're told when someone asks.",

        // Messages
        [PermissionCodes.MessageAnnounce] = "Write in Announcements, the chat every active member of staff reads and is told about on their phone. Everyone else only reads it.",
        [PermissionCodes.MessageManageGroups] = "Create chat groups with a name and any active staff from any business, rename them, change their photo, add and remove people, and delete a group with its whole history. You read a group only if you are in it.",

        // The company website
        [PermissionCodes.WebsiteView] = "See the Website page: the projects, services, locations, contact details and favicon the company's public website shows. Changing them needs \"Edit the company website\".",
        [PermissionCodes.WebsiteManage] = "Change what the company's public website shows: add, edit, publish and remove projects, choose the up to 20 in the moving strip, and edit services, locations, social links, the contact email and the favicon. Everything here is public once saved.",
        [PermissionCodes.WebsiteAnalyticsView] = "See the company website's visitor statistics from Google Analytics: visitors, where they come from, the pages they read, contact requests, and who is on the website right now.",

        // Social media
        [PermissionCodes.SocialView] = "See the Social media area: the calendar of posts, each post and its status, and the media library. Writing posts needs \"Add media to the social media library, write draft posts and send them for approval\".",
        [PermissionCodes.SocialManage] = "Add pictures and videos to the social media library, write and edit draft posts, and send them for approval. Nothing reaches a platform until someone who publishes approves it.",
        [PermissionCodes.SocialAnalyticsView] = "See how the company's social media does: each account's followers and how they move, and each published post's reach, views, likes, comments, shares and saves, as Facebook and Instagram report them. It changes nothing.",
        [PermissionCodes.SocialAdsManage] = "Spend the company's money on Facebook and Instagram ads: boost a published post with a budget and an audience, pause, start again or stop an ad, and set the caps on what one boost and one month may spend. Also see every ad's spend and results. Ad spend is a company expense.",
        [PermissionCodes.SocialEnquiriesView] = "See the name, email, phone and message of everyone who wrote through the website's contact form, with the link they arrived by, and mark each as contacted, a new client or not interested.",
        [PermissionCodes.HiggsfieldBudgetManage] = "See what Higgsfield, which makes videos and pictures for social posts, spends each month: by kind, by person, by Proton and by Plan with Proton runs. Set the monthly cap that every new job is held to. Making media itself needs \"Add media to the social media library\".",
        [PermissionCodes.SocialLeadsView] = "See the name, phone, email and answers of everyone who filled in one of the company's ad forms, and mark each as contacted, a new client or not interested.",
        [PermissionCodes.SocialPublish] = "Approve drafts, schedule posts and publish them on the company's Facebook Page and Instagram account, where everyone can see them. Also check the connection to the platforms and change how long media is kept.",

        // Lead Search
        [PermissionCodes.LeadSearchView] = "See Lead Search: the leads it found on the web, each with the short quotes and page link behind it, whether it matches an existing client, the searches that ran and what each one cost. It changes nothing.",
        [PermissionCodes.LeadSearchRun] = "Start lead searches and deeper looks at a lead, which pay outside providers within the monthly cap, and cancel them. Also edit the company profile and objectives searches use, and shortlist, dismiss or note leads. Nothing is ever sent to anyone found.",
        [PermissionCodes.OpportunityView] = "See the opportunity board: every piece of work the company is trying to win, with its stage, owner, next step, history and the contact's name, email and phone. It changes nothing.",
        [PermissionCodes.OpportunityManage] = "Add opportunities, by hand or from a lead, a website enquiry or an ad lead; move them from research to won or lost; set their owner, next step and contact; write notes; and delete them. Nothing is ever sent to anyone on the board.",
        // Talent
        [PermissionCodes.TalentView] = "See the Talent area: the company's job openings, everyone who applied through the website or was added by hand, their answers and their CVs. These are people's personal details: only for those who take part in hiring. Changing anything needs \"Post and close job openings, and move applicants through hiring\".",
        [PermissionCodes.TalentManage] = "Write, open and close the job openings the website's careers page shows, move applicants from new to shortlisted, interview, offer, hired or not selected, keep notes on them, add a CV by hand, and delete an applicant and their CV for good. Telling an applicant they weren't selected emails them.",

        // Proton
        [PermissionCodes.ProtonUse] = "Ask Proton about the company and have it prepare changes. It sees only what this person could see in Hourline themselves, and changes nothing until they confirm.",
        [PermissionCodes.ProtonBudgetManage] = "See what Proton costs and who uses it, and top up its monthly budget.",
        [PermissionCodes.ProtonMemoryUse] = "Proton keeps a small memory file about this person: notes it takes by itself from what they tell it, read in their later chats. It says so each time it saves one, and they can read and delete them.",
    };
}
