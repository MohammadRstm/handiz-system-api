using ID_Indetails.api.Business.Auth;
using ID_Indetails.api.Constants;

namespace ID_Indetails.api.Business.Notifications;

/// <summary>
/// The permission a notification was sent under because of what it says (someone's hours, money, salaries). It is
/// checked again whenever the notification is read, so someone who has lost it no longer sees what it told them.
/// </summary>
public static class NotificationAccess
{
    private static readonly IReadOnlyDictionary<string, string> SentUnder = new Dictionary<string, string>
    {
        [NotificationKinds.WorkLogged] = PermissionCodes.WorkEntryViewAll,
        [NotificationKinds.WorkDigest] = PermissionCodes.WorkEntryViewAll,
        [NotificationKinds.HoursMissedList] = PermissionCodes.WorkEntryViewAll,
        [NotificationKinds.HoursShort] = PermissionCodes.SalaryView,
        [NotificationKinds.ProjectClosed] = PermissionCodes.FinancialView,
        [NotificationKinds.ProjectCostHigh] = PermissionCodes.FinancialView,
        [NotificationKinds.InvoiceIssued] = PermissionCodes.FinancialView,
        [NotificationKinds.InvoiceOverdue] = PermissionCodes.FinancialView,
        [NotificationKinds.InvoiceDraftWaiting] = PermissionCodes.FinancialView,
        [NotificationKinds.PaymentRecorded] = PermissionCodes.FinancialView,
        [NotificationKinds.PocketRequested] = PermissionCodes.FinancialView,
        [NotificationKinds.PocketRoundOff] = PermissionCodes.FinancialView,
        [NotificationKinds.ChangeBlocked] = PermissionCodes.FinancialView,
        [NotificationKinds.PayChangeHeld] = PermissionCodes.EmployeePayManage,
        [NotificationKinds.ProfitLow] = PermissionCodes.FinancialView,
        [NotificationKinds.ProfitAtZero] = PermissionCodes.FinancialView,
        [NotificationKinds.TimeOffRequested] = PermissionCodes.TimeOffDecide,
        [NotificationKinds.TimeOffUndecided] = PermissionCodes.TimeOffDecide,
        [NotificationKinds.TimeOffWithdrawn] = PermissionCodes.TimeOffDecide,
        [NotificationKinds.TimeOffEnded] = PermissionCodes.TimeOffDecide,
        [NotificationKinds.TimeOffOnline] = PermissionCodes.TimeOffDecide,
        [NotificationKinds.TimeOffHours] = PermissionCodes.TimeOffDecide,
        [NotificationKinds.SalaryAdvanceRequested] = PermissionCodes.SalaryAdvanceManage,
        [NotificationKinds.SalaryAdvanceWithdrawn] = PermissionCodes.SalaryAdvanceManage,
        [NotificationKinds.SalaryAdvanceUnsettled] = PermissionCodes.SalaryAdvanceManage,
        [NotificationKinds.SocialPostSubmitted] = PermissionCodes.SocialPublish,
        [NotificationKinds.SocialConnectionProblem] = PermissionCodes.SocialPublish,
        [NotificationKinds.SocialPlanDone] = PermissionCodes.SocialPublish,
        [NotificationKinds.SocialGenerationDone] = PermissionCodes.SocialManage,
        [NotificationKinds.SocialAdRejected] = PermissionCodes.SocialAdsManage,
        [NotificationKinds.SocialAdFinished] = PermissionCodes.SocialAdsManage,
        [NotificationKinds.SocialAdCapReached] = PermissionCodes.SocialAdsManage,
        [NotificationKinds.SocialLeadReceived] = PermissionCodes.SocialLeadsView,
        [NotificationKinds.OpportunityStepDue] = PermissionCodes.OpportunityView,
        [NotificationKinds.TalentApplications] = PermissionCodes.TalentView,
        [NotificationKinds.ProtonFollowUp] = PermissionCodes.ProtonUse,
        [NotificationKinds.ProtonScheduledChange] = PermissionCodes.ProtonUse,
    };

    /// <summary>The kinds <paramref name="reader"/> may no longer read.</summary>
    public static IReadOnlyList<string> HiddenKinds(UserAccess reader)
        => SentUnder.Where(k => !reader.Has(k.Value)).Select(k => k.Key).ToList();
}
