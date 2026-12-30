using System.Globalization;
using System.Text.Json;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Enums;

namespace ID_Indetails.api.Business.Push;

/// <summary>What a push shows on the phone's lock screen.</summary>
public sealed record PushMessageText(string Title, string Body);

/// <summary>
/// The text of each push, written by the server. Pushes pass through Expo, Apple and Google and show on a lock screen,
/// so they are short and privacy-safe: the money kinds get a fixed neutral text and never a client's name, an amount, a
/// margin, a cost or pay (not even a project title, which can hold a client's name). Other kinds may name the project
/// and the person who acted. The in-app list keeps its own, fuller wording.
/// </summary>
public static class PushText
{
    public const int MaxPreviewLength = 100;

    private const string Someone = "Someone";
    private const string AProject = "a project";

    private static readonly IReadOnlyDictionary<string, PushMessageText> MoneyTexts = new Dictionary<string, PushMessageText>
    {
        [NotificationKinds.PaymentRecorded] = new("Payment", "Payment recorded. Open ID InDetails to see it."),
        [NotificationKinds.PocketRequested] = new("Pocket money", "A site asks for pocket money. Open ID InDetails to decide."),
        [NotificationKinds.PocketRoundOff] = new("Pocket money", "A site's profit can be rounded off into the pocket money. Open ID InDetails to see it."),
        [NotificationKinds.ChangeBlocked] = new("Project money", "A change was stopped to keep a project above zero profit. Open ID InDetails to decide."),
        [NotificationKinds.PayChangeHeld] = new("Pay", "A pay change was held to keep a project above zero profit. Open ID InDetails to decide."),
        [NotificationKinds.ProfitLow] = new("Project money", "A project is close to zero profit."),
        [NotificationKinds.ProfitAtZero] = new("Project money", "A project is at zero profit or below."),
        [NotificationKinds.InvoiceOverdue] = new("Invoices", "An invoice needs your attention."),
        [NotificationKinds.InvoiceDraftWaiting] = new("Invoices", "An invoice needs your attention."),
        [NotificationKinds.InvoiceReminderDue] = new("Invoices", "An invoice needs your attention."),
        [NotificationKinds.InvoiceSendDue] = new("Invoices", "An invoice needs your attention."),
        [NotificationKinds.InvoiceSendFailed] = new("Invoices", "An invoice couldn't be sent automatically."),
        [NotificationKinds.InvoiceIssued] = new("Billing", "Billing update. Open ID InDetails to see it."),
        [NotificationKinds.InvoiceSentAutomatically] = new("Billing", "Billing update. Open ID InDetails to see it."),
        [NotificationKinds.ProjectClosed] = new("Project money", "A project's money needs a look."),
        [NotificationKinds.ProjectCostHigh] = new("Project money", "A project's money needs a look."),
        [NotificationKinds.ClientAdded] = new("Clients", "A new client was added."),
        [NotificationKinds.PayChanged] = new("Pay and hours", "Pay and hours update."),
        [NotificationKinds.HoursShort] = new("Pay and hours", "Pay and hours update."),
        [NotificationKinds.SalaryAdvanceRequested] = new("Pay and hours", "Pay and hours update."),
        [NotificationKinds.SalaryAdvanceWithdrawn] = new("Pay and hours", "Pay and hours update."),
        [NotificationKinds.SalaryAdvanceApproved] = new("Pay and hours", "Pay and hours update."),
        [NotificationKinds.SalaryAdvanceDeclined] = new("Pay and hours", "Pay and hours update."),
        [NotificationKinds.SalaryAdvanceRecorded] = new("Pay and hours", "Pay and hours update."),
        [NotificationKinds.SalaryAdvanceUnsettled] = new("Pay and hours", "Pay and hours update."),
    };

