using System.Reflection;
using System.Text.Json;
using ID_Indetails.api.Business.Push;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Enums;
using Shouldly;

namespace ID_Indetails.UnitTests.Business;

public class PushTextTests
{
    /// <summary>Every kind the API writes to <c>notifications.kind</c>.</summary>
    public static readonly IReadOnlyList<string> AllKinds = typeof(NotificationKinds)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Where(f => f.IsLiteral)
        .Select(f => (string)f.GetRawConstantValue()!)
        .ToList();

    public static TheoryData<string> Kinds() => new(AllKinds);

    public static TheoryData<string> MoneyKinds() => new(AllKinds.Where(k => PushCategories.Of(k) == NotificationCategory.Money));

    /// <summary>A payload holding everything a lock screen must never show.</summary>
    private static readonly JsonElement Revealing = JsonDocument.Parse("""
        {
          "name": "Haddad Holdings", "organisation": "Haddad Holdings SAL", "number": "INV-2026-031", "invoiceNumber": "INV-2026-031",
          "amount": 48250.75, "marginPct": 17.4, "usedPct": 91, "to": "accounts@haddad.example", "sendTo": "accounts@haddad.example",
          "projectTitle": "Villa Haddad", "isInitial": true, "dueOn": "2026-10-01", "effectiveFrom": "2026-10-01", "month": "2026-09",
          "count": 3, "people": [{ "id": 4, "name": "Sami Khoury", "shortMinutes": 615 }]
        }
        """).RootElement;

    [Fact]
    public void There_are_102_notification_kinds_and_each_has_its_own_text()
    {
        AllKinds.Count.ShouldBe(102);
        foreach (var kind in AllKinds)
        {
            var text = PushText.ForNotification(kind, "Rana Haddad", "Villa Haddad", Revealing, 2);
            text.Title.ShouldNotBeNullOrWhiteSpace(kind);
            text.Body.ShouldNotBeNullOrWhiteSpace(kind);
            text.Body.ShouldNotBe("You have a new notification.", kind);
        }
    }

    [Fact]
    public void An_opportunitys_next_step_names_nothing_on_a_lock_screen()
    {
        var payload = JsonDocument.Parse("""{ "name": "Villa Haddad", "organisation": "Haddad Holdings", "step": "Call Sami Khoury" }""").RootElement;
        var text = PushText.ForNotification(NotificationKinds.OpportunityStepDue, null, null, payload, 1);
        text.ShouldBe(PushText.ForNotification(NotificationKinds.OpportunityStepDue, null, null, null, 1));
        text.Title.ShouldBe("Next step due");
    }

    [Theory]
    [MemberData(nameof(MoneyKinds))]
    public void Money_kinds_never_show_a_client_an_amount_a_margin_or_pay(string kind)
    {
        var text = PushText.ForNotification(kind, "Rana Haddad", "Villa Haddad", Revealing, 3);
        var shown = text.Title + " " + text.Body;

        foreach (var secret in new[] { "Haddad", "INV-", "48250", "48,250", "17.4", "91", "@", "Sami", "615", "Villa", "2026" })
        {
            shown.ShouldNotContain(secret, Case.Sensitive, $"{kind}: {shown}");
        }

        // the same text whatever the notification says
        PushText.ForNotification(kind, null, null, null, 1).ShouldBe(text);
    }

