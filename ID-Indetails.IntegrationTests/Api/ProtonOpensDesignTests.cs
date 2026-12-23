using System.Text.Json.Nodes;
using ID_Indetails.api.Constants;
using ID_Indetails.api.DTO.Response.Auth;
using ID_Indetails.api.DTO.Response.Meetings;
using ID_Indetails.api.DTO.Response.Projects;
using ID_Indetails.api.DTO.Response.Proton;
using ID_Indetails.api.DTO.Response.Requirements;
using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Proton.Ui;
using Shouldly;

namespace ID_Indetails.IntegrationTests.Api;

/// <summary>
/// Proton opens Design's own records and windows (16 December 2026): a work entry, a requirement, a meeting and a variation
/// order by id, and the windows that open on a team, a person or a BOA row. Each opens only for whoever its page's endpoint
/// allows, a missing id opens nothing, and opening never changes anything. Every test class shares one database, so each
/// test follows its own rows.
/// </summary>
public class ProtonOpensDesignTests(ProtonApiFactory api) : IClassFixture<ProtonApiFactory>
{
    private readonly AuthTestSteps _steps = new(api);
    private HttpClient Client => _steps.Client;
    private ProjectTestSteps Projects => new(_steps);
    private WorkEntryTestSteps Work => new(_steps);

