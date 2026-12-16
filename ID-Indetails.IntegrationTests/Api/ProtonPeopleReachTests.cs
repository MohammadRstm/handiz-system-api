using System.Net;
using System.Text.Json.Nodes;
using ID_Indetails.api.Constants;
using ID_Indetails.api.DTO.Response.Auth;
using ID_Indetails.api.DTO.Response.Company;
using ID_Indetails.api.DTO.Response.Employees;
using ID_Indetails.api.DTO.Response.Proton;
using ID_Indetails.api.DTO.Response.TimeOff;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Proton.Actions;
using Shouldly;

namespace ID_Indetails.IntegrationTests.Api;

/// <summary>
/// What Proton reaches in the company area and among people, with a scripted model: excused hours paid or not, time
/// off, holidays and the company calendar, who isn't logging, people lists, the company's settings and Proton's own
/// admin reads. Each action goes through its service, and only on the user's Confirm; each read only for those the
/// endpoint lets in. Pay never reaches the model.
/// </summary>
public class ProtonPeopleReachTests(ProtonAllActionsApiFactory api) : IClassFixture<ProtonAllActionsApiFactory>
{
    private readonly AuthTestSteps _steps = new(api);
    private HttpClient Client => _steps.Client;

    /// <param name="said">What the user typed: values only the user may give must come from it.</param>
    private async Task<(ProtonReplyResponse Reply, JsonNode Result)> ProposeAsync(AuthResponse who, string tool, object input, string said = "Please make that change.")
    {
        api.Anthropic.Reset();
        api.Anthropic.Reply(FakeAnthropic.ToolUse(tool, input), FakeAnthropic.Text("Here is the change for you to confirm."));
        var response = await Client.PostJsonAsync("/api/proton/messages", new { text = said }, who.AccessToken);
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync());
        var result = JsonNode.Parse(api.Anthropic.ToolResults(1).Single()["content"]!.GetValue<string>())!;
        return (await response.ReadAsync<ProtonReplyResponse>(), result);
    }

    /// <summary>What a read tool gives the model (its whole result: <c>data</c>, or <c>error</c> and <c>message</c>).</summary>
    private async Task<JsonNode> ReadAsync(AuthResponse who, string tool, object input)
    {
        api.Anthropic.Reset();
        api.Anthropic.Reply(FakeAnthropic.ToolUse(tool, input), FakeAnthropic.Text("Here it is."));
        var response = await Client.PostJsonAsync("/api/proton/messages", new { text = "Show me." }, who.AccessToken);
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync());
        return JsonNode.Parse(api.Anthropic.ToolResults(1).Single()["content"]!.GetValue<string>())!;
    }

    /// <param name="typed">What the user types on the strongest card: the name it shows.</param>
    private async Task<ProtonActionOutcomeResponse> ConfirmAsync(AuthResponse who, ProtonReplyResponse reply, string? typed = null)
    {
        var card = reply.PendingAction.ShouldNotBeNull();
        var response = await Client.PostJsonAsync($"/api/proton/actions/{card.Id}/confirm", new { reply.ConversationId, typed }, who.AccessToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return await response.ReadAsync<ProtonActionOutcomeResponse>();
    }

    private async Task<T> OkAsync<T>(Task<HttpResponseMessage> request)
    {
        var response = await request;
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync());
        return await response.ReadAsync<T>();
    }

    private static string Change(ProtonReplyResponse reply, string label)
        => reply.PendingAction.ShouldNotBeNull().Preview.Changes.Single(c => c.Label == label).After;

    private static DateOnly Today => WorkEntryTestSteps.CompanyDay(DateTime.UtcNow);

    private static string Day(DateOnly day) => day.ToString("yyyy-MM-dd");

    private async Task<TimeOffResponse> MyRequestAsync(AuthResponse employee, long id)
        => (await OkAsync<List<TimeOffResponse>>(Client.GetAsync("/api/me/time-off", employee.AccessToken))).Single(r => r.Id == id);

    /// <summary>A week of time off from <paramref name="daysAhead"/> days on, asked in the app: it always holds working days.</summary>
    private Task<TimeOffResponse> AskAsync(AuthResponse employee, int daysAhead, int length = 7)
        => OkAsync<TimeOffResponse>(Client.PostJsonAsync("/api/me/time-off",
            new { firstDay = Day(Today.AddDays(daysAhead)), lastDay = Day(Today.AddDays(daysAhead + length - 1)), reason = "Family wedding" },
            employee.AccessToken));

    /// <summary>A request in list_time_off, looked for page by page: other classes' requests share the database.</summary>
    private Task<JsonNode?> ListedAsync(AuthResponse who, string view, long id) => ListedAsync(who, view, r => r["id"]!.GetValue<long>() == id);

    private async Task<JsonNode?> ListedAsync(AuthResponse who, string view, Func<JsonNode, bool> match)
    {
        for (var page = 1; page <= 20; page++)
        {
            var data = (await ReadAsync(who, "list_time_off", new { view, page }))["data"]!;
            if (data["requests"]!.AsArray().FirstOrDefault(r => match(r!)) is { } found)
            {
                return found;
            }

            if (!data["more"]!.GetValue<bool>())
            {
                return null;
            }
        }

        return null;
    }

    [Fact]
    public async Task An_excuse_is_paid_or_unpaid_only_as_the_user_said_and_keeps_their_note()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var (_, _, designer) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Employee, DomainCodes.Design);
        var month = WorkEntryTestSteps.CompanyDay(DateTime.UtcNow).ToString("yyyy-MM");
        // excuses are read from the person's salary for the month, as the Salaries page shows them
        await _steps.SetJoinedOnAsync(designer.User.Id, "2026-01-01");
        await OkAsync<JsonNode>(Client.PostJsonAsync($"/api/employees/{designer.User.Id}/pay",
            new { amount = 1760m, currency = "USD", effectiveFrom = "2026-01-01" }, superAdmin.AccessToken));

        // the user didn't say whether it is paid: Proton is sent back to ask, and nothing is proposed
        var (unsaidCard, unsaid) = await ProposeAsync(superAdmin, "propose_hour_excuse", new { user_id = designer.User.Id, month, minutes = 45 });
        unsaidCard.PendingAction.ShouldBeNull();
        unsaid["message"]!.GetValue<string>().ShouldContain("paid or unpaid");

        var (card, _) = await ProposeAsync(superAdmin, "propose_hour_excuse",
            new { user_id = designer.User.Id, month, minutes = 45, is_paid = false, note = "Left early for a family matter" },
            "Excuse 45 minutes of her hours this month, unpaid: she left early for a family matter");
        Change(card, "Paid").ShouldBe("unpaid");
        Change(card, "Note").ShouldBe("Left early for a family matter");
        card.PendingAction!.Preview.Note!.ShouldContain("taken off their pay");
        var done = await ConfirmAsync(superAdmin, card);
        done.Status.ShouldBe(ProtonActionStatus.Succeeded, done.Message);

        var excuses = (await ReadAsync(superAdmin, "list_hour_excuses", new { user_id = designer.User.Id, month }))["data"]!.AsArray();
        var excuse = excuses.Single(e => e!["minutes"]?.GetValue<int>() == 45)!;
        excuse["is_paid"]!.GetValue<bool>().ShouldBeFalse();
        excuse["note"]!.GetValue<string>().ShouldBe("Left early for a family matter");

        // a paid one says so too
        var (paid, _) = await ProposeAsync(superAdmin, "propose_hour_excuse", new { user_id = designer.User.Id, month, minutes = 30, is_paid = true },
            "Excuse 30 minutes, paid");
        Change(paid, "Paid").ShouldBe("paid");
        paid.PendingAction!.Preview.Changes.ShouldNotContain(c => c.Label == "Note");
        await ConfirmAsync(superAdmin, paid);
        (await ReadAsync(superAdmin, "list_hour_excuses", new { user_id = designer.User.Id, month }))["data"]!.AsArray()
            .Single(e => e!["minutes"]?.GetValue<int>() == 30)!["is_paid"]!.GetValue<bool>().ShouldBeTrue();
    }

    [Fact]
    public async Task A_design_employee_asks_for_their_own_time_off_and_takes_it_back_through_cards()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var (_, _, designer) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Employee, DomainCodes.Design);
        var first = Today.AddDays(12);
        var last = Today.AddDays(18);

        // the reason is the user's to give: without one Proton is sent back to ask
        var (noReason, refused) = await ProposeAsync(designer, "propose_my_time_off", new { step = "ask", first_day = Day(first), last_day = Day(last) });
        noReason.PendingAction.ShouldBeNull();
        refused["message"]!.GetValue<string>().ShouldContain("why");

        var (ask, _) = await ProposeAsync(designer, "propose_my_time_off",
            new { step = "ask", first_day = Day(first), last_day = Day(last), reason = "My sister's wedding abroad" },
            "Ask for time off for my sister's wedding abroad");
        Change(ask, "Reason").ShouldBe("My sister's wedding abroad");
        Change(ask, "Status").ShouldBe("waiting for a super admin");
        (await OkAsync<List<TimeOffResponse>>(Client.GetAsync("/api/me/time-off", designer.AccessToken))).ShouldBeEmpty();

        var asked = await ConfirmAsync(designer, ask);
        asked.Status.ShouldBe(ProtonActionStatus.Succeeded, asked.Message);
        var request = (await OkAsync<List<TimeOffResponse>>(Client.GetAsync("/api/me/time-off", designer.AccessToken))).Single();
        request.Status.ShouldBe(TimeOffStatus.Pending);
        request.FirstDay.ShouldBe(first);

        var mine = (await ReadAsync(designer, "list_my_time_off", new { }))["data"]!["requests"]!.AsArray().Single()!;
        mine["status"]!.GetValue<string>().ShouldBe("pending");
        mine["reason"]!.GetValue<string>().ShouldBe("My sister's wedding abroad");

        // the same days again overlap their own request: refused before any card
        var (twice, overlap) = await ProposeAsync(designer, "propose_my_time_off",
            new { step = "ask", first_day = Day(first), last_day = Day(first), reason = "Again" });
        twice.PendingAction.ShouldBeNull();
        overlap["message"]!.GetValue<string>().ShouldContain("already asked");

        var (withdraw, _) = await ProposeAsync(designer, "propose_my_time_off", new { step = "withdraw", request_id = request.Id });
        Change(withdraw, "Status").ShouldBe("withdrawn");
        (await MyRequestAsync(designer, request.Id)).Status.ShouldBe(TimeOffStatus.Pending);
        await ConfirmAsync(designer, withdraw);
        (await MyRequestAsync(designer, request.Id)).Status.ShouldBe(TimeOffStatus.Withdrawn);

        // super admins log no hours and ask for no time off: the tool isn't theirs
        var (notTheirs, denied) = await ProposeAsync(superAdmin, "propose_my_time_off",
            new { step = "ask", first_day = Day(first), last_day = Day(last), reason = "Holiday" });
        notTheirs.PendingAction.ShouldBeNull();
        denied["message"]!.GetValue<string>().ShouldContain("isn't available");
    }

    [Fact]
    public async Task A_super_admin_decides_time_off_paid_only_as_said_on_a_card_naming_the_person()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var (_, _, designer) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Employee, DomainCodes.Design);
        var asked = await AskAsync(designer, 10);

        var listed = (await ListedAsync(superAdmin, "pending", asked.Id)).ShouldNotBeNull();
        var name = listed["person"]!.GetValue<string>();
        listed["reason"]!.GetValue<string>().ShouldBe("Family wedding");
        listed["working_days"]!.GetValue<int>().ShouldBe(5);

        // an employee doesn't decide time off, nor read the requests
        (await ReadAsync(designer, "list_time_off", new { }))["message"]!.GetValue<string>().ShouldContain("isn't available");

        // paid or unpaid is never assumed
        var (unsaid, refused) = await ProposeAsync(superAdmin, "propose_time_off_decision", new { step = "approve", request_id = asked.Id });
        unsaid.PendingAction.ShouldBeNull();
        refused["message"]!.GetValue<string>().ShouldContain("paid or unpaid");

        var (approve, _) = await ProposeAsync(superAdmin, "propose_time_off_decision",
            new { step = "approve", request_id = asked.Id, is_paid = false }, "Approve it, unpaid");
        var card = approve.PendingAction!;
        card.Preview.Confirm.ShouldBe(ProtonConfirm.Typed);
        card.Preview.Phrase.ShouldBe(name);
        Change(approve, "Paid").ShouldBe("unpaid");
        Change(approve, "Working days").ShouldBe("5 working days");
        Change(approve, "Their reason").ShouldBe("Family wedding");
        card.Preview.Note!.ShouldContain("comes off their salary");
        (await MyRequestAsync(designer, asked.Id)).Status.ShouldBe(TimeOffStatus.Pending);

        var approved = await ConfirmAsync(superAdmin, approve, name);
        approved.Status.ShouldBe(ProtonActionStatus.Succeeded, approved.Message);
        var mine = await MyRequestAsync(designer, asked.Id);
        mine.Status.ShouldBe(TimeOffStatus.Approved);
        mine.IsPaid.ShouldBe(false);

        // anyone signed in sees who is off and until when, never whether it is paid
        var away = (await ReadAsync(superAdmin, "who_is_away", new { from = Day(asked.FirstDay) }))["data"]!;
        var off = away["away"]!.AsArray().Single(a => a!["user_id"]!.GetValue<long>() == designer.User.Id)!;
        off["name"]!.GetValue<string>().ShouldBe(name);
        off["last_day"]!.GetValue<string>().ShouldBe(Day(asked.LastDay));
        off.AsObject().ShouldNotContainKey("is_paid");

        // correcting the pay needs the user's reason, which the person is told
        var (noReason, why) = await ProposeAsync(superAdmin, "propose_time_off_decision", new { step = "change", request_id = asked.Id, is_paid = true });
        noReason.PendingAction.ShouldBeNull();
        why["message"]!.GetValue<string>().ShouldContain("why");
        var (change, _) = await ProposeAsync(superAdmin, "propose_time_off_decision",
            new { step = "change", request_id = asked.Id, is_paid = true, note = "Agreed as paid leave after all" }, "Make it paid: agreed as paid leave after all");
        var paidChange = change.PendingAction!.Preview.Changes.Single(c => c.Label == "Paid");
        paidChange.Before.ShouldBe("unpaid");
        paidChange.After.ShouldBe("paid");
        await ConfirmAsync(superAdmin, change, name);
        (await MyRequestAsync(designer, asked.Id)).IsPaid.ShouldBe(true);

        // taken back before it starts: no day of it is taken
        var (reject, _) = await ProposeAsync(superAdmin, "propose_time_off_decision", new { step = "reject", request_id = asked.Id });
        reject.PendingAction!.Preview.Changes.Single(c => c.Label == "Days off").After.ShouldBe("none");
        await ConfirmAsync(superAdmin, reject, name);
        (await MyRequestAsync(designer, asked.Id)).Status.ShouldBe(TimeOffStatus.Rejected);

        // a second request is declined, with the user's note
        var second = await AskAsync(designer, 30, 3);
        var (decline, _) = await ProposeAsync(superAdmin, "propose_time_off_decision",
            new { step = "decline", request_id = second.Id, note = "Deadline week" }, "Decline it: deadline week");
        Change(decline, "Note").ShouldBe("Deadline week");
        await ConfirmAsync(superAdmin, decline, name);
        var declined = await MyRequestAsync(designer, second.Id);
        declined.Status.ShouldBe(TimeOffStatus.Declined);
        declined.DecisionNote.ShouldBe("Deadline week");
    }

    [Fact]
    public async Task A_support_staff_members_time_off_is_recorded_paid_or_unpaid_as_said()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var monthStart = new DateOnly(Today.Year, Today.Month, 1);
        var firstName = "Nadim" + Guid.NewGuid().ToString("N")[..6];
        var staff = await OkAsync<EmployeeResponse>(Client.PostJsonAsync("/api/employees/support-staff",
            new { firstName, lastName = "Driver", position = "Driver", startedOn = Day(monthStart), amount = 300m, currency = "USD" },
            superAdmin.AccessToken));
        var name = $"{firstName} Driver";
        var (_, _, designer) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Employee, DomainCodes.Design);
        var first = Today.AddDays(3);
        var last = Today.AddDays(9);

        var (unsaid, refused) = await ProposeAsync(superAdmin, "propose_time_off_decision",
            new { step = "record", user_id = staff.Id, first_day = Day(first), last_day = Day(last) });
        unsaid.PendingAction.ShouldBeNull();
        refused["message"]!.GetValue<string>().ShouldContain("paid or unpaid");

        // only support staff have time off recorded for them: employees ask
        var (notStaff, ask) = await ProposeAsync(superAdmin, "propose_time_off_decision",
            new { step = "record", user_id = designer.User.Id, first_day = Day(first), last_day = Day(last), is_paid = true });
        notStaff.PendingAction.ShouldBeNull();
        ask["message"]!.GetValue<string>().ShouldContain("only for support staff");

        var (record, _) = await ProposeAsync(superAdmin, "propose_time_off_decision",
            new { step = "record", user_id = staff.Id, first_day = Day(first), last_day = Day(last), is_paid = true }, "Record his week off, paid");
        record.PendingAction!.Preview.Phrase.ShouldBe(name);
        Change(record, "Paid").ShouldBe("paid");
        var done = await ConfirmAsync(superAdmin, record, name);
        done.Status.ShouldBe(ProtonActionStatus.Succeeded, done.Message);

        var recorded = (await ListedAsync(superAdmin, "current", r => r["person"]?.GetValue<string>() == name)).ShouldNotBeNull();
        recorded["first_day"]!.GetValue<string>().ShouldBe(Day(first));
        recorded["status"]!.GetValue<string>().ShouldBe("approved");
        recorded["is_paid"]!.GetValue<bool>().ShouldBeTrue();
    }

    [Fact]
    public async Task A_super_admin_adds_changes_and_removes_a_holiday_on_cards_naming_it()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var (_, _, designer) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Employee, DomainCodes.Design);
        // a day of its own: a day belongs to one holiday at most, and other classes share the database
        var day = Today.AddDays(60 + Random.Shared.Next(600));
        var name = "Proton Day " + Guid.NewGuid().ToString("N")[..6];

        async Task<JsonNode?> HolidayAsync(string named)
            => (await ReadAsync(superAdmin, "list_holidays", new { year = day.Year }))["data"]!["holidays"]!.AsArray()
                .FirstOrDefault(h => h!["name"]!.GetValue<string>() == named);

        // an employee doesn't set holidays, nor read the company calendar
        (await ProposeAsync(designer, "propose_holiday", new { step = "add", name, days = new[] { Day(day) } })).Result["message"]!
            .GetValue<string>().ShouldContain("isn't available");
        (await ReadAsync(designer, "get_company_calendar", new { day = Day(day) }))["message"]!.GetValue<string>().ShouldContain("isn't available");

        var (add, _) = await ProposeAsync(superAdmin, "propose_holiday",
            new { step = "add", name, days = new[] { Day(day), Day(day.AddDays(1)) }, starts = new[] { new { day = Day(day.AddDays(1)), start = "13:00" } } },
            $"Add a holiday called {name}");
        var card = add.PendingAction!;
        card.Preview.Confirm.ShouldBe(ProtonConfirm.Typed);
        card.Preview.Phrase.ShouldBe(name);
        card.Preview.Reach.ShouldNotBeNull();
        Change(add, "Days").ShouldEndWith("from 13:00");
        card.Preview.Note!.ShouldContain("Nobody has logged hours");
        (await HolidayAsync(name)).ShouldBeNull();

        (await ConfirmAsync(superAdmin, add, name)).Status.ShouldBe(ProtonActionStatus.Succeeded);
        var added = (await HolidayAsync(name)).ShouldNotBeNull();
        added["days"]!.AsArray().Count.ShouldBe(2);
        added["starts"]!.AsArray().Single()!["minute"]!.GetValue<int>().ShouldBe(780);
        (await ReadAsync(superAdmin, "get_company_calendar", new { day = Day(day) }))["data"]!["holiday"]!.GetValue<string>().ShouldBe(name);

        // a day another holiday covers is refused before any card
        var (taken, refused) = await ProposeAsync(superAdmin, "propose_holiday", new { step = "add", name = name + " again", days = new[] { Day(day) } });
        taken.PendingAction.ShouldBeNull();
        refused["message"]!.GetValue<string>().ShouldContain("Another holiday already covers");

        var id = added["id"]!.GetValue<long>();
        var renamed = name + " (moved)";
        var (change, _) = await ProposeAsync(superAdmin, "propose_holiday",
            new { step = "change", holiday_id = id, name = renamed, days = new[] { Day(day) } }, $"Rename it to {renamed}, on the first day only");
        change.PendingAction!.Preview.Phrase.ShouldBe(name);
        Change(change, "Name").ShouldBe(renamed);
        await ConfirmAsync(superAdmin, change, name);
        (await HolidayAsync(renamed)).ShouldNotBeNull()["days"]!.AsArray().Count.ShouldBe(1);

        var (remove, _) = await ProposeAsync(superAdmin, "propose_holiday", new { step = "remove", holiday_id = id });
        remove.PendingAction!.Preview.Irreversible.ShouldBeTrue();
        await ConfirmAsync(superAdmin, remove, renamed);
        (await HolidayAsync(renamed)).ShouldBeNull();
    }

    [Fact]
    public async Task Someone_not_logging_is_reminded_once_a_day_on_a_card_naming_them()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var (_, _, admin) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Admin, DomainCodes.Design);
        var (_, _, idle) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Employee, DomainCodes.Design);
        await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Employee, DomainCodes.Design);

        async Task<JsonNode> RowAsync() => (await ReadAsync(admin, "get_not_logging", new { }))["data"]!["people"]!.AsArray()
            .Single(p => p!["id"]!.GetValue<long>() == idle.User.Id)!;
        async Task<int> RemindersAsync() => (await OkAsync<JsonNode>(Client.GetAsync("/api/notifications?pageSize=100", idle.AccessToken)))["items"]!.AsArray()
            .Count(n => n!["kind"]!.GetValue<string>() == NotificationKinds.HoursReminder);

        var row = await RowAsync();
        row["reminded_today"]!.GetValue<bool>().ShouldBeFalse();
        row.AsObject().ShouldNotContainKey("email");
        var name = row["name"]!.GetValue<string>();

        // an employee doesn't see the list, nor reminds anyone
        (await ReadAsync(idle, "get_not_logging", new { }))["message"]!.GetValue<string>().ShouldContain("isn't available");

        var (remind, _) = await ProposeAsync(admin, "propose_logging_reminder", new { user_id = idle.User.Id }, "Remind them to log their hours");
        var card = remind.PendingAction!;
        card.Preview.Confirm.ShouldBe(ProtonConfirm.Typed);
        card.Preview.Phrase.ShouldBe(name);
        card.Preview.Reach!.ShouldContain(name);
        (await RemindersAsync()).ShouldBe(0);

        (await ConfirmAsync(admin, remind, name)).Status.ShouldBe(ProtonActionStatus.Succeeded);
        (await RemindersAsync()).ShouldBe(1);
        (await RowAsync())["reminded_today"]!.GetValue<bool>().ShouldBeTrue();

        // one reminder a day, from anyone
        var (again, refused) = await ProposeAsync(superAdmin, "propose_logging_reminder", new { user_id = idle.User.Id });
        again.PendingAction.ShouldBeNull();
        refused["message"]!.GetValue<string>().ShouldContain("already reminded today");

        // everyone at once is a two-step card listing who is left out; nothing is sent before Confirm
        var (all, _) = await ProposeAsync(admin, "propose_logging_reminder", new { });
        all.PendingAction!.Preview.Confirm.ShouldBe(ProtonConfirm.TwoStep);
        all.PendingAction.Preview.Changes.ShouldContain(c => c.Label == "Already reminded today");
        (await RemindersAsync()).ShouldBe(1);
    }

    [Fact]
    public async Task People_are_listed_by_status_and_role_with_presence_and_overtime_minutes_but_never_pay()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var (_, _, designer) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Employee, DomainCodes.Design);
        await _steps.SetJoinedOnAsync(designer.User.Id, "2026-01-01");
        await OkAsync<JsonNode>(Client.PostJsonAsync($"/api/employees/{designer.User.Id}/pay",
            // an amount no id or time of day can spell
            new { amount = 1987.55m, currency = "USD", effectiveFrom = "2026-01-01" }, superAdmin.AccessToken));
        var staffName = "Rana" + Guid.NewGuid().ToString("N")[..6];
        var staff = await OkAsync<EmployeeResponse>(Client.PostJsonAsync("/api/employees/support-staff",
            new { firstName = staffName, lastName = "Cleaner", position = "Cleaner", startedOn = Day(new DateOnly(Today.Year, Today.Month, 1)), amount = 250m, currency = "USD" },
            superAdmin.AccessToken));

        var found = await ReadAsync(superAdmin, "list_people", new { search = designer.User.Email, role = "employee", domain = "design", status = "active" });
        var person = found["data"]!["people"]!.AsArray().Single()!;
        person["id"]!.GetValue<long>().ShouldBe(designer.User.Id);
        person["status"]!.GetValue<string>().ShouldBe("active");
        person["online"]!.GetValue<bool>().ShouldBeFalse();
        found.ToJsonString().ShouldNotContain("1987.55");

        var staffRows = (await ReadAsync(superAdmin, "list_people", new { search = staffName, role = "staff" }))["data"]!["people"]!.AsArray();
        staffRows.Single()!["id"]!.GetValue<long>().ShouldBe(staff.Id);
        (await ReadAsync(superAdmin, "list_people", new { search = staffName, status = "deactivated" }))["data"]!["people"]!.AsArray().ShouldBeEmpty();

        // employees don't see the people list
        (await ReadAsync(designer, "list_people", new { }))["message"]!.GetValue<string>().ShouldContain("isn't available");

        var activity = await ReadAsync(superAdmin, "list_people_activity", new { search = designer.User.Email });
        var row = activity["data"]!["people"]!.AsArray().Single(p => p!["id"]!.GetValue<long>() == designer.User.Id)!;
        row["online"]!.GetValue<bool>().ShouldBeFalse();

        var overtime = await ReadAsync(superAdmin, "get_person_overtime", new { user_id = designer.User.Id });
        var data = overtime["data"]!;
        data["overtime_minutes"]!.GetValue<int>().ShouldBe(0);
        data.AsObject().ShouldNotContainKey("paid_minutes");
        data.AsObject().ShouldNotContainKey("made_up_minutes");
        overtime.ToJsonString().ShouldNotContain("1987.55");
    }

    [Fact]
    public async Task A_super_admin_keeps_the_project_types_on_cards_and_everyone_reads_them()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var (_, _, employee) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Employee, DomainCodes.Design);
        var name = "Proton type " + Guid.NewGuid().ToString("N")[..6];
        var renamed = name + " renamed";

        async Task<JsonNode?> TypeAsync(AuthResponse who, string typeName, bool archived = false)
            => (await ReadAsync(who, "list_project_types", new { include_archived = archived }))["data"]!.AsArray()
                .SingleOrDefault(t => t!["name"]!.GetValue<string>() == typeName);

        // only who manages the company settings changes them
        (await ProposeAsync(employee, "propose_project_type", new { step = "create", name })).Result["message"]!.GetValue<string>()
            .ShouldContain("isn't available");

        var (add, _) = await ProposeAsync(superAdmin, "propose_project_type", new { step = "create", name });
        add.PendingAction!.Preview.Confirm.ShouldBe(ProtonConfirm.TwoStep);
        Change(add, "Project type").ShouldBe(name);
        (await TypeAsync(superAdmin, name)).ShouldBeNull();
        (await ConfirmAsync(superAdmin, add)).Status.ShouldBe(ProtonActionStatus.Succeeded);
        // everyone signed in reads the types
        (await TypeAsync(employee, name)).ShouldNotBeNull()["in_use"]!.GetValue<bool>().ShouldBeFalse();

        var (taken, refused) = await ProposeAsync(superAdmin, "propose_project_type", new { step = "create", name = name.ToUpperInvariant() });
        taken.PendingAction.ShouldBeNull();
        refused["message"]!.GetValue<string>().ShouldContain("already a project type");

        var (rename, _) = await ProposeAsync(superAdmin, "propose_project_type", new { step = "rename", name, new_name = renamed });
        rename.PendingAction!.Preview.Confirm.ShouldBe(ProtonConfirm.Typed);
        rename.PendingAction.Preview.Phrase.ShouldBe(name);
        (await ConfirmAsync(superAdmin, rename, name)).Status.ShouldBe(ProtonActionStatus.Succeeded);

        var (archive, _) = await ProposeAsync(superAdmin, "propose_project_type", new { step = "archive", name = renamed });
        (await ConfirmAsync(superAdmin, archive, renamed)).Status.ShouldBe(ProtonActionStatus.Succeeded);
        (await TypeAsync(superAdmin, renamed)).ShouldBeNull();
        (await TypeAsync(superAdmin, renamed, archived: true)).ShouldNotBeNull()["archived"]!.GetValue<bool>().ShouldBeTrue();

        var (delete, _) = await ProposeAsync(superAdmin, "propose_project_type", new { step = "delete", name = renamed });
        delete.PendingAction!.Preview.Irreversible.ShouldBeTrue();
        (await ConfirmAsync(superAdmin, delete, renamed)).Status.ShouldBe(ProtonActionStatus.Succeeded);
        (await TypeAsync(superAdmin, renamed, archived: true)).ShouldBeNull();
    }

    [Fact]
    public async Task A_super_admin_reopens_a_closed_month_on_a_card_and_locks_it_again()
    {
        // reopened months are company-wide: this month is no other test's, and it is locked again at the end
        const string month = "2023-11";
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var (_, _, employee) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Employee, DomainCodes.Design);
        var until = Today.AddDays(5);
        try
        {
            // the day comes from the user: Proton is sent back to ask for it
            var (unsaid, ask) = await ProposeAsync(superAdmin, "propose_reopen_month", new { step = "reopen", month });
            unsaid.PendingAction.ShouldBeNull();
            ask["message"]!.GetValue<string>().ShouldContain("until which day");

            (await ProposeAsync(superAdmin, "propose_reopen_month", new { step = "reopen", month = Today.ToString("yyyy-MM"), open_until = Day(until) }))
                .Result["message"]!.GetValue<string>().ShouldContain("still open");
            (await ProposeAsync(employee, "propose_reopen_month", new { step = "reopen", month, open_until = Day(until) }))
                .Result["message"]!.GetValue<string>().ShouldContain("isn't available");

            var (reopen, _) = await ProposeAsync(superAdmin, "propose_reopen_month", new { step = "reopen", month, open_until = Day(until), note = "Late timesheets" });
            var card = reopen.PendingAction!;
            card.Preview.Confirm.ShouldBe(ProtonConfirm.Typed);
            card.Preview.Phrase.ShouldBe("November 2023");
            card.Preview.Reach!.ShouldContain("Design");
            Change(reopen, "Logging").ShouldStartWith("open until");
            (await ConfirmAsync(superAdmin, reopen, "November 2023")).Status.ShouldBe(ProtonActionStatus.Succeeded);

            // everyone reads which months are open
            var open = (await ReadAsync(employee, "list_reopened_months", new { }))["data"]!.AsArray().Single(m => m!["month"]!.GetValue<string>() == month)!;
            open["open_until"]!.GetValue<string>().ShouldBe(Day(until));
            open["note"]!.GetValue<string>().ShouldBe("Late timesheets");

            var (end, _) = await ProposeAsync(superAdmin, "propose_reopen_month", new { step = "end", month });
            end.PendingAction!.Preview.Confirm.ShouldBe(ProtonConfirm.TwoStep);
            (await ConfirmAsync(superAdmin, end)).Status.ShouldBe(ProtonActionStatus.Succeeded);
            (await ReadAsync(employee, "list_reopened_months", new { }))["data"]!.AsArray().ShouldNotContain(m => m!["month"]!.GetValue<string>() == month);
        }
        finally
        {
            await Client.DeleteAsync($"/api/reopened-months/{month}", superAdmin.AccessToken);
        }
    }

    [Fact]
    public async Task The_company_week_the_schedules_and_Proton_s_own_record_are_read_only_by_those_allowed()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var (_, _, employee) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Employee, DomainCodes.Design);

        // the company week is everyone's to read
        (await ReadAsync(employee, "get_working_time", new { }))["data"]!["current"]!["hours"]!.GetValue<string>().ShouldContain(":");

        var schedules = await ReadAsync(superAdmin, "list_schedules", new { search = employee.User.Email });
        schedules["data"]!["company_week"].ShouldNotBeNull();
        (await ReadAsync(employee, "list_schedules", new { }))["message"]!.GetValue<string>().ShouldContain("isn't available");

        // the look is proposed on a card; it isn't confirmed here, as the look is the whole company's (and another test sets it)
        var current = (await OkAsync<CompanySettingsResponse>(Client.GetAsync("/api/company/settings", superAdmin.AccessToken))).Branding.Theme;
        var other = current == BrandTheme.Monochrome ? "default" : "monochrome";
        var (look, _) = await ProposeAsync(superAdmin, "propose_company_branding", new { step = "look", theme = other });
        look.PendingAction!.Preview.Confirm.ShouldBe(ProtonConfirm.TwoStep);
        look.PendingAction.Preview.Changes.ShouldContain(c => c.Label == "Theme");
        (await ProposeAsync(employee, "propose_company_branding", new { step = "look", theme = "monochrome" }))
            .Result["message"]!.GetValue<string>().ShouldContain("isn't available");

        // Proton's own budget and record: for who manages its budget, people named with their questions only
        var budget = (await ReadAsync(superAdmin, "get_proton_budget", new { }))["data"]!;
        budget["budget_usd"].ShouldNotBeNull();
        foreach (var row in budget["most_questions"]!.AsArray())
        {
            row!.AsObject().Select(p => p.Key).ShouldBe(["name", "questions"], ignoreOrder: true);
        }

        (await ReadAsync(employee, "get_proton_budget", new { }))["message"]!.GetValue<string>().ShouldContain("isn't available");
        var record = (await ReadAsync(superAdmin, "list_proton_actions", new { tool = "propose_company_branding", status = "pending" }))["data"]!;
        record["actions"]!.AsArray().ShouldContain(a => a!["id"]!.GetValue<Guid>() == look.PendingAction.Id);
        (await ReadAsync(employee, "list_proton_actions", new { }))["message"]!.GetValue<string>().ShouldContain("isn't available");
    }
}