    [Fact]
    public void Money_kinds_get_the_agreed_neutral_lock_screen_texts()
    {
        string Body(string kind) => PushText.ForNotification(kind, "Rana", "Villa Haddad", Revealing, 1).Body;

        AllKinds.Count(k => PushCategories.Of(k) == NotificationCategory.Money).ShouldBe(25);
        Body(NotificationKinds.PaymentRecorded).ShouldBe("Payment recorded. Open ID InDetails to see it.");
        Body(NotificationKinds.PocketRequested).ShouldBe("A site asks for pocket money. Open ID InDetails to decide.");
        Body(NotificationKinds.PocketRoundOff).ShouldBe("A site's profit can be rounded off into the pocket money. Open ID InDetails to see it.");
        Body(NotificationKinds.ChangeBlocked).ShouldBe("A change was stopped to keep a project above zero profit. Open ID InDetails to decide.");
        Body(NotificationKinds.PayChangeHeld).ShouldBe("A pay change was held to keep a project above zero profit. Open ID InDetails to decide.");
        Body(NotificationKinds.ProfitLow).ShouldBe("A project is close to zero profit.");
        Body(NotificationKinds.ProfitAtZero).ShouldBe("A project is at zero profit or below.");
        Body(NotificationKinds.InvoiceOverdue).ShouldBe("An invoice needs your attention.");
        Body(NotificationKinds.InvoiceDraftWaiting).ShouldBe("An invoice needs your attention.");
        Body(NotificationKinds.InvoiceReminderDue).ShouldBe("An invoice needs your attention.");
        Body(NotificationKinds.InvoiceSendDue).ShouldBe("An invoice needs your attention.");
        Body(NotificationKinds.InvoiceSendFailed).ShouldBe("An invoice couldn't be sent automatically.");
        Body(NotificationKinds.InvoiceIssued).ShouldBe("Billing update. Open ID InDetails to see it.");
        Body(NotificationKinds.InvoiceSentAutomatically).ShouldBe("Billing update. Open ID InDetails to see it.");
        Body(NotificationKinds.ProjectClosed).ShouldBe("A project's money needs a look.");
        Body(NotificationKinds.ProjectCostHigh).ShouldBe("A project's money needs a look.");
        Body(NotificationKinds.ClientAdded).ShouldBe("A new client was added.");
        Body(NotificationKinds.PayChanged).ShouldBe("Pay and hours update.");
        Body(NotificationKinds.HoursShort).ShouldBe("Pay and hours update.");
        Body(NotificationKinds.SalaryAdvanceUnsettled).ShouldBe("Pay and hours update.");
        Body(NotificationKinds.SalaryAdvanceRecorded).ShouldBe("Pay and hours update.");
        Body(NotificationKinds.SalaryAdvanceDeclined).ShouldBe("Pay and hours update.");
        Body(NotificationKinds.SalaryAdvanceApproved).ShouldBe("Pay and hours update.");
        Body(NotificationKinds.SalaryAdvanceWithdrawn).ShouldBe("Pay and hours update.");
        Body(NotificationKinds.SalaryAdvanceRequested).ShouldBe("Pay and hours update.");
    }

    [Fact]
    public void Other_kinds_name_the_project_and_who_acted()
    {
        PushText.ForNotification(NotificationKinds.RequirementAssigned, "Rana", "Villa Haddad", null, 1)
            .ShouldBe(new PushMessageText("New requirement", "Rana assigned you a requirement on Villa Haddad."));
        PushText.ForNotification(NotificationKinds.MaterialsAdded, "Sami", "Tower B", JsonDocument.Parse("""{"count":4}""").RootElement, 1)
            .Body.ShouldBe("Sami added 4 expenses on Tower B.");
        PushText.ForNotification(NotificationKinds.LabourWeekSubmitted, "Sami", "Tower B",
                JsonDocument.Parse("""{"weekStart":"2026-10-05","updated":true}""").RootElement, 1)
            .Body.ShouldBe("Sami updated the labour week of 5 Oct on Tower B.");
        PushText.ForNotification(NotificationKinds.ProjectStatusChanged, "Rana", "Tower B", JsonDocument.Parse("""{"change":"hold"}""").RootElement, 1)
            .Body.ShouldBe("Tower B was put on hold.");
        PushText.ForNotification(NotificationKinds.RequirementsAdded, "Rana", "Tower B", null, 3)
            .Body.ShouldBe("3 requirements were added to Tower B today.");
        PushText.ForNotification(NotificationKinds.RoleChanged, "Rana", null, JsonDocument.Parse("""{"to":"admin"}""").RootElement, 1)
            .Body.ShouldBe("You're now an admin.");
    }

    [Fact]
    public void A_file_comment_names_who_which_file_and_where_but_never_the_text()
    {
        var payload = JsonDocument.Parse("""{"projectTitle":"Villa Haddad","fileTitle":"Living room","authorName":"Rana Haddad","text":"Darker sofa?"}""").RootElement;

        PushText.ForNotification(NotificationKinds.ProjectFileComment, "Rana Haddad", "Villa Haddad", payload, 2)
            .ShouldBe(new PushMessageText("File comment", "Rana Haddad commented on Living room in Villa Haddad."));
        PushText.ForNotification(NotificationKinds.ProjectFileComment, null, null, null, 1).Body.ShouldBe("Someone commented on a file in a project.");
        PushCategories.Of(NotificationKinds.ProjectFileComment).ShouldBe(NotificationCategory.Messages);
        PushTarget.ForNotification(NotificationKinds.ProjectFileComment, 7, DomainCodes.Design, "item", 12, payload).ShouldBe(PushTarget.Notifications);
    }

