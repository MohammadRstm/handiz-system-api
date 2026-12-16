using System.Net;
using ID_Indetails.api.Constants;
using ID_Indetails.api.DTO.Response.Auth;
using ID_Indetails.api.DTO.Response.Common;
using ID_Indetails.api.DTO.Response.Notifications;
using ID_Indetails.api.DTO.Response.Proton;
using ID_Indetails.api.DTO.Response.Social;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Services.Social.Abstraction;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace ID_Indetails.IntegrationTests.Api;

/// <summary>Proton with Meta and Higgsfield answered by the fakes, the Social actions on and three questions a person.</summary>
public sealed class SocialPlanApiFactory : ProtonApiFactory
{
    protected override int MonthlyQuestionsPerUser => 3;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Social:Meta:Enabled", "true");
        builder.UseSetting("Social:Meta:AppId", "1000");
        builder.UseSetting("Social:Meta:AppSecret", "not a real secret");
        builder.UseSetting("Social:Meta:AccessToken", "not a real token");
        builder.UseSetting("Social:Meta:PageId", "111");
        builder.UseSetting("Proton:Actions:Social", "true");
        builder.UseSetting("Proton:Actions:MaxConfirmedActionsPerHour", "200");
        builder.UseSetting("Social:Higgsfield:Enabled", "true");
        builder.UseSetting("Social:Higgsfield:KeyId", "not-a-real-key");
        builder.UseSetting("Social:Higgsfield:KeySecret", "not a real secret");
        // the generation worker is off here, so a run's media is never ready: it plans without waiting
        builder.UseSetting("Proton:SocialPlanning:MediaWaitSeconds", "0");
    }
}

/// <summary>
/// "Plan with Proton" runs (docs/social-media.md, "Planning with Proton"): who may start one, what is checked, one at a
/// time for the company, stopping, and a run planned end to end with a scripted model. The worker is off here: the
/// tests plan a run by calling the runner themselves.
/// </summary>
public class SocialPlanRunsTests : IClassFixture<SocialPlanApiFactory>
{
    private const string Runs = "/api/social/plan-runs";

    private readonly SocialPlanApiFactory _api;
    private readonly AuthTestSteps _steps;

    public SocialPlanRunsTests(SocialPlanApiFactory api)
    {
        _api = api;
        _steps = new AuthTestSteps(api);
        ((MemoryCache)api.Services.GetRequiredService<IMemoryCache>()).Clear();
        api.Meta.Reset();
        api.Anthropic.Reset();
        api.Higgsfield.Reset();
    }

    private HttpClient Client => _steps.Client;

