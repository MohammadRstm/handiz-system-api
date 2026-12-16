using System.Text.Json;
using System.Text.RegularExpressions;
using ID_Indetails.api.Constants;
using ID_Indetails.api.DTO.Response.Auth;
using ID_Indetails.api.DTO.Response.Reports;
using ID_Indetails.api.Enums;
using Shouldly;

namespace ID_Indetails.IntegrationTests.Api;

/// <summary>
/// Who of a business is overloaded and who has room, each from stated rules: Design employees from their hours and what
/// is ahead of them, site staff from their sites. report:view and the business; hours only, never pay. Every test follows
/// its own people (asked for one by one), since the classes share one database.
/// </summary>
public class WorkloadTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    private readonly AuthTestSteps _steps = new(api);
    private HttpClient Client => _steps.Client;
    private ProjectTestSteps Projects => new(_steps);
    private WorkEntryTestSteps Work => new(_steps);

    private static readonly TimeZoneInfo Beirut = TimeZoneInfo.FindSystemTimeZoneById("Asia/Beirut");

    private static DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, Beirut));

    private static string Url(string domain, string query = "") => $"/api/reports/workload/{domain}{query}";

    private async Task<WorkloadResponse> ReadAsync(string domain, AuthResponse who, string query = "")
    {
        var response = await Client.GetAsync(Url(domain, query), who.AccessToken);
        ((int)response.StatusCode).ShouldBe(200, await response.Content.ReadAsStringAsync());
        return await response.ReadAsync<WorkloadResponse>();
    }

    /// <summary>One person's row, asked for on its own.</summary>
    private async Task<WorkloadPersonResponse> PersonAsync(string domain, AuthResponse who, long userId)
        => (await ReadAsync(domain, who, $"?userId={userId}")).People.ShouldHaveSingleItem();

    /// <summary>Fifteen minutes of work early on today's company day, written straight to the database.</summary>
    private async Task LogTodayAsync(long userId, long projectId, int offset = 0)
    {
        var midnight = TimeZoneInfo.ConvertTimeToUtc(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, Beirut).Date, Beirut);
        var start = midnight.AddMinutes(1 + offset * 20);
        await Work.InsertAsync(userId, projectId, start.ToString("yyyy-MM-dd HH:mm:ss"), start.AddMinutes(15).ToString("yyyy-MM-dd HH:mm:ss"));
    }

    private async Task RequireAsync(string token, long projectId, string text, DateOnly deadline, long assigneeId)
    {
        var response = await Client.PostJsonAsync($"/api/projects/{projectId}/requirements",
            new { text, deadline = deadline.ToString("yyyy-MM-dd"), assigneeIds = new[] { assigneeId } }, token);
        ((int)response.StatusCode).ShouldBe(201, await response.Content.ReadAsStringAsync());
    }

    /// <summary>Every property name anywhere in a JSON value, nested objects and arrays included.</summary>
    private static IEnumerable<string> PropertyNames(JsonElement element)
        => element.ValueKind switch
        {
            JsonValueKind.Object => element.EnumerateObject().SelectMany(p => PropertyNames(p.Value).Prepend(p.Name)),
            JsonValueKind.Array => element.EnumerateArray().SelectMany(PropertyNames),
            _ => [],
        };

    [Fact]
    public async Task A_design_admin_sees_who_is_overloaded_and_who_has_room_with_the_facts_and_rules_and_nothing_about_pay()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var (_, _, admin) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Admin, DomainCodes.Design);
        var (_, _, stretched) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Employee, DomainCodes.Design);
        var (_, _, late) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Employee, DomainCodes.Design);
        var (_, _, free) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Employee, DomainCodes.Design);
        var projects = new List<long>();
        for (var i = 0; i < 4; i++)
        {
            projects.Add((await Projects.CreateProjectAsync(admin.AccessToken, DomainCodes.Design)).Id);
        }

        // four open projects worked on in the last 2 weeks, and a requirement past its deadline: two signs
        for (var i = 0; i < projects.Count; i++)
        {
            await LogTodayAsync(stretched.User.Id, projects[i], i);
        }

        await RequireAsync(admin.AccessToken, projects[0], "Late elevations", Today.AddDays(-2), stretched.User.Id);
        // one sign: a requirement past its deadline
        await RequireAsync(admin.AccessToken, projects[1], "Late sections", Today.AddDays(-1), late.User.Id);

        var whole = await ReadAsync(DomainCodes.Design, admin);
        whole.Domain.ShouldBe(DomainCodes.Design);
        whole.Today.ShouldBe(Today);
        (whole.HoursFrom, whole.HoursTo, whole.AheadTo).ShouldBe((Today.AddDays(-28), Today.AddDays(-1), Today.AddDays(13)));
        // admins log no hours and aren't read
        whole.People.ShouldNotContain(p => p.UserId == admin.User.Id);
        // most loaded first, and the counts add up
        whole.People.Select(p => p.Level).ShouldBe(whole.People.Select(p => p.Level).OrderBy(l => l).ToList());
        (whole.Counts.Overloaded + whole.Counts.Busy + whole.Counts.Steady + whole.Counts.HasRoom).ShouldBe(whole.People.Count);
        whole.People.Select(p => p.RoomRank).Order().ShouldBe(Enumerable.Range(1, whole.People.Count));
        whole.Basis.Assumptions.ShouldContain(a => a.StartsWith("Overloaded: a hard sign, or two signs or more."));
        whole.Basis.LeftOut.ShouldContain(l => l.Contains("pay", StringComparison.OrdinalIgnoreCase));

        var overloaded = whole.People.Single(p => p.UserId == stretched.User.Id);
        overloaded.Level.ShouldBe(WorkloadLevel.Overloaded);
        overloaded.Signs.Select(s => s.Kind).ShouldBe([WorkloadSignKind.Overdue, WorkloadSignKind.Spread], ignoreOrder: true);
        overloaded.Signs.Single(s => s.Kind == WorkloadSignKind.Spread).Fact.ShouldBe("Worked on 4 open projects in the last 2 weeks.");
        overloaded.Signs.ShouldAllBe(s => s.Rule.Length > 0 && !s.Hard);
        overloaded.Room.ShouldBeEmpty();
        overloaded.Projects.Select(p => p.ProjectId).ShouldBe(projects, ignoreOrder: true);
        overloaded.Projects.ShouldAllBe(p => p.Minutes == 15);
        overloaded.Requirements.Overdue.ShouldBe(1);
        // the next deadline is one still ahead: the overdue one isn't
        overloaded.Requirements.DueSoon.ShouldBe(0);
        overloaded.Requirements.NextDeadline.ShouldBeNull();

        var busy = whole.People.Single(p => p.UserId == late.User.Id);
        busy.Level.ShouldBe(WorkloadLevel.Busy);
        busy.Signs.ShouldHaveSingleItem().Fact.ShouldBe("One requirement assigned to them is past its deadline.");

        // joined today: nothing to log yet, so the hours say nothing, but nothing on their plate shows room
        var room = whole.People.Single(p => p.UserId == free.User.Id);
        room.Level.ShouldBe(WorkloadLevel.HasRoom);
        room.Room.ShouldHaveSingleItem().Kind.ShouldBe(WorkloadSignKind.FewCommitments);
        room.Caveats.ShouldHaveSingleItem().Kind.ShouldBe(WorkloadSignKind.LimitedHistory);
        room.Hours.ShouldNotBeNull().Pace.ShouldBeNull();
        room.Department.ShouldNotBeNull();
        room.RoomRank.ShouldBeLessThan(busy.RoomRank);
        busy.RoomRank.ShouldBeLessThan(overloaded.RoomRank);

        // one person, and one department
        (await PersonAsync(DomainCodes.Design, admin, late.User.Id)).Level.ShouldBe(WorkloadLevel.Busy);
        var department = await ReadAsync(DomainCodes.Design, admin, $"?teamId={room.TeamId}");
        department.People.ShouldContain(p => p.UserId == free.User.Id);
        department.People.ShouldAllBe(p => p.TeamId == room.TeamId);
        // someone it doesn't read: nobody
        (await ReadAsync(DomainCodes.Design, admin, $"?userId={admin.User.Id}")).People.ShouldBeEmpty();

        // hours only: no cost, rate, pay or salary anywhere
        var body = await (await Client.GetAsync(Url(DomainCodes.Design, $"?userId={stretched.User.Id}"), admin.AccessToken)).Content.ReadAsStringAsync();
        using var json = JsonDocument.Parse(body);
        var money = new Regex("cost|rate|usd|pay|salary|short|madeUp", RegexOptions.IgnoreCase);
        PropertyNames(json.RootElement).ShouldNotContain(n => money.IsMatch(n));
        // levels and kinds read as the rest of the API's enums
        body.ShouldContain("\"level\":\"overloaded\"");
        body.ShouldContain("\"kind\":\"spread\"");
    }

    [Fact]
    public async Task Time_off_ahead_holds_room_back_and_meetings_are_shown_but_are_no_sign()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var (_, _, admin) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Admin, DomainCodes.Design);
        var (_, _, away) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Employee, DomainCodes.Design);

        // a week off from the day after tomorrow, granted
        var asked = await Client.PostJsonAsync("/api/me/time-off",
            new { firstDay = Today.AddDays(2), lastDay = Today.AddDays(8), reason = "Family wedding" }, away.AccessToken);
        asked.IsSuccessStatusCode.ShouldBeTrue(await asked.Content.ReadAsStringAsync());
        var id = (await asked.ReadAsync<JsonElement>()).GetProperty("id").GetInt64();
        (await Client.PostJsonAsync($"/api/time-off/{id}/approve", new { isPaid = true }, superAdmin.AccessToken)).IsSuccessStatusCode.ShouldBeTrue();

        // an hour's meeting tomorrow
        var start = DateTime.UtcNow.Date.AddDays(1).AddHours(8);
        var meeting = await Client.PostJsonAsync("/api/meetings",
            new { startsAt = start, endsAt = start.AddHours(1), topic = "Studio planning", attendeeIds = new[] { away.User.Id } }, admin.AccessToken);
        ((int)meeting.StatusCode).ShouldBe(201, await meeting.Content.ReadAsStringAsync());

        var person = await PersonAsync(DomainCodes.Design, admin, away.User.Id);

        person.Away.ShouldNotBeNull();
        person.Away.FirstDay.ShouldBe(Today.AddDays(2));
        person.Away.LastDay.ShouldBe(Today.AddDays(8));
        person.Away.WorkingDays.ShouldBeGreaterThanOrEqualTo(3);
        person.Away.OffToday.ShouldBeFalse();
        // nothing on their plate, but away long enough: never said to have room
        person.Level.ShouldBe(WorkloadLevel.Steady);
        person.Room.ShouldBeEmpty();
        person.Caveats.ShouldContain(c => c.Kind == WorkloadSignKind.Away);
        person.Signs.ShouldBeEmpty();
        (person.Meetings.Count, person.Meetings.Minutes).ShouldBe((1, 60));
    }

    [Fact]
    public async Task Site_staff_are_read_from_the_sites_they_oversee()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var (_, _, siteAdmin) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Admin, DomainCodes.Execution);
        var (_, _, rami) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Employee, DomainCodes.Execution);
        var (_, _, layla) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Employee, DomainCodes.Execution);
        var sites = new List<long>();
        for (var i = 0; i < 4; i++)
        {
            sites.Add((await Projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Execution, staffIds: [rami.User.Id])).Id);
        }

        var one = await Projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Execution, staffIds: [layla.User.Id]);

        var overloaded = await PersonAsync(DomainCodes.Execution, siteAdmin, rami.User.Id);
        overloaded.Level.ShouldBe(WorkloadLevel.Overloaded);
        var sign = overloaded.Signs.ShouldHaveSingleItem();
        (sign.Kind, sign.Hard, sign.Fact).ShouldBe((WorkloadSignKind.ManySites, true, "Oversees 4 active sites."));
        overloaded.Projects.Select(p => p.ProjectId).ShouldBe(sites, ignoreOrder: true);
        overloaded.Projects.ShouldAllBe(p => p.Minutes == null);
        // site staff log no hours
        overloaded.Hours.ShouldBeNull();
        overloaded.Away.ShouldBeNull();

        var room = await PersonAsync(DomainCodes.Execution, siteAdmin, layla.User.Id);
        room.Level.ShouldBe(WorkloadLevel.HasRoom);
        room.Room.ShouldHaveSingleItem().Fact.ShouldBe("One active site, and nothing due in the next 2 weeks.");
        room.Projects.ShouldHaveSingleItem().ProjectId.ShouldBe(one.Id);

        // on hold, a site is listed but no longer counts as active
        for (var i = 0; i < 2; i++)
        {
            (await Client.PostEmptyAsync($"/api/projects/{sites[i]}/hold", superAdmin.AccessToken)).IsSuccessStatusCode.ShouldBeTrue();
        }

        var lighter = await PersonAsync(DomainCodes.Execution, siteAdmin, rami.User.Id);
        lighter.Level.ShouldBe(WorkloadLevel.Steady);
        lighter.Projects.Count.ShouldBe(4);
        lighter.Projects.Count(p => p.Status == ProjectStatus.Hold).ShouldBe(2);

        var whole = await ReadAsync(DomainCodes.Execution, siteAdmin);
        whole.HoursFrom.ShouldBeNull();
        whole.HoursTo.ShouldBeNull();
        whole.People.ShouldNotContain(p => p.UserId == siteAdmin.User.Id);
    }

    [Fact]
    public async Task Employees_cannot_read_workload_and_an_admin_does_not_find_a_business_they_cannot_see()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var (_, _, employee) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Employee, DomainCodes.Design);
        var (_, _, executionAdmin) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Admin, DomainCodes.Execution);

        // an employee never sees their colleagues' hours
        await (await Client.GetAsync(Url(DomainCodes.Design), employee.AccessToken)).ShouldFailWithAsync(403, ErrorCodes.Forbidden);
        await (await Client.GetAsync(Url(DomainCodes.Design, $"?userId={employee.User.Id}"), employee.AccessToken))
            .ShouldFailWithAsync(403, ErrorCodes.Forbidden);
        // another business reads as not there, as does one that isn't Design or Execution
        await (await Client.GetAsync(Url(DomainCodes.Design), executionAdmin.AccessToken)).ShouldFailWithAsync(404, ErrorCodes.NotFound);
        (await ReadAsync(DomainCodes.Execution, executionAdmin)).Domain.ShouldBe(DomainCodes.Execution);
        await (await Client.GetAsync(Url(DomainCodes.Website), superAdmin.AccessToken)).ShouldFailWithAsync(404, ErrorCodes.NotFound);
        await (await Client.GetAsync(Url("nowhere"), superAdmin.AccessToken)).ShouldFailWithAsync(404, ErrorCodes.NotFound);
        // ids are checked
        await (await Client.GetAsync(Url(DomainCodes.Design, "?teamId=0"), superAdmin.AccessToken)).ShouldFailWithAsync(400, ErrorCodes.ValidationFailed);
    }
}
