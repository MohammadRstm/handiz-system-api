using System.Net;
using System.Text.Json.Nodes;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Data;
using ID_Indetails.api.DTO.Response.Auth;
using ID_Indetails.api.DTO.Response.Common;
using ID_Indetails.api.DTO.Response.Notifications;
using ID_Indetails.api.DTO.Response.Projects;
using ID_Indetails.api.DTO.Response.Proton;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Models;
using ID_Indetails.api.Proton.FollowUps;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace ID_Indetails.IntegrationTests.Api;

/// <summary>
/// Proton following up, with a scripted model. What a person asks it to keep track of is theirs alone, kept only from
/// their own words, and brought back to them when it falls due. A change confirmed for a later time changes nothing
/// until then, runs once as its owner if their access is what it was, and they are told how it went; they can cancel
/// it before. The minute's job is off in the tests, which run its two steps on their own rows.
/// </summary>
public class ProtonFollowUpTests(ProtonApiFactory api) : IClassFixture<ProtonApiFactory>
{
    private readonly AuthTestSteps _steps = new(api);
    private HttpClient Client => _steps.Client;

    private async Task<AuthResponse> SuperAdminAsync()
    {
        api.Anthropic.Reset();
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        return superAdmin;
    }

    private async Task<ProtonReplyResponse> AskAsync(AuthResponse who, object body)
    {
        var response = await Client.PostJsonAsync("/api/proton/messages", body, who.AccessToken);
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync());
        return await response.ReadAsync<ProtonReplyResponse>();
    }

    /// <summary>What the tool call answered by request <paramref name="request"/> returned to the model.</summary>
    private JsonNode Result(int request) => JsonNode.Parse(api.Anthropic.ToolResults(request).Single()["content"]!.GetValue<string>())!;

    private async Task<T> GetAsync<T>(AuthResponse who, string path) => await (await Client.GetAsync(path, who.AccessToken)).ReadAsync<T>();

    private Task<ProtonFollowUpsResponse> FollowUpsAsync(AuthResponse who) => GetAsync<ProtonFollowUpsResponse>(who, "/api/proton/follow-ups");

    private async Task<IReadOnlyList<NotificationResponse>> NotificationsAsync(AuthResponse who, string kind)
        => (await GetAsync<PagedResponse<NotificationResponse>>(who, "/api/notifications")).Items.Where(n => n.Kind == kind).ToList();

    private Task<HttpResponseMessage> ConfirmAsync(AuthResponse who, Guid actionId, Guid conversationId)
        => Client.PostJsonAsync($"/api/proton/actions/{actionId}/confirm", new { conversationId }, who.AccessToken);

    private async Task<T> InDbAsync<T>(Func<IdIndetailsDbContext, Task<T>> read)
    {
        await using var scope = api.Services.CreateAsyncScope();
        return await read(scope.ServiceProvider.GetRequiredService<IdIndetailsDbContext>());
    }

    private Task<ProtonAction> ActionAsync(Guid id) => InDbAsync(db => db.ProtonActions.AsNoTracking().SingleAsync(a => a.PublicId == id));

    /// <summary>Its time has come: moved to <paramref name="ago"/> before now.</summary>
    private Task<int> MakeDueAsync(Guid id, TimeSpan ago)
    {
        DateTime? at = DateTime.UtcNow - ago;
        return InDbAsync(db => db.ProtonActions.Where(a => a.PublicId == id).ExecuteUpdateAsync(s => s.SetProperty(a => a.RunAt, at)));
    }

    /// <summary>The minute's job, for one change.</summary>
    private async Task RunScheduledAsync(Guid id)
    {
        await using var scope = api.Services.CreateAsyncScope();
        (await scope.ServiceProvider.GetRequiredService<ProtonScheduledChangeRunner>().RunAsync(id)).ShouldBeTrue();
    }

    /// <summary>The minute's job, for what has fallen due.</summary>
    private async Task RaiseDueAsync()
    {
        await using var scope = api.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<ProtonCommitmentService>().RaiseDueAsync(CancellationToken.None);
    }

    private async Task<long> SeedCommitmentAsync(AuthResponse who, ProtonCommitmentKind kind, string text, DateTime? dueAt)
        => await InDbAsync(async db =>
        {
            var commitment = new ProtonCommitment
            {
                UserId = who.User.Id, Kind = kind, Text = text, DueAt = dueAt, Status = ProtonCommitmentStatus.Open, CreatedAt = DateTime.UtcNow.AddDays(-3),
            };
            db.ProtonCommitments.Add(commitment);
            await db.SaveChangesAsync();
            return commitment.Id;
        });

    private Task<HttpResponseMessage> CalendarResponseAsync(AuthResponse who, DateOnly from, DateOnly to)
        => Client.GetAsync($"/api/proton/follow-ups/calendar?from={from:yyyy-MM-dd}&to={to:yyyy-MM-dd}", who.AccessToken);

    /// <summary>A change to put <paramref name="project"/> on hold at nine on <paramref name="day"/>, proposed in a chat of its own and confirmed unless asked not to.</summary>
    private async Task<(Guid Id, Guid ConversationId)> ScheduleHoldAsync(AuthResponse who, ProjectResponse project, DateOnly day, bool confirm = true)
    {
        api.Anthropic.Reset();
        api.Anthropic.Reply(
            FakeAnthropic.ToolUse("propose_change_project_status", new { project_id = project.Id, change = "hold", run_at = $"{day:yyyy-MM-dd}T09:00" }),
            FakeAnthropic.Text("Confirm?"));
        var asked = await AskAsync(who, new { text = $"Put {project.Title} on hold on {day:yyyy-MM-dd} at 9" });
        var card = asked.PendingAction.ShouldNotBeNull();
        if (confirm)
        {
            var confirmed = await ConfirmAsync(who, card.Id, asked.ConversationId);
            confirmed.StatusCode.ShouldBe(HttpStatusCode.OK, await confirmed.Content.ReadAsStringAsync());
        }

        return (card.Id, asked.ConversationId);
    }

    private Task<ProjectStatus> ProjectStatusAsync(AuthResponse who, long projectId)
        => GetAsync<ProjectResponse>(who, $"/api/projects/{projectId}").ContinueWith(t => t.Result.Status);

    /// <summary>Tomorrow at nine, in the company's time, as Proton writes it.</summary>
    private static string TomorrowAtNine => $"{DateTime.UtcNow.AddDays(1):yyyy-MM-dd}T09:00";

    [Fact]
    public async Task Proton_keeps_track_of_what_the_user_asks_the_reply_says_so_and_the_next_question_knows_it()
    {
        var superAdmin = await SuperAdminAsync();
        var project = await new ProjectTestSteps(_steps).CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Design);
        api.Anthropic.Reply(
            FakeAnthropic.ToolUse("find", new { text = project.Title }),
            FakeAnthropic.ToolUse("keep_follow_up", new { kind = "promise", text = "Send the revised drawings", due = TomorrowAtNine, project_id = project.Id }, id: "toolu_2"),
            FakeAnthropic.Text("I'll keep track of it and remind you tomorrow at 9."),
            FakeAnthropic.Text("You promised the revised drawings for tomorrow."));

        var first = await AskAsync(superAdmin, new { text = $"I told the client of {project.Title} he'd have the revised drawings tomorrow, keep track of it" });

        Result(2)["status"]!.GetValue<string>().ShouldBe("kept");
        var kept = first.Commitments.ShouldHaveSingleItem();
        kept.Kind.ShouldBe(ProtonCommitmentChangeKind.Kept);
        (kept.Commitment.Kind, kept.Commitment.Text, kept.Commitment.Overdue).ShouldBe((ProtonCommitmentKind.Promise, "Send the revised drawings", false));
        kept.Commitment.Project.ShouldNotBeNull().Id.ShouldBe(project.Id);
        kept.Commitment.DueAt.ShouldNotBeNull().ShouldBeGreaterThan(DateTime.UtcNow);

        var listed = (await FollowUpsAsync(superAdmin)).Commitments.Single(c => c.Id == kept.Commitment.Id);
        listed.Project!.Name.ShouldBe(project.Title);

        // a new chat about the same project has it in front of the model, and the time of day to work a "tomorrow" out from
        await AskAsync(superAdmin, new { text = $"How is {project.Title} doing?" });
        var context = api.Anthropic.Requests[^1].ToJsonString();
        context.ShouldContain("What you keep track of for the user about this");
        context.ShouldContain($"#{kept.Commitment.Id} their promise");
        context.ShouldContain("Send the revised drawings");
        context.ShouldContain("Time now:");
    }

    /// <summary>
    /// With all of them in every question's context they were brought up in most answers, whatever was asked: only those
    /// about what the question names are listed, each once a chat, and the rest are a number and where to read them.
    /// </summary>
    [Fact]
    public async Task Only_what_the_question_or_the_page_is_about_is_told_once_a_chat()
    {
        var superAdmin = await SuperAdminAsync();
        var project = await new ProjectTestSteps(_steps).CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Design);
        var about = await SeedCommitmentAsync(superAdmin, ProtonCommitmentKind.WaitingOn, "The signed offer", DateTime.UtcNow.AddDays(-1));
        await InDbAsync(db => db.ProtonCommitments.Where(c => c.Id == about).ExecuteUpdateAsync(s => s.SetProperty(c => c.ProjectId, project.Id)));
        await SeedCommitmentAsync(superAdmin, ProtonCommitmentKind.Promise, "Send Quillon Partners the drawings", DateTime.UtcNow.AddDays(-2));
        api.Anthropic.Reply(
            FakeAnthropic.Text("Two are."), FakeAnthropic.Text("On track."), FakeAnthropic.Text("Still on track."), FakeAnthropic.Text("They pay late."), FakeAnthropic.Text("On track."));

        // about nothing they name: a number, and none of their words
        var first = await AskAsync(superAdmin, new { text = "Which invoices are overdue?" });
        var note = Context();
        note.ShouldContain("You keep track of 2 things for the user");
        note.ShouldContain("list_follow_ups");
        note.ShouldNotContain("The signed offer");
        note.ShouldNotContain("Quillon");

        // naming the project brings its own, and only that one
        await AskAsync(superAdmin, new { conversationId = first.ConversationId, text = $"And how is {project.Title}?" });
        note = Context();
        note.ShouldContain($"#{about} waiting on someone");
        note.ShouldContain("There is 1 more, about other things");
        note.ShouldNotContain("Quillon");

        // told once in a chat
        await AskAsync(superAdmin, new { conversationId = first.ConversationId, text = $"Is {project.Title} late?" });
        Context().ShouldContain("Nothing more to bring up in this answer");

        // a name in their own words counts too, and so does the page a new chat is asked from
        await AskAsync(superAdmin, new { conversationId = first.ConversationId, text = "How do Quillon pay?" });
        Context().ShouldContain("Send Quillon Partners the drawings");
        await AskAsync(superAdmin, new { text = "Is it on track?", page = new { area = "design", entityType = "project", entityId = project.Id } });
        Context().ShouldContain("The signed offer");
    }

    /// <summary>The app's own note with the latest question, without what earlier questions of the chat were told.</summary>
    private string Context() => api.Anthropic.Requests[^1]["messages"]!.AsArray().Last(m => m!["role"]!.GetValue<string>() == "user")!["content"]!.ToString();

    [Fact]
    public async Task Only_the_users_own_words_start_one_and_never_with_a_secret_pay_or_a_record_it_did_not_find()
    {
        var superAdmin = await SuperAdminAsync();
        var project = await new ProjectTestSteps(_steps).CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Design);
        api.Anthropic.Reply(
            FakeAnthropic.ToolUse("keep_follow_up", new { kind = "reminder", text = "The bank password is Tr0ub4dor", due = TomorrowAtNine }),
            FakeAnthropic.ToolUse("keep_follow_up", new { kind = "reminder", text = "Raise Sami's salary to 2,000 USD", due = TomorrowAtNine }, id: "toolu_2"),
            FakeAnthropic.ToolUse("keep_follow_up", new { kind = "waiting_on", text = "The signed plan", project_id = project.Id }, id: "toolu_3"),
            FakeAnthropic.ToolUse("keep_follow_up", new { kind = "reminder", text = "Call the bank" }, id: "toolu_4"),
            FakeAnthropic.Text("I couldn't keep those."));

        var reply = await AskAsync(superAdmin, new { text = "Remind me of all of that" });

        Result(1)["message"]!.GetValue<string>().ShouldContain("never kept");
        Result(2)["message"]!.GetValue<string>().ShouldContain("pay");
        Result(3)["message"]!.GetValue<string>().ShouldContain("Find the project first");
        Result(4)["message"]!.GetValue<string>().ShouldContain("needs its time");
        reply.Commitments.ShouldBeEmpty();
        (await FollowUpsAsync(superAdmin)).Commitments.ShouldNotContain(c => c.Text.Contains("bank") || c.Text.Contains("signed plan"));

        // a suggested reply the user tapped is the app's words, not theirs: nothing is kept from it
        api.Anthropic.Reset();
        api.Anthropic.Reply(
            FakeAnthropic.ToolUse("suggest_replies", new { replies = new[] { "Remind me tomorrow" } }),
            FakeAnthropic.Text("Anything else?"),
            FakeAnthropic.ToolUse("keep_follow_up", new { kind = "reminder", text = "Check the plan", due = TomorrowAtNine }),
            FakeAnthropic.Text("Noted."));
        var offered = await AskAsync(superAdmin, new { text = "Thanks" });
        await AskAsync(superAdmin, new { conversationId = offered.ConversationId, suggestion = 0 });
        Result(3)["message"]!.GetValue<string>().ShouldContain("typed or said themselves");
        (await FollowUpsAsync(superAdmin)).Commitments.ShouldNotContain(c => c.Text == "Check the plan");
    }

    [Fact]
    public async Task What_falls_due_is_told_to_its_owner_alone_a_reminder_once_and_a_promise_until_it_is_closed()
    {
        var superAdmin = await SuperAdminAsync();
        var (_, _, other) = await _steps.ActiveSuperAdminAsync();
        var reminder = await SeedCommitmentAsync(superAdmin, ProtonCommitmentKind.Reminder, "Call the bank about the transfer", DateTime.UtcNow.AddMinutes(-5));
        var promise = await SeedCommitmentAsync(superAdmin, ProtonCommitmentKind.Promise, "Send Haddad the 48,250 USD statement", DateTime.UtcNow.AddMinutes(-5));
        var later = await SeedCommitmentAsync(superAdmin, ProtonCommitmentKind.WaitingOn, "The signed permit", DateTime.UtcNow.AddDays(2));

        await RaiseDueAsync();
        await RaiseDueAsync();

        var told = await NotificationsAsync(superAdmin, NotificationKinds.ProtonFollowUp);
        told.Count(n => n.SubjectId == reminder).ShouldBe(1);
        told.Count(n => n.SubjectId == promise).ShouldBe(1);
        told.ShouldNotContain(n => n.SubjectId == later);
        told.Single(n => n.SubjectId == reminder).Payload!.Value.GetProperty("text").GetString().ShouldBe("Call the bank about the transfer");
        // a figure never travels in a notification, even the person's own
        told.Single(n => n.SubjectId == promise).Payload!.Value.GetProperty("text").ValueKind.ShouldBe(System.Text.Json.JsonValueKind.Null);
        (await NotificationsAsync(other, NotificationKinds.ProtonFollowUp)).ShouldBeEmpty();

        // the reminder did its work; the promise stays open, and overdue, until they close it
        var open = (await FollowUpsAsync(superAdmin)).Commitments;
        open.ShouldNotContain(c => c.Id == reminder);
        open.Single(c => c.Id == promise).Overdue.ShouldBeTrue();
        open.Single(c => c.Id == later).Overdue.ShouldBeFalse();
    }

    [Fact]
    public async Task People_close_their_own_and_nobody_elses()
    {
        var superAdmin = await SuperAdminAsync();
        var (_, _, other) = await _steps.ActiveSuperAdminAsync();
        var promise = await SeedCommitmentAsync(superAdmin, ProtonCommitmentKind.Promise, "Send the drawings", null);

        await (await Client.PostJsonAsync($"/api/proton/commitments/{promise}/close", new { done = true }, other.AccessToken))
            .ShouldFailWithAsync(404, ErrorCodes.NotFound);
        await (await Client.PostJsonAsync($"/api/proton/commitments/{promise}/close", new { }, superAdmin.AccessToken))
            .ShouldFailWithAsync(400, ErrorCodes.ValidationFailed);
        (await Client.PostJsonAsync($"/api/proton/commitments/{promise}/close", new { done = true }, null)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await Client.GetAsync("/api/proton/follow-ups")).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await FollowUpsAsync(other)).Commitments.ShouldNotContain(c => c.Id == promise);

        var closed = await (await Client.PostJsonAsync($"/api/proton/commitments/{promise}/close", new { done = false }, superAdmin.AccessToken))
            .ReadAsync<ProtonCommitmentResponse>();
        closed.Status.ShouldBe(ProtonCommitmentStatus.Dropped);
        (await FollowUpsAsync(superAdmin)).Commitments.ShouldNotContain(c => c.Id == promise);
    }

    /// <summary>
    /// The Calendar shows the person's own on its days (16 Dec 2026): their commitments due then, open or closed, and the
    /// changes they confirmed for then, waiting, done, missed or cancelled. Never one with no time, a day outside the
    /// range, a card that was never confirmed, or anyone else's.
    /// </summary>
    [Fact]
    public async Task The_calendar_shows_the_users_own_on_their_days_open_or_closed()
    {
        var superAdmin = await SuperAdminAsync();
        var (_, _, other) = await _steps.ActiveSuperAdminAsync();
        var project = await new ProjectTestSteps(_steps).CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Design);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var day = today.AddDays(10);
        static DateTime At(DateOnly d) => d.ToDateTime(new TimeOnly(10, 0), DateTimeKind.Utc);

        var promise = await SeedCommitmentAsync(superAdmin, ProtonCommitmentKind.Promise, "Send the drawings", At(day));
        var reminder = await SeedCommitmentAsync(superAdmin, ProtonCommitmentKind.Reminder, "Call the bank", At(day.AddDays(-1)));
        var wait = await SeedCommitmentAsync(superAdmin, ProtonCommitmentKind.WaitingOn, "The signed permit", At(day.AddDays(1)));
        await SeedCommitmentAsync(superAdmin, ProtonCommitmentKind.Promise, "With no time", null);
        await SeedCommitmentAsync(superAdmin, ProtonCommitmentKind.Promise, "After the days asked for", At(day.AddDays(6)));
        await SeedCommitmentAsync(other, ProtonCommitmentKind.Promise, "Someone else's", At(day));
        (await Client.PostJsonAsync($"/api/proton/commitments/{reminder}/close", new { done = true }, superAdmin.AccessToken)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await Client.PostJsonAsync($"/api/proton/commitments/{wait}/close", new { done = false }, superAdmin.AccessToken)).StatusCode.ShouldBe(HttpStatusCode.OK);

        var waiting = await ScheduleHoldAsync(superAdmin, project, day);
        var cancelled = await ScheduleHoldAsync(superAdmin, project, day.AddDays(2));
        (await Client.PostEmptyAsync($"/api/proton/scheduled/{cancelled.Id}/cancel", superAdmin.AccessToken)).StatusCode.ShouldBe(HttpStatusCode.OK);
        await ScheduleHoldAsync(superAdmin, project, day.AddDays(3), confirm: false);
        var refused = await ScheduleHoldAsync(superAdmin, project, day.AddDays(4), confirm: false);
        (await Client.PostJsonAsync($"/api/proton/actions/{refused.Id}/cancel", new { conversationId = refused.ConversationId }, superAdmin.AccessToken))
            .StatusCode.ShouldBe(HttpStatusCode.OK);
        var missed = await ScheduleHoldAsync(superAdmin, project, day.AddDays(5));
        await MakeDueAsync(missed.Id, TimeSpan.FromHours(13));
        await RunScheduledAsync(missed.Id);
        var ran = await ScheduleHoldAsync(superAdmin, project, day.AddDays(5));
        await MakeDueAsync(ran.Id, TimeSpan.FromMinutes(1));
        await RunScheduledAsync(ran.Id);

        var response = await CalendarResponseAsync(superAdmin, today.AddDays(-2), day.AddDays(5));
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        var calendar = await response.ReadAsync<ProtonCalendarResponse>();

        calendar.Commitments.Select(c => (c.Id, c.Status)).ShouldBe(
            [(reminder, ProtonCommitmentStatus.Done), (promise, ProtonCommitmentStatus.Open), (wait, ProtonCommitmentStatus.Dropped)]);
        calendar.Scheduled.Select(s => (s.Id, s.Status)).ShouldBe(
            [(missed.Id, ProtonActionStatus.Failed), (ran.Id, ProtonActionStatus.Succeeded), (waiting.Id, ProtonActionStatus.Scheduled), (cancelled.Id, ProtonActionStatus.Cancelled)]);
        var shown = calendar.Scheduled.Single(s => s.Id == waiting.Id);
        shown.Title.ShouldNotBeNullOrWhiteSpace();
        shown.Message.ShouldBeNull();
        calendar.Scheduled.Single(s => s.Id == missed.Id).Message.ShouldNotBeNullOrWhiteSpace();

        var theirs = await (await CalendarResponseAsync(other, today.AddDays(-2), day.AddDays(5))).ReadAsync<ProtonCalendarResponse>();
        theirs.Commitments.Select(c => c.Text).ShouldBe(["Someone else's"]);
        theirs.Scheduled.ShouldBeEmpty();
    }

    /// <summary>The Calendar's days are asked for a few weeks at a time, by someone who uses Proton.</summary>
    [Fact]
    public async Task The_calendar_reads_a_few_weeks_at_a_time_for_those_who_use_proton()
    {
        var superAdmin = await SuperAdminAsync();
        var (_, _, websiteAdmin) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Admin, DomainCodes.Website);
        var day = DateOnly.FromDateTime(DateTime.UtcNow);

        (await CalendarResponseAsync(superAdmin, day, day.AddDays(ID_Indetails.api.Validators.Proton.ProtonCalendarQueryValidator.MaxDays - 1)))
            .StatusCode.ShouldBe(HttpStatusCode.OK);
        await (await CalendarResponseAsync(superAdmin, day, day.AddDays(ID_Indetails.api.Validators.Proton.ProtonCalendarQueryValidator.MaxDays)))
            .ShouldFailWithAsync(400, ErrorCodes.ValidationFailed);
        await (await CalendarResponseAsync(superAdmin, day, day.AddDays(-1))).ShouldFailWithAsync(400, ErrorCodes.ValidationFailed);
        await (await Client.GetAsync($"/api/proton/follow-ups/calendar?from={day:yyyy-MM-dd}", superAdmin.AccessToken))
            .ShouldFailWithAsync(400, ErrorCodes.ValidationFailed);
        (await Client.GetAsync($"/api/proton/follow-ups/calendar?from={day:yyyy-MM-dd}&to={day:yyyy-MM-dd}")).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        // the website's staff don't use Proton by default
        await (await CalendarResponseAsync(websiteAdmin, day, day)).ShouldFailWithAsync(403, ErrorCodes.Forbidden);
    }

    [Fact]
    public async Task A_change_confirmed_for_later_waits_then_runs_once_as_its_owner_who_is_told()
    {
        var superAdmin = await SuperAdminAsync();
        var project = await new ProjectTestSteps(_steps).CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Design);
        api.Anthropic.Reply(
            FakeAnthropic.ToolUse("propose_change_project_status", new { project_id = project.Id, change = "hold", run_at = TomorrowAtNine }),
            FakeAnthropic.Text("This puts it on hold tomorrow at 9. Confirm?"));

        var asked = await AskAsync(superAdmin, new { text = $"Put {project.Title} on hold tomorrow morning" });

        Result(1)["runs_at"]!.GetValue<string>().ShouldEndWith("09:00");
        var card = asked.PendingAction.ShouldNotBeNull();
        card.Preview.RunAt.ShouldNotBeNull();
        var confirmed = await ConfirmAsync(superAdmin, card.Id, asked.ConversationId);
        confirmed.StatusCode.ShouldBe(HttpStatusCode.OK, await confirmed.Content.ReadAsStringAsync());
        var outcome = await confirmed.ReadAsync<ProtonActionOutcomeResponse>();
        outcome.Status.ShouldBe(ProtonActionStatus.Scheduled);
        outcome.Message.ShouldStartWith("Scheduled for");

        // nothing has changed, the card can't be confirmed twice, and the list shows it waiting
        (await ProjectStatusAsync(superAdmin, project.Id)).ShouldBe(ProjectStatus.Active);
        await (await ConfirmAsync(superAdmin, card.Id, asked.ConversationId)).ShouldFailWithAsync(409, ErrorCodes.ProtonActionNotPending);
        var waiting = (await FollowUpsAsync(superAdmin)).Scheduled.Single(s => s.Id == card.Id);
        waiting.Title.ShouldBe(card.Preview.Title);

        // its time comes: it runs as them, once
        await MakeDueAsync(card.Id, TimeSpan.FromMinutes(1));
        await RunScheduledAsync(card.Id);
        (await ProjectStatusAsync(superAdmin, project.Id)).ShouldBe(ProjectStatus.Hold);
        (await ActionAsync(card.Id)).Status.ShouldBe(ProtonActionStatus.Succeeded);
        await using (var scope = api.Services.CreateAsyncScope())
        {
            (await scope.ServiceProvider.GetRequiredService<ProtonScheduledChangeRunner>().RunAsync(card.Id)).ShouldBeFalse();
        }

        var row = await ActionAsync(card.Id);
        var told = (await NotificationsAsync(superAdmin, NotificationKinds.ProtonScheduledChange)).Where(n => n.SubjectId == row.Id).ShouldHaveSingleItem();
        told.Payload!.Value.GetProperty("status").GetString().ShouldBe("done");
        (await FollowUpsAsync(superAdmin)).Scheduled.ShouldNotContain(s => s.Id == card.Id);

        // the conversation is told too, so Proton doesn't say it is still waiting
        api.Anthropic.Reply(FakeAnthropic.Text("It was put on hold."));
        await AskAsync(superAdmin, new { conversationId = asked.ConversationId, text = "Did it happen?" });
        api.Anthropic.Requests[^1].ToJsonString().ShouldContain("was carried out at its time");
    }

    [Fact]
    public async Task A_scheduled_change_can_be_cancelled_by_its_owner_alone_and_then_never_runs()
    {
        var superAdmin = await SuperAdminAsync();
        var (_, _, other) = await _steps.ActiveSuperAdminAsync();
        var project = await new ProjectTestSteps(_steps).CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Design);
        api.Anthropic.Reply(
            FakeAnthropic.ToolUse("propose_change_project_status", new { project_id = project.Id, change = "hold", run_at = TomorrowAtNine }),
            FakeAnthropic.Text("Confirm?"),
            FakeAnthropic.ToolUse("confirm_action", new { user_said = "yes" }),
            FakeAnthropic.Text("Scheduled for tomorrow at 9."),
            FakeAnthropic.ToolUse("cancel_scheduled_change", new { action_id = Guid.Empty }),
            FakeAnthropic.Text("I couldn't find that one."));
        var asked = await AskAsync(superAdmin, new { text = $"Put {project.Title} on hold tomorrow at 9" });
        var card = asked.PendingAction.ShouldNotBeNull();

        // a yes in words schedules it, and the model is told it isn't done yet
        var yes = await AskAsync(superAdmin, new { conversationId = asked.ConversationId, text = "Yes" });
        Result(3)["status"]!.GetValue<string>().ShouldBe("scheduled");
        yes.Decided.ShouldHaveSingleItem().Status.ShouldBe(ProtonActionStatus.Scheduled);

        await AskAsync(superAdmin, new { conversationId = asked.ConversationId, text = "Cancel the other one" });
        Result(5)["status"]!.GetValue<string>().ShouldBe("not_found");

        await (await Client.PostEmptyAsync($"/api/proton/scheduled/{card.Id}/cancel", other.AccessToken)).ShouldFailWithAsync(404, ErrorCodes.ProtonActionNotFound);
        var cancelled = await (await Client.PostEmptyAsync($"/api/proton/scheduled/{card.Id}/cancel", superAdmin.AccessToken)).ReadAsync<ProtonActionOutcomeResponse>();
        cancelled.Status.ShouldBe(ProtonActionStatus.Cancelled);
        await (await Client.PostEmptyAsync($"/api/proton/scheduled/{card.Id}/cancel", superAdmin.AccessToken)).ShouldFailWithAsync(409, ErrorCodes.ProtonActionNotScheduled);

        await MakeDueAsync(card.Id, TimeSpan.FromMinutes(1));
        await using (var scope = api.Services.CreateAsyncScope())
        {
            (await scope.ServiceProvider.GetRequiredService<ProtonScheduledChangeRunner>().RunAsync(card.Id)).ShouldBeFalse();
        }

        (await ProjectStatusAsync(superAdmin, project.Id)).ShouldBe(ProjectStatus.Active);
        (await ActionAsync(card.Id)).Status.ShouldBe(ProtonActionStatus.Cancelled);
    }

    [Fact]
    public async Task A_change_found_long_after_its_time_is_not_run_and_its_owner_is_told()
    {
        var superAdmin = await SuperAdminAsync();
        var project = await new ProjectTestSteps(_steps).CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Design);
        api.Anthropic.Reply(
            FakeAnthropic.ToolUse("propose_change_project_status", new { project_id = project.Id, change = "hold", run_at = TomorrowAtNine }),
            FakeAnthropic.Text("Confirm?"));
        var asked = await AskAsync(superAdmin, new { text = $"Put {project.Title} on hold tomorrow" });
        var card = asked.PendingAction.ShouldNotBeNull();
        (await ConfirmAsync(superAdmin, card.Id, asked.ConversationId)).StatusCode.ShouldBe(HttpStatusCode.OK);

        await MakeDueAsync(card.Id, TimeSpan.FromHours(13));
        await RunScheduledAsync(card.Id);

        (await ProjectStatusAsync(superAdmin, project.Id)).ShouldBe(ProjectStatus.Active);
        var action = await ActionAsync(card.Id);
        (action.Status, action.ErrorCode).ShouldBe((ProtonActionStatus.Failed, ErrorCodes.ProtonActionMissed));
        (await NotificationsAsync(superAdmin, NotificationKinds.ProtonScheduledChange))
            .ShouldContain(n => n.Payload!.Value.GetProperty("status").GetString() == "missed");
    }

    [Fact]
    public async Task A_change_whose_owner_lost_access_meanwhile_is_not_run()
    {
        var superAdmin = await SuperAdminAsync();
        var (_, _, admin) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Admin, DomainCodes.Design);
        var project = await new ProjectTestSteps(_steps).CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Design);
        api.Anthropic.Reset();
        api.Anthropic.Reply(
            FakeAnthropic.ToolUse("propose_change_project_status", new { project_id = project.Id, change = "hold", run_at = TomorrowAtNine }),
            FakeAnthropic.Text("Confirm?"));
        var asked = await AskAsync(admin, new { text = $"Put {project.Title} on hold tomorrow" });
        var card = asked.PendingAction.ShouldNotBeNull();
        (await ConfirmAsync(admin, card.Id, asked.ConversationId)).StatusCode.ShouldBe(HttpStatusCode.OK);

        var revoked = await Client.PutJsonAsync($"/api/users/{admin.User.Id}/permissions",
            new { changes = new[] { new { code = PermissionCodes.RequirementView, action = "revoke", reason = "Test" } } }, superAdmin.AccessToken);
        revoked.IsSuccessStatusCode.ShouldBeTrue(await revoked.Content.ReadAsStringAsync());

        await MakeDueAsync(card.Id, TimeSpan.FromMinutes(1));
        await RunScheduledAsync(card.Id);

        (await ProjectStatusAsync(superAdmin, project.Id)).ShouldBe(ProjectStatus.Active);
        (await ActionAsync(card.Id)).ErrorCode.ShouldBe(ErrorCodes.ProtonActionAccessChanged);
        (await NotificationsAsync(admin, NotificationKinds.ProtonScheduledChange))
            .ShouldHaveSingleItem().Payload!.Value.GetProperty("status").GetString().ShouldBe("failed");
    }
}

