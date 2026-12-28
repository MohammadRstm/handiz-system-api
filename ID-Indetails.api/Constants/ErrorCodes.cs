namespace ID_Indetails.api.Constants;

/// <summary>Machine-readable error codes returned in <c>ApiErrorResponse.Code</c>.</summary>
public static class ErrorCodes
{
    // Generic
    public const string ValidationFailed = "validation_failed";
    public const string Unauthenticated = "unauthenticated";
    public const string Forbidden = "forbidden";
    public const string NotFound = "not_found";
    public const string TooManyRequests = "too_many_requests";
    public const string InternalError = "internal_error";

    // Authentication
    public const string InvalidCredentials = "invalid_credentials";
    public const string RefreshTokenInvalid = "refresh_token_invalid";
    public const string RefreshTokenReused = "refresh_token_reused";
    public const string PasswordChangeRequired = "password_change_required";
    public const string CurrentPasswordIncorrect = "current_password_incorrect";
    public const string PasswordResetInvalid = "password_reset_invalid";
    public const string SignInSuspended = "sign_in_suspended";

    // Accounts and invitations
    public const string EmailAlreadyRegistered = "email_already_registered";
    public const string InvitationInvalid = "invitation_invalid";
    public const string InvitationNotAllowed = "invitation_not_allowed";
    public const string TeamNotInDomain = "team_not_in_domain";

    /// <summary>400 (teamId) or 422. A Design employee belongs to a department: their hours are counted in it.</summary>
    public const string DepartmentRequired = "department_required";

    /// <summary>422. Hours logged by someone whose department isn't on the project: kept until it is added.</summary>
    public const string DepartmentNotOnProject = "department_not_on_project";

    /// <summary>422. A department with hours logged on the project can't be taken off it.</summary>
    public const string DepartmentHasHours = "department_has_hours";

    /// <summary>422. A department an applied variation order gives money to comes off only once its money is given to those staying.</summary>
    public const string DepartmentHasVariationOrders = "department_has_variation_orders";

    /// <summary>422. Hours waiting for a department go through once it is added, never by forcing.</summary>
    public const string DepartmentStillMissing = "department_still_missing";

    /// <summary>422. A team that is a department of a project can't be deleted.</summary>
    public const string TeamOnProjects = "team_on_projects";

    /// <summary>422. Only a pending variation order is confirmed or cancelled.</summary>
    public const string DesignVoNotPending = "design_vo_not_pending";

    /// <summary>422. A variation order can't take the price below zero.</summary>
    public const string DesignVoBelowZero = "design_vo_below_zero";
    public const string UserNotInvited = "user_not_invited";
    public const string UserDeactivated = "user_deactivated";

    // Permissions
    public const string PermissionsLocked = "permissions_locked";
    public const string PermissionChangeNotAllowed = "permission_change_not_allowed";
    public const string UnknownPermission = "unknown_permission";

    // People
    public const string EmployeeChangeNotAllowed = "employee_change_not_allowed";
    public const string LastSuperAdmin = "last_super_admin";
    public const string UserAlreadyDeactivated = "user_already_deactivated";
    public const string SessionsAlreadyEnded = "sessions_already_ended";
    public const string SessionsNotEnded = "sessions_not_ended";
    public const string UserNotDeactivated = "user_not_deactivated";

    /// <summary>422. Support staff have no account: no sign-in, email, role change or business move.</summary>
    public const string SupportStaffHaveNoAccount = "support_staff_have_no_account";
    public const string LastWorkingDayInvalid = "last_working_day_invalid";
    public const string PayGapRequired = "pay_gap_required";
    public const string PayGapNotAsked = "pay_gap_not_asked";
    public const string RoleUnchanged = "role_unchanged";
    public const string DomainUnchanged = "domain_unchanged";
    public const string EmailUnchanged = "email_unchanged";
    public const string SuperAdminHasNoDomain = "super_admin_has_no_domain";
    public const string PayDateInFuture = "pay_date_in_future";
    public const string PayCurrencyChangeNotFirst = "pay_currency_change_not_first";

    // Teams
    public const string TeamNameTaken = "team_name_taken";
    public const string TeamNotEmpty = "team_not_empty";

    // Clients
    public const string ContactTaken = "contact_taken";
    public const string ClientHasProjects = "client_has_projects";
    public const string ClientAlreadyArchived = "client_already_archived";
    public const string ClientNotArchived = "client_not_archived";

