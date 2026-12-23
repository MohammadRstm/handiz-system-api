using System.Net;
using System.Text.Json.Nodes;
using ID_Indetails.api.Constants;
using ID_Indetails.api.DTO.Response.Auth;
using ID_Indetails.api.DTO.Response.Common;
using ID_Indetails.api.DTO.Response.Notifications;
using ID_Indetails.api.DTO.Response.Proton;
using ID_Indetails.api.DTO.Response.Social;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Proton.Ui;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace ID_Indetails.IntegrationTests.Api;

/// <summary>Proton with Meta answered by the fake and the Social family of actions switched on.</summary>
public class ProtonSocialApiFactory : ProtonApiFactory
{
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
    }
}

/// <summary>
/// Proton in the Social media area, with a scripted model (docs/proton.md, "Social media"): it reads the area for those
/// who see it, opens its pages, drafts through cards (a post, a campaign of posts, a draft sent for approval), and,
/// when asked to schedule, gives posts their time at once, with a notice instead of a card. It never sends one out
/// on the spot.
/// </summary>
public class ProtonSocialTests : IClassFixture<ProtonSocialApiFactory>
{
    private const string Posts = "/api/social/posts";

    private readonly ProtonSocialApiFactory _api;
    private readonly AuthTestSteps _steps;
    private readonly SocialTestSteps _social;

    public ProtonSocialTests(ProtonSocialApiFactory api)
    {
        _api = api;
        _steps = new AuthTestSteps(api);
        _social = new SocialTestSteps(api, _steps);
        ((MemoryCache)api.Services.GetRequiredService<IMemoryCache>()).Clear();
        api.Meta.Reset();
    }

    private HttpClient Client => _steps.Client;