    /// <summary>A notification's push, from its kind, who acted, its project, its payload and its digest count.</summary>
    public static PushMessageText ForNotification(string kind, string? actorName, string? projectTitle, JsonElement? payload, int count)
    {
        // The money kinds never look at the payload or the project, so nothing from them can reach the text.
        if (MoneyTexts.TryGetValue(kind, out var neutral) || PushCategories.Of(kind) == NotificationCategory.Money)
        {
            return neutral ?? new("ID InDetails", "You have a new update. Open ID InDetails to see it.");
        }

        var actor = Named(actorName, Someone);
        var project = Named(projectTitle, AProject);
        // a general meeting has no project
        var onProject = string.IsNullOrWhiteSpace(projectTitle) ? "" : $" on {project}";
        return kind switch
        {
            NotificationKinds.RequirementAssigned => new("New requirement", $"{actor} assigned you a requirement on {project}."),
            NotificationKinds.RequirementsAdded => new("New requirements", count > 1
                ? $"{count} requirements were added to {project} today."
                : $"{actor} added a requirement to {project}."),
            NotificationKinds.RequirementDone => new("Requirement done", $"{actor} completed a requirement on {project}."),
            NotificationKinds.RequirementDueSoon => new("Due tomorrow", $"A requirement on {project} is due tomorrow."),
            NotificationKinds.RequirementOverdue => new("Requirement overdue", $"A requirement on {project} is past its deadline."),

            NotificationKinds.WorkLogged => new("Work logged", $"{actor} logged work on {project}."),
            NotificationKinds.WorkDigest => WorkDigest(payload, actor, project, count),
            NotificationKinds.EntryComment => new("New comment", $"{actor} commented on your work on {project}."),
            NotificationKinds.LogDepartmentBlocked => new("Hours waiting", count > 1
                ? $"{count} logs on {project} wait for {Named(Text(payload, "departmentName"), "a department")} to be added."
                : $"{actor}'s hours on {project} wait for {Named(Text(payload, "departmentName"), "their department")} to be added."),
            NotificationKinds.WorkEntryReleased => Bool(payload, "released") == false
                ? new("Hours not added", $"Your hours waiting on {project} couldn't be added. Open ID InDetails to see why and log them again.")
                : new("Hours added", count > 1
                    ? $"{count} of your logs waiting on {project} went through."
                    : $"Your hours waiting on {project} went through."),
            NotificationKinds.WeeklySummary => new("Your week", "Last week's summary is ready."),
            NotificationKinds.HoursExcused => new("Hours excused", "Some of your hours were excused."),
            NotificationKinds.HoursExcuseReduced => Bool(payload, "wholeMonth") == true
                ? new("Hours logged in an excused month", $"{actor} logged hours in a month you excused in full. The excuse stays: remove it if it no longer applies.")
                : new("Excuse reduced", $"{actor} logged hours an excuse you gave stood in for, so the excuse gave way."),
            NotificationKinds.MonthReopened => new("Month open for logging", Text(payload, "monthName") is { } name
                ? $"You can log your hours for {name} until {Text(payload, "openUntilName") ?? "the day it closes"}."
                : "A past month is open for logging again."),
            NotificationKinds.HoursMissed => new("Hours to log", Date(payload, "day") is { } day
                ? $"You logged less than {Day(day)} asked for. You can still log it this month."
                : "You logged less than a working day asked for. You can still log it this month."),
            NotificationKinds.HoursReminder => new("Log your hours", $"{Named(Text(payload, "senderName"), actor)} wants you to log your hours for this week now."),
            NotificationKinds.HoursMissedList => new("Hours to log", Date(payload, "day") is { } listed
                ? $"Some people logged less than {Day(listed)} asked for."
                : "Some people logged less than a working day asked for."),
            NotificationKinds.ScheduleChanged => new("Schedule changed", Date(payload, "effectiveFrom") is { } from
                ? $"Your working schedule changes from {Day(from)}."
                : "Your working schedule changed."),
            NotificationKinds.HolidayAdded => new("Company holiday", $"{Named(Text(payload, "name"), "A holiday")} is a company holiday{OnDays(payload)}."),
            NotificationKinds.HolidayChanged => new("Holiday changed", $"{Named(Text(payload, "name"), "A company holiday")} is now{OnDays(payload)}."),
            NotificationKinds.HolidayRemoved => new("Holiday removed", $"{Named(Text(payload, "name"), "A company holiday")}{OnDays(payload)} is no longer a company holiday."),

            // BOQ drafts: who and which, never the amounts
            NotificationKinds.BoqSubmitted => new("BOQ submitted", $"{Named(Text(payload, "authorName"), actor)} submitted {Named(Text(payload, "title"), "a BOQ draft")} on {project}."),
            NotificationKinds.BoqDraftEdited => new("BOQ draft changed", $"{Named(Text(payload, "editorName"), actor)} changed your BOQ draft {Named(Text(payload, "title"), "")} on {Named(Text(payload, "projectTitle"), AProject)}."),

            // social media: who and when; a post's text isn't put on a lock screen
            NotificationKinds.SocialPostSubmitted => Bool(payload, "changed") == true
                ? new("Post to approve", $"{actor} changed a scheduled post. It waits for approval again.")
                : new("Post to approve", $"{actor} sent a post for approval."),
            NotificationKinds.SocialPostApproved => new("Post approved", Date(payload, "day") is { } goesOut
                ? $"{actor} approved your post. It goes out on {Day(goesOut)}{At(payload)}."
                : $"{actor} approved your post. It is going out now."),
            NotificationKinds.SocialPostReturned => new("Post sent back", $"{actor} sent your post back to drafts."),
            NotificationKinds.SocialPostPublished => new("Post published", $"A post is out{On(payload)}."),
            NotificationKinds.SocialPostFailed => Bool(payload, "partly") == true
                ? new("Post needs a look", "A post went out only in part. Open ID InDetails to see what is left.")
                : new("Post not published", "A post couldn't be published. Open ID InDetails to see why."),
            NotificationKinds.SocialPostMissed => new("Post missed", "A scheduled post came too late to send. Open ID InDetails to send it or set a new time."),
            NotificationKinds.SocialConnectionProblem => new("Social media", "The connection to Facebook and Instagram needs attention."),
            NotificationKinds.SocialPostsScheduledByProton => new(
                "Posts scheduled",
                Property(payload, "count") is { ValueKind: JsonValueKind.Number } posts && posts.GetInt32() > 1
                    ? $"{actor} scheduled {posts.GetInt32()} posts through Proton. Open ID InDetails to look, or to move them back to drafts."
                    : $"{actor} scheduled a post through Proton. Open ID InDetails to look, or to move it back to drafts."),
            NotificationKinds.SocialPlanDone => PlanDone(payload),
            NotificationKinds.SocialGenerationDone => GenerationDone(payload),

            // The person's own note to themselves: shown as they wrote it, unless it holds a figure (then the server
            // left it out of the payload). A scheduled change is never named: its title can hold a client's name.
            NotificationKinds.ProtonFollowUp => new(
                Text(payload, "kind") switch { "promise" => "You said you would", "waiting_on" => "Still waiting on", _ => "Reminder" },
                Text(payload, "text") is { } words && Business.Proton.ProtonCommitmentRules.SafeOnLockScreen(words) && Preview(words) is { } line
                    ? line
                    : "Something you asked Proton to keep track of is due. Open ID InDetails to see it."),
            NotificationKinds.ProtonScheduledChange => Text(payload, "status") switch
            {
                "done" => new("Proton", "A change you scheduled was carried out. Open ID InDetails to see it."),
                "partly" => new("Proton", "A change you scheduled was only carried out in part. Open ID InDetails to see what is left."),
                "uncertain" => new("Proton", "A change you scheduled may not have been carried out. Open ID InDetails to check it."),
                _ => new("Proton", "A change you scheduled wasn't carried out. Open ID InDetails to see why."),
            },
            NotificationKinds.TalentApplications => new(
                "New applications",
                (count > 1 ? $"{count} new applications" : "A new application") + (Text(payload, "job") is { } job ? $" for {job}." : " to work with us.")),

            // ads: never an amount on a lock screen; leads: never a person's details
            NotificationKinds.SocialAdRejected => new("Ad refused", $"Meta refused the ad {Named(Text(payload, "name"), "of a boost")}. Open ID InDetails to see why."),
            NotificationKinds.SocialAdFinished => new("Boost ended", $"The boost {Named(Text(payload, "name"), "")} has ended. Its results are in ID InDetails."),
            NotificationKinds.SocialAdCapReached => new("Ad spending cap", "This month's ad spend reached its cap. Open ID InDetails to see it."),
            NotificationKinds.SocialLeadReceived => new(
                "New lead",
                Property(payload, "count") is { ValueKind: JsonValueKind.Number } leads && leads.GetInt32() > 1
                    ? $"{leads.GetInt32()} new leads{FromCampaign(payload)}."
                    : $"A new lead{FromCampaign(payload)}."),
            // lead search: how it ended and how many leads qualified, never a lead's name
            NotificationKinds.LeadSearchFinished => LeadSearchFinished(payload),
            // an opportunity: never the company, the work or the step, which can hold a person's name
            NotificationKinds.OpportunityStepDue => new("Next step due", "An opportunity's next step is due today. Open ID InDetails to see it."),

            // time off: who and when, never why or whether it is paid
            NotificationKinds.TimeOffRequested => new("Time off", $"{Named(Text(payload, "name"), Someone)} asks for time off{From(payload)}."),
            NotificationKinds.TimeOffUndecided => new("Time off", $"{Named(Text(payload, "name"), Someone)}'s time off{From(payload)} is still undecided."),
            NotificationKinds.TimeOffWithdrawn => new("Time off", $"{Named(Text(payload, "name"), Someone)} took back their request for time off."),
            NotificationKinds.TimeOffApproved => new("Time off", $"Your time off{From(payload)} was approved."),
            NotificationKinds.TimeOffDeclined => new("Time off", $"Your request for time off{From(payload)} was declined."),
            NotificationKinds.TimeOffRejected => new("Time off", "Your time off was taken back from today."),
            NotificationKinds.TimeOffChanged => new("Time off changed", Date(payload, "firstDay") is { } first && Date(payload, "lastDay") is { } last
                ? $"Your time off is now from {Day(first)} to {Day(last)}."
                : "Your time off was changed."),
            NotificationKinds.TimeOffExpired => new("Time off", $"Your request for time off{From(payload)} expired undecided."),
            NotificationKinds.TimeOffStarts => new("Off today", Date(payload, "lastDay") is { } until
                ? $"{Named(Text(payload, "name"), Someone)} is off until {Day(until)}."
                : $"{Named(Text(payload, "name"), Someone)} is off today."),
            NotificationKinds.TimeOffBack => new("Back at work", $"{Named(Text(payload, "name"), Someone)} is back at work today."),
            NotificationKinds.TimeOffEnded => new("Time off", $"{Named(Text(payload, "name"), Someone)}'s time off was cut short."),
            NotificationKinds.TimeOffOnline => new("On time off, but online", $"{Named(Text(payload, "name"), Someone)} is on time off but is using the app."),
            NotificationKinds.TimeOffHours => new("Hours on a day off", $"{Named(Text(payload, "name"), Someone)} logged hours on a day of their time off. They wait for your approval."),
            NotificationKinds.TimeOffHoursDecided => Bool(payload, "approved") == false
                ? new("Hours turned down", $"Your hours on a day of your time off, on {project}, were turned down.")
                : new("Hours approved", Bool(payload, "asOvertime") == true
                    ? $"Your hours on a day of your time off, on {project}, were approved as overtime."
                    : $"Your hours on a day of your time off, on {project}, were approved."),

            NotificationKinds.ProjectCreated => new("New project", $"{actor} added {project}."),
            NotificationKinds.ProjectStatusChanged => new("Project update", StatusChange(Text(payload, "change"), project)),
            NotificationKinds.ProjectOwnerSet => new("Project owner", $"You're now the owner of {project}."),
            NotificationKinds.ProjectNearlyDone => new("Nearly done", Int(payload, "progressPct") is { } pct
                ? $"{project} is {pct}% done."
                : $"{project} is nearly done."),
            NotificationKinds.ProjectIdle => new("No recent work", Int(payload, "days") is { } days
                ? $"{project} has had no work for {days} days."
                : $"{project} has had no work for a while."),

            NotificationKinds.MeetingScheduled => new("Meeting set", $"{actor} set a meeting on {project}."),
            NotificationKinds.MeetingInvited => new("Meeting", $"{actor} invited you to a meeting{onProject}."),
            NotificationKinds.MeetingMoved => new("Meeting moved", $"{actor} moved a meeting you're in{onProject}."),
            NotificationKinds.MeetingCancelled => new("Meeting cancelled", $"{actor} cancelled a meeting you were in{onProject}."),
            NotificationKinds.MeetingSoon => new("Meeting soon", Text(payload, "startTime") is { } time
                ? $"Your meeting{onProject} starts at {time}."
                : $"Your meeting{onProject} starts soon."),

            NotificationKinds.MaterialsAdded => new("Expenses added", Int(payload, "count") is > 1 and var expenses
                ? $"{actor} added {expenses} expenses on {project}."
                : $"{actor} added an expense on {project}."),
            NotificationKinds.LabourWeekSubmitted => new("Labour week", LabourWeek(payload, actor, project)),

            NotificationKinds.InvitationAccepted => new("New colleague", $"{actor} accepted the invitation and joined."),
            NotificationKinds.RoleChanged => new("Your role changed", Role(Text(payload, "to")) is { } role
                ? $"You're now {role}."
                : "Your role changed."),
            NotificationKinds.DomainChanged => new("You moved", Domain(Text(payload, "to")) is { } domain
                ? $"You're now in {domain}."
                : "You moved to the other domain."),
            NotificationKinds.TeamChanged => new("Your department changed", HasValue(payload, "teamId")
                ? "You were moved to another department."
                : "You were taken out of your department."),
            NotificationKinds.PermissionsChanged => new("Permissions changed", "Your permissions changed."),

            // the client portal: who and where, never what they wrote
            NotificationKinds.PortalClientMessage => new("Client message", count > 1
                ? $"{count} new client messages in {project}."
                : $"{Named(Text(payload, "authorName"), Someone)} wrote in {project}'s client chat."),
            NotificationKinds.PortalClientComment => new("Client comment", count > 1
                ? $"{count} new client comments on {Text(payload, "itemTitle") ?? "a file"} in {project}."
                : $"{Named(Text(payload, "authorName"), Someone)} commented on {Text(payload, "itemTitle") ?? "a file"} in {project}."),
            NotificationKinds.PortalMention => new("Mentioned", $"{Named(Text(payload, "authorName"), Someone)} mentioned you in {project}'s client portal."),

            // the team's comments on project files: who and which file, never the text
            NotificationKinds.ProjectFileComment => new("File comment",
                $"{Named(Text(payload, "authorName"), actor)} commented on {Named(Text(payload, "fileTitle"), "a file")} in {project}."),

            _ => new("ID InDetails", "You have a new notification."),
        };
    }