    // Projects
    public const string ClientIsArchived = "client_archived";
    public const string OwnerNotAllowed = "owner_not_allowed";
    public const string ProjectLocked = "project_locked";
    public const string ProjectCodeTaken = "project_code_taken";
    public const string ProjectHasBilling = "project_has_billing";
    public const string NotForThisDomain = "not_for_this_domain";
    /// <summary>A simulated change that doesn't apply to this project, such as a price change on internal work.</summary>
    public const string ScenarioNotApplicable = "scenario_not_applicable";
    public const string StatusUnchanged = "status_unchanged";
    public const string InvalidStatusChange = "invalid_status_change";

    // Requirements
    public const string ProjectClosed = "project_closed";
    public const string ProjectNotActive = "project_not_active";
    public const string AssigneeNotAllowed = "assignee_not_allowed";

    // Work entries
    public const string ProjectNotAcceptingWork = "project_not_accepting_work";
    public const string EntryInFuture = "entry_in_future";
    public const string EntryOverlaps = "entry_overlaps";
    public const string DescriptionRequired = "description_required";
    public const string EditWindowClosed = "edit_window_closed";
    public const string MonthClosed = "month_closed";

    /// <summary>400. Only a closed month can be reopened for logging.</summary>
    public const string MonthNotClosed = "month_not_closed";

    /// <summary>422. An expense category some expense or budget line uses can't be removed.</summary>
    public const string ExpenseCategoryInUse = "expense_category_in_use";

    /// <summary>422. "Other" can be renamed but never removed.</summary>
    public const string ExpenseCategoryProtected = "expense_category_protected";

    /// <summary>400. A business's categories have different names.</summary>
    public const string ExpenseCategoryNameTaken = "expense_category_name_taken";

    /// <summary>400. A reopened month stays open until today or a later day.</summary>
    public const string ReopenUntilInPast = "reopen_until_in_past";

    // Messaging
    public const string NoTeamChat = "no_team_chat";
    public const string TeamHasChat = "team_has_chat";
    public const string TooManyVoiceNotes = "too_many_voice_notes";
    public const string MessageNotDeletable = "message_not_deletable";

    // Files
    public const string FileTypeNotAllowed = "file_type_not_allowed";
    public const string FileTooLarge = "file_too_large";
    public const string UploadQuotaReached = "upload_quota_reached";
    public const string FileInUse = "file_in_use";

    // Billing
    public const string BillingSettingsMissing = "billing_settings_missing";
    public const string InvoicePrefixTaken = "invoice_prefix_taken";
    public const string ProjectNotBillable = "project_not_billable";
    public const string InvoiceNotDraft = "invoice_not_draft";
    public const string InvoiceNotIssued = "invoice_not_issued";
    public const string InvoiceVoided = "invoice_voided";
    public const string InvoiceHasPayments = "invoice_has_payments";
    public const string IssueDateInFuture = "issue_date_in_future";
    public const string SendDateInPast = "send_date_in_past";
    public const string PaymentExceedsBalance = "payment_exceeds_balance";
    public const string PaymentTooSmall = "payment_too_small";
    public const string ExchangeRateMissing = "exchange_rate_missing";
    public const string ReceivedDateInFuture = "received_date_in_future";
    public const string InitialPaymentExists = "initial_payment_exists";
    public const string PaymentAlreadyVoided = "payment_already_voided";
    public const string PaymentAlreadyApplied = "payment_already_applied";
    public const string RateDateInFuture = "rate_date_in_future";
    public const string RateNotAfterLatest = "rate_not_after_latest";

    // Execution site costs
    public const string LabourWeekOutOfRange = "labour_week_out_of_range";
    public const string LabourDayOutsideWeek = "labour_day_outside_week";
    public const string LabourDayInFuture = "labour_day_in_future";
    public const string LabourWeekChanged = "labour_week_changed";
    public const string LabourWeekNotOver = "labour_week_not_over";

    /// <summary>403. Only a site's own staff report its labour and write its daily logs.</summary>
    public const string NotOnSiteTeam = "not_on_site_team";

    /// <summary>422. A daily log can only be changed on the day it was written.</summary>
    public const string SiteLogLocked = "site_log_locked";

    /// <summary>422. The pocket money holds less than the amount asked for.</summary>
    public const string PocketShort = "pocket_short";