/// <summary>
/// The floor under scheduling, with every family of changes switched on: a change that isn't an everyday one gets no
/// card for a later time, and Proton is told to offer a reminder instead, so the person makes it themselves.
/// </summary>
public class ProtonScheduleFloorTests(ProtonAllActionsApiFactory api) : IClassFixture<ProtonAllActionsApiFactory>
{
    private readonly AuthTestSteps _steps = new(api);
    private HttpClient Client => _steps.Client;

    private static string TomorrowAtNine => $"{DateTime.UtcNow.AddDays(1):yyyy-MM-dd}T09:00";

    private JsonNode Result(int request) => JsonNode.Parse(api.Anthropic.ToolResults(request).Single()["content"]!.GetValue<string>())!;

    [Fact]
    public async Task Only_an_everyday_change_can_be_scheduled_and_the_rest_is_offered_as_a_reminder()
    {
        api.Anthropic.Reset();
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var project = await new ProjectTestSteps(_steps).CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Design);
        api.Anthropic.Reply(
            FakeAnthropic.ToolUse("propose_project_lifecycle", new { project_id = project.Id, change = "complete", run_at = TomorrowAtNine }),
            FakeAnthropic.Text("I can't schedule that one."));

        var response = await Client.PostJsonAsync("/api/proton/messages", new { text = $"Complete {project.Title} tomorrow at 9" }, superAdmin.AccessToken);
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync());
        var asked = await response.ReadAsync<ProtonReplyResponse>();

        asked.PendingAction.ShouldBeNull();
        Result(1)["message"]!.GetValue<string>().ShouldContain("keep_follow_up");
        // the strong tools aren't offered a time at all
        var lifecycle = api.Anthropic.Requests[0]["tools"]!.AsArray().Single(t => t!["name"]?.GetValue<string>() == "propose_project_lifecycle")!;
        lifecycle["input_schema"]!["properties"]!.AsObject().ContainsKey("run_at").ShouldBeFalse();
        (await (await Client.GetAsync($"/api/projects/{project.Id}", superAdmin.AccessToken)).ReadAsync<ProjectResponse>()).Status.ShouldBe(ProjectStatus.Active);
    }
}