    [Fact]
    public void A_company_holiday_names_itself_and_its_days()
    {
        var oneDay = JsonDocument.Parse("""{"name":"Independence Day","firstDay":"2026-11-22","lastDay":"2026-11-22"}""").RootElement;
        var severalDays = JsonDocument.Parse("""{"name":"Eid al-Adha","firstDay":"2027-05-16","lastDay":"2027-05-18"}""").RootElement;

        PushText.ForNotification(NotificationKinds.HolidayAdded, "Rana", null, oneDay, 1)
            .ShouldBe(new PushMessageText("Company holiday", "Independence Day is a company holiday on 22 Nov."));
        PushText.ForNotification(NotificationKinds.HolidayChanged, "Rana", null, severalDays, 1)
            .ShouldBe(new PushMessageText("Holiday changed", "Eid al-Adha is now from 16 May to 18 May."));
        PushText.ForNotification(NotificationKinds.HolidayRemoved, "Rana", null, oneDay, 1)
            .ShouldBe(new PushMessageText("Holiday removed", "Independence Day on 22 Nov is no longer a company holiday."));
        PushText.ForNotification(NotificationKinds.HolidayAdded, null, null, null, 1).Body.ShouldBe("A holiday is a company holiday.");
        PushCategories.Of(NotificationKinds.HolidayAdded).ShouldBe(NotificationCategory.Work);
        PushTarget.ForNotification(NotificationKinds.HolidayAdded, null, null, "holiday", 3, oneDay).ShouldBe(PushTarget.Notifications);
    }

    [Fact]
    public void Missing_names_read_naturally()
        => PushText.ForNotification(NotificationKinds.WorkLogged, null, " ", null, 1).Body.ShouldBe("Someone logged work on a project.");

    [Fact]
    public void A_message_shows_its_sender_and_a_one_line_preview()
    {
        PushText.ForMessage("Rana", null, "Can you send\n\nthe  drawings?", MessageKinds.Text, false, false)
            .ShouldBe(new PushMessageText("Rana", "Can you send the drawings?"));
        PushText.ForMessage("Rana", "Site team", "On my way", MessageKinds.Text, false, mentioned: false).Title.ShouldBe("Rana in Site team");
        PushText.ForMessage("Rana", "Site team", "@Sami look", MessageKinds.Text, false, mentioned: true).Title.ShouldBe("Rana mentioned you in Site team");
        PushText.ForMessage("Rana", "Site team", "Fix the joint", MessageKinds.TaskComment, false, true).Title.ShouldBe("Rana commented on a task in Site team");
        PushText.ForMessage("Rana", null, null, MessageKinds.Text, hasAttachments: true, false).Body.ShouldBe("Sent a photo or video.");
    }

    [Fact]
    public void A_voice_note_with_no_text_is_a_voice_message()
    {
        PushText.ForMessage("Rana", null, null, MessageKinds.Text, hasAttachments: true, false, voiceOnly: true).Body.ShouldBe("Sent a voice message.");
        PushText.ForAnnouncement("Rana", null, hasAttachments: true, voiceOnly: true).Body.ShouldBe("Rana: Sent a voice message.");
        // the words, when there are any, still come first
        PushText.ForMessage("Rana", null, "Listen", MessageKinds.Text, hasAttachments: true, false, voiceOnly: true).Body.ShouldBe("Listen");
    }

    [Fact]
    public void An_announcement_is_titled_Announcements_and_names_who_wrote_it()
    {
        PushText.ForAnnouncement("Rana", "Closed on\nFriday", false).ShouldBe(new PushMessageText("Announcements", "Rana: Closed on Friday"));
        PushText.ForAnnouncement("Rana", null, hasAttachments: true).Body.ShouldBe("Rana: Sent a photo or video.");
    }

    [Fact]
    public void A_long_message_is_cut_to_100_characters()
    {
        var preview = PushText.Preview(new string('a', 300))!;

        preview.Length.ShouldBe(PushText.MaxPreviewLength);
        preview.ShouldEndWith("…");
        PushText.Preview("   ").ShouldBeNull();
    }