    /// <summary>422. Moving that much into the pocket money would take the site's profit to zero or below.</summary>
    public const string PocketWouldEmptySite = "pocket_would_empty_site";

    /// <summary>422. The pocket money request was already approved or denied.</summary>
    public const string PocketRequestDecided = "pocket_request_decided";


    /// <summary>422. The change would take the project's profit to zero or below; it was kept for forcing (see <c>blockedChangeId</c>).</summary>
    public const string ProfitFloor = "profit_floor";

    /// <summary>422. The blocked change was already forced through or dismissed.</summary>
    public const string BlockedChangeDecided = "blocked_change_decided";
    public const string PayChangeHeld = "pay_change_held";
    public const string PayChangeStale = "pay_change_stale";

    /// <summary>422. BOQs belong to Execution client projects; any other project has none.</summary>
    public const string BoqExecutionOnly = "boq_execution_only";

    /// <summary>422. An agreed BOQ can't be changed or deleted; withdraw its agreement first.</summary>
    public const string BoqLocked = "boq_locked";

    /// <summary>409. Someone saved the BOQ after the caller loaded it: saving the older copy would undo their changes.</summary>
    public const string BoqChanged = "boq_changed";

    /// <summary>422. Another client BOQ of the project is already agreed.</summary>
    public const string BoqAlreadyAgreed = "boq_already_agreed";

    /// <summary>422. A variation order needs the project's client BOQ to be agreed first.</summary>
    public const string BoqNotAgreedYet = "boq_not_agreed_yet";

    /// <summary>422. The client BOQ can't be withdrawn while variation orders are agreed on top of it.</summary>
    public const string BoqHasAgreedVos = "boq_has_agreed_vos";

    /// <summary>422. A BOQ with no lines can't be sent or agreed.</summary>
    public const string BoqEmpty = "boq_empty";

    /// <summary>422. An internal draft is never sent, agreed or withdrawn.</summary>
    public const string BoqInternal = "boq_internal";

    /// <summary>422. Only an internal draft is submitted to its site.</summary>
    public const string BoqNotInternal = "boq_not_internal";

    /// <summary>422. The internal draft is already submitted.</summary>
    public const string BoqAlreadySubmitted = "boq_already_submitted";

    /// <summary>422. The internal draft isn't submitted, so there is nothing to withdraw or keep.</summary>
    public const string BoqNotSubmitted = "boq_not_submitted";

    /// <summary>422. A project that isn't archived, or that holds money that moved or hours logged, can't be deleted.</summary>
    public const string ProjectNotDeletable = "project_not_deletable";

    /// <summary>422. Excusing or writing off what a client owes, on a project whose client owes nothing.</summary>
    public const string NothingOwed = "nothing_owed";

    /// <summary>422. A site's client paid less than its permits alone, so no work price makes what they paid the price.</summary>
    public const string OwedBeyondWork = "owed_beyond_work";

    /// <summary>
    /// 400 (lines[i].teamId or lines[i].category). A budget line the project can't have: a department not on it, a
    /// category of the other business, or a department on an Execution site.
    /// </summary>
    public const string BudgetLineInvalid = "budget_line_invalid";

    /// <summary>422. Only a variation order can have a negative rate.</summary>
    public const string BoqNegativeRate = "boq_negative_rate";

    /// <summary>422. Only an agreed BOQ has an agreement to withdraw.</summary>
    public const string BoqNotAgreed = "boq_not_agreed";

    /// <summary>422. The agreed BOQs would take the project's work price below zero.</summary>
    public const string BoqPriceBelowZero = "boq_price_below_zero";

    // Dependencies
    public const string EmailDeliveryFailed = "email_delivery_failed";

    // Company layer
    public const string WorkingTimeInPast = "working_time_in_past";
    public const string WorkingTimeAlreadyChanged = "working_time_already_changed";
    public const string OverheadMonthInPast = "overhead_month_in_past";
    public const string OverheadEnded = "overhead_ended";
    public const string OverheadAlreadyCancelled = "overhead_already_cancelled";
    public const string OverheadNotCancelled = "overhead_not_cancelled";
    public const string OverheadSameCurrency = "overhead_same_currency";
    public const string OverheadCarriedOn = "overhead_carried_on";
    public const string OverheadGroupNotFound = "overhead_group_not_found";
    public const string OverheadGroupExists = "overhead_group_exists";
    public const string OverheadGroupInUse = "overhead_group_in_use";