    /// <summary>A chat message: who sent it and the start of what they wrote.</summary>
    /// <param name="teamName">Null for a direct message.</param>
    /// <param name="voiceOnly">The message's only attachment is a voice note.</param>
    public static PushMessageText ForMessage(string senderName, string? teamName, string? body, string messageKind, bool hasAttachments, bool mentioned, bool voiceOnly = false)
    {
        var sender = Named(senderName, Someone);
        var preview = Preview(body) ?? AttachmentPreview(hasAttachments, voiceOnly);
        if (teamName is null)
        {
            return new(sender, preview);
        }

        var title = messageKind == MessageKinds.TaskComment
            ? $"{sender} commented on a task in {teamName}"
            : mentioned ? $"{sender} mentioned you in {teamName}" : $"{sender} in {teamName}";
        return new(title, preview);
    }

    /// <summary>"Announcements", with who wrote it before the preview.</summary>
    public static PushMessageText ForAnnouncement(string senderName, string? body, bool hasAttachments, bool voiceOnly = false)
        => new("Announcements", $"{Named(senderName, Someone)}: {Preview(body) ?? AttachmentPreview(hasAttachments, voiceOnly)}");

    private static string AttachmentPreview(bool hasAttachments, bool voiceOnly)
        => voiceOnly ? "Sent a voice message." : hasAttachments ? "Sent a photo or video." : "Sent a message.";

