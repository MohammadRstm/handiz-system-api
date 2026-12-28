namespace ID_Indetails.api.Proton.Actions;

/// <summary>How Proton handles one of the API's write endpoints (see docs/proton-stage-5-plan.md, section 2.1).</summary>
public enum ProtonCoverageKind
{
    /// <summary>A confirmed action exists for it today.</summary>
    Action,
    /// <summary>To be built as a confirmed action at <see cref="ProtonCoverageEntry.Tier"/>, in its family: Proton can't do it yet.</summary>
    Planned,
    /// <summary>Proton fills the real form; the user presses the app's own button.</summary>
    Prefill,
    /// <summary>Proton opens the place in the app and fills nothing; the user does it.</summary>
    Open,
    /// <summary>A POST that only reads (a check or a preview).</summary>
    ReadOnly,
    /// <summary>
    /// Not something the person signed in here does: someone else's sign-in or invitation, the client's side of the
    /// portal, the phone app's own device, a website visitor. There is nothing for Proton to do it as.
    /// </summary>
    Elsewhere,
    /// <summary>Proton's own controls: asking, confirming, cancelling.</summary>
    Own,
}

/// <summary>How a confirmed action is confirmed.</summary>
public enum ProtonTier
{
    /// <summary>One Confirm on a card with the exact change.</summary>
    Standard,
    /// <summary>A summary of the effect and a second step; what it acts on named to check when it can't be undone, moves money or reaches people.</summary>
    Strong,
}

/// <summary>Groups of actions switched on together, each only once approved; everything outside Core is off by default.</summary>
public enum ProtonFamily
{
    Core,
    Lifecycle,
    Deletes,
    Access,
    CompanyRules,
    PayRules,
    Money,
    Messaging,
    /// <summary>The company's public website, which anyone on the internet sees.</summary>
    Website,
    /// <summary>
    /// Social media: writing a draft, planning a campaign, sending a draft for approval, scheduling posts with a notice
    /// to the area's admins and the super admins, and having Higgsfield make media within the month's cap. Never sending
    /// a post out on the spot.
    /// </summary>
    Social,
}

/// <param name="Endpoint">"Controller.Action", as <see cref="Tools.ProtonEndpoint"/> names it.</param>
/// <param name="Tool">The action tool, for <see cref="ProtonCoverageKind.Action"/>.</param>
/// <param name="Note">The form, the place opened, what reads it, or whose action it is.</param>
/// <param name="ExternalSend">It emails someone outside Proton's reach to undo.</param>
public sealed record ProtonCoverageEntry(
    string Endpoint,
    ProtonCoverageKind Kind,
    ProtonTier? Tier = null,
    ProtonFamily? Family = null,
    string? Tool = null,
    string? Note = null,
    bool ExternalSend = false);

/// <summary>
/// Every write endpoint of the API and how Proton handles it, so "every action a user can do" is a checked list rather
/// than a hope: a test fails when an endpoint is added without an entry, when an action's tool and endpoint disagree,
/// or when an action needing a sensitive permission isn't confirmed strongly in the matching family.
/// </summary>
public static class ProtonCoverage
{
    private static ProtonCoverageEntry Action(
        string endpoint, string tool, ProtonTier tier = ProtonTier.Standard, ProtonFamily family = ProtonFamily.Core, bool externalSend = false)
        => new(endpoint, ProtonCoverageKind.Action, tier, family, tool, ExternalSend: externalSend);

    private static ProtonCoverageEntry Planned(string endpoint, ProtonTier tier, ProtonFamily family, bool externalSend = false)
        => new(endpoint, ProtonCoverageKind.Planned, tier, family, ExternalSend: externalSend);

    private static ProtonCoverageEntry Open(string endpoint, string why, bool externalSend = false)
        => new(endpoint, ProtonCoverageKind.Open, Note: why, ExternalSend: externalSend);

    private static ProtonCoverageEntry ReadOnly(string endpoint, string usedBy) => new(endpoint, ProtonCoverageKind.ReadOnly, Note: usedBy);

    private static ProtonCoverageEntry Elsewhere(string endpoint, string whose, bool externalSend = false)
        => new(endpoint, ProtonCoverageKind.Elsewhere, Note: whose, ExternalSend: externalSend);

    private static ProtonCoverageEntry Own(string endpoint) => new(endpoint, ProtonCoverageKind.Own);

    /// <summary>
    /// Whether an action may only be proposed on a turn the user typed or said or said in their own words (decision 33, and
    /// 14 December 2026 for speech): every family that sends, deletes, moves money or changes access, company rules or
    /// pay rules. A button can't start one: text in the data could have steered the option. A tool without an entry
    /// counts as one, so a new action is held back until it is classified.
    /// </summary>
    public static bool NeedsOwnWords(string tool)
        => FamilyOf(tool) is not (ProtonFamily.Core or ProtonFamily.Lifecycle);

    /// <summary>
    /// Whether an action may ever run with no card, when the user plainly asked for it and Proton judged it small
    /// (decided 14 December 2026): only the everyday changes, confirmed with one click today. Anything strong, in a
    /// gated family or emailing outside the company always waits for the user's yes. A tool without an entry is strong.
    /// </summary>
    public static bool MayRunWithoutCard(string tool)
        => FamilyOf(tool) == ProtonFamily.Core && TierOf(tool) == ProtonTier.Standard && !SendsOutside(tool);

    /// <summary>Whether a built action emails someone outside the company. Such a tool does nothing else, so it counts whole.</summary>
    public static bool SendsOutside(string tool) => Built.Any(e => e.Tool == tool && e.ExternalSend);

    /// <summary>Every built action that emails someone outside the company: their daily count is capped together.</summary>
    public static IReadOnlyList<string> SendingTools => Entries.Where(e => e.ExternalSend && e.Tool is not null).Select(e => e.Tool!).Distinct().ToList();

    /// <summary>The family a built action belongs to; null for a tool with no entry, which no switch turns on.</summary>
    public static ProtonFamily? FamilyOf(string tool) => Built.FirstOrDefault(e => e.Tool == tool)?.Family;

    /// <summary>
    /// How strongly a built action is confirmed: the strongest of its endpoints. This, not anything stored with the
    /// proposal, is what the confirmation enforces. A tool with no entry is strong.
    /// </summary>
    public static ProtonTier TierOf(string tool)
        => Built.Where(e => e.Tool == tool).Select(e => e.Tier ?? ProtonTier.Strong).DefaultIfEmpty(ProtonTier.Strong).Max();