    /// <summary>400. A one-off expense is dated from the first of this month up to today.</summary>
    public const string OneOffOutsideThisMonth = "one_off_outside_this_month";

    /// <summary>422. A one-off expense of a closed month can't be changed or removed.</summary>
    public const string OneOffLocked = "one_off_locked";

    /// <summary>409. Another account label already has this name, whatever its case.</summary>
    public const string AccountLabelTaken = "account_label_taken";

    /// <summary>422. The account labels changed since the new order was made.</summary>
    public const string AccountLabelOrderStale = "account_label_order_stale";

    /// <summary>422. An archived account label can't be newly picked.</summary>
    public const string AccountLabelArchived = "account_label_archived";

    /// <summary>422. Payments or expenses are filed under this account label, so it can only be archived.</summary>
    public const string AccountLabelInUse = "account_label_in_use";

    /// <summary>409. Another project type already has this name, whatever its case.</summary>
    public const string ProjectTypeTaken = "project_type_taken";

    /// <summary>422. The project types changed since the new order was made.</summary>
    public const string ProjectTypeOrderStale = "project_type_order_stale";

    /// <summary>422. An archived project type can't be newly picked.</summary>
    public const string ProjectTypeArchived = "project_type_archived";

    /// <summary>422. Projects carry this type, so it can only be archived.</summary>
    public const string ProjectTypeInUse = "project_type_in_use";

    /// <summary>400. Supervision can't be recorded as taken on a day that hasn't come.</summary>
    public const string TakenDateInFuture = "taken_date_in_future";

    /// <summary>422. An Execution site keeps its costs as site expenses, not project expenses.</summary>
    public const string ExpenseExecutionUsesSiteExpenses = "expense_execution_uses_site_expenses";

    // Payroll
    public const string SalaryMonthInFuture = "salary_month_in_future";
    public const string ExcuseMonthInFuture = "excuse_month_in_future";

    /// <summary>422. A day of approved time off can't also be excused by hand, nor a month that holds one excused whole.</summary>
    public const string ExcuseOnTimeOff = "excuse_on_time_off";

    /// <summary>422. A company holiday can't also be excused by hand: it is a paid day off already.</summary>
    public const string ExcuseOnHoliday = "excuse_on_holiday";

    // Company holidays
    /// <summary>400. A holiday's days start from 1 November 2026, the first month with an overtime threshold.</summary>
    public const string HolidayTooEarly = "holiday_too_early";

    /// <summary>422. Another holiday already covers one of the days: a day belongs to one holiday at most.</summary>
    public const string HolidayDayTaken = "holiday_day_taken";

    // Time off
    /// <summary>400. Time off starts tomorrow at the earliest.</summary>
    public const string TimeOffTooSoon = "time_off_too_soon";

    /// <summary>400. Time off starts at most 6 months ahead.</summary>
    public const string TimeOffTooFar = "time_off_too_far";

    /// <summary>400. The days asked for hold none of the person's working days.</summary>
    public const string TimeOffNoWorkingDay = "time_off_no_working_day";

    /// <summary>422. The days overlap the person's own pending or approved time off.</summary>
    public const string TimeOffOverlaps = "time_off_overlaps";

    /// <summary>422. Some of the days are already excused in the hours ledger.</summary>
    public const string TimeOffExcused = "time_off_excused";

    /// <summary>422. Someone already decided the request, or the employee withdrew it.</summary>
    public const string TimeOffDecided = "time_off_decided";

    /// <summary>422. The request's first day came while it was pending.</summary>
    public const string TimeOffExpired = "time_off_expired";

    /// <summary>422. Only approved time off can be rejected.</summary>
    public const string TimeOffNotApproved = "time_off_not_approved";

    /// <summary>422. The time off's last day has passed.</summary>
    public const string TimeOffOver = "time_off_over";

    /// <summary>422. Hours logged for someone (a release or a forced change) can't be dated on a day of their time off unless approved.</summary>
    public const string TimeOffDay = "time_off_day";

    /// <summary>422. Hours someone logged on a day of their own time off: kept, waiting for a super admin to approve them.</summary>
    public const string TimeOffHoursHeld = "time_off_hours_held";

    /// <summary>422. Changing time off's days would add a day that already holds hours.</summary>
    public const string TimeOffHoursLogged = "time_off_hours_logged";