    public static PushMessageText LogReminder()
        => new("Log your hours", "Your working day ends soon and some of today's hours aren't logged yet.");

    public static PushMessageText LabourWeekReminder(string? projectTitle)
        => new("Labour week", $"This week's labour on {Named(projectTitle, AProject)} isn't reported yet.");

    /// <summary>One line of at most <see cref="MaxPreviewLength"/> characters, or null when there is no text.</summary>
    public static string? Preview(string? body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return null;
        }

        var line = string.Join(' ', body.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return line.Length <= MaxPreviewLength ? line : line[..(MaxPreviewLength - 1)].TrimEnd() + "…";
    }

    private static PushMessageText WorkDigest(JsonElement? payload, string actor, string project, int count)
    {
        var latest = Named(Text(payload, "latestName"), actor);
        var on = Named(Text(payload, "projectTitle"), project);
        return new("Work logged today", count > 1
            ? $"{count} entries so far today, the latest by {latest} on {on}."
            : $"{latest} logged work on {on}.");
    }

    private static string LabourWeek(JsonElement? payload, string actor, string project)
    {
        var verb = Bool(payload, "updated") == true ? "updated" : "submitted";
        return Date(payload, "weekStart") is { } week
            ? $"{actor} {verb} the labour week of {Day(week)} on {project}."
            : $"{actor} {verb} a labour week on {project}.";
    }