    [Fact]
    public void A_meeting_names_its_project_and_a_reminder_its_start_but_never_the_topic()
    {
        var payload = JsonDocument.Parse("""{"topic":"Haddad budget","startTime":"14:30"}""").RootElement;

        PushText.ForNotification(NotificationKinds.MeetingSoon, null, "Villa Haddad", payload, 1)
            .ShouldBe(new PushMessageText("Meeting soon", "Your meeting on Villa Haddad starts at 14:30."));
        PushText.ForNotification(NotificationKinds.MeetingSoon, null, null, payload, 1).Body.ShouldBe("Your meeting starts at 14:30.");
        PushText.ForNotification(NotificationKinds.MeetingSoon, null, null, null, 1).Body.ShouldBe("Your meeting starts soon.");
        PushText.ForNotification(NotificationKinds.MeetingInvited, "Rana", "Tower B", payload, 1).Body.ShouldBe("Rana invited you to a meeting on Tower B.");
        PushText.ForNotification(NotificationKinds.MeetingInvited, "Rana", null, payload, 1).Body.ShouldBe("Rana invited you to a meeting.");
        PushCategories.Of(NotificationKinds.MeetingSoon).ShouldBe(NotificationCategory.Meetings);
    }

    [Fact]
    public void A_follow_up_shows_the_persons_own_words_unless_they_hold_a_figure_and_a_scheduled_change_is_never_named()
    {
        static JsonElement Payload(string json) => JsonDocument.Parse(json).RootElement;

        PushText.ForNotification(NotificationKinds.ProtonFollowUp, null, null, Payload("""{"kind":"reminder","text":"Call the bank about the transfer","again":false}"""), 1)
            .ShouldBe(new PushMessageText("Reminder", "Call the bank about the transfer"));
        PushText.ForNotification(NotificationKinds.ProtonFollowUp, null, null, Payload("""{"kind":"promise","text":"Send the drawings to the client"}"""), 1)
            .Title.ShouldBe("You said you would");
        PushText.ForNotification(NotificationKinds.ProtonFollowUp, null, null, Payload("""{"kind":"waiting_on","text":"The signed permit"}"""), 1)
            .Title.ShouldBe("Still waiting on");

        // the server leaves a text with a figure out of the payload; one that slipped through is still not shown
        const string hidden = "Something you asked Proton to keep track of is due. Open ID InDetails to see it.";
        PushText.ForNotification(NotificationKinds.ProtonFollowUp, null, null, Payload("""{"kind":"reminder","text":null}"""), 1).Body.ShouldBe(hidden);
        PushText.ForNotification(NotificationKinds.ProtonFollowUp, null, null, Payload("""{"kind":"reminder","text":"Ask Haddad for the 48,250 USD"}"""), 1).Body.ShouldBe(hidden);

        var done = PushText.ForNotification(NotificationKinds.ProtonScheduledChange, null, "Villa Haddad",
            Payload("""{"title":"Archive Haddad Holdings","status":"done","message":"Haddad Holdings is archived."}"""), 1);
        done.Body.ShouldBe("A change you scheduled was carried out. Open ID InDetails to see it.");
        foreach (var status in new[] { "failed", "missed" })
        {
            var text = PushText.ForNotification(NotificationKinds.ProtonScheduledChange, null, null,
                Payload($$"""{"title":"Archive Haddad Holdings","status":"{{status}}","message":"Your access changed."}"""), 1);
            text.Body.ShouldBe("A change you scheduled wasn't carried out. Open ID InDetails to see why.");
            (text.Title + text.Body).ShouldNotContain("Haddad");
        }

        // made in part, or no one knows: never said to be done, or not done
        foreach (var status in new[] { "partly", "uncertain" })
        {
            var text = PushText.ForNotification(NotificationKinds.ProtonScheduledChange, null, null,
                Payload($$"""{"title":"Archive Haddad Holdings","status":"{{status}}","message":"Check it."}"""), 1);
            text.Body.ShouldNotContain("was carried out.");
            text.Body.ShouldNotContain("wasn't carried out");
            (text.Title + text.Body).ShouldNotContain("Haddad");
        }

        PushCategories.Of(NotificationKinds.ProtonFollowUp).ShouldBe(NotificationCategory.Work);
        PushCategories.Of(NotificationKinds.ProtonScheduledChange).ShouldBe(NotificationCategory.Work);
    }

    [Fact]
    public void Reminders_have_their_own_texts()
    {
        PushText.LogReminder().Title.ShouldBe("Log your hours");
        PushText.LabourWeekReminder("Tower B").Body.ShouldBe("This week's labour on Tower B isn't reported yet.");
    }
}