    // Salary advances
    /// <summary>422. The person has no pay set today, so there is nothing an advance could come off.</summary>
    public const string SalaryAdvanceNoPay = "salary_advance_no_pay";

    /// <summary>422. The person already has a request waiting for a decision.</summary>
    public const string SalaryAdvancePending = "salary_advance_pending";

    /// <summary>422. The person's last advance isn't paid back yet: a new one waits until it is.</summary>
    public const string SalaryAdvanceOpen = "salary_advance_open";

    /// <summary>422. Someone already decided the request, or the person withdrew it.</summary>
    public const string SalaryAdvanceDecided = "salary_advance_decided";

    /// <summary>422. An advance, or a month's repayment, can't be more than the person's monthly pay.</summary>
    public const string SalaryAdvanceOverPay = "salary_advance_over_pay";

    /// <summary>400. An approved advance can't be more than was asked for.</summary>
    public const string SalaryAdvanceMoreThanAsked = "salary_advance_more_than_asked";

    /// <summary>400. The repayment months are missing, repeated, closed, too far ahead or not above zero.</summary>
    public const string SalaryAdvanceMonthsInvalid = "salary_advance_months_invalid";

    /// <summary>400. The repayment months don't add up to what is to be paid back.</summary>
    public const string SalaryAdvanceMonthsTotal = "salary_advance_months_total";

    /// <summary>400. An advance is given from the first of this month up to today.</summary>
    public const string SalaryAdvanceGivenOn = "salary_advance_given_on";

    /// <summary>422. The advance is settled, cancelled or not given, so it can't be changed.</summary>
    public const string SalaryAdvanceClosed = "salary_advance_closed";

    /// <summary>422. Nothing of the advance is left to plan or settle.</summary>
    public const string SalaryAdvanceNothingLeft = "salary_advance_nothing_left";

    /// <summary>422. An advance can be cancelled only while the month it was given in is still open.</summary>
    public const string SalaryAdvanceCancelClosed = "salary_advance_cancel_closed";

    /// <summary>422. Someone on time off that day can't be put in a meeting.</summary>
    public const string MeetingAttendeeOff = "meeting_attendee_off";
    public const string ProjectPayPeriodInFuture = "project_pay_period_in_future";

    // Proton
    public const string ProtonUnavailable = "proton_unavailable";
    public const string ProtonAllowanceUsed = "proton_allowance_used";
    public const string ProtonBudgetUsed = "proton_budget_used";
    public const string ProtonBusy = "proton_busy";
    public const string ProtonConversationEnded = "proton_conversation_ended";
    public const string ProtonActionNotFound = "proton_action_not_found";
    public const string ProtonActionNotPending = "proton_action_not_pending";
    public const string ProtonActionExpired = "proton_action_expired";
    public const string ProtonActionStale = "proton_action_stale";

    /// <summary>A confirmed change hit an unexpected error while it was being made: it may or may not have been saved.</summary>
    public const string ProtonActionUncertain = "proton_action_uncertain";

    /// <summary>A change made in several steps was refused after some of them were saved: its message says what was made.</summary>
    public const string ProtonActionPartial = "proton_action_partial";
    public const string ProtonChoiceInvalid = "proton_choice_invalid";
    public const string ProtonActionsOff = "proton_actions_off";
    public const string ProtonTooManyPending = "proton_too_many_pending";
    public const string ProtonActionLimit = "proton_action_limit";

    /// <summary>A commitment Proton tracked is already done or dropped, so it can't be changed.</summary>
    public const string ProtonFollowUpClosed = "proton_follow_up_closed";

    /// <summary>A change was asked for a later time, and it is not one that can wait for one (only everyday changes can).</summary>
    public const string ProtonActionNotSchedulable = "proton_action_not_schedulable";

    /// <summary>A scheduled change is no longer waiting: it ran, failed or was cancelled.</summary>
    public const string ProtonActionNotScheduled = "proton_action_not_scheduled";

    /// <summary>A scheduled change was found too long after its time (the server was down) and wasn't run.</summary>
    public const string ProtonActionMissed = "proton_action_missed";

    /// <summary>A scheduled change wasn't run because whoever scheduled it can no longer use Proton, or their access changed.</summary>
    public const string ProtonActionAccessChanged = "proton_action_access_changed";
    /// <summary>A strong card was answered in words that hold no plain yes: only Proton sees it, and asks the user for one.</summary>
    public const string ProtonPhraseMismatch = "proton_phrase_mismatch";