    private async Task<T> OkAsync<T>(Task<HttpResponseMessage> call)
    {
        var response = await call;
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync());
        return await response.ReadAsync<T>();
    }

    /// <summary>A super admin, who sees the area and has Proton, with the Page and Instagram account connected.</summary>
    private async Task<AuthResponse> ReadyAsync()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        await OkAsync<SocialConnectionResponse>(Client.PostEmptyAsync("/api/social/connection/check", superAdmin.AccessToken));
        return superAdmin;
    }

    private async Task<(ProtonReplyResponse Reply, JsonNode Result)> AskAsync(AuthResponse who, string tool, object input, string said = "Please do that for our social media.")
    {
        _api.Anthropic.Reset();
        _api.Anthropic.Reply(FakeAnthropic.ToolUse(tool, input), FakeAnthropic.Text("Here it is."));
        var response = await Client.PostJsonAsync("/api/proton/messages", new { text = said }, who.AccessToken);
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync());
        var result = JsonNode.Parse(_api.Anthropic.ToolResults(1).Single()["content"]!.GetValue<string>())!;
        return (await response.ReadAsync<ProtonReplyResponse>(), result);
    }

    private async Task<JsonNode> ReadAsync(AuthResponse who, string tool, object input)
    {
        var (_, result) = await AskAsync(who, tool, input);
        result["status"]!.GetValue<string>().ShouldBe("ok", result.ToJsonString());
        return result["data"]!;
    }

    private async Task<ProtonActionOutcomeResponse> ConfirmAsync(AuthResponse who, ProtonReplyResponse reply)
    {
        var response = await Client.PostJsonAsync(
            $"/api/proton/actions/{reply.PendingAction.ShouldNotBeNull().Id}/confirm", new { reply.ConversationId, typed = (string?)null }, who.AccessToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return await response.ReadAsync<ProtonActionOutcomeResponse>();
    }

    [Fact]
    public async Task Social_media_staff_have_Protons_page_tools_though_they_see_no_projects()
    {
        var superAdmin = await ReadyAsync();
        var (_, _, staff) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Admin, DomainCodes.Social);

        var (reply, result) = await AskAsync(staff, "open_page", new { page = "social_analytics" }, "Open the social media analytics.");
        result["status"]!.GetValue<string>().ShouldBe("ok", result.ToJsonString());
        reply.UiCommands.ShouldHaveSingleItem().Page.ShouldBe(ProtonPage.SocialAnalytics);

        // each page still checks its own permission: the businesses' pages stay closed to them
        var (_, outside) = await AskAsync(staff, "open_page", new { page = "projects" }, "Open the projects.");
        outside["status"]!.GetValue<string>().ShouldNotBe("ok");
    }

    private static object Draft(string text, params object[] pictures) => new
    {
        text,
        kind = "Projects",
        pictures,
        places = new object[] { new { platform = "instagram", placement = "feed", text = text + " #architecture" }, new { platform = "facebook", placement = "feed" } },
        day = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(5)).ToString("yyyy-MM-dd"),
        time = "09:30",
    };

    [Fact]
    public async Task The_area_is_read_and_opened_by_those_who_see_it()
    {
        var superAdmin = await ReadyAsync();
        var (_, _, designAdmin) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Admin, DomainCodes.Design);
        var facebook = (await OkAsync<SocialPostOptionsResponse>(Client.GetAsync($"{Posts}/options", superAdmin.AccessToken))).Accounts
            .First(a => a.Platform == SocialPlatform.Facebook).Id;
        var post = await OkAsync<SocialPostResponse>(Client.PostJsonAsync(Posts, new
        {
            caption = "The office is closed on Friday.", media = Array.Empty<object>(), targets = new object[] { new { accountId = facebook, placement = "feed" } },
        }, superAdmin.AccessToken));

        var one = await ReadAsync(superAdmin, "get_social_post", new { post_id = post.Id });
        one["text"]!.GetValue<string>().ShouldBe("The office is closed on Friday.");
        one["status"]!.GetValue<string>().ShouldBe("draft");
        one["places"]!.AsArray().Single()!["where"]!.GetValue<string>().ShouldBe("Facebook post");

        var listed = await ReadAsync(superAdmin, "get_social_posts", new { status = "draft" });
        listed["posts"]!.AsArray().ShouldContain(p => p!["id"]!.GetValue<long>() == post.Id);

        var overview = await ReadAsync(superAdmin, "get_social_overview", new { });
        overview["connected"]!.GetValue<bool>().ShouldBeTrue();
        overview["accounts"]!.AsArray().Select(a => a!["platform"]!.GetValue<string>()).ShouldBe(["facebook", "instagram"], ignoreOrder: true);

        var (opened, _) = await AskAsync(superAdmin, "open_page", new { page = "social_calendar" });
        opened.UiCommands.ShouldHaveSingleItem().Page.ShouldBe(ProtonPage.SocialCalendar);

        // someone who doesn't see the area isn't offered its tools, and can't have its pages opened
        var (_, refused) = await AskAsync(designAdmin, "open_page", new { page = "social_posts" });
        refused["status"]!.GetValue<string>().ShouldNotBe("ok");
        _api.Anthropic.ToolsOffered(0).ShouldNotContain("get_social_posts");
        _api.Anthropic.ToolsOffered(0).ShouldNotContain("propose_social_post");
    }

    [Fact]
    public async Task A_draft_is_proposed_then_saved_as_proton_s_and_never_given_a_time_that_holds()
    {
        var superAdmin = await ReadyAsync();
        var pool = await _social.PictureAsync(superAdmin, "pool.jpg");

        var (reply, card) = await AskAsync(superAdmin, "propose_social_post", new
        {
            post = Draft("A villa above the sea.", new { library_id = pool.Id, description = "The pool at dusk" }),
        });

        card["status"]!.GetValue<string>().ShouldBe("proposed", card.ToJsonString());
        var pending = reply.PendingAction.ShouldNotBeNull();
        pending.Preview.Title.ShouldBe("Save a draft social media post");
        pending.Preview.Changes.Single(c => c.Label == "Goes to").After.ShouldBe("Instagram post, Facebook post");
        pending.Preview.Note!.ShouldContain("Nothing goes out");
        // nothing is saved until the card is confirmed
        (await OkAsync<SocialPostsResponse>(Client.GetAsync($"{Posts}?status=draft&pageSize=100", superAdmin.AccessToken)))
            .Items.ShouldNotContain(p => p.Caption == "A villa above the sea.");

        var done = await ConfirmAsync(superAdmin, reply);

        done.Status.ShouldBe(ProtonActionStatus.Succeeded);
        var saved = (await OkAsync<SocialPostsResponse>(Client.GetAsync($"{Posts}?status=draft&pageSize=100", superAdmin.AccessToken)))
            .Items.Single(p => p.Caption == "A villa above the sea." && p.ByProton);
        var post = await OkAsync<SocialPostResponse>(Client.GetAsync($"{Posts}/{saved.Id}", superAdmin.AccessToken));
        (post.Status, post.ByProton, post.Pillar).ShouldBe((SocialPostStatus.Draft, true, "Projects"));
        post.ScheduledAt.ShouldNotBeNull();
        post.Media.ShouldHaveSingleItem().ShouldSatisfyAllConditions(m => m.AssetId.ShouldBe(pool.Id), m => m.AltText.ShouldBe("The pool at dusk"));
        post.Targets.Select(t => (t.Platform, t.Placement)).ShouldBe(
            [(SocialPlatform.Instagram, SocialPlacement.Feed), (SocialPlatform.Facebook, SocialPlacement.Feed)], ignoreOrder: true);
        post.Targets.Single(t => t.Platform == SocialPlatform.Instagram).Caption.ShouldBe("A villa above the sea. #architecture");
        _api.Meta.Published.ShouldBeEmpty();

        // the draft is changed the same way, and sent for approval
        var (changed, _) = await AskAsync(superAdmin, "propose_social_post", new
        {
            post_id = post.Id,
            post = new { text = "A villa above the sea, finished this spring.", places = new object[] { new { platform = "facebook", placement = "feed" } } },
        });
        await ConfirmAsync(superAdmin, changed);
        var after = await OkAsync<SocialPostResponse>(Client.GetAsync($"{Posts}/{post.Id}", superAdmin.AccessToken));
        (after.Caption, after.Targets.Count, after.Media.Count).ShouldBe(("A villa above the sea, finished this spring.", 1, 0));

        var (sent, _) = await AskAsync(superAdmin, "propose_social_submit", new { post_id = post.Id });
        await ConfirmAsync(superAdmin, sent);
        (await OkAsync<SocialPostResponse>(Client.GetAsync($"{Posts}/{post.Id}", superAdmin.AccessToken))).Status.ShouldBe(SocialPostStatus.AwaitingApproval);
        _api.Meta.Published.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_campaign_is_planned_as_drafts_in_one_card()
    {
        var superAdmin = await ReadyAsync();
        var pool = await _social.PictureAsync(superAdmin, "pool.jpg");
        var name = "Villa Rizk " + Guid.NewGuid().ToString("N")[..6];

        var (reply, card) = await AskAsync(superAdmin, "propose_social_campaign", new
        {
            name,
            brief = "Two posts on the villa: the pool, then the concept.",
            posts = new[]
            {
                Draft("The pool, above the sea.", new { library_id = pool.Id, description = "The pool at dusk" }),
                Draft("How the house steps down the hill.", new { library_id = pool.Id }),
            },
        });

        card["status"]!.GetValue<string>().ShouldBe("proposed", card.ToJsonString());
        var preview = reply.PendingAction.ShouldNotBeNull().Preview;
        preview.Title.ShouldBe($"Plan the campaign {name}: 2 draft posts");
        preview.Changes.Count(c => c.Label.StartsWith("Post ")).ShouldBe(2);

        (await ConfirmAsync(superAdmin, reply)).Status.ShouldBe(ProtonActionStatus.Succeeded);

        var campaign = (await OkAsync<SocialCampaignsResponse>(Client.GetAsync("/api/social/campaigns", superAdmin.AccessToken))).Items.Single(c => c.Name == name);
        (campaign.ByProton, campaign.Posts, campaign.Drafts).ShouldBe((true, 2, 2));
        var full = await OkAsync<SocialCampaignResponse>(Client.GetAsync($"/api/social/campaigns/{campaign.Id}", superAdmin.AccessToken));
        full.Posts.ShouldAllBe(p => p.Status == SocialPostStatus.Draft && p.ByProton && p.Pictures == 1);
        _api.Meta.Published.ShouldBeEmpty();

        // a plan that would fail the API's own checks is refused before any card is drawn
        var (_, tooLong) = await AskAsync(superAdmin, "propose_social_campaign", new { name = "Too long", posts = new[] { Draft(new string('x', 70_000)) } });
        tooLong["status"]!.GetValue<string>().ShouldNotBe("proposed");
        var (_, nowhere) = await AskAsync(superAdmin, "propose_social_campaign", new { name = "Nowhere", posts = new[] { new { text = "Hello", places = Array.Empty<object>() } } });
        nowhere["status"]!.GetValue<string>().ShouldNotBe("proposed");
    }
}

