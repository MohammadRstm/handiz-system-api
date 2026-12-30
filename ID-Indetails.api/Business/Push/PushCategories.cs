using ID_Indetails.api.Constants;
using ID_Indetails.api.Enums;

namespace ID_Indetails.api.Business.Push;

/// <summary>
/// The category of each push kind (what a person can mute) and the Android channel it goes on. The phone app creates
/// the channels; their names are part of the app's contract.
/// </summary>
public static class PushCategories
{
    /// <summary>The log-your-hours reminder: it belongs to no category, so it can't be muted.</summary>
    public const string RemindersChannel = "reminders";

    /// <summary>Everything sent during the person's quiet hours: low importance, no sound.</summary>
    public const string QuietChannel = "quiet";

    private static readonly IReadOnlyDictionary<string, NotificationCategory> ByKind = new Dictionary<string, NotificationCategory>
    {
        [NotificationKinds.WorkLogged] = NotificationCategory.Work,
        [NotificationKinds.WorkDigest] = NotificationCategory.Work,
        [NotificationKinds.EntryComment] = NotificationCategory.Work,
        [NotificationKinds.LogDepartmentBlocked] = NotificationCategory.Work,
        [NotificationKinds.WorkEntryReleased] = NotificationCategory.Work,
        [NotificationKinds.WeeklySummary] = NotificationCategory.Work,
        [NotificationKinds.HoursExcused] = NotificationCategory.Work,
        [NotificationKinds.HoursExcuseReduced] = NotificationCategory.Work,
        [NotificationKinds.MonthReopened] = NotificationCategory.Work,
        [NotificationKinds.ScheduleChanged] = NotificationCategory.Work,
        [NotificationKinds.HoursMissed] = NotificationCategory.Work,
        [NotificationKinds.HoursReminder] = NotificationCategory.Work,
        [NotificationKinds.HoursMissedList] = NotificationCategory.Work,
        [NotificationKinds.HolidayAdded] = NotificationCategory.Work,
        [NotificationKinds.HolidayChanged] = NotificationCategory.Work,
        [NotificationKinds.HolidayRemoved] = NotificationCategory.Work,

        [NotificationKinds.RequirementAssigned] = NotificationCategory.Requirements,
        [NotificationKinds.RequirementsAdded] = NotificationCategory.Requirements,
        [NotificationKinds.RequirementDone] = NotificationCategory.Requirements,
        [NotificationKinds.RequirementDueSoon] = NotificationCategory.Requirements,
        [NotificationKinds.RequirementOverdue] = NotificationCategory.Requirements,

        [NotificationKinds.ProjectCreated] = NotificationCategory.Projects,
        [NotificationKinds.ProjectStatusChanged] = NotificationCategory.Projects,
        [NotificationKinds.ProjectOwnerSet] = NotificationCategory.Projects,
        [NotificationKinds.ProjectNearlyDone] = NotificationCategory.Projects,
        [NotificationKinds.ProjectIdle] = NotificationCategory.Projects,

        [NotificationKinds.MeetingScheduled] = NotificationCategory.Meetings,
        [NotificationKinds.MeetingInvited] = NotificationCategory.Meetings,
        [NotificationKinds.MeetingMoved] = NotificationCategory.Meetings,
        [NotificationKinds.MeetingCancelled] = NotificationCategory.Meetings,
        [NotificationKinds.MeetingSoon] = NotificationCategory.Meetings,

        [NotificationKinds.MaterialsAdded] = NotificationCategory.Sites,
        [NotificationKinds.BoqSubmitted] = NotificationCategory.Sites,
        [NotificationKinds.BoqDraftEdited] = NotificationCategory.Sites,
        [NotificationKinds.LabourWeekSubmitted] = NotificationCategory.Sites,
        [PushKinds.LabourWeekReminder] = NotificationCategory.Sites,

        [NotificationKinds.InvoiceIssued] = NotificationCategory.Money,
        [NotificationKinds.InvoiceSentAutomatically] = NotificationCategory.Money,
        [NotificationKinds.InvoiceSendDue] = NotificationCategory.Money,
        [NotificationKinds.InvoiceSendFailed] = NotificationCategory.Money,
        [NotificationKinds.InvoiceReminderDue] = NotificationCategory.Money,
        [NotificationKinds.InvoiceOverdue] = NotificationCategory.Money,
        [NotificationKinds.InvoiceDraftWaiting] = NotificationCategory.Money,
        [NotificationKinds.PaymentRecorded] = NotificationCategory.Money,
        [NotificationKinds.PocketRequested] = NotificationCategory.Money,
        [NotificationKinds.PocketRoundOff] = NotificationCategory.Money,
        [NotificationKinds.ChangeBlocked] = NotificationCategory.Money,
        [NotificationKinds.PayChangeHeld] = NotificationCategory.Money,
        [NotificationKinds.ProfitLow] = NotificationCategory.Money,
        [NotificationKinds.ProfitAtZero] = NotificationCategory.Money,
        [NotificationKinds.ProjectClosed] = NotificationCategory.Money,
        [NotificationKinds.ProjectCostHigh] = NotificationCategory.Money,
        [NotificationKinds.ClientAdded] = NotificationCategory.Money,
        [NotificationKinds.PayChanged] = NotificationCategory.Money,
        [NotificationKinds.HoursShort] = NotificationCategory.Money,
        [NotificationKinds.SalaryAdvanceRequested] = NotificationCategory.Money,
        [NotificationKinds.SalaryAdvanceWithdrawn] = NotificationCategory.Money,
        [NotificationKinds.SalaryAdvanceApproved] = NotificationCategory.Money,
        [NotificationKinds.SalaryAdvanceDeclined] = NotificationCategory.Money,
        [NotificationKinds.SalaryAdvanceRecorded] = NotificationCategory.Money,
        [NotificationKinds.SalaryAdvanceUnsettled] = NotificationCategory.Money,

        [NotificationKinds.InvitationAccepted] = NotificationCategory.People,
        [NotificationKinds.RoleChanged] = NotificationCategory.People,
        [NotificationKinds.DomainChanged] = NotificationCategory.People,
        [NotificationKinds.TeamChanged] = NotificationCategory.People,
        [NotificationKinds.PermissionsChanged] = NotificationCategory.People,
        [NotificationKinds.TimeOffRequested] = NotificationCategory.People,
        [NotificationKinds.TimeOffWithdrawn] = NotificationCategory.People,
        [NotificationKinds.TimeOffApproved] = NotificationCategory.People,
        [NotificationKinds.TimeOffDeclined] = NotificationCategory.People,
        [NotificationKinds.TimeOffRejected] = NotificationCategory.People,
        [NotificationKinds.TimeOffChanged] = NotificationCategory.People,
        [NotificationKinds.TimeOffExpired] = NotificationCategory.People,
        [NotificationKinds.TimeOffUndecided] = NotificationCategory.People,
        [NotificationKinds.TimeOffStarts] = NotificationCategory.People,
        [NotificationKinds.TimeOffBack] = NotificationCategory.People,
        [NotificationKinds.TimeOffEnded] = NotificationCategory.People,
        [NotificationKinds.TimeOffOnline] = NotificationCategory.People,
        [NotificationKinds.TimeOffHours] = NotificationCategory.People,
        [NotificationKinds.TimeOffHoursDecided] = NotificationCategory.People,

        [PushKinds.Message] = NotificationCategory.Messages,
        [NotificationKinds.PortalClientMessage] = NotificationCategory.Messages,
        [NotificationKinds.PortalClientComment] = NotificationCategory.Messages,
        [NotificationKinds.PortalMention] = NotificationCategory.Messages,
        [NotificationKinds.ProjectFileComment] = NotificationCategory.Messages,

        [NotificationKinds.SocialPostSubmitted] = NotificationCategory.Social,
        [NotificationKinds.SocialPostApproved] = NotificationCategory.Social,
        [NotificationKinds.SocialPostReturned] = NotificationCategory.Social,
        [NotificationKinds.SocialPostPublished] = NotificationCategory.Social,
        [NotificationKinds.SocialPostFailed] = NotificationCategory.Social,
        [NotificationKinds.SocialPostMissed] = NotificationCategory.Social,
        [NotificationKinds.SocialConnectionProblem] = NotificationCategory.Social,
        [NotificationKinds.SocialAdRejected] = NotificationCategory.Social,
        [NotificationKinds.SocialAdFinished] = NotificationCategory.Social,
        [NotificationKinds.SocialAdCapReached] = NotificationCategory.Social,
        [NotificationKinds.SocialLeadReceived] = NotificationCategory.Social,
        [NotificationKinds.SocialPostsScheduledByProton] = NotificationCategory.Social,
        [NotificationKinds.SocialPlanDone] = NotificationCategory.Social,
        [NotificationKinds.SocialGenerationDone] = NotificationCategory.Social,

        [NotificationKinds.LeadSearchFinished] = NotificationCategory.Projects,
        [NotificationKinds.OpportunityStepDue] = NotificationCategory.Projects,
        [NotificationKinds.TalentApplications] = NotificationCategory.People,

        // what a person asked Proton to bring back to them, and how a change they scheduled went
        [NotificationKinds.ProtonFollowUp] = NotificationCategory.Work,
        [NotificationKinds.ProtonScheduledChange] = NotificationCategory.Work,
    };

    /// <summary>Null for the log-your-hours reminder, and for a kind this API doesn't know.</summary>
    public static NotificationCategory? Of(string kind) => ByKind.TryGetValue(kind, out var category) ? category : null;

    /// <summary>
    /// The Android channel outside quiet hours: the category's, or <see cref="RemindersChannel"/>. Social media has no
    /// channel of its own in the phone app yet, and a push on a channel a phone doesn't have is never shown, so its
    /// pushes go on the reminders channel until the app adds one.
    /// </summary>
    public static string ChannelOf(string kind) => Of(kind) switch
    {
        NotificationCategory.Work => "work",
        NotificationCategory.Requirements => "requirements",
        NotificationCategory.Projects => "projects",
        NotificationCategory.Meetings => "meetings",
        NotificationCategory.Sites => "sites",
        NotificationCategory.Money => "money",
        NotificationCategory.People => "people",
        NotificationCategory.Messages => "messages",
        _ => RemindersChannel,
    };
}