    /// <summary>
    /// Actions that carry out an endpoint another tool already stands for in <see cref="Entries"/>: a second way to the
    /// same change, at the same tier and in the same family. Each endpoint keeps its one entry there.
    /// </summary>
    public static readonly IReadOnlyList<ProtonCoverageEntry> SecondWays =
    [
        // a project onto the website in one card, filled from its presentation file and its pictures
        Action("Website.CreateProject", ProposeWebsiteFromDesignTool.ToolName, T2, ProtonFamily.Website),
        // media made with no card, only inside a "Plan with Proton" run given money for it (business-rules-review S26)
        Action("SocialGenerations.Create", MakeSocialMediaTool.ToolName, T2, ProtonFamily.Social),
    ];

    private static IEnumerable<ProtonCoverageEntry> Built => Entries.Concat(SecondWays);

    private const ProtonTier T1 = ProtonTier.Standard;
    private const ProtonTier T2 = ProtonTier.Strong;

    public static readonly IReadOnlyList<ProtonCoverageEntry> Entries =
    [
        // Projects and their work
        Action("Projects.Create", "propose_create_project"),
        Action("Projects.Update", "propose_update_project"),
        Action("Projects.Hold", "propose_change_project_status"),
        Action("Projects.Resume", "propose_change_project_status"),
        Action("Projects.Complete", "propose_project_lifecycle", T2, ProtonFamily.Lifecycle),
        Action("Projects.Archive", "propose_project_lifecycle", T2, ProtonFamily.Lifecycle),
        Action("Projects.Reopen", "propose_project_lifecycle", T2, ProtonFamily.Lifecycle),
        Action("Projects.UpdatePayment", "propose_project_money", T2, ProtonFamily.Money),
        Action("Projects.UpdateBilling", "propose_project_billing", T2, ProtonFamily.Money),
        Action("Projects.UpdateStaff", "propose_site_staff", T1, ProtonFamily.Core),
        Action("Projects.SetProgress", "propose_project_progress"),
        Open("Projects.SwapColor", "it changes another project's colour too: Proton opens the colour picker, where the swap is shown"),
        Open("Projects.SetPhoto", "it needs a file from the person's own device, which Proton doesn't have: it opens the place to upload it"),
        Open("Projects.RemovePhoto", "the photo is chosen and taken off in the same place on the project's page: it opens it"),
        Action("ProjectDepartments.Set", "propose_project_departments", T1, ProtonFamily.Core),
        Action("ProjectDepartments.SetShares", "propose_department_shares", T2, ProtonFamily.Money),
        // a money change, proposed on a card like the others once built; until then Proton opens the budget window
        Action("ProjectBudgets.Set", "propose_project_budget", T2, ProtonFamily.Money),
        Action("DesignVos.Create", "propose_design_vo", T2, ProtonFamily.Money),
        Action("DesignVos.Confirm", "propose_design_vo", T2, ProtonFamily.Money),
        Action("DesignVos.Cancel", "propose_design_vo", T2, ProtonFamily.Money),
        Action("DesignVos.SetTva", "propose_design_vo", T2, ProtonFamily.Money),
        Action("DesignVos.Email", "propose_send_design_vo", T2, ProtonFamily.Money, externalSend: true),
        Action("SiteLogs.Create", "propose_site_log", T1, ProtonFamily.Core),
        Action("SiteLogs.Update", "propose_site_log", T1, ProtonFamily.Core),
        Action("Pocket.Contribute", "propose_pocket_contribution", T2, ProtonFamily.Money),
        Action("Pocket.Ask", "propose_pocket_request", T2, ProtonFamily.Money),
        Action("Pocket.Approve", "propose_pocket_decision", T2, ProtonFamily.Money),
        Action("Pocket.Deny", "propose_pocket_decision", T2, ProtonFamily.Money),
        Action("SupervisionWithdrawals.Create", "propose_supervision_taken", T2, ProtonFamily.Money),
        Action("SupervisionWithdrawals.Delete", "propose_supervision_taken", T2, ProtonFamily.Money),
        Action("AccountLabels.Create", "propose_account_label", T2, ProtonFamily.CompanyRules),
        Action("AccountLabels.Rename", "propose_account_label", T2, ProtonFamily.CompanyRules),
        Action("AccountLabels.Archive", "propose_account_label", T2, ProtonFamily.CompanyRules),
        Action("AccountLabels.Restore", "propose_account_label", T2, ProtonFamily.CompanyRules),
        Action("AccountLabels.Order", "propose_account_label", T2, ProtonFamily.CompanyRules),
        Action("AccountLabels.Delete", "propose_account_label", T2, ProtonFamily.CompanyRules),
        Action("ProjectTypes.Create", "propose_project_type", T2, ProtonFamily.CompanyRules),
        Action("ProjectTypes.Rename", "propose_project_type", T2, ProtonFamily.CompanyRules),
        Action("ProjectTypes.Archive", "propose_project_type", T2, ProtonFamily.CompanyRules),
        Action("ProjectTypes.Restore", "propose_project_type", T2, ProtonFamily.CompanyRules),
        Action("ProjectTypes.Order", "propose_project_type", T2, ProtonFamily.CompanyRules),
        Action("ProjectTypes.Delete", "propose_project_type", T2, ProtonFamily.CompanyRules),
        Action("Boqs.Create", "propose_boq", T2, ProtonFamily.Money),
        Action("Boqs.Save", "propose_edit_boq", T2, ProtonFamily.Money),
        Action("Boqs.CopyLines", "propose_boq", T2, ProtonFamily.Money),
        Action("Boqs.Duplicate", "propose_boq", T2, ProtonFamily.Money),
        Action("Boqs.Delete", "propose_boq", T2, ProtonFamily.Money),
        Action("Boqs.Submit", "propose_boq", T2, ProtonFamily.Money),
        Action("Boqs.WithdrawSubmission", "propose_boq", T2, ProtonFamily.Money),
        Action("Boqs.Keep", "propose_boq", T2, ProtonFamily.Money),
        Action("Boqs.Agree", "propose_boq_agreement", T2, ProtonFamily.Money),
        Action("Boqs.WithdrawAgreement", "propose_boq_agreement", T2, ProtonFamily.Money),
        Action("Boqs.RecordDelivery", "propose_boq_agreement", T2, ProtonFamily.Money),
        Action("Boqs.Email", "propose_send_boq", T2, ProtonFamily.Money, externalSend: true),
        Action("BlockedChanges.Force", "propose_blocked_change", T2, ProtonFamily.Money),
        Action("BlockedChanges.Dismiss", "propose_blocked_change", T2, ProtonFamily.Money),
        Action("Projects.UpdatePricing", "propose_site_pricing", T2, ProtonFamily.Money),
        Action("Requirements.Create", "propose_add_requirement"),
        Action("Requirements.Update", "propose_update_requirement"),
        Action("Requirements.Done", "propose_set_requirement_done"),
        Action("Requirements.Undone", "propose_set_requirement_done"),
        Action("Requirements.Delete", "propose_delete", T2, ProtonFamily.Deletes),
        Action("Meetings.Create", "propose_schedule_meeting"),
        Action("Meetings.Update", "propose_update_meeting"),
        Action("Meetings.Delete", "propose_delete", T2, ProtonFamily.Deletes),
        Action("Meetings.SaveNotes", "propose_meeting_notes"),
        Action("Meetings.CreateGeneral", "propose_create_general_meeting"),
        Action("Clients.Create", "propose_create_client"),
        Action("Clients.Update", "propose_update_client"),
        Action("Clients.Archive", "propose_set_client_archived"),
        Action("Clients.Restore", "propose_set_client_archived"),
        Action("Clients.Delete", "propose_delete", T2, ProtonFamily.Deletes),
        ReadOnly("Clients.Check", "the duplicate warning when proposing a client"),
        // own work: employees only, once they get Proton (decision 26); the delete has a restore, so it stays standard
        Action("WorkEntries.Create", "propose_log_work"),
        Action("WorkEntries.Update", "propose_update_my_work"),
        Action("WorkEntries.Delete", "propose_delete_my_work"),
        Action("WorkEntries.Restore", "propose_restore_my_work"),
        Action("WorkEntries.SetScope", "propose_set_work_entry_scope"),
        Action("WorkEntries.AddComment", "propose_comment_work_entry"),
        Action("BoardLayouts.Save", "propose_arrange_board"),
        // a person's own board layout: a preference, not a record
        Action("BoardLayouts.Delete", "propose_arrange_board"),
        // BOQ drafts: submitting, withdrawing and keeping are the author's, on the BOQs page
        Open("Projects.Delete", "it can't be undone and needs the project's name typed in the app: Proton opens the project"),
        Open("Files.Upload", "it needs a file from the person's own device, which Proton doesn't have: it opens the place to upload it"),
        Open("Files.UploadVoice", "it is a recording made on the person's own device, which Proton doesn't have: it opens the place to record it"),
        Open("Files.UploadDocument", "it needs a document from the person's own device, which Proton doesn't have: it opens Log work to attach it"),

        // Project expenses (Design) and an Execution site's costs
        Action("Expenses.Create", "propose_add_expense", T2, ProtonFamily.Money),
        Action("Expenses.Delete", "propose_delete_expense", T2, ProtonFamily.Money),
        Action("SiteExpenses.Add", "propose_add_site_expenses", T2, ProtonFamily.Money),
        Action("SiteExpenses.Update", "propose_site_expense_step", T2, ProtonFamily.Money),
        Action("SiteExpenses.Delete", "propose_site_expense_step", T2, ProtonFamily.Money),
        Action("Labour.SubmitWeek", "propose_submit_labour_week", T2, ProtonFamily.Money),
        Action("Labour.SetDefaults", "propose_labour_defaults", T2, ProtonFamily.Money),

        // Billing
        Action("Invoices.Create", "propose_create_invoice", T2, ProtonFamily.Money),
        Action("Invoices.Update", "propose_update_invoice", T2, ProtonFamily.Money),
        Action("Invoices.Discard", "propose_invoice_step", T2, ProtonFamily.Money),
        Action("Invoices.Issue", "propose_invoice_step", T2, ProtonFamily.Money),
        Action("Invoices.RecordDelivery", "propose_record_invoice_delivery", T2, ProtonFamily.Money),
        Action("Invoices.Unschedule", "propose_invoice_step", T2, ProtonFamily.Money),
        Action("Invoices.Void", "propose_invoice_step", T2, ProtonFamily.Money),
        Action("Invoices.Email", "propose_send_invoice", T2, ProtonFamily.Money, externalSend: true),
        Action("Invoices.CreatePlan", "propose_invoice_plan", T2, ProtonFamily.Money, externalSend: true),
        Action("Invoices.Schedule", "propose_send_invoice", T2, ProtonFamily.Money, externalSend: true),
        Action("Payments.Record", "propose_record_payment", T2, ProtonFamily.Money),
        Action("Payments.Apply", "propose_payment_step", T2, ProtonFamily.Money),
        Action("Payments.Void", "propose_payment_step", T2, ProtonFamily.Money),
        Action("Payments.SetLabel", "propose_payment_label", T2, ProtonFamily.Money),
        Action("Payments.EmailReceipt", "propose_send_receipt", T2, ProtonFamily.Money, externalSend: true),
        // bank fields are never shown to Proton nor stored in a proposal
        Action("BillingSettings.Save", "propose_billing_settings", T2, ProtonFamily.Money),
        Action("BillingSettings.AddExchangeRate", "propose_exchange_rate", T2, ProtonFamily.Money),

        // Company
        Action("Overhead.AddGroup", "propose_overhead", T2, ProtonFamily.Money),
        Action("Overhead.RenameGroup", "propose_overhead", T2, ProtonFamily.Money),
        Action("Overhead.RemoveGroup", "propose_overhead", T2, ProtonFamily.Money),
        Action("Overhead.Create", "propose_overhead", T2, ProtonFamily.Money),
        Action("Overhead.Update", "propose_overhead", T2, ProtonFamily.Money),
        Action("Overhead.ChangeAmount", "propose_overhead", T2, ProtonFamily.Money),
        Action("Overhead.ChangeCurrency", "propose_overhead", T2, ProtonFamily.Money),
        Action("Overhead.Cancel", "propose_overhead", T2, ProtonFamily.Money),
        Action("Overhead.Resume", "propose_overhead", T2, ProtonFamily.Money),
        Action("Overhead.CreateOneOff", "propose_overhead", T2, ProtonFamily.Money),
        Action("Overhead.UpdateOneOff", "propose_overhead", T2, ProtonFamily.Money),
        Action("Overhead.DeleteOneOff", "propose_overhead", T2, ProtonFamily.Money),
        Action("Company.UpdateSettings", "propose_company_settings", T2, ProtonFamily.CompanyRules),
        Action("DomainSettings.Save", "propose_domain_settings", T2, ProtonFamily.CompanyRules),
        Open("Company.SetLogo", "it needs a file from the person's own device, which Proton doesn't have: it opens the place to upload it"),
        Action("Company.UpdateBranding", "propose_company_branding", T2, ProtonFamily.CompanyRules),
        Open("Company.SetSignInPicture", "it needs a file from the person's own device, which Proton doesn't have: it opens the place to upload it"),
        Action("Company.RemoveSignInPicture", "propose_company_branding", T2, ProtonFamily.CompanyRules),
        Open("Company.SetBackgroundMark", "it needs a file from the person's own device, which Proton doesn't have: it opens the place to upload it"),
        Action("Company.RemoveBackgroundMark", "propose_company_branding", T2, ProtonFamily.CompanyRules),
        Action("Company.SetProtonSuggestions", "propose_company_proton", T2, ProtonFamily.CompanyRules),
        Action("Profile.SetProtonSuggestions", "propose_my_proton_suggestions", T1, ProtonFamily.Core),
        Action("Profile.SetProtonOffers", "propose_my_proton_offers", T1, ProtonFamily.Core),
        Action("Company.SetProtonFiles", "propose_company_proton", T2, ProtonFamily.CompanyRules),
        Action("Company.SetVoiceTranscripts", "propose_company_proton", T2, ProtonFamily.CompanyRules),
        Action("Company.SetContactEmail", "propose_company_contact_email", T2, ProtonFamily.CompanyRules),
        Action("Company.RemoveLogo", "propose_remove_company_logo", T2, ProtonFamily.CompanyRules),
        Action("Company.SetWorkingTime", "propose_working_time", T2, ProtonFamily.PayRules),
        Action("Schedules.Set", "propose_schedule", T2, ProtonFamily.PayRules),
        Action("HourExcuses.Add", "propose_hour_excuse", T2, ProtonFamily.PayRules),
        Action("HourExcuses.Delete", "propose_hour_excuse", T2, ProtonFamily.PayRules),
        Action("ReopenedMonths.Reopen", "propose_reopen_month", T2, ProtonFamily.CompanyRules),
        Open("Boa.Add", "the BOA is the CEO's own record for the client, typed on its tab: Proton opens the project's BOA"),
        Open("Boa.Update", "the BOA is the CEO's own record for the client, edited on its tab: Proton opens the project's BOA"),
        Open("Boa.Delete", "the BOA is the CEO's own record for the client: Proton opens the project's BOA"),
        Action("ExpenseCategories.Add", "propose_expense_category", T2, ProtonFamily.Money),
        Action("ExpenseCategories.Rename", "propose_expense_category", T2, ProtonFamily.Money),
        Action("ExpenseCategories.Order", "propose_expense_category", T2, ProtonFamily.Money),
        Action("ExpenseCategories.Remove", "propose_expense_category", T2, ProtonFamily.Money),
        Action("CompanyCash.SetOpening", "propose_company_cash", T2, ProtonFamily.Money),
        Action("CompanyCash.AddAdjustment", "propose_company_cash", T2, ProtonFamily.Money),
        Action("CompanyCash.RemoveAdjustment", "propose_company_cash", T2, ProtonFamily.Money),
        Action("ReopenedMonths.End", "propose_reopen_month", T2, ProtonFamily.CompanyRules),
        Action("Reports.Remind", "propose_logging_reminder", T2, ProtonFamily.Messaging),
        Action("Reports.RemindAll", "propose_logging_reminder", T2, ProtonFamily.Messaging),

        // Time off and holidays: asked for, decided and set through cards since 15 Dec 2026 (they stayed in the app until
        // then, the user's decision of 9 Nov 2026). Pay amounts still never reach Proton: advances stay in the app.
        Action("MeTimeOff.Ask", "propose_my_time_off", T1, ProtonFamily.Core),
        Action("MeTimeOff.Withdraw", "propose_my_time_off", T1, ProtonFamily.Core),
        Action("TimeOff.Approve", "propose_time_off_decision", T2, ProtonFamily.PayRules),
        Action("TimeOff.Decline", "propose_time_off_decision", T2, ProtonFamily.PayRules),
        Action("TimeOff.Reject", "propose_time_off_decision", T2, ProtonFamily.PayRules),
        Action("TimeOff.Change", "propose_time_off_decision", T2, ProtonFamily.PayRules),
        Action("TimeOff.RecordForStaff", "propose_time_off_decision", T2, ProtonFamily.PayRules),
        Action("Holidays.Create", "propose_holiday", T2, ProtonFamily.PayRules),
        Action("Holidays.Update", "propose_holiday", T2, ProtonFamily.PayRules),
        Action("Holidays.Delete", "propose_holiday", T2, ProtonFamily.PayRules),
        Open("MySalaryAdvances.Ask", "pay amounts never reach Proton: a salary advance is asked for on the person's profile"),
        Open("MySalaryAdvances.Withdraw", "pay amounts never reach Proton: a request for an advance is taken back on the person's profile"),
        Open("SalaryAdvances.Record", "pay amounts never reach Proton: advances are given on Company › Salaries"),
        Open("SalaryAdvances.Approve", "pay amounts never reach Proton: advances are approved on Company › Salaries"),
        Open("SalaryAdvances.Decline", "pay amounts never reach Proton: requests for an advance are declined on Company › Salaries"),
        Open("SalaryAdvances.ChangeMonths", "pay amounts never reach Proton: an advance's months are changed on Company › Salaries"),
        Open("SalaryAdvances.Cancel", "pay amounts never reach Proton: an advance is cancelled on Company › Salaries"),
        Open("SalaryAdvances.Settle", "pay amounts never reach Proton: what is left of an advance is settled on Company › Salaries"),
        ReadOnly("MyTime.OvertimePreview", "an employee's own overtime preview"),

        // People and access
        Action("Employees.Update", "propose_update_employee", T2, ProtonFamily.Access),
        Action("Employees.Deactivate", "propose_deactivate_employee", T2, ProtonFamily.Access),
        Action("Employees.Reactivate", "propose_reactivate_employee", T2, ProtonFamily.Access),
        Action("Employees.EndSessions", "propose_end_sessions", T2, ProtonFamily.Access),
        Action("Employees.RestoreSignIn", "propose_end_sessions", T2, ProtonFamily.Access),
        Open("Employees.ChangeEmail", "it takes a password or a sign-in address, which never go through a chat: Proton opens the form", externalSend: true),
        Open("Employees.ChangePay", "pay amounts never reach Proton: it opens the person's pay"),
        Open("Employees.AddSupportStaff", "a salary amount never reaches Proton: it opens Employees, where support staff are added"),
        ReadOnly("Employees.PreviewPay", "the pay form's preview of what a pay change does"),
        Action("Employees.ChangeRole", "propose_employee_access", T2, ProtonFamily.Access),
        Action("Employees.Move", "propose_employee_access", T2, ProtonFamily.Access),
        Open("Employees.SetPhoto", "it needs a file from the person's own device, which Proton doesn't have: it opens the place to upload it"),
        Action("Employees.RemovePhoto", "propose_employee_access", T2, ProtonFamily.Access),
        Action("Permissions.Update", "propose_permissions", T2, ProtonFamily.Access),
        Action("Invitations.Create", "propose_invitation", T2, ProtonFamily.Access, externalSend: true),
        Action("Invitations.Resend", "propose_invitation", T2, ProtonFamily.Access, externalSend: true),
        Elsewhere("Invitations.Validate", "the invited person's own sign-up, with their secret token: not something the person signed in here does"),
        Elsewhere("Invitations.Accept", "the invited person's own sign-up, with their secret token: not something the person signed in here does"),
        Action("Teams.Create", "propose_create_team"),
        Action("Teams.Rename", "propose_rename_team"),
        Action("Teams.Delete", "propose_delete_team", T2, ProtonFamily.Deletes),
        Action("Profile.UpdateProfile", "propose_update_my_profile"),
        Open("Profile.SetPhoto", "it needs a file from the person's own device, which Proton doesn't have: it opens the place to upload it"),
        Action("Profile.RemovePhoto", "propose_remove_my_photo", T2, ProtonFamily.Deletes),

        // Messages and notifications
        Action("Messages.SendDirect", "propose_send_message", T2, ProtonFamily.Messaging),
        Action("Messages.SendToTeam", "propose_send_message", T2, ProtonFamily.Messaging),
        Action("Messages.MarkDirectRead", "propose_mark_chat_read"),
        Action("Messages.MarkTeamRead", "propose_mark_chat_read"),
        Action("Messages.MarkAnnouncementsRead", "propose_mark_chat_read"),
        Action("Messages.SendAnnouncement", "propose_send_announcement", T2, ProtonFamily.Messaging),
        Open("Messages.Delete", "it deletes a message and its files for everyone and can't be undone: its sender does it from the message's menu, and Proton opens the chat"),
        Action("Messages.SendToGroup", "propose_send_message", T2, ProtonFamily.Messaging),
        Action("Messages.MarkGroupRead", "propose_mark_chat_read"),
        Open("Messages.CreateGroup", "who goes in a new chat group is picked from everyone on staff in its form: Proton opens the Messages page, where a super admin makes it"),
        Open("Messages.RenameGroup", "a group is renamed in its manage panel, beside who is in it: Proton opens the Messages page"),
        Open("Messages.DeleteGroup", "it deletes a group's whole history for everyone and can't be undone: a super admin does it from the group's manage panel, and Proton opens the Messages page"),
        Open("Messages.AddGroupMembers", "people are added from the group's manage panel, where everyone on staff is listed by business: Proton opens the Messages page"),
        Open("Messages.RemoveGroupMember", "it takes the chat and its history away from someone: a super admin does it from the group's manage panel, and Proton opens the Messages page"),
        Open("Messages.SetGroupPhoto", "it needs a file from the person's own device, which Proton doesn't have: it opens the Messages page, where the group's photo is changed"),
        Open("Messages.RemoveGroupPhoto", "the photo is chosen and taken off in the same place, the group's manage panel: Proton opens the Messages page"),
        Open("Messages.LeaveGroup", "leaving takes the group and its history away from the person: they do it from the chat's menu, and Proton opens the Messages page"),
        Action("Notifications.MarkRead", "propose_mark_notifications_read"),
        Action("Notifications.MarkAllRead", "propose_mark_notifications_read"),
        Action("BugReports.Report", "propose_report_bug", T2, ProtonFamily.Messaging, externalSend: true),

        // Sign-in and setup: passwords and sign-in addresses are typed on their own forms, never in a chat
        Elsewhere("Auth.Login", "signing in happens before there is a session for Proton to run in"),
        Open("Auth.Logout", "signing out ends the session Proton runs in: it is the menu's Sign out"),
        Elsewhere("Auth.Refresh", "the browser rotating its own sign-in cookie: not something the person signed in here does"),
        Elsewhere("Auth.ForgotPassword", "an account recovery, started from the sign-in page when signed out"),
        Elsewhere("Auth.ResetPassword", "takes the emailed secret token and a new password, on the sign-in pages"),
        Open("Auth.ChangePassword", "it takes a password or a sign-in address, which never go through a chat: Proton opens the form"),
        Open("Auth.ChangeEmail", "it takes a password or a sign-in address, which never go through a chat: Proton opens the form"),
        Elsewhere("Setup.CreateSuperAdmin", "the first super admin, made with the setup key before anyone can sign in"),
        Elsewhere("DevSignIn.SignIn", "the development sign-in, from the sign-in page before there is a session (Development only)"),
        Elsewhere("DevSignIn.PortalSignIn", "the development sign-in to the client portal, from the sign-in page (Development only)"),
        Elsewhere("Demo.Access", "the demo server's access code, typed on its access page before there is a session (demo server only)"),
        Elsewhere("Demo.Reset", "the demo server's Reset demo button, on its sign-in page (demo server only)"),
        // the phone app: its sign-in, its device for pushes, and the person's push settings
        Elsewhere("MobileAuth.Login", "the phone app's own sign-in"),
        Elsewhere("MobileAuth.Refresh", "the phone app rotating its own sign-in token"),
        Elsewhere("MobileAuth.Logout", "the phone app ending its own session"),
        Open("MobileAuth.ChangePassword", "it takes a password or a sign-in address, which never go through a chat: Proton opens the form"),
        Elsewhere("Devices.Register", "the phone app registering itself for pushes"),
        Elsewhere("Devices.DeleteCurrent", "the phone app stopping its own pushes"),
        Elsewhere("WebPush.Register", "the browser registering itself for pushes, from the notification settings' switch"),
        Elsewhere("WebPush.Delete", "the browser stopping its own pushes, from the same switch"),
        Action("Devices.Delete", "propose_remove_device", T2, ProtonFamily.Access),
        Action("NotificationSettings.Save", "propose_notification_settings", T1, ProtonFamily.Core),
        // the client portal: who outside the company may see a project, and the clients' own side
        Action("ProjectPortal.Invite", "propose_portal_invitation", T2, ProtonFamily.Access, externalSend: true),
        Action("ProjectPortal.Resend", "propose_portal_invitation", T2, ProtonFamily.Access, externalSend: true),
        Action("ProjectPortal.RevokeInvitation", "propose_portal_end_access", T2, ProtonFamily.Access),
        Action("ProjectPortal.RevokeAccess", "propose_portal_end_access", T2, ProtonFamily.Access),
        Elsewhere("PortalAuth.Login", "a client's own sign-in to the portal"),
        Elsewhere("PortalAuth.Refresh", "a client's browser rotating its sign-in cookie"),
        Elsewhere("PortalAuth.Logout", "a client ending their portal session"),
        Elsewhere("PortalAuth.ForgotPassword", "a client's own account recovery"),
        Elsewhere("PortalAuth.ResetPassword", "a client's new password, with their emailed token"),
        Elsewhere("PortalInvitations.Validate", "a client opening their own invitation"),
        Elsewhere("PortalInvitations.Accept", "a client accepting their own invitation, with a new password"),
        Elsewhere("Portal.Contact", "a client's own message to the developer, from the portal", externalSend: true),
        // a project's files: uploads come from the person's device; arranging them and their comments are actions
        Open("ProjectFiles.StartUpload", "it needs a file from the person's own device, which Proton doesn't have: it opens the place to upload it"),
        Open("ProjectFiles.PartLinks", "it needs a file from the person's own device, which Proton doesn't have: it opens the place to upload it"),
        Open("ProjectFiles.Complete", "it needs a file from the person's own device, which Proton doesn't have: it opens the place to upload it"),
        Open("ProjectFiles.Cancel", "it needs a file from the person's own device, which Proton doesn't have: it opens the place to upload it"),
        Action("ProjectFiles.Update", "propose_rename_file"),
        Action("ProjectFiles.Delete", "propose_delete", T2, ProtonFamily.Deletes),
        Action("ProjectFiles.Restore", "propose_restore_file"),
        Action("ProjectFiles.Reorder", "propose_reorder_files"),
        Action("ProjectFiles.SetForClient", "propose_file_for_client"),
        Action("ProjectFiles.Comment", "propose_comment_on_file"),
        Action("ProjectFiles.EditComment", "propose_edit_file_comment"),
        Action("ProjectFiles.DeleteComment", "propose_delete_file_comment", T2, ProtonFamily.Deletes),
        Action("ProjectFiles.SetFixed", "propose_set_comment_fixed"),

        // The company's public website: everything there is public the moment it is saved
        Action("Website.CreateProject", "propose_website_project", T2, ProtonFamily.Website),
        Action("Website.UpdateProject", "propose_website_project", T2, ProtonFamily.Website),
        Action("Website.DeleteProject", "propose_website_project", T2, ProtonFamily.Website),
        Action("Website.SetConveyor", "propose_website_conveyor", T2, ProtonFamily.Website),
        // from a company project's pictures, copied in as the person's own upload; one from their device is theirs to add
        Action("Website.AddImage", "propose_website_picture", T2, ProtonFamily.Website),
        Action("Website.UpdateImage", "propose_website_picture", T2, ProtonFamily.Website),
        Action("Website.RemoveImage", "propose_website_picture", T2, ProtonFamily.Website),
        Action("Website.OrderImages", "propose_website_picture", T2, ProtonFamily.Website),
        Action("Website.AddService", "propose_website_service", T2, ProtonFamily.Website),
        Action("Website.UpdateService", "propose_website_service", T2, ProtonFamily.Website),
        Action("Website.DeleteService", "propose_website_service", T2, ProtonFamily.Website),
        Action("Website.OrderServices", "propose_website_order", T2, ProtonFamily.Website),
        Action("Website.AddLocation", "propose_website_location", T2, ProtonFamily.Website),
        Action("Website.UpdateLocation", "propose_website_location", T2, ProtonFamily.Website),
        Action("Website.DeleteLocation", "propose_website_location", T2, ProtonFamily.Website),
        Action("Website.OrderLocations", "propose_website_order", T2, ProtonFamily.Website),
        Action("Website.AddSocialLink", "propose_website_social_link", T2, ProtonFamily.Website),
        Action("Website.UpdateSocialLink", "propose_website_social_link", T2, ProtonFamily.Website),
        Action("Website.DeleteSocialLink", "propose_website_social_link", T2, ProtonFamily.Website),
        Action("Website.OrderSocialLinks", "propose_website_order", T2, ProtonFamily.Website),
        Action("Website.SetFavicon", "propose_website_favicon", T2, ProtonFamily.Website),
        Open("Website.CheckWatermark", "it needs a file from the person's own device, which Proton doesn't have: it opens the place to upload it"),
        Action("Website.RemoveFavicon", "propose_remove_website_favicon", T2, ProtonFamily.Website),
        Action("Website.SetUnderConstruction", "propose_website_under_construction", T2, ProtonFamily.Website),
        Elsewhere("PublicWebsite.SendContactMessage", "a website visitor's message, sent without signing in", externalSend: true),
        Elsewhere("PublicWebsite.Apply", "someone applying for a job on the careers page, with their own CV, without signing in", externalSend: true),
        // Talent: hiring decisions and anything about a person who applied stay with a person, on the Talent pages. Proton
        // reads the jobs and how many applied (never a CV) and opens the page; it never moves, rejects or emails an applicant.
        // Its job openings are cards: the careers page is the public website's, so they are in its family; a job's pay
        // range never reaches Proton
        Action("Talent.CreateJob", ProposeJobTool.ToolName, T2, ProtonFamily.Website),
        Action("Talent.UpdateJob", ProposeJobTool.ToolName, T2, ProtonFamily.Website),
        Action("Talent.OpenJob", ProposeJobTool.ToolName, T2, ProtonFamily.Website),
        Action("Talent.CloseJob", ProposeJobTool.ToolName, T2, ProtonFamily.Website),
        Action("Talent.DeleteJob", "propose_delete_job", T2, ProtonFamily.Deletes),
        Open("Talent.SetStatus", "moving someone through hiring is a person's decision, made after reading their CV; it may email them", externalSend: true),
        Open("Talent.SetNote", "notes on a person who applied are written on their application"),
        Open("Talent.AddApplication", "it needs the person's CV from the device of whoever adds them, which Proton doesn't have"),
        Open("Talent.Consider", "putting someone forward for another job is a person's decision, made on their application"),
        Open("Talent.DeleteApplicant", "deleting a person who applied, with their CVs, for good is done on their application"),
        // Social media: Proton drafts posts, plans campaigns, sends drafts for approval, and schedules posts with a notice
        // (its two tools that run at once, with no card: decided by the owner, business-rules-review S11). Giving a post its time and
        // sending it out stay with a person who publishes, on the page: they reach the public and can't be taken back
        Open("Social.UpdateSettings", "the Social media area's settings are changed on its Settings page"),
        Open("SocialAnalytics.Refresh", "the figures are read again from the Social media area's Analytics page"),
        Open("SocialAnalytics.RunMetricChecks", "which figures the platforms give is checked from the Social media area's Accounts page"),
        ReadOnly("Social.PermissionLetter", "the permission letter's PDF, made on the Social media area's page and saved nowhere"),
        Open("Social.SendPermissionLetter", "it emails someone outside the company about their own project: a person writes and sends it from the page", externalSend: true),
        Open("Social.UpdateBranding", "the logo and the closing line of captions are set on the Social media area's Settings page"),
        Open("Social.CheckConnection", "the connection to Meta is checked from the Social media area's Settings page"),
        Open("SocialAssets.StartUpload", "it needs a file from the person's own device, which Proton doesn't have: it opens the library to add it"),
        Open("SocialAssets.PartLinks", "part of sending a file from the person's own device"),
        Open("SocialAssets.CompleteUpload", "part of sending a file from the person's own device"),
        Open("SocialAssets.CancelUpload", "part of sending a file from the person's own device"),
        Action("SocialAssets.Update", "propose_social_library_item", T2, ProtonFamily.Social),
        Action("SocialAssets.Delete", "propose_delete_social_item", T2, ProtonFamily.Deletes),
        Open("SocialAssets.ImportWebsitePictures", "website pictures are brought in from the library"),
        Open("SocialAssets.ImportProjectPictures", "a project's pictures are brought in from the library"),
        // Higgsfield (docs/social-media.md, "Made with Higgsfield"): it spends money, so a person asks for it where its price shows
        Action("SocialGenerations.Create", ProposeSocialMediaMakeTool.ToolName, T2, ProtonFamily.Social),
        Open("SocialPrompts.Create", "a person saves a prompt for Higgsfield by choice, in the library's Make window; Proton writes its own on the make card"),
        Open("SocialPrompts.Update", "a saved Higgsfield prompt is changed in the library's Make window, by whoever makes media"),
        Open("SocialPrompts.Delete", "a saved Higgsfield prompt is deleted in the library's Make window, by whoever makes media"),
        // the monthly cap, a company matter for holders of higgsfield_budget:manage, typed like Proton's own top-up
        Action("SocialGenerations.SetCap", "propose_higgsfield_cap", T2, ProtonFamily.Money),
        Action("SocialCampaigns.Create", "propose_social_campaign", T2, ProtonFamily.Social),
        Action("SocialCampaigns.CreateScheduled", "schedule_social_campaign", T2, ProtonFamily.Social),
        Action("SocialCampaigns.AddScheduled", "schedule_social_campaign", T2, ProtonFamily.Social),
        Open("SocialCampaigns.Withdraw", "a campaign's scheduled posts are moved back to drafts from its page"),
        Action("SocialCampaigns.Update", "propose_social_campaign_change", T2, ProtonFamily.Social),
        Action("SocialCampaigns.Delete", "propose_delete_social_item", T2, ProtonFamily.Deletes),
        Action("SocialCampaigns.SetPostCampaign", "propose_social_campaign_change", T2, ProtonFamily.Social),
        // "Plan with Proton": a person starts and stops a run on the Calendar after seeing what it takes; Proton is what the run uses
        Open("SocialPlanRuns.Start", "a run is started on the Calendar's \"Plan with Proton\", after its cost warning: Proton is what the run uses, never what starts it"),
        Open("SocialPlanRuns.Stop", "a run is stopped from the Calendar, where its progress shows"),
        Action("SocialPosts.Create", "propose_social_post", T2, ProtonFamily.Social),
        Action("SocialPosts.Update", "propose_social_post", T2, ProtonFamily.Social),
        // a draft only: one past that is refused on the card (deleting a scheduled post would take back what a publisher approved)
        Action("SocialPosts.Delete", "propose_delete_social_item", T2, ProtonFamily.Deletes),
        Open("SocialPosts.SaveRender", "a picture is edited in the image editor, which works on the person's own screen"),
        Open("SocialPosts.RemoveRender", "an edit is undone from the composer, which fits the picture automatically again"),
        Open("SocialPosts.SaveVideo", "a video is cut in its own window, where the person watches what is kept"),
        Open("SocialPosts.SetAiLabel", "a person decides about Instagram's AI label on the post, after its warning"),
        Open("SocialPosts.RemoveVideo", "a cut is undone from the composer, which sends the video whole again"),
        Action("SocialPosts.Submit", "propose_social_submit", T2, ProtonFamily.Social),
        Action("SocialPosts.ScheduleWithNotice", "schedule_social_posts", T2, ProtonFamily.Social),
        Open("SocialPosts.Withdraw", "a post is moved back to drafts from the post"),
        Open("SocialPosts.Schedule", "a post is given its time in the composer or on the calendar, by someone who publishes"),
        Open("SocialPosts.Return", "a post is sent back to its writer from the post, by someone who publishes"),
        Open("SocialPosts.PublishNow", "a post is sent out from the composer, by someone who publishes"),
        Open("SocialPosts.Retry", "a post's failed places are sent again from the post"),
        Open("SocialPosts.ResolveTarget", "what became of a post nobody could tell had gone out is said on the post"),
        // Social media ads: spending is the Money family's, confirmed on a card that shows the amount
        Action("SocialAds.Boost", "propose_social_boost", T2, ProtonFamily.Money),
        Open("SocialAds.Refresh", "the ads are read again from the Ads page"),
        // pausing, resuming, stopping and retrying an ad move what the ad account spends: the Money family, its card naming the ad
        Action("SocialAds.Pause", "propose_social_ad_step", T2, ProtonFamily.Money),
        Action("SocialAds.Resume", "propose_social_ad_step", T2, ProtonFamily.Money),
        Action("SocialAds.Stop", "propose_social_ad_step", T2, ProtonFamily.Money),
        Action("SocialAds.Retry", "propose_social_ad_step", T2, ProtonFamily.Money),
        Open("SocialAds.UpdateCaps", "the spending caps are set on the Ads page"),
        Action("SocialEnquiries.Update", "propose_social_contact_status", T2, ProtonFamily.Social),
        Action("SocialLeads.Update", "propose_social_contact_status", T2, ProtonFamily.Social),
        Action("ProjectPortalContent.AddHero", "propose_portal_heroes", T2, ProtonFamily.Access),
        Action("ProjectPortalContent.RemoveHero", "propose_portal_heroes", T2, ProtonFamily.Access),
        Action("ProjectPortalContent.OrderHeroes", "propose_portal_heroes", T2, ProtonFamily.Access),
        Action("ProjectPortalContent.SetSummary", "propose_portal_summary", T2, ProtonFamily.Access),
        Action("ProjectPortalContent.Publish", "propose_portal_step", T2, ProtonFamily.Access),
        Action("ProjectPortalContent.Discard", "propose_portal_step", T2, ProtonFamily.Access),
        Action("ProjectPortalDiscussion.Send", "propose_discussion_post", T2, ProtonFamily.Messaging),
        Action("ProjectPortalDiscussion.EditMessage", "propose_discussion_change", T2, ProtonFamily.Messaging),
        Action("ProjectPortalDiscussion.DeleteMessage", "propose_discussion_change", T2, ProtonFamily.Messaging),
        Action("ProjectPortalDiscussion.Comment", "propose_discussion_post", T2, ProtonFamily.Messaging),
        Action("ProjectPortalDiscussion.EditComment", "propose_discussion_change", T2, ProtonFamily.Messaging),
        Action("ProjectPortalDiscussion.DeleteComment", "propose_discussion_change", T2, ProtonFamily.Messaging),
        Action("ProjectPortalDiscussion.Read", "propose_mark_discussion_read"),
        Elsewhere("PortalDiscussion.Send", "a client's own message"),
        Elsewhere("PortalDiscussion.EditMessage", "a client's own message"),
        Elsewhere("PortalDiscussion.DeleteMessage", "a client's own message"),
        Elsewhere("PortalDiscussion.Comment", "a client's own comment"),
        Elsewhere("PortalDiscussion.EditComment", "a client's own comment"),
        Elsewhere("PortalDiscussion.DeleteComment", "a client's own comment"),
        Elsewhere("PortalDiscussion.Read", "a client's own read marker"),
        Elsewhere("PortalNotifications.Read", "a client's own notifications"),
        Elsewhere("LocalContentStore.PutPart", "the development store's signed link a browser sends a file's bytes to"),

        // Lead Search: a search and a deeper look cost money, and the profile and objectives are sent to the providers, so
        // they stay on their pages with their estimate in front of the person. Shortlisting and dismissing come later, in
        // Money: lead_search:run, which they need, lets a person spend on searches
        // shortlisting, dismissing and noting a lead spends nothing, but lead_search:run does: strong, in Money
        Action("Leads.Update", "propose_lead_decision", T2, ProtonFamily.Money),
        Open("Leads.DeeperLook", "a deeper look costs money: it is started from the lead's page, beside its estimate"),
        Open("LeadSearches.Start", "a search costs money: it is started from Lead Search's searches page, after its estimate"),
        Open("LeadSearches.Cancel", "a search is cancelled from Lead Search's searches page"),
        Open("LeadSearchSetup.UpdateSettings", "the profile is changed on Lead Search's setup page: it is sent to the providers"),
        Open("LeadSearchSetup.CreateObjective", "objectives are added on Lead Search's setup page: their queries are sent to the providers"),
        Open("LeadSearchSetup.UpdateObjective", "objectives are changed on Lead Search's setup page: their queries are sent to the providers"),

        // the opportunity board: everyday changes that contact nobody and spend nothing
        Action("Opportunities.Create", "propose_opportunity", T1),
        Action("Opportunities.Update", "propose_opportunity_change", T1),
        Action("Opportunities.Move", "propose_opportunity_move", T1),
        Action("Opportunities.AddNote", "propose_opportunity_note", T1),
        Open("Opportunities.SetContact", "a contact's name, email and phone are typed by a person on the opportunity's page, and Proton never reads the last two"),
        Open("Opportunities.Win", "winning one picks or makes its client: a person does it on the opportunity's page"),
        Open("Opportunities.Delete", "deleting one takes its history with it: a person does it on the opportunity's page"),

        // Proton itself
        Own("Proton.Ask"),
        Own("Proton.SuggestReply"),
        Own("Proton.Stream"),
        Own("Proton.Confirm"),
        Own("Proton.Cancel"),
        Own("Proton.Remember"),
        Own("Proton.Forget"),
        Own("Proton.ForgetMemoryNote"),
        Own("Proton.ClearMemoryFile"),
        // a standing fact everyone it is for is told: a company rule, strong, in the user's own words
        Action("Proton.SaveCompanyFact", "propose_company_fact", T2, ProtonFamily.CompanyRules),
        Action("Proton.ForgetCompanyFact", "propose_forget_company_fact", T2, ProtonFamily.CompanyRules),
        Own("Proton.DeleteConversation"),
        Own("Proton.RenameConversation"),
        Own("Proton.NextOffer"),
        Own("Proton.AnswerOffer"),
        Own("Proton.CloseCommitment"),
        Own("Proton.CancelScheduled"),
        // it only proposes the reverse card; the change itself goes through Proton.Confirm
        Own("Proton.UndoChange"),
        Own("Proton.StartVoice"),
        Own("Proton.EndVoice"),
        Own("Proton.WriteOutVoiceNote"),
        Action("Proton.TopUp", "propose_proton_top_up", T2, ProtonFamily.Money),
    ];
}