    private async Task<ProtonReplyResponse> AskAsync(AuthResponse who)
    {
        var response = await Client.PostJsonAsync("/api/proton/messages", new { text = "Open it" }, who.AccessToken);
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync());
        return await response.ReadAsync<ProtonReplyResponse>();
    }

    /// <summary>One tool call on its own typed question: what the app is told to open, if anything, and the tool's result.</summary>
    private async Task<(ProtonUiCommand? Opened, JsonNode Result)> CallAsync(AuthResponse who, string tool, object input)
    {
        api.Anthropic.Reset();
        api.Anthropic.Reply(FakeAnthropic.ToolUse(tool, input), FakeAnthropic.Text("Done."));
        var reply = await AskAsync(who);
        return (reply.UiCommands.SingleOrDefault(), JsonNode.Parse(api.Anthropic.ToolResults(1).Single()["content"]!.GetValue<string>())!);
    }

    private static string Status(JsonNode result) => result["status"]!.GetValue<string>();

    private async Task<(AuthResponse SuperAdmin, AuthResponse Admin, AuthResponse Employee, AuthResponse Colleague, AuthResponse SiteStaff)> PeopleAsync()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var (_, _, admin) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Admin, DomainCodes.Design);
        var (_, _, employee) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Employee, DomainCodes.Design);
        var (_, _, colleague) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Employee, DomainCodes.Design);
        var (_, _, siteStaff) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Employee, DomainCodes.Execution);
        return (superAdmin, admin, employee, colleague, siteStaff);
    }

    private async Task AssertRefusedAsync(AuthResponse who, string type, long id)
    {
        var (opened, result) = await CallAsync(who, "open_record", new { type, id });
        opened.ShouldBeNull();
        Status(result).ShouldNotBe("ok");
    }

    [Fact]
    public async Task A_work_entry_opens_for_its_own_person_and_never_for_a_colleague()
    {
        var (superAdmin, _, employee, colleague, siteStaff) = await PeopleAsync();
        var project = await Projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Design);
        var entry = await Work.LogAsync(employee.AccessToken, project.Id, WorkEntryTestSteps.HoursAgoOnOneDay(5, 30), 30);

        var (opened, result) = await CallAsync(employee, "open_record", new { type = "work_entry", id = entry.Id });
        Status(result).ShouldBe("ok", result.ToJsonString());
        (opened!.Type, opened.Kind, opened.Id, opened.Domain, opened.ParentId)
            .ShouldBe((ProtonUiCommandType.OpenRecord, ProtonRefType.WorkEntry, entry.Id, DomainCodes.Design, employee.User.Id));
        (await CallAsync(superAdmin, "open_record", new { type = "work_entry", id = entry.Id })).Opened!.Id.ShouldBe(entry.Id);

        // employees never see a colleague's hours
        await AssertRefusedAsync(colleague, "work_entry", entry.Id);
        await AssertRefusedAsync(siteStaff, "work_entry", entry.Id);
        await AssertRefusedAsync(employee, "work_entry", long.MaxValue);
    }

    [Fact]
    public async Task A_requirement_opens_on_its_project_for_those_who_see_the_project()
    {
        var (superAdmin, _, employee, _, siteStaff) = await PeopleAsync();
        var project = await Projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Design);
        var response = await Client.PostJsonAsync($"/api/projects/{project.Id}/requirements",
            new { text = "Elevations of the east side", assigneeIds = new[] { employee.User.Id } }, superAdmin.AccessToken);
        ((int)response.StatusCode).ShouldBe(201, await response.Content.ReadAsStringAsync());
        var requirement = await response.ReadAsync<RequirementResponse>();

        foreach (var who in new[] { superAdmin, employee })
        {
            var (opened, result) = await CallAsync(who, "open_record", new { type = "requirement", id = requirement.Id });
            Status(result).ShouldBe("ok", result.ToJsonString());
            (opened!.Kind, opened.Id, opened.ParentId, opened.Domain).ShouldBe((ProtonRefType.Requirement, requirement.Id, project.Id, DomainCodes.Design));
        }

        await AssertRefusedAsync(siteStaff, "requirement", requirement.Id);
        await AssertRefusedAsync(superAdmin, "requirement", long.MaxValue);
    }

    [Fact]
    public async Task A_meeting_opens_on_its_project_for_those_who_see_it()
    {
        var (superAdmin, admin, employee, _, siteStaff) = await PeopleAsync();
        var project = await Projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Design);
        var start = DateTime.SpecifyKind(DateTime.UtcNow.Date.AddDays(2).AddHours(8), DateTimeKind.Utc);
        var response = await Client.PostJsonAsync($"/api/projects/{project.Id}/meetings",
            new { startsAt = start, endsAt = start.AddHours(1), topic = "Facade review" }, admin.AccessToken);
        ((int)response.StatusCode).ShouldBe(201, await response.Content.ReadAsStringAsync());
        var meeting = await response.ReadAsync<MeetingResponse>();

        foreach (var who in new[] { admin, employee, superAdmin })
        {
            var (opened, result) = await CallAsync(who, "open_record", new { type = "meeting", id = meeting.Id });
            Status(result).ShouldBe("ok", result.ToJsonString());
            (opened!.Kind, opened.Id, opened.ParentId, opened.Label).ShouldBe((ProtonRefType.Meeting, meeting.Id, project.Id, "Facade review"));
        }

        await AssertRefusedAsync(siteStaff, "meeting", meeting.Id);
        await AssertRefusedAsync(admin, "meeting", long.MaxValue);
    }

    [Fact]
    public async Task A_variation_order_opens_for_those_who_see_the_money_only()
    {
        var (superAdmin, admin, employee, _, _) = await PeopleAsync();
        var architecture = await _steps.DesignDepartmentAsync();
        var client = await Projects.CreateClientAsync(superAdmin.AccessToken, DomainCodes.Design);
        var created = await Client.PostJsonAsync("/api/projects", new
        {
            title = "Villa " + Guid.NewGuid().ToString("N")[..8],
            domainCode = DomainCodes.Design,
            clientId = client.Id,
            revenue = 9000m,
            tvaRate = 0.11m,
            departmentIds = new[] { architecture },
        }, superAdmin.AccessToken);
        ((int)created.StatusCode).ShouldBe(201, await created.Content.ReadAsStringAsync());
        var project = await created.ReadAsync<ProjectResponse>();
        var made = await Client.PostJsonAsync($"/api/projects/{project.Id}/design-vos", new
        {
            title = "Main building",
            lines = new[] { new { description = "Main building", amount = 1000m } },
            split = "departments",
            allocations = new[] { new { departmentId = architecture, amount = 1000m } },
            apply = true,
        }, superAdmin.AccessToken);
        ((int)made.StatusCode).ShouldBe(201, await made.Content.ReadAsStringAsync());
        var vo = await made.ReadAsync<DesignVoResponse>();

        var (opened, result) = await CallAsync(superAdmin, "open_record", new { type = "design_vo", id = vo.Id });
        Status(result).ShouldBe("ok", result.ToJsonString());
        (opened!.Kind, opened.Id, opened.ParentId).ShouldBe((ProtonRefType.DesignVo, vo.Id, project.Id));

        await AssertRefusedAsync(admin, "design_vo", vo.Id);
        await AssertRefusedAsync(employee, "design_vo", vo.Id);
        await AssertRefusedAsync(superAdmin, "design_vo", long.MaxValue);
    }

    [Fact]
    public async Task A_departments_cost_and_a_contributors_work_open_on_their_own_item_only()
    {
        var (superAdmin, admin, employee, _, _) = await PeopleAsync();
        var architecture = await _steps.DesignDepartmentAsync();
        var project = await Projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Design);
        await Work.LogAsync(employee.AccessToken, project.Id, WorkEntryTestSteps.HoursAgoOnOneDay(6, 30), 30);

        // the team's window: needs the team to be on the project and the money to be seen
        var (_, noTeam) = await CallAsync(superAdmin, "open_surface", new { surface = "department_cost", id = project.Id, item_id = long.MaxValue });
        Status(noTeam).ShouldNotBe("ok");
        var (_, noItem) = await CallAsync(superAdmin, "open_surface", new { surface = "department_cost", id = project.Id });
        Status(noItem).ShouldNotBe("ok");
        var (refusedCost, refused) = await CallAsync(admin, "open_surface", new { surface = "department_cost", id = project.Id, item_id = architecture });
        refusedCost.ShouldBeNull();
        Status(refused).ShouldNotBe("ok");

        // the person's window: someone who logged there, never someone who didn't, and not the employee's own to open
        var (opened, result) = await CallAsync(superAdmin, "open_surface", new { surface = "project_contributor", id = project.Id, item_id = employee.User.Id });
        Status(result).ShouldBe("ok", result.ToJsonString());
        (opened!.Surface, opened.Id, opened.ItemId).ShouldBe((ProtonSurface.ProjectContributor, project.Id, employee.User.Id));
        var (none, missing) = await CallAsync(superAdmin, "open_surface", new { surface = "project_contributor", id = project.Id, item_id = admin.User.Id });
        none.ShouldBeNull();
        Status(missing).ShouldNotBe("ok");
        var (alone, forbidden) = await CallAsync(employee, "open_surface", new { surface = "project_contributor", id = project.Id, item_id = employee.User.Id });
        alone.ShouldBeNull();
        Status(forbidden).ShouldNotBe("ok");
    }

    [Fact]
    public async Task A_boa_row_opens_for_a_row_of_the_project_and_a_new_one_for_no_row()
    {
        var (superAdmin, admin, _, _, _) = await PeopleAsync();
        var project = await Projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Design);
        var other = await Projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Design);
        var added = await Client.PostJsonAsync($"/api/projects/{project.Id}/boa",
            new { date = "2026-03-23", receipts = "A request for a server room" }, superAdmin.AccessToken);
        ((int)added.StatusCode).ShouldBe(201, await added.Content.ReadAsStringAsync());
        var row = await added.ReadAsync<ID_Indetails.api.DTO.Response.Boa.BoaEntryResponse>();

        var (fresh, newResult) = await CallAsync(superAdmin, "open_surface", new { surface = "boa_entry", id = project.Id });
        Status(newResult).ShouldBe("ok", newResult.ToJsonString());
        fresh!.ItemId.ShouldBeNull();
        var (existing, result) = await CallAsync(superAdmin, "open_surface", new { surface = "boa_entry", id = project.Id, item_id = row.Id });
        Status(result).ShouldBe("ok", result.ToJsonString());
        (existing!.Surface, existing.ItemId).ShouldBe((ProtonSurface.BoaEntry, row.Id));

        // another project's row isn't this one's, and a Design admin doesn't keep the BOA by default
        Status((await CallAsync(superAdmin, "open_surface", new { surface = "boa_entry", id = other.Id, item_id = row.Id })).Result).ShouldNotBe("ok");
        var (none, refused) = await CallAsync(admin, "open_surface", new { surface = "boa_entry", id = project.Id, item_id = row.Id });
        none.ShouldBeNull();
        Status(refused).ShouldNotBe("ok");
    }

    [Fact]
    public async Task The_time_off_request_opens_for_a_design_employee_and_my_work_and_requirements_take_a_project()
    {
        var (superAdmin, _, employee, _, siteStaff) = await PeopleAsync();
        var project = await Projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Design);

        (await CallAsync(employee, "open_surface", new { surface = "request_time_off" })).Opened!.Surface.ShouldBe(ProtonSurface.RequestTimeOff);
        (await CallAsync(siteStaff, "open_surface", new { surface = "request_time_off" })).Opened.ShouldBeNull();

        (await CallAsync(employee, "open_page", new { page = "my_work", project_id = project.Id })).Opened!.ParentId.ShouldBe(project.Id);
        (await CallAsync(employee, "open_page", new { page = "requirements", project_id = project.Id })).Opened!.ParentId.ShouldBe(project.Id);
        (await CallAsync(employee, "open_page", new { page = "log_hours" })).Opened!.Page.ShouldBe(ProtonPage.LogHours);
        Status((await CallAsync(employee, "open_page", new { page = "my_work", project_id = long.MaxValue })).Result).ShouldNotBe("ok");
    }
}