    private static string StatusChange(string? change, string project) => change switch
    {
        "hold" => $"{project} was put on hold.",
        "resume" => $"{project} was resumed.",
        "complete" => $"{project} was completed.",
        "reopen" => $"{project} was reopened.",
        _ => $"{project} changed status.",
    };

    private static string? Role(string? code) => code switch
    {
        RoleCodes.SuperAdmin => "a super admin",
        RoleCodes.Admin => "an admin",
        RoleCodes.Employee => "an employee",
        RoleCodes.Staff => "support staff",
        _ => null,
    };

    private static string? Domain(string? code) => code switch
    {
        DomainCodes.Design => "Design",
        DomainCodes.Execution => "Execution",
        DomainCodes.Website => "Website",
        DomainCodes.Social => "Social media",
        DomainCodes.Leads => "Lead Search",
        DomainCodes.Talent => "Talent",
        _ => null,
    };

    private static string Named(string? value, string fallback) => string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();

    private static string Day(DateOnly day) => day.ToString("d MMM", CultureInfo.InvariantCulture);

    /// <summary>" on 1 Jan", or " from 1 Jan to 3 Jan" for a holiday of several days.</summary>
    private static string OnDays(JsonElement? payload) => (Date(payload, "firstDay"), Date(payload, "lastDay")) switch
    {
        ({ } first, { } last) when last > first => $" from {Day(first)} to {Day(last)}",
        ({ } first, _) => $" on {Day(first)}",
        _ => "",
    };