    /// <summary>Voice is switched off, the provider refused the session, or the session asked about isn't running.</summary>
    public const string ProtonVoiceUnavailable = "proton_voice_unavailable";

    /// <summary>The person already has a voice session open.</summary>
    public const string ProtonVoiceBusy = "proton_voice_busy";

    /// <summary>A spoken question that was already asked in this session: it isn't asked twice.</summary>
    public const string ProtonVoiceRepeated = "proton_voice_repeated";

    /// <summary>422. A voice note no question could be made of: nothing was heard in it, the provider couldn't read it, or it is too long.</summary>
    public const string ProtonVoiceNoteUnclear = "proton_voice_note_unclear";

    /// <summary>Not something Proton may remember: not the person's own words, a full list, or not a preference.</summary>
    public const string ProtonMemoryRefused = "proton_memory_refused";
    public const string ProtonCompanyFactRefused = "proton_company_fact_refused";

    /// <summary>A change made through Proton that can't be put back from the What Proton changed page, or not now.</summary>
    public const string ProtonUndoUnavailable = "proton_undo_unavailable";

    // Client portal
    /// <summary>No invitation matches the link.</summary>
    public const string PortalInvitationInvalid = "portal_invitation_invalid";

    public const string PortalInvitationExpired = "portal_invitation_expired";
    public const string PortalInvitationRevoked = "portal_invitation_revoked";

    /// <summary>The link was already used to set up the account: sign in instead.</summary>
    public const string PortalInvitationUsed = "portal_invitation_used";

    /// <summary>The project can't have a client portal: not a Design client project, or archived.</summary>
    public const string PortalProjectNotEligible = "portal_project_not_eligible";

    /// <summary>Only an email address among the project client's contacts can be invited.</summary>
    public const string PortalEmailNotClientContact = "portal_email_not_client_contact";

    /// <summary>The client already has access, or a pending invitation, to this project.</summary>
    public const string PortalAlreadyInvited = "portal_already_invited";

    public const string PortalAccessAlreadyEnded = "portal_access_already_ended";

    /// <summary>503. Client portal content storage isn't configured (ContentStore:Provider), or can't be reached.</summary>
    public const string ContentStorageUnavailable = "content_storage_unavailable";

    /// <summary>The file's extension isn't one the client portal accepts.</summary>
    public const string PortalFileTypeNotAllowed = "portal_file_type_not_allowed";

    /// <summary>The uploaded bytes aren't the kind of file the extension says; the upload was refused and removed.</summary>
    public const string PortalFileContentMismatch = "portal_file_content_mismatch";

    /// <summary>Not every part of the upload has arrived, or a part has the wrong size.</summary>
    public const string PortalUploadIncomplete = "portal_upload_incomplete";

    /// <summary>The upload was cancelled, refused or expired, so it can't continue or be completed.</summary>
    public const string PortalUploadEnded = "portal_upload_ended";

    /// <summary>The project's client portal content can't change now (an archived project is read-only).</summary>
    public const string PortalContentReadOnly = "portal_content_read_only";

    /// <summary>409. The drafts changed since the revision the person saw: they should look again before publishing or discarding.</summary>
    public const string PortalRevisionStale = "portal_revision_stale";

    /// <summary>409. A new order must list exactly the section's current files; someone added, removed or moved one meanwhile.</summary>
    public const string PortalOrderStale = "portal_order_stale";

    /// <summary>Only a JPEG, PNG or WebP image can be a hero image.</summary>
    public const string PortalHeroNotImage = "portal_hero_not_image";

    /// <summary>409. The image is already one of the draft hero images.</summary>
    public const string PortalHeroAlreadyAdded = "portal_hero_already_added";

    /// <summary>422. The draft already has as many hero images as allowed (12).</summary>
    public const string PortalHeroLimit = "portal_hero_limit";

    /// <summary>Discarding needs a published version to go back to.</summary>
    public const string PortalNeverPublished = "portal_never_published";

    /// <summary>422. The project is archived: its discussion can be read, but nothing new can be written.</summary>
    public const string PortalDiscussionClosed = "portal_discussion_closed";

    /// <summary>422. The website project lacks something the public site needs (the message lists what).</summary>
    public const string WebsiteProjectIncomplete = "website_project_incomplete";

    /// <summary>422. The moving strip on the website shows at most 20 projects, all of them published.</summary>
    public const string WebsiteConveyorInvalid = "website_conveyor_invalid";