    // the company's day, which the period is checked against (from 22:00 UTC it is already tomorrow in Beirut)
    private static DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTime.UtcNow, "Asia/Beirut"));

    private async Task<T> OkAsync<T>(Task<HttpResponseMessage> call)
    {
        var response = await call;
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync());
        return await response.ReadAsync<T>();
    }

    /// <summary>No run of an earlier test holds the company's one place.</summary>
    private Task EndEarlierRunsAsync()
        => _steps.ExecuteAsync("UPDATE social_plan_runs SET status = 'stopped', finished_at = UTC_TIMESTAMP(3) WHERE status IN ('queued', 'running')");

    private async Task<AuthResponse> SuperAdminAsync()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        await OkAsync<SocialConnectionResponse>(Client.PostEmptyAsync("/api/social/connection/check", superAdmin.AccessToken));
        return superAdmin;
    }

    /// <summary>A social media admin who may also approve and schedule, as the runs need.</summary>
    private async Task<AuthResponse> PublisherAsync(AuthResponse superAdmin)
    {
        var (_, _, staff) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Admin, DomainCodes.Social);
        var grant = await Client.PutJsonAsync($"/api/users/{staff.User.Id}/permissions",
            new { changes = new[] { new { code = PermissionCodes.SocialPublish, action = "grant", reason = "Plans with Proton" } } }, superAdmin.AccessToken);
        grant.IsSuccessStatusCode.ShouldBeTrue(await grant.Content.ReadAsStringAsync());
        return staff;
    }

    private async Task<long> CampaignAsync(AuthResponse who, string name)
        => (await OkAsync<SocialCampaignResponse>(Client.PostJsonAsync("/api/social/campaigns",
            new { name = $"{name} {Guid.NewGuid():N}"[..30] }, who.AccessToken))).Id;

    private static object Body(IEnumerable<long> campaignIds, int fromDays = 1, int toDays = 14)
        => new { campaignIds, from = Today.AddDays(fromDays).ToString("yyyy-MM-dd"), to = Today.AddDays(toDays).ToString("yyyy-MM-dd") };

    private Task<HttpResponseMessage> StartAsync(AuthResponse who, object body) => Client.PostJsonAsync(Runs, body, who.AccessToken);

    private async Task<List<NotificationResponse>> PlanNoticesAsync(AuthResponse person, long runId)
        => (await OkAsync<PagedResponse<NotificationResponse>>(Client.GetAsync("/api/notifications?pageSize=100", person.AccessToken))).Items
            .Where(n => n.Kind == NotificationKinds.SocialPlanDone && n.SubjectId == runId).ToList();

    [Fact]
    public async Task Only_those_who_schedule_and_have_Proton_reach_the_runs()
    {
        var superAdmin = await SuperAdminAsync();
        var (_, _, drafter) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Admin, DomainCodes.Social);
        var (_, _, designAdmin) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Admin, DomainCodes.Design);
        var campaign = await CampaignAsync(superAdmin, "Villa");

        foreach (var outsider in new[] { drafter, designAdmin })
        {
            await (await Client.GetAsync($"{Runs}/estimate?campaignIds={campaign}", outsider.AccessToken)).ShouldFailWithAsync(403, ErrorCodes.Forbidden);
            await (await Client.GetAsync($"{Runs}/current", outsider.AccessToken)).ShouldFailWithAsync(403, ErrorCodes.Forbidden);
            await (await StartAsync(outsider, Body([campaign]))).ShouldFailWithAsync(403, ErrorCodes.Forbidden);
        }

        var estimate = await OkAsync<SocialPlanEstimateResponse>(Client.GetAsync($"{Runs}/estimate?campaignIds={campaign}", superAdmin.AccessToken));
        estimate.Campaigns.ShouldBe(1);
        estimate.Questions.ShouldBe(1);
        estimate.QuestionsLeft.ShouldBe(3);
    }

    [Fact]
    public async Task The_choice_and_the_period_are_checked()
    {
        await EndEarlierRunsAsync();
        var superAdmin = await SuperAdminAsync();
        var one = await CampaignAsync(superAdmin, "Gate");

        async Task RefusedAsync(object body, string field)
        {
            var error = await (await StartAsync(superAdmin, body)).ShouldFailWithAsync(400, ErrorCodes.ValidationFailed);
            error.Errors.ShouldNotBeNull().ShouldContainKey(field);
        }

        await RefusedAsync(Body([]), "campaignIds");
        await RefusedAsync(Body(Enumerable.Range(1, 11).Select(i => (long)i)), "campaignIds");
        await RefusedAsync(Body([one, one]), "campaignIds");
        await RefusedAsync(Body([one], fromDays: 0), "from");
        await RefusedAsync(Body([one], fromDays: 5, toDays: 4), "to");
        await RefusedAsync(Body([one], fromDays: 1, toDays: 32), "to");
        await RefusedAsync(Body([one, long.MaxValue]), "campaignIds");

        // a removed campaign can't be chosen
        (await Client.DeleteAsync($"/api/social/campaigns/{one}", superAdmin.AccessToken)).IsSuccessStatusCode.ShouldBeTrue();
        await RefusedAsync(Body([one]), "campaignIds");
    }

    [Fact]
    public async Task Each_campaign_takes_a_question_and_the_money_shows_only_to_those_who_see_the_budget()
    {
        await EndEarlierRunsAsync();
        var superAdmin = await SuperAdminAsync();
        var publisher = await PublisherAsync(superAdmin);
        var campaigns = new List<long>();
        for (var i = 0; i < 4; i++)
        {
            campaigns.Add(await CampaignAsync(superAdmin, "Stair"));
        }

        var query = string.Join('&', campaigns.Select(c => $"campaignIds={c}"));
        var theirs = await OkAsync<SocialPlanEstimateResponse>(Client.GetAsync($"{Runs}/estimate?{query}", publisher.AccessToken));
        theirs.Questions.ShouldBe(4);
        theirs.QuestionsLeft.ShouldBe(3);
        theirs.Usd.ShouldBeNull();
        var owners = await OkAsync<SocialPlanEstimateResponse>(Client.GetAsync($"{Runs}/estimate?{query}", superAdmin.AccessToken));
        owners.Usd.ShouldNotBeNull().ShouldBeGreaterThan(0m);

        // three questions left: four campaigns are too many
        await (await StartAsync(publisher, Body(campaigns))).ShouldFailWithAsync(422, ErrorCodes.ProtonAllowanceUsed);

        var run = await OkAsync<SocialPlanRunResponse>(StartAsync(publisher, Body(campaigns.Take(3))));
        run.Usd.ShouldBeNull();
        (await OkAsync<SocialPlanRunResponse>(Client.GetAsync($"{Runs}/{run.Id}", superAdmin.AccessToken))).Usd.ShouldBe(0m);
        await OkAsync<SocialPlanRunResponse>(Client.PostEmptyAsync($"{Runs}/{run.Id}/stop", publisher.AccessToken));
    }

    [Fact]
    public async Task One_run_at_a_time_and_stopping_one_skips_what_is_left()
    {
        await EndEarlierRunsAsync();
        var superAdmin = await SuperAdminAsync();
        var publisher = await PublisherAsync(superAdmin);
        var first = await CampaignAsync(superAdmin, "Pool");
        var second = await CampaignAsync(superAdmin, "Roof");

        var started = await StartAsync(publisher, Body([first, second]));
        started.StatusCode.ShouldBe(HttpStatusCode.Created);
        var run = await started.ReadAsync<SocialPlanRunResponse>();
        run.Status.ShouldBe(SocialPlanRunStatus.Queued);
        run.StartedBy.Id.ShouldBe(publisher.User.Id);
        run.Campaigns.Select(c => c.CampaignId).ShouldBe([first, second]);
        run.Campaigns.ShouldAllBe(c => c.Status == SocialPlanCampaignStatus.Queued);

        // nobody else starts one meanwhile
        await (await StartAsync(superAdmin, Body([first]))).ShouldFailWithAsync(409, ErrorCodes.SocialPlanBusy);
        (await OkAsync<SocialPlanRunResponse>(Client.GetAsync($"{Runs}/current", superAdmin.AccessToken))).Id.ShouldBe(run.Id);

        // the super admin stops it: whoever started it is told
        var stopped = await OkAsync<SocialPlanRunResponse>(Client.PostEmptyAsync($"{Runs}/{run.Id}/stop", superAdmin.AccessToken));
        stopped.Status.ShouldBe(SocialPlanRunStatus.Stopped);
        stopped.FinishedAt.ShouldNotBeNull();
        stopped.Campaigns.ShouldAllBe(c => c.Status == SocialPlanCampaignStatus.Skipped);
        var notice = (await PlanNoticesAsync(publisher, run.Id)).ShouldHaveSingleItem();
        notice.Payload.ShouldNotBeNull().GetProperty("status").GetString().ShouldBe("stopped");
        notice.Payload!.Value.GetProperty("postsScheduled").GetInt32().ShouldBe(0);
        notice.Payload!.Value.GetProperty("campaigns").GetInt32().ShouldBe(2);
        (await PlanNoticesAsync(superAdmin, run.Id)).ShouldBeEmpty();

        // stopping again changes nothing; the place is free again
        (await OkAsync<SocialPlanRunResponse>(Client.PostEmptyAsync($"{Runs}/{run.Id}/stop", publisher.AccessToken))).Status.ShouldBe(SocialPlanRunStatus.Stopped);
        await (await Client.PostEmptyAsync($"{Runs}/999999999/stop", publisher.AccessToken)).ShouldFailWithAsync(404, ErrorCodes.NotFound);
        var next = await OkAsync<SocialPlanRunResponse>(StartAsync(superAdmin, Body([first])));
        await OkAsync<SocialPlanRunResponse>(Client.PostEmptyAsync($"{Runs}/{next.Id}/stop", superAdmin.AccessToken));
    }

    [Fact]
    public async Task A_run_is_planned_campaign_by_campaign_and_its_posts_wait_for_approval()
    {
        await EndEarlierRunsAsync();
        var superAdmin = await SuperAdminAsync();
        var publisher = await PublisherAsync(superAdmin);
        var villa = await CampaignAsync(superAdmin, "Villa Hassan");
        var office = await CampaignAsync(superAdmin, "Office");
        var run = await OkAsync<SocialPlanRunResponse>(StartAsync(publisher, Body([villa, office], fromDays: 2, toDays: 20)));

        object Post(string text, int daysAhead) => new
        {
            text,
            kind = "Projects",
            places = new object[] { new { platform = "facebook", placement = "feed" } },
            day = Today.AddDays(daysAhead).ToString("yyyy-MM-dd"),
            time = "09:30",
        };
        _api.Anthropic.Reset();
        _api.Anthropic.Reply(
            FakeAnthropic.ToolUse("schedule_social_campaign", new { campaign_id = villa, posts = new[] { Post("The gate and the drive.", 3), Post("The terrace at noon.", 6) } }),
            FakeAnthropic.Text("Two posts for the villa: the gate on the first Monday, the terrace that Thursday."),
            FakeAnthropic.Text("Nothing usable in the office's material yet, so nothing was scheduled."));

        await using (var scope = _api.Services.CreateAsyncScope())
        {
            (await scope.ServiceProvider.GetRequiredService<ISocialPlanRunner>().ProcessNextAsync(CancellationToken.None)).ShouldBeTrue();
        }

        // the request named the campaign and the period
        _api.Anthropic.Requests.First().ToJsonString().ShouldContain($"campaign_id {villa}");

        var planned = await OkAsync<SocialPlanRunResponse>(Client.GetAsync($"{Runs}/{run.Id}", superAdmin.AccessToken));
        planned.Status.ShouldBe(SocialPlanRunStatus.Done);
        planned.StartedAt.ShouldNotBeNull();
        planned.FinishedAt.ShouldNotBeNull();
        planned.PostsScheduled.ShouldBe(2);
        planned.Usd.ShouldNotBeNull().ShouldBeGreaterThan(0m);
        planned.Campaigns[0].Status.ShouldBe(SocialPlanCampaignStatus.Done);
        planned.Campaigns[0].PostsScheduled.ShouldBe(2);
        planned.Campaigns[0].Summary.ShouldNotBeNull().ShouldContain("Two posts for the villa");
        planned.Campaigns[1].Status.ShouldBe(SocialPlanCampaignStatus.Done);
        planned.Campaigns[1].PostsScheduled.ShouldBe(0);

        // scheduled, never sent: they wait for approval as ever
        var full = await OkAsync<SocialCampaignResponse>(Client.GetAsync($"/api/social/campaigns/{villa}", superAdmin.AccessToken));
        full.Posts.Count.ShouldBe(2);
        full.Posts.ShouldAllBe(p => p.Status == SocialPostStatus.Scheduled && p.ByProton);
        _api.Meta.Published.ShouldBeEmpty();

        // the starter is told; a campaign takes one of their questions when Proton works on it (the office's used no
        // tools, so it counts as no question, as in the chat); the chats aren't among theirs
        var notice = (await PlanNoticesAsync(publisher, run.Id)).ShouldHaveSingleItem();
        notice.Payload.ShouldNotBeNull().GetProperty("postsScheduled").GetInt32().ShouldBe(2);
        notice.Payload!.Value.GetProperty("campaigns").GetInt32().ShouldBe(2);
        (await OkAsync<ProtonUsageResponse>(Client.GetAsync("/api/proton/usage", publisher.AccessToken))).QuestionsRemaining.ShouldBe(2);
        (await OkAsync<PagedResponse<ProtonConversationSummaryResponse>>(Client.GetAsync("/api/proton/conversations", publisher.AccessToken))).Items.ShouldBeEmpty();

        // the run shows as current, without money for the starter
        var current = await OkAsync<SocialPlanRunResponse>(Client.GetAsync($"{Runs}/current", publisher.AccessToken));
        current.Id.ShouldBe(run.Id);
        current.Usd.ShouldBeNull();
    }

    [Fact]
    public async Task A_run_given_money_for_media_has_Proton_make_it_first_within_that_money_then_plan()
    {
        await EndEarlierRunsAsync();
        var superAdmin = await SuperAdminAsync();
        var publisher = await PublisherAsync(superAdmin);
        var villa = await CampaignAsync(superAdmin, "Villa Rizk");
        var lobby = await new SocialTestSteps(_api, _steps).PictureAsync(publisher, "lobby.jpg");

        // the estimate counts two questions a campaign, and says what is left of the month's cap
        var estimate = await OkAsync<SocialPlanEstimateResponse>(Client.GetAsync($"{Runs}/estimate?campaignIds={villa}&withMedia=true", publisher.AccessToken));
        estimate.Questions.ShouldBe(2);
        var left = estimate.MediaLeftUsd.ShouldNotBeNull();

        // no more than is left of the month
        var over = await (await StartAsync(publisher, new { campaignIds = new[] { villa }, from = Today.AddDays(1).ToString("yyyy-MM-dd"), to = Today.AddDays(7).ToString("yyyy-MM-dd"), mediaLimitUsd = left + 1 }))
            .ShouldFailWithAsync(400, ErrorCodes.ValidationFailed);
        over.Errors.ShouldNotBeNull().ShouldContainKey("mediaLimitUsd");

        var run = await OkAsync<SocialPlanRunResponse>(StartAsync(publisher,
            new { campaignIds = new[] { villa }, from = Today.AddDays(1).ToString("yyyy-MM-dd"), to = Today.AddDays(7).ToString("yyyy-MM-dd"), mediaLimitUsd = 0.60m }));
        run.MediaLimitUsd.ShouldBe(0.60m);

        // the first question makes media: a relit picture (0.05 USD) fits, a 5-second video (0.56 USD) would pass the 0.60
        _api.Anthropic.Reset();
        _api.Anthropic.Reply(
            FakeAnthropic.ToolUse("make_social_media", new { kind = "relight", picture_id = lobby.Id, preset = "dusk" }),
            FakeAnthropic.ToolUse("make_social_media", new { kind = "animate", picture_id = lobby.Id, preset = "orbit" }),
            // no one sees a card in a run, so it never sends a prompt of its own
            FakeAnthropic.ToolUse("make_social_media", new { kind = "relight", picture_id = lobby.Id, preset = "own", prompt = "Moonlight." }),
            FakeAnthropic.Text("Asked for the lobby at dusk."),
            FakeAnthropic.Text("Nothing scheduled: the media isn't ready."));

        await using (var scope = _api.Services.CreateAsyncScope())
        {
            (await scope.ServiceProvider.GetRequiredService<ISocialPlanRunner>().ProcessNextAsync(CancellationToken.None)).ShouldBeTrue();
        }

        var requests = _api.Anthropic.Requests.Select(r => r.ToJsonString()).ToList();
        requests[0].ShouldContain("This first step only makes media for it");
        requests.ShouldContain(r => r.Contains("never a prompt of your own"));
        // the plan question was told what wasn't ready, and may not use it
        requests.Last().ShouldContain("Not ready, so not to be used: the picture in another light from library picture " + lobby.Id);

        await using (var db = _api.Database.CreateContext())
        {
            var jobs = db.SocialGenerations.Where(g => g.PlanRunId == run.Id).ToList();
            var job = jobs.ShouldHaveSingleItem();
            (job.Kind, job.Preset, job.ByProton, job.RequestedById).ShouldBe((SocialGenerationKind.Relight, "dusk", true, publisher.User.Id));
        }

        var planned = await OkAsync<SocialPlanRunResponse>(Client.GetAsync($"{Runs}/{run.Id}", publisher.AccessToken));
        planned.Status.ShouldBe(SocialPlanRunStatus.Done);
        (planned.MediaLimitUsd, planned.MediaSpentUsd).ShouldBe((0.60m, 0.05m));
    }

    [Fact]
    public async Task A_starter_who_lost_access_has_the_rest_of_the_run_failed()
    {
        await EndEarlierRunsAsync();
        var superAdmin = await SuperAdminAsync();
        var publisher = await PublisherAsync(superAdmin);
        var campaign = await CampaignAsync(superAdmin, "Terrace");
        var run = await OkAsync<SocialPlanRunResponse>(StartAsync(publisher, Body([campaign])));

        var revoke = await Client.PutJsonAsync($"/api/users/{publisher.User.Id}/permissions",
            new { changes = new[] { new { code = PermissionCodes.SocialPublish, action = "revoke", reason = "No longer schedules" } } }, superAdmin.AccessToken);
        revoke.IsSuccessStatusCode.ShouldBeTrue(await revoke.Content.ReadAsStringAsync());
        _api.Anthropic.Reset();

        await using (var scope = _api.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<ISocialPlanRunner>().ProcessNextAsync(CancellationToken.None);
        }

        var ended = await OkAsync<SocialPlanRunResponse>(Client.GetAsync($"{Runs}/{run.Id}", superAdmin.AccessToken));
        ended.Status.ShouldBe(SocialPlanRunStatus.Failed);
        ended.Campaigns.ShouldHaveSingleItem().Status.ShouldBe(SocialPlanCampaignStatus.Failed);
        ended.Campaigns[0].Error.ShouldNotBeNull().ShouldContain("no longer plan");
        _api.Anthropic.Requests.ShouldBeEmpty();
    }
}