public class ProtonSocialSchedulingTests : IClassFixture<ProtonSocialApiFactory>
{
    private const string Posts = "/api/social/posts";
    private const string Campaigns = "/api/social/campaigns";

    private readonly ProtonSocialApiFactory _api;
    private readonly AuthTestSteps _steps;
    private readonly SocialTestSteps _social;

    public ProtonSocialSchedulingTests(ProtonSocialApiFactory api)
    {
        _api = api;
        _steps = new AuthTestSteps(api);
        _social = new SocialTestSteps(api, _steps);
        ((MemoryCache)api.Services.GetRequiredService<IMemoryCache>()).Clear();
        api.Meta.Reset();
    }

    private HttpClient Client => _steps.Client;

    private async Task<T> OkAsync<T>(Task<HttpResponseMessage> call)
    {
        var response = await call;
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync());
        return await response.ReadAsync<T>();
    }

    private async Task<(ProtonReplyResponse Reply, JsonNode Result)> AskAsync(AuthResponse who, string tool, object input, string said)
    {
        _api.Anthropic.Reset();
        _api.Anthropic.Reply(FakeAnthropic.ToolUse(tool, input), FakeAnthropic.Text("Done."));
        var response = await Client.PostJsonAsync("/api/proton/messages", new { text = said }, who.AccessToken);
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync());
        var result = JsonNode.Parse(_api.Anthropic.ToolResults(1).Single()["content"]!.GetValue<string>())!;
        return (await response.ReadAsync<ProtonReplyResponse>(), result);
    }

    private static object Post(string text, int daysAhead, string time = "09:30") => new
    {
        text,
        kind = "Projects",
        places = new object[] { new { platform = "facebook", placement = "feed" } },
        day = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(daysAhead)).ToString("yyyy-MM-dd"),
        time,
    };

    private async Task<List<NotificationResponse>> NoticesAsync(AuthResponse person, string subjectType, long subjectId)
        => (await OkAsync<PagedResponse<NotificationResponse>>(Client.GetAsync("/api/notifications?pageSize=100", person.AccessToken))).Items
            .Where(n => n.Kind == NotificationKinds.SocialPostsScheduledByProton && n.SubjectType == subjectType && n.SubjectId == subjectId).ToList();

    [Fact]
    public async Task Asked_to_plan_and_schedule_a_campaign_proton_does_it_at_once_and_the_admins_are_told()
    {
        // someone who drafts asks (social media's staff hold Proton by default); the super admin and the area's other
        // admin are told
        var (superAdmin, staff) = await _social.PeopleAsync();
        await OkAsync<SocialConnectionResponse>(Client.PostEmptyAsync("/api/social/connection/check", superAdmin.AccessToken));
        var (_, _, colleague) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Admin, DomainCodes.Social);
        var name = "Villa Hassan " + Guid.NewGuid().ToString("N")[..6];

        var (reply, result) = await AskAsync(staff, "schedule_social_campaign", new
        {
            name,
            brief = "A week on the villa: the gate, the terrace, the stair.",
            posts = new[] { Post("The gate and the drive.", 2), Post("The terrace at noon.", 3), Post("The stair, in oak.", 4) },
        }, "Open a new campaign for the Villa Hassan project and schedule three posts for the coming week.");

        // no card: it is done
        result["status"]!.GetValue<string>().ShouldBe("done", result.ToJsonString());
        reply.PendingAction.ShouldBeNull();
        result["message"]!.GetValue<string>().ShouldContain("3 posts are scheduled");
        result["message"]!.GetValue<string>().ShouldContain("were told");

        var campaign = (await OkAsync<SocialCampaignsResponse>(Client.GetAsync(Campaigns, staff.AccessToken))).Items.Single(c => c.Name == name);
        campaign.ByProton.ShouldBeTrue();
        var full = await OkAsync<SocialCampaignResponse>(Client.GetAsync($"{Campaigns}/{campaign.Id}", staff.AccessToken));
        full.Posts.Count.ShouldBe(3);
        full.Posts.ShouldAllBe(p => p.Status == SocialPostStatus.Scheduled && p.ScheduledWithNotice && p.ByProton);
        // nothing has gone out: each waits for its own time
        _api.Meta.Published.ShouldBeEmpty();

        (await NoticesAsync(superAdmin, "social_campaign", campaign.Id)).ShouldHaveSingleItem().Actor!.Id.ShouldBe(staff.User.Id);
        (await NoticesAsync(colleague, "social_campaign", campaign.Id)).ShouldHaveSingleItem();
        (await NoticesAsync(staff, "social_campaign", campaign.Id)).ShouldBeEmpty();
        // it is on record as carried out, like a confirmed change
        var mine = await OkAsync<List<ProtonActionSummaryResponse>>(Client.GetAsync("/api/proton/actions", staff.AccessToken));
        mine.First(a => a.Tool == "schedule_social_campaign").Status.ShouldBe(ProtonActionStatus.Succeeded);

        // more posts for the campaign that now exists
        var (_, added) = await AskAsync(staff, "schedule_social_campaign", new
        {
            campaign_id = campaign.Id, posts = new[] { Post("The pool, a week later.", 9) },
        }, "Add one more scheduled post to that campaign for the week after.");
        added["status"]!.GetValue<string>().ShouldBe("done", added.ToJsonString());
        added["message"]!.GetValue<string>().ShouldContain($"Added to the campaign {name}");
        (await OkAsync<SocialCampaignResponse>(Client.GetAsync($"{Campaigns}/{campaign.Id}", staff.AccessToken))).Posts.Count.ShouldBe(4);

        // any of those told dismisses the lot
        (await OkAsync<SocialWithdrawnResponse>(Client.PostEmptyAsync($"{Campaigns}/{campaign.Id}/withdraw", colleague.AccessToken))).Moved.ShouldBe(4);
    }

    [Fact]
    public async Task Existing_posts_are_scheduled_at_once_and_one_too_soon_stays_a_draft()
    {
        var (superAdmin, staff) = await _social.PeopleAsync();
        var connection = await OkAsync<SocialConnectionResponse>(Client.PostEmptyAsync("/api/social/connection/check", superAdmin.AccessToken));
        var facebook = connection.Accounts.Single(a => a.Platform == SocialPlatform.Facebook).Id;
        async Task<SocialPostResponse> DraftAsync(string caption) => await OkAsync<SocialPostResponse>(Client.PostJsonAsync(Posts, new
        {
            caption, media = Array.Empty<object>(), targets = new object[] { new { accountId = facebook, placement = "feed" } },
        }, staff.AccessToken));
        var ready = await DraftAsync("The office is closed on Friday.");
        var soon = await DraftAsync("Back on Monday.");
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        // the super admin asks here; the area's own admin is told
        var (reply, result) = await AskAsync(superAdmin, "schedule_social_posts", new
        {
            posts = new object[]
            {
                new { post_id = ready.Id, day = today.AddDays(2).ToString("yyyy-MM-dd"), time = "08:00" },
                new { post_id = soon.Id, day = today.AddDays(-1).ToString("yyyy-MM-dd"), time = "08:00" },
            },
        }, "Schedule those two posts.");

        result["status"]!.GetValue<string>().ShouldBe("done", result.ToJsonString());
        reply.PendingAction.ShouldBeNull();
        var message = result["message"]!.GetValue<string>();
        message.ShouldContain("1 post is scheduled");
        message.ShouldContain($"post {soon.Id}:");
        (await OkAsync<SocialPostResponse>(Client.GetAsync($"{Posts}/{ready.Id}", staff.AccessToken))).ScheduledWithNotice.ShouldBeTrue();
        (await OkAsync<SocialPostResponse>(Client.GetAsync($"{Posts}/{soon.Id}", staff.AccessToken))).Status.ShouldBe(SocialPostStatus.Draft);
        (await NoticesAsync(staff, "social_post", ready.Id)).ShouldHaveSingleItem();
    }
}

