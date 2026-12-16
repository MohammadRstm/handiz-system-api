using System.Net;
using ID_Indetails.api.Business.Requirements;
using ID_Indetails.api.Constants;
using ID_Indetails.api.DTO.Response.Requirements;
using Shouldly;

namespace ID_Indetails.IntegrationTests.Api;

/// <summary>
/// The work someone handed out (roadmap item 8): the requirements they added and assigned to others, late first, then
/// due soon, the rest open, and what was done lately. Never what someone else added, nor what they kept for themselves.
/// </summary>
public class HandedOutTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    private readonly AuthTestSteps _steps = new(api);
    private HttpClient Client => _steps.Client;
    private ProjectTestSteps Projects => new(_steps);

    private async Task<RequirementResponse> AddAsync(long projectId, string token, object body)
    {
        var response = await Client.PostJsonAsync($"/api/projects/{projectId}/requirements", body, token);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return await response.ReadAsync<RequirementResponse>();
    }

    [Fact]
    public async Task A_manager_sees_what_they_handed_out_late_first_and_what_was_done_lately()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var (_, _, admin) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Admin, DomainCodes.Design);
        var (_, _, sarah) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Employee, DomainCodes.Design);
        var (_, _, rami) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Employee, DomainCodes.Design);
        var project = await Projects.CreateProjectAsync(admin.AccessToken, DomainCodes.Design);
        var soon = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(3).ToString("yyyy-MM-dd");

        var later = await AddAsync(project.Id, admin.AccessToken, new { text = "Elevations", deadline = "2099-01-01", assigneeIds = new[] { sarah.User.Id, rami.User.Id } });
        var late = await AddAsync(project.Id, admin.AccessToken, new { text = "Concept plans", deadline = "2020-01-01", assigneeIds = new[] { sarah.User.Id } });
        var dueSoon = await AddAsync(project.Id, admin.AccessToken, new { text = "Facade drawings", deadline = soon, assigneeIds = new[] { rami.User.Id } });
        var undated = await AddAsync(project.Id, admin.AccessToken, new { text = "Material board", assigneeIds = new[] { sarah.User.Id } });
        var done = await AddAsync(project.Id, admin.AccessToken, new { text = "Site survey", assigneeIds = new[] { rami.User.Id } });
        var doneLongAgo = await AddAsync(project.Id, admin.AccessToken, new { text = "Old survey", assigneeIds = new[] { rami.User.Id } });
        // not handed out: nobody, or only someone else's
        await AddAsync(project.Id, admin.AccessToken, new { text = "Nobody's" });
        await AddAsync(project.Id, superAdmin.AccessToken, new { text = "The owner's", assigneeIds = new[] { sarah.User.Id } });
        (await Client.PostEmptyAsync($"/api/projects/{project.Id}/requirements/{done.Id}/done", rami.AccessToken)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await Client.PostEmptyAsync($"/api/projects/{project.Id}/requirements/{doneLongAgo.Id}/done", rami.AccessToken)).StatusCode.ShouldBe(HttpStatusCode.OK);
        await _steps.ExecuteAsync("UPDATE project_requirements SET done_at = DATE_SUB(UTC_TIMESTAMP(3), INTERVAL 30 DAY) WHERE id = @id", ("@id", doneLongAgo.Id));

        var work = await (await Client.GetAsync("/api/me/handed-out", admin.AccessToken)).ReadAsync<HandedOutResponse>();

        work.Items.Select(i => i.Id).ShouldBe([late.Id, dueSoon.Id, later.Id, undated.Id, done.Id]);
        work.Items.Select(i => i.State).ShouldBe([HandedOutState.Overdue, HandedOutState.DueSoon, HandedOutState.Open, HandedOutState.Open, HandedOutState.Done]);
        (work.Open, work.Overdue, work.DueSoon, work.Done, work.Projects, work.Days).ShouldBe((4, 1, 1, 1, 1, 14));
        work.Items[0].DaysLeft!.Value.ShouldBeLessThan(0);
        work.Items[2].Assignees.Select(a => a.Id).ShouldBe([sarah.User.Id, rami.User.Id], ignoreOrder: true);
        work.Items[4].ShouldSatisfyAllConditions(
            i => i.DoneAt.ShouldNotBeNull(),
            i => i.DoneBy.ShouldNotBeNullOrWhiteSpace(),
            i => i.Domain.ShouldBe(DomainCodes.Design));

        // a longer look back brings the old one in; another business has none of it
        (await (await Client.GetAsync("/api/me/handed-out?days=60", admin.AccessToken)).ReadAsync<HandedOutResponse>()).Done.ShouldBe(2);
        var owner = await (await Client.GetAsync("/api/me/handed-out?domain=execution", superAdmin.AccessToken)).ReadAsync<HandedOutResponse>();
        owner.Items.ShouldBeEmpty();
    }

    [Fact]
    public async Task Only_those_who_hand_out_work_read_it_and_the_query_is_checked()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var (_, _, employee) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Employee, DomainCodes.Design);
        var (_, _, admin) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Admin, DomainCodes.Design);

        (await Client.GetAsync("/api/me/handed-out", employee.AccessToken)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await Client.GetAsync("/api/me/handed-out?days=0", admin.AccessToken)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await Client.GetAsync("/api/me/handed-out?days=91", admin.AccessToken)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await Client.GetAsync("/api/me/handed-out?domain=website", admin.AccessToken)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        // a business they don't see reads as not found
        (await Client.GetAsync("/api/me/handed-out?domain=execution", admin.AccessToken)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }
}