    /// <summary>422. A website project has at most five concept pictures.</summary>
    public const string WebsiteConceptFull = "website_concept_full";

    /// <summary>409. A new order must list exactly the current items; one was added or removed meanwhile.</summary>
    public const string WebsiteOrderStale = "website_order_stale";

    /// <summary>503. The website's contact form can't send: the company has no contact email yet, and there is no fallback address.</summary>
    public const string WebsiteContactUnavailable = "website_contact_unavailable";

    /// <summary>422. A website place couldn't be found on the map: the message says what to type in.</summary>
    public const string WebsitePlaceNotFound = "website_place_not_found";

    /// <summary>422. A website project only links to a system project once.</summary>
    public const string WebsiteProjectAlreadyLinked = "website_project_already_linked";

    /// <summary>503. Google Analytics isn't connected: it is switched off, or its property or key is missing.</summary>
    public const string WebsiteAnalyticsNotConfigured = "website_analytics_not_configured";

    /// <summary>503. Google Analytics didn't answer, refused the request or is out of quota; the reason is in the server log.</summary>
    public const string WebsiteAnalyticsUnavailable = "website_analytics_unavailable";

    /// <summary>503. Social media isn't connected: Meta's app, token or Page isn't set on the server.</summary>
    public const string SocialNotConfigured = "social_not_configured";

    /// <summary>503. Meta didn't answer, is failing or is limiting requests; the reason is in the server log.</summary>
    public const string SocialUnavailable = "social_unavailable";

    /// <summary>400. The social media library doesn't take this kind of file.</summary>
    public const string SocialFileTypeNotAllowed = "social_file_type_not_allowed";

    /// <summary>400. The file is larger than the social media library takes.</summary>
    public const string SocialFileTooLarge = "social_file_too_large";

    /// <summary>400. What arrived isn't the kind of file its name says, or not the size announced; it was removed.</summary>
    public const string SocialFileContentMismatch = "social_file_content_mismatch";

    /// <summary>409. Some parts of a library upload haven't fully arrived: send them again, then complete it.</summary>
    public const string SocialUploadIncomplete = "social_upload_incomplete";

    /// <summary>409. A library upload was cancelled, refused or has expired: upload the file again.</summary>
    public const string SocialUploadEnded = "social_upload_ended";

    /// <summary>422. A library item is still being prepared, or failed, so it has nothing to open yet.</summary>
    public const string SocialAssetNotReady = "social_asset_not_ready";

    /// <summary>422. A library item is in a post that hasn't gone out, so it can't be removed.</summary>
    public const string SocialAssetInUse = "social_asset_in_use";

    /// <summary>422. A post can't be changed, removed or sent in the state it is in.</summary>
    public const string SocialPostLocked = "social_post_locked";

    /// <summary>422. A post doesn't pass the checks to go out; the message says what to fix.</summary>
    public const string SocialPostNotReady = "social_post_not_ready";

    /// <summary>422. The social media figures were read from the platforms a few minutes ago; they aren't read again yet.</summary>
    public const string SocialFiguresJustRead = "social_figures_just_read";

    /// <summary>503. Videos can't be cut on this server: ffmpeg isn't set up.</summary>
    public const string SocialVideoUnavailable = "social_video_unavailable";

    /// <summary>422. The person has scheduled as many posts with a notice today as one person may.</summary>
    public const string SocialNoticeLimit = "social_notice_limit";

    /// <summary>503. Ads aren't connected: they are switched off, or the ad account isn't set on the server.</summary>
    public const string SocialAdsNotConfigured = "social_ads_not_configured";

    /// <summary>422. A boost would spend more than the cap per boost or the month's cap allows.</summary>
    public const string SocialAdCapExceeded = "social_ad_cap_exceeded";

    /// <summary>409. The recipe already has a saved Higgsfield prompt of this name, whatever its case.</summary>
    public const string SocialPromptNameTaken = "social_prompt_name_taken";

    /// <summary>422. Making this with Higgsfield would take the month's spending past its cap.</summary>
    public const string SocialGenerationCapExceeded = "social_generation_cap_exceeded";

    /// <summary>422. Making this with Higgsfield would take a "Plan with Proton" run past the money it was given for media.</summary>
    public const string SocialGenerationRunLimit = "social_generation_run_limit";