/// <summary>With the Social family off, as it is until someone switches it on, Proton reads the area but proposes nothing in it.</summary>
public class ProtonSocialOffTests(ProtonApiFactory api) : IClassFixture<ProtonApiFactory>
{
    private readonly AuthTestSteps _steps = new(api);

    [Fact]
    public async Task While_the_family_is_off_a_draft_is_refused()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        api.Anthropic.Reset();
        api.Anthropic.Reply(
            FakeAnthropic.ToolUse("propose_social_post", new { post = new { text = "Hello", places = new object[] { new { platform = "facebook", placement = "feed" } } } }),
            FakeAnthropic.Text("I can't do that here."));

        var response = await _steps.Client.PostJsonAsync("/api/proton/messages", new { text = "Draft a post saying hello." }, superAdmin.AccessToken);

        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync());
        (await response.ReadAsync<ProtonReplyResponse>()).PendingAction.ShouldBeNull();
        JsonNode.Parse(api.Anthropic.ToolResults(1).Single()["content"]!.GetValue<string>())!["status"]!.GetValue<string>().ShouldBe("refused");
    }

    [Fact]
    public async Task While_the_family_is_off_nothing_is_scheduled_either()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        api.Anthropic.Reset();
        api.Anthropic.Reply(
            FakeAnthropic.ToolUse("schedule_social_posts", new { posts = new object[] { new { post_id = 1, day = "2030-01-01", time = "09:00" } } }),
            FakeAnthropic.Text("I can't do that here."));

        var response = await _steps.Client.PostJsonAsync("/api/proton/messages", new { text = "Schedule post 1." }, superAdmin.AccessToken);

        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync());
        JsonNode.Parse(api.Anthropic.ToolResults(1).Single()["content"]!.GetValue<string>())!["status"]!.GetValue<string>().ShouldBe("refused");
    }
}