    private static string From(JsonElement? payload) => Date(payload, "firstDay") is { } first ? $" from {Day(first)}" : "";

    /// <summary>" at 09:30", from a payload's company-time <c>time</c>.</summary>
    private static string At(JsonElement? payload) => Text(payload, "time") is { Length: > 0 } time ? $" at {time}" : "";

    /// <summary>" on Facebook and Instagram", from a payload's <c>platforms</c>.</summary>
    private static string FromCampaign(JsonElement? payload) => Text(payload, "campaign") is { Length: > 0 } campaign ? $" from {campaign}" : "";

    private static string On(JsonElement? payload) => Text(payload, "platforms") is { Length: > 0 } platforms ? $" on {platforms}" : "";

    /// <summary>"Proton scheduled 9 posts for 3 campaigns", or why it didn't finish.</summary>
    private static PushMessageText GenerationDone(JsonElement? payload)
    {
        var from = Named(Text(payload, "name"), "a library picture");
        return Text(payload, "status") switch
        {
            "done" => new("Media ready", $"Higgsfield made what you asked from {from}. It is in the library."),
            "refused" => new("Media refused", $"Higgsfield's moderation refused what you asked from {from}."),
            _ => new("Media not made", $"Higgsfield couldn't make what you asked from {from}. Open the library to see why."),
        };
    }