    /// <summary>503. Higgsfield isn't set up on this server, or can't be reached.</summary>
    public const string SocialGenerationUnavailable = "social_generation_unavailable";

    /// <summary>422. A picture can't be sent to Higgsfield: it is still being prepared, it is a video, or its files are gone.</summary>
    public const string SocialGenerationSourceNotReady = "social_generation_source_not_ready";

    /// <summary>422. Only a post's place that went out can be boosted, with a goal and audience that suit it.</summary>
    public const string SocialAdNotBoostable = "social_ad_not_boostable";

    /// <summary>422. An ad campaign can't be paused, started again, stopped or tried again in the state it is in.</summary>
    public const string SocialAdLocked = "social_ad_locked";

    /// <summary>409. Proton is already planning social media posts: one "Plan with Proton" run at a time for the company.</summary>
    public const string SocialPlanBusy = "social_plan_busy";

    /// <summary>503. A research provider (Exa, Anthropic) has no key set on the server.</summary>
    public const string ResearchNotConfigured = "research_not_configured";

    /// <summary>503. A research provider didn't answer, is failing or is limiting requests; the reason is in the server log.</summary>
    public const string ResearchUnavailable = "research_unavailable";

    /// <summary>409. A Lead Search search or deeper look is already queued or running; one runs at a time.</summary>
    public const string LeadSearchBusy = "lead_search_busy";

    /// <summary>422. The search's or deeper look's estimate is more than its cap, or than what is left of the month's.</summary>
    public const string LeadSearchOverCap = "lead_search_over_cap";

    /// <summary>422. The search has already ended, so it can't be cancelled.</summary>
    public const string LeadSearchEnded = "lead_search_ended";

    /// <summary>422. A deeper look isn't offered on a lead that matches an existing client, so no client's name is sent out.</summary>
    public const string LeadIsClient = "lead_is_client";

    /// <summary>422. A deeper look isn't offered on a private person's request.</summary>
    public const string LeadPrivatePerson = "lead_private_person";

    /// <summary>409. Another Lead Search objective has this code.</summary>
    public const string LeadObjectiveCodeTaken = "lead_objective_code_taken";

    /// <summary>422. The objective's market isn't one of the Lead Search profile's markets.</summary>
    public const string LeadObjectiveMarketUnknown = "lead_objective_market_unknown";

    /// <summary>422. The profile leaves out a market that active objectives still search.</summary>
    public const string LeadSearchMarketInUse = "lead_search_market_in_use";

    /// <summary>409. This lead, enquiry or ad lead already has an opportunity: each makes one.</summary>
    public const string OpportunityExists = "opportunity_exists";

    /// <summary>422. The opportunity can't move there: it is there already, it is closed, or it is won only with its client.</summary>
    public const string OpportunityMoveRefused = "opportunity_move_refused";

    /// <summary>422. The opportunity is won or lost, so it has no next step until it is opened again.</summary>
    public const string OpportunityClosed = "opportunity_closed";

    /// <summary>422. Nobody has been contacted yet, so a contact's details or a contact made can't be kept.</summary>
    public const string OpportunityContactTooEarly = "opportunity_contact_too_early";

    /// <summary>422. A job can't open yet: it needs a must-have requirement and a closing day still ahead.</summary>
    public const string JobNotReady = "job_not_ready";

    /// <summary>422. A job's title or requirement asks about age, gender, marital status, religion, nationality, appearance, health or a photo.</summary>
    public const string JobRequirementUnfair = "job_requirement_unfair";

    /// <summary>422. The job no longer takes applications: it closed, or was never opened.</summary>
    public const string JobClosed = "job_closed";

    /// <summary>422. A job someone applied to can't be deleted, only closed: its applications are kept for their time.</summary>
    public const string JobHasApplications = "job_has_applications";

    /// <summary>422. The applicant can't be emailed: they aren't "not selected", or were already told.</summary>
    public const string ApplicantNotTold = "applicant_not_told";

    /// <summary>409. The applicant already has an application for that job.</summary>
    public const string ApplicationExists = "application_exists";

    /// <summary>422. One email address has sent as many applications today as it may.</summary>
    public const string ApplicationLimit = "application_limit";

    /// <summary>401. The demo server asks for its access code first (docs/demo.md).</summary>
    public const string DemoAccessRequired = "demo_access_required";

    /// <summary>401. The demo server's access code was wrong.</summary>
    public const string DemoAccessCodeWrong = "demo_access_code_wrong";

}