    private static PushMessageText PlanDone(JsonElement? payload)
    {
        var posts = Int(payload, "postsScheduled") ?? 0;
        var campaigns = Int(payload, "campaigns") ?? 0;
        var scheduled = $"{posts} post{(posts == 1 ? "" : "s")}";
        return Text(payload, "status") switch
        {
            "stopped" => new("Plan stopped", $"The plan with Proton was stopped after {scheduled}. Open the Calendar to see them."),
            "failed" => new("Plan not finished", $"Proton couldn't plan every campaign: it scheduled {scheduled}. Open the Calendar to see why."),
            _ => new("Plan ready", $"Proton scheduled {scheduled} for {campaigns} campaign{(campaigns == 1 ? "" : "s")}. They wait for approval on the Calendar."),
        };
    }

    private static PushMessageText LeadSearchFinished(JsonElement? payload)
    {
        var ended = Text(payload, "status");
        if (Text(payload, "kind") == "deeper_look")
        {
            return ended == "completed"
                ? new("Deeper look done", "The deeper look at a lead is done. Open ID InDetails to read it.")
                : new("Deeper look stopped", "A deeper look at a lead didn't finish. Open ID InDetails to see why.");
        }

        if (ended == "cancelled") return new("Lead search cancelled", "A lead search was cancelled.");
        if (ended != "completed") return new("Lead search stopped", "A lead search didn't finish. Open ID InDetails to see why.");
        var found = Int(payload, "qualified") switch
        {
            null or 0 => "No qualified lead was found",
            1 => "1 qualified lead was found",
            var n => $"{n} qualified leads were found",
        };
        var capped = Text(payload, "stopReason") is { Length: > 0 } ? ", before the search reached its cost cap" : "";
        return new("Lead search done", $"{found}{capped}. Open ID InDetails to look.");
    }

    private static JsonElement? Property(JsonElement? payload, string name)
        => payload is { ValueKind: JsonValueKind.Object } p && p.TryGetProperty(name, out var value) ? value : null;

    private static string? Text(JsonElement? payload, string name)
        => Property(payload, name) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;

    private static int? Int(JsonElement? payload, string name)
        => Property(payload, name) is { ValueKind: JsonValueKind.Number } value && value.TryGetDecimal(out var number)
            ? (int)Math.Round(number, MidpointRounding.AwayFromZero)
            : null;

    private static bool? Bool(JsonElement? payload, string name) => Property(payload, name)?.ValueKind switch
    {
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        _ => null,
    };

    private static bool HasValue(JsonElement? payload, string name)
        => Property(payload, name) is { ValueKind: not JsonValueKind.Null and not JsonValueKind.Undefined };

    private static DateOnly? Date(JsonElement? payload, string name)
        => DateOnly.TryParseExact(Text(payload, name), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null;
}
