using System.Net;
using ID_Indetails.api.Business.Social;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Data;
using ID_Indetails.api.DTO.Response.Auth;
using ID_Indetails.api.DTO.Response.Clients;
using ID_Indetails.api.DTO.Response.Company;
using ID_Indetails.api.DTO.Response.Social;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Models;
using Microsoft.EntityFrameworkCore;
using ID_Indetails.api.Services.Social.Abstraction;
using ID_Indetails.api.Services.Social.Implementation;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace ID_Indetails.IntegrationTests.Api;

/// <summary>Social media with the company's ad account switched on, against the fake Meta.</summary>
public sealed class SocialAdsApiFactory : SocialPublishingApiFactory
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Social:Ads:Enabled", "true");
        builder.UseSetting("Social:Ads:AdAccountId", "333");
        builder.UseSetting("Social:Ads:ReadingEnabled", "false");
    }
}

/// <summary>
/// The company's Meta ads and the leads of its forms (docs/social-media.md, "Ads" and "Leads"). The ad account and
/// the database are shared by every test here, so each test follows the campaigns, days and leads it made itself; the
/// days a test reads in are dated in 2003, which no other test's period reaches.
/// </summary>
public class SocialAdsTests : IClassFixture<SocialAdsApiFactory>
{
    private const string Posts = "/api/social/posts";
    private const string Ads = "/api/social/ads";
    private const string Leads = "/api/social/leads";

    private readonly SocialAdsApiFactory _api;
    private readonly AuthTestSteps _steps;
    private readonly SocialTestSteps _social;

    public SocialAdsTests(SocialAdsApiFactory api)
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

    private sealed record Setup(AuthResponse SuperAdmin, AuthResponse Staff, long Facebook, long Instagram);

    private async Task<Setup> ReadyAsync()
    {
        var (superAdmin, staff) = await _social.PeopleAsync();
        var connection = await OkAsync<SocialConnectionResponse>(Client.PostEmptyAsync("/api/social/connection/check", superAdmin.AccessToken));
        // no caps unless a test sets them
        await OkAsync<SocialAdCapsResponse>(Client.PutJsonAsync($"{Ads}/caps", new { perBoost = (decimal?)null, perMonth = (decimal?)null }, superAdmin.AccessToken));
        return new Setup(
            superAdmin, staff,
            connection.Accounts.Single(a => a is { Platform: SocialPlatform.Facebook, Status: SocialAccountStatus.Ok }).Id,
            connection.Accounts.Single(a => a is { Platform: SocialPlatform.Instagram, Status: SocialAccountStatus.Ok }).Id);
    }

    /// <summary>A post with one picture, out on Facebook and Instagram.</summary>
    private async Task<SocialPostResponse> PublishedAsync(Setup s)
    {
        var picture = await _social.PictureAsync(s.Staff, "villa.jpg");
        var draft = await OkAsync<SocialPostResponse>(Client.PostJsonAsync(Posts, new
        {
            caption = "A villa above the sea.",
            media = new object[] { new { assetId = picture.Id } },
            targets = new object[] { new { accountId = s.Facebook, placement = "feed" }, new { accountId = s.Instagram, placement = "feed" } },
        }, s.Staff.AccessToken));
        await OkAsync<SocialPostResponse>(Client.PostEmptyAsync($"{Posts}/{draft.Id}/publish", s.SuperAdmin.AccessToken));
        await _social.PublishDueAsync();
        var post = await OkAsync<SocialPostResponse>(Client.GetAsync($"{Posts}/{draft.Id}", s.Staff.AccessToken));
        post.Status.ShouldBe(SocialPostStatus.Published);
        return post;
    }

    private static object Boost(long targetId, string goal = "messages", decimal daily = 10m, int days = 5, string? chat = "messenger", string? leadFormId = null)
        => new
        {
            targetId,
            goal,
            dailyBudget = daily,
            days,
            chat,
            leadFormId,
            audience = new
            {
                places = new object[] { new { key = "LB", name = "Lebanon", kind = "country" }, new { key = "1234", name = "Beirut", kind = "city", radiusKm = 20 } },
                ageMin = 25,
                ageMax = 55,
                interests = Array.Empty<object>(),
                facebook = true,
                instagram = true,
            },
        };

    private async Task<int> ReadAdsAsync()
    {
        await using var scope = _api.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ISocialAdsReader>().ReadAdsAsync();
    }

    private async Task<int> ReadLeadsAsync()
    {
        await using var scope = _api.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ISocialAdsReader>().ReadLeadsAsync();
    }

    [Fact]
    public async Task A_boost_makes_its_campaign_ad_set_and_ad_paused_and_switches_them_on_campaign_last()
    {
        var s = await ReadyAsync();
        var post = await PublishedAsync(s);
        var facebook = post.Targets.Single(t => t.Platform == SocialPlatform.Facebook);

        var boost = await OkAsync<SocialAdResponse>(Client.PostJsonAsync($"{Ads}/boosts", Boost(facebook.Id), s.SuperAdmin.AccessToken));

        boost.Campaign.Status.ShouldBe(SocialAdStatus.InReview);
        boost.Campaign.Goal.ShouldBe(SocialAdGoal.Messages);
        boost.Campaign.FromHourline.ShouldBeTrue();
        boost.Campaign.PostId.ShouldBe(post.Id);
        boost.Campaign.Currency.ShouldBe("USD");
        boost.Chat.ShouldBe(SocialAdChat.Messenger);
        boost.Audience!.Places.Count.ShouldBe(2);

        var campaign = _api.Meta.AdRequests.OfType<MetaCampaignRequest>().ShouldHaveSingleItem();
        campaign.Objective.ShouldBe("OUTCOME_ENGAGEMENT");
        campaign.Name.ShouldEndWith(SocialAdsService.Tag(boost.Campaign.Id));
        var adSet = _api.Meta.AdRequests.OfType<MetaAdSetRequest>().ShouldHaveSingleItem();
        (adSet.OptimizationGoal, adSet.DestinationType, adSet.DailyBudget).ShouldBe(("CONVERSATIONS", "MESSENGER", 10m));
        adSet.Targeting.ShouldContain("\"countries\":[\"LB\"]");
        adSet.Targeting.ShouldContain("\"age_min\":25");
        var ad = _api.Meta.AdRequests.OfType<MetaAdRequest>().ShouldHaveSingleItem();
        ad.PagePostId.ShouldNotBeNull().ShouldStartWith("111_");
        ad.InstagramMediaId.ShouldBeNull();
        // the ad and its ad set go on before the campaign: until it is on, nothing spends
        _api.Meta.AdStatusChanges.Select(c => c.Split(':')[1]).ShouldBe(["ACTIVE", "ACTIVE", "ACTIVE"]);
        _api.Meta.AdStatusChanges[^1].ShouldBe($"{_api.Meta.AdCampaigns.Keys.Single()}:ACTIVE");

        // the post's boosts are listed on it
        var ofPost = await OkAsync<SocialAdsResponse>(Client.GetAsync($"{Ads}?postId={post.Id}", s.SuperAdmin.AccessToken));
        ofPost.Connected.ShouldBeTrue();
        ofPost.Campaigns.ShouldHaveSingleItem().Id.ShouldBe(boost.Campaign.Id);
    }

    [Fact]
    public async Task A_refused_step_leaves_the_boost_failed_and_trying_again_carries_on_from_there()
    {
        var s = await ReadyAsync();
        var post = await PublishedAsync(s);
        var instagram = post.Targets.Single(t => t.Platform == SocialPlatform.Instagram);
        _api.Meta.Refuses.Add(nameof(IMetaClient.CreateAdSetAsync));

        var failed = await OkAsync<SocialAdResponse>(Client.PostJsonAsync($"{Ads}/boosts", Boost(instagram.Id, "seen", chat: null), s.SuperAdmin.AccessToken));

        failed.Campaign.Status.ShouldBe(SocialAdStatus.Failed);
        failed.Campaign.ErrorMessage.ShouldNotBeNullOrWhiteSpace();
        failed.Campaign.CanRetry.ShouldBeTrue();
        _api.Meta.AdStatusChanges.ShouldBeEmpty();

        _api.Meta.Refuses.Clear();
        var retried = await OkAsync<SocialAdResponse>(Client.PostEmptyAsync($"{Ads}/{failed.Campaign.Id}/retry", s.SuperAdmin.AccessToken));

        retried.Campaign.Status.ShouldBe(SocialAdStatus.InReview);
        retried.Campaign.ErrorMessage.ShouldBeNull();
        // one campaign in all: the retry started from the ad set
        _api.Meta.AdRequests.OfType<MetaCampaignRequest>().Count().ShouldBe(1);
        _api.Meta.AdRequests.OfType<MetaAdRequest>().ShouldHaveSingleItem().InstagramMediaId.ShouldNotBeNullOrWhiteSpace();
        (await Client.PostEmptyAsync($"{Ads}/{failed.Campaign.Id}/retry", s.SuperAdmin.AccessToken)).StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
    }

    [Fact]
    public async Task A_campaign_whose_answer_was_lost_is_found_again_by_its_tag_and_not_made_twice()
    {
        var s = await ReadyAsync();
        var post = await PublishedAsync(s);
        var facebook = post.Targets.Single(t => t.Platform == SocialPlatform.Facebook);
        _api.Meta.LosesAnswerOf.Add(nameof(IMetaClient.CreateAdCampaignAsync));

        var failed = await OkAsync<SocialAdResponse>(Client.PostJsonAsync($"{Ads}/boosts", Boost(facebook.Id, "seen", chat: null), s.SuperAdmin.AccessToken));
        failed.Campaign.Status.ShouldBe(SocialAdStatus.Failed);

        _api.Meta.LosesAnswerOf.Clear();
        var retried = await OkAsync<SocialAdResponse>(Client.PostEmptyAsync($"{Ads}/{failed.Campaign.Id}/retry", s.SuperAdmin.AccessToken));

        retried.Campaign.Status.ShouldBe(SocialAdStatus.InReview);
        _api.Meta.AdRequests.OfType<MetaCampaignRequest>().Count().ShouldBe(1);
        _api.Meta.AdStatusChanges[^1].ShouldBe($"{_api.Meta.AdCampaigns.Keys.Single()}:ACTIVE");
    }

    [Fact]
    public async Task The_caps_hold_a_boost_back_and_a_story_or_a_draft_is_never_boosted()
    {
        var s = await ReadyAsync();
        var post = await PublishedAsync(s);
        var facebook = post.Targets.Single(t => t.Platform == SocialPlatform.Facebook);
        await OkAsync<SocialAdCapsResponse>(Client.PutJsonAsync($"{Ads}/caps", new { perBoost = 40m, perMonth = 100_000m }, s.SuperAdmin.AccessToken));

        var tooMuch = await Client.PostJsonAsync($"{Ads}/boosts", Boost(facebook.Id, daily: 10m, days: 5), s.SuperAdmin.AccessToken);

        tooMuch.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await tooMuch.Content.ReadAsStringAsync()).ShouldContain(ErrorCodes.SocialAdCapExceeded);
        _api.Meta.AdRequests.ShouldBeEmpty();

        // a leads boost needs a form, and Messages needs where people write
        var noForm = await Client.PostJsonAsync($"{Ads}/boosts", Boost(facebook.Id, "leads", daily: 2m, days: 2, chat: null), s.SuperAdmin.AccessToken);
        noForm.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        var unknown = await Client.PostJsonAsync($"{Ads}/boosts", Boost(long.MaxValue, daily: 2m, days: 2), s.SuperAdmin.AccessToken);
        unknown.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task A_running_ad_pauses_starts_again_and_once_stopped_stays_stopped()
    {
        var s = await ReadyAsync();
        var post = await PublishedAsync(s);
        var boost = await OkAsync<SocialAdResponse>(Client.PostJsonAsync(
            $"{Ads}/boosts", Boost(post.Targets.Single(t => t.Platform == SocialPlatform.Facebook).Id, "seen", chat: null), s.SuperAdmin.AccessToken));
        var id = boost.Campaign.Id;

        (await OkAsync<SocialAdResponse>(Client.PostEmptyAsync($"{Ads}/{id}/pause", s.SuperAdmin.AccessToken))).Campaign.Status.ShouldBe(SocialAdStatus.Paused);
        (await OkAsync<SocialAdResponse>(Client.PostEmptyAsync($"{Ads}/{id}/resume", s.SuperAdmin.AccessToken))).Campaign.Status.ShouldBe(SocialAdStatus.Active);
        var stopped = await OkAsync<SocialAdResponse>(Client.PostEmptyAsync($"{Ads}/{id}/stop", s.SuperAdmin.AccessToken));

        stopped.Campaign.Status.ShouldBe(SocialAdStatus.Stopped);
        stopped.Campaign.CanResume.ShouldBeFalse();
        _api.Meta.AdStatusChanges[^1].ShouldEndWith(":ARCHIVED");
        (await Client.PostEmptyAsync($"{Ads}/{id}/resume", s.SuperAdmin.AccessToken)).StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
    }

    [Fact]
    public async Task Campaigns_made_in_ads_manager_are_read_in_and_their_spend_is_a_company_expense()
    {
        var s = await ReadyAsync();
        var id = FakeMeta.NewAdId();
        _api.Meta.AdCampaigns[id] = new MetaAdCampaign(id, $"Spring leads {id}", "OUTCOME_LEADS", "ACTIVE", 12m, null, new DateTime(2003, 1, 1, 0, 0, 0, DateTimeKind.Utc), null);
        _api.Meta.AdDays[id] =
        [
            new MetaAdDay(new DateOnly(2003, 1, 10), 12.5m, 900, 1400, 30, 0, 2),
            new MetaAdDay(new DateOnly(2003, 1, 11), 7.5m, 600, 800, 20, 0, 1),
        ];

        (await ReadAdsAsync()).ShouldBeGreaterThanOrEqualTo(1);

        var report = await OkAsync<SocialAdsResponse>(Client.GetAsync($"{Ads}?from=2003-01-01&to=2003-01-31&search={id}", s.SuperAdmin.AccessToken));
        var row = report.Campaigns.ShouldHaveSingleItem();
        (row.FromHourline, row.Goal, row.Status, row.Spend, row.Leads, row.Reach).ShouldBe((false, SocialAdGoal.Leads, SocialAdStatus.Active, 20m, 2L + 1, 1500L));
        report.LastReadAt.ShouldNotBeNull();

        // reading again replaces each day rather than adding it twice
        await ReadAdsAsync();
        var again = await OkAsync<SocialAdResponse>(Client.GetAsync($"{Ads}/{row.Id}", s.SuperAdmin.AccessToken));
        again.Days.Count.ShouldBe(2);

        var overview = await OkAsync<CompanyOverviewResponse>(Client.GetAsync("/api/company/overview?from=2003-01-01&to=2003-01-31", s.SuperAdmin.AccessToken));
        overview.Advertising.ShouldBeGreaterThanOrEqualTo(20m);
        overview.Expenses.ShouldBe(
            overview.Overhead + overview.OneOffExpenses + overview.FixedSalaries + overview.PaidLeave + overview.OvertimePremium
            + overview.AdvanceWriteOffs + overview.Advertising + overview.AiMedia);
    }

    [Fact]
    public async Task Paid_media_sets_each_goal_s_spend_against_its_results_and_says_where_the_money_went()
    {
        var s = await ReadyAsync();
        var id = FakeMeta.NewAdId();
        _api.Meta.AdCampaigns[id] = new MetaAdCampaign(id, $"Autumn leads {id}", "OUTCOME_LEADS", "ACTIVE", 12m, null, new DateTime(2004, 5, 1, 0, 0, 0, DateTimeKind.Utc), null);
        _api.Meta.AdDays[id] =
        [
            new MetaAdDay(new DateOnly(2004, 5, 10), 12.5m, 900, 1400, 30, 0, 2),
            new MetaAdDay(new DateOnly(2004, 5, 11), 7.5m, 600, 800, 20, 0, 2),
        ];
        _api.Meta.AdParts[$"{id}/publisher_platform"] =
        [
            new MetaAdPart(new DateOnly(2004, 5, 10), "instagram", 9m, 700, 1000, 22, 0, 2),
            new MetaAdPart(new DateOnly(2004, 5, 10), "facebook", 3.5m, 200, 400, 8, 0, 0),
        ];
        _api.Meta.AdParts[$"{id}/age,gender"] = [new MetaAdPart(new DateOnly(2004, 5, 11), "25-34.female", 7.5m, 600, 800, 20, 0, 2)];
        await ReadAdsAsync();
        // read again: a day's parts are replaced, never added twice
        await ReadAdsAsync();

        const string span = "from=2004-05-01&to=2004-05-31";
        var paid = await OkAsync<SocialPaidResponse>(Client.GetAsync($"/api/social/analytics/paid?{span}", s.SuperAdmin.AccessToken));
        var row = paid.Campaigns.Single(c => c.Name.EndsWith(id));
        (row.Goal, row.ResultKind, row.Spend, row.Impressions, row.Clicks, row.Results, row.CostPerResult)
            .ShouldBe((SocialAdGoal.Leads, SocialPaidResult.Leads, 20m, 2200, 50, 4, 5m));
        (paid.Connected, paid.Currency, paid.PreviousFrom, paid.PreviousTo).ShouldBe((true, "USD", new DateOnly(2004, 3, 31), new DateOnly(2004, 4, 30)));
        var leads = paid.Goals.Single(g => g.Goal == SocialAdGoal.Leads);
        leads.ResultKind.ShouldBe(SocialPaidResult.Leads);
        leads.Spend.Value!.Value.ShouldBeGreaterThanOrEqualTo(20m);
        leads.Results.Value!.Value.ShouldBeGreaterThanOrEqualTo(4m);
        paid.Spend.Value!.Value.ShouldBeGreaterThanOrEqualTo(20m);
        paid.Campaigns.Select(c => c.Spend).ShouldBe(paid.Campaigns.Select(c => c.Spend).OrderByDescending(x => x));

        var byPlatform = paid.Splits.Single(x => x.Dimension == SocialAdDimension.Platform).Parts;
        byPlatform.Single(p => p.Key == "instagram").Spend.ShouldBeGreaterThanOrEqualTo(9m);
        byPlatform.Sum(p => p.SpendShare ?? 0).ShouldBeInRange(99.5m, 100.5m);
        paid.Splits.Single(x => x.Dimension == SocialAdDimension.AgeGender).Parts.Single(p => p.Key == "25-34.female").Results!.Value.ShouldBeGreaterThanOrEqualTo(2);
        await using (var scope = _api.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<IdIndetailsDbContext>();
            (await db.SocialAdBreakdowns.CountAsync(b => b.CampaignId == row.Id)).ShouldBe(3);
        }

        // the span before had no ads: unknown, never zero
        var before = await OkAsync<SocialPaidResponse>(Client.GetAsync("/api/social/analytics/paid?from=1999-01-01&to=1999-01-31", s.SuperAdmin.AccessToken));
        (before.Spend.Value, before.Campaigns.Count, before.Splits.Count, before.Goals.Count).ShouldBe((null, 0, 0, 0));

        // money is for those who run the ads
        await (await Client.GetAsync($"/api/social/analytics/paid?{span}", s.Staff.AccessToken)).ShouldFailWithAsync(403, ErrorCodes.Forbidden);
        await (await Client.GetAsync($"/api/social/analytics/paid?{span}")).ShouldFailWithAsync(401, ErrorCodes.Unauthenticated);
    }

    [Fact]
    public async Task A_boosted_post_is_shown_beside_its_ad_and_a_split_meta_refuses_is_passed_over()
    {
        var s = await ReadyAsync();
        var post = await PublishedAsync(s);
        var facebook = post.Targets.Single(t => t.Platform == SocialPlatform.Facebook);
        var boost = await OkAsync<SocialAdResponse>(Client.PostJsonAsync($"{Ads}/boosts", Boost(facebook.Id), s.SuperAdmin.AccessToken));
        var external = _api.Meta.AdCampaigns.Keys.Single();
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        _api.Meta.AdDays[external] = [new MetaAdDay(today, 10m, 500, 800, 12, 4, 0)];
        _api.Meta.Refuses.Add(nameof(IMetaClient.GetAdCampaignPartsAsync));

        // the days are kept though every split was refused
        (await ReadAdsAsync()).ShouldBe(1);

        var paid = await OkAsync<SocialPaidResponse>(Client.GetAsync($"/api/social/analytics/paid?from={today.AddDays(-1):yyyy-MM-dd}&to={today.AddDays(1):yyyy-MM-dd}", s.SuperAdmin.AccessToken));
        var boosted = paid.Boosted.Single(b => b.CampaignId == boost.Campaign.Id);
        (boosted.PostId, boosted.TargetId, boosted.Platform, boosted.Spend, boosted.PaidImpressions, boosted.ResultKind, boosted.Results, boosted.CostPerResult)
            .ShouldBe((post.Id, facebook.Id, SocialPlatform.Facebook, 10m, 800, SocialPaidResult.Messages, 4, 2.5m));
        // never read before the boost began: unknown, not zero
        (boosted.ReachBefore, boosted.InteractionsBefore).ShouldBe((null, null));
    }

    [Fact]
    public async Task New_leads_arrive_once_and_are_marked_and_linked_to_the_client_they_became()
    {
        var s = await ReadyAsync();
        var form = new MetaLeadForm(FakeMeta.NewAdId(), "Villa enquiries", true);
        _api.Meta.LeadForms.Add(form);
        var (first, second) = (FakeMeta.NewAdId(), FakeMeta.NewAdId());
        var name = $"Test Lead {first}";
        _api.Meta.Leads[form.Id] =
        [
            new MetaLead(first, DateTime.UtcNow.AddHours(-2), null, form.Id,
                [new("full_name", name), new("phone_number", "+961 70 000 001"), new("email", "one@example.test"), new("what_kind_of_project", "A villa")]),
            new MetaLead(second, DateTime.UtcNow.AddHours(-1), null, form.Id, [new("full_name", $"Test Lead {second}"), new("phone_number", "+961 70 000 002")]),
        ];

        (await ReadLeadsAsync()).ShouldBe(2);
        (await ReadLeadsAsync()).ShouldBe(0);

        var page = await OkAsync<SocialLeadsResponse>(Client.GetAsync($"{Leads}?search={first}", s.SuperAdmin.AccessToken));
        var row = page.Items.ShouldHaveSingleItem();
        (row.Phone, row.Email, row.FormName, row.Status).ShouldBe(("+961 70 000 001", "one@example.test", "Villa enquiries", SocialLeadStatus.New));
        // the list carries what they answered, so the page and Proton can show what each one wants
        row.Answers.ShouldBe([new SocialLeadAnswer("what_kind_of_project", "A villa")]);
        var lead = await OkAsync<SocialLeadResponse>(Client.GetAsync($"{Leads}/{row.Id}", s.SuperAdmin.AccessToken));
        lead.Answers.ShouldBe([new SocialLeadAnswer("what_kind_of_project", "A villa")]);

        var client = await OkAsync<ClientResponse>(Client.PostJsonAsync("/api/clients", new
        {
            name,
            domainCode = DomainCodes.Design,
            organisation = $"Lead {Guid.NewGuid():N}"[..20],
            label = "Client",
            contacts = new[] { new { kind = "email", value = AuthTestSteps.NewEmail("lead"), isWhatsapp = false } },
        }, s.SuperAdmin.AccessToken));
        var marked = await OkAsync<SocialLeadResponse>(Client.PatchJsonAsync($"{Leads}/{row.Id}", new { status = "became_client", clientId = client.Id, note = "Called back" }, s.SuperAdmin.AccessToken));

        (marked.Status, marked.ClientId, marked.Note).ShouldBe((SocialLeadStatus.BecameClient, client.Id, "Called back"));
        marked.HandledByName.ShouldNotBeNullOrWhiteSpace();
        // the client it became found the company through a lead ad
        (await OkAsync<ClientResponse>(Client.GetAsync($"/api/clients/{client.Id}", s.SuperAdmin.AccessToken))).Source.ShouldBe(ClientSource.LeadAd);
        (await Client.PatchJsonAsync($"{Leads}/{row.Id}", new { status = "contacted", clientId = client.Id }, s.SuperAdmin.AccessToken))
            .StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Only_super_admins_spend_and_see_leads_unless_leads_are_given_by_hand()
    {
        var s = await ReadyAsync();

        // social media's own staff see neither
        (await Client.GetAsync(Ads, s.Staff.AccessToken)).StatusCode.ShouldBeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.NotFound);
        (await Client.GetAsync(Leads, s.Staff.AccessToken)).StatusCode.ShouldBeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.NotFound);
        (await Client.PostJsonAsync($"{Ads}/boosts", Boost(1), s.Staff.AccessToken)).StatusCode.ShouldBeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.NotFound);
        (await Client.PutJsonAsync($"{Ads}/caps", new { perBoost = 1m }, s.Staff.AccessToken)).StatusCode.ShouldBeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.NotFound);

        // nor does anyone outside the area
        var (_, _, designer) = await _steps.InviteAndAcceptAsync(s.SuperAdmin, RoleCodes.Admin, DomainCodes.Design);
        (await Client.GetAsync(Ads, designer.AccessToken)).StatusCode.ShouldBeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.NotFound);
        (await Client.GetAsync(Leads, designer.AccessToken)).StatusCode.ShouldBeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.NotFound);

        // leads given by hand open the leads, and still no ads
        var granted = await Client.PutJsonAsync($"/api/users/{s.Staff.User.Id}/permissions",
            new { changes = new[] { new { code = PermissionCodes.SocialLeadsView, action = "grant", reason = "Test" } } }, s.SuperAdmin.AccessToken);
        granted.IsSuccessStatusCode.ShouldBeTrue(await granted.Content.ReadAsStringAsync());
        (await Client.GetAsync(Leads, s.Staff.AccessToken)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await Client.GetAsync(Ads, s.Staff.AccessToken)).StatusCode.ShouldBeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Posts_of_the_company_s_usual_work_are_suggested_first_with_where_its_clients_live()
    {
        var s = await ReadyAsync();
        var tag = Guid.NewGuid().ToString("N")[..6];
        async Task<long> TypeAsync(string name)
            => (await OkAsync<ProjectTypeResponse>(Client.PostJsonAsync("/api/project-types", new { name = $"{name} {tag}" }, s.SuperAdmin.AccessToken))).Id;
        var (tower, kiosk) = (await TypeAsync("Tower"), await TypeAsync("Kiosk"));
        var client = await OkAsync<ClientResponse>(Client.PostJsonAsync("/api/clients", new
        {
            name = $"Gulf client {tag}",
            domainCode = DomainCodes.Design,
            label = "Client",
            countryCode = "AE",
            contacts = new[] { new { kind = "email", value = AuthTestSteps.NewEmail("gulf"), isWhatsapp = false } },
        }, s.SuperAdmin.AccessToken));
        async Task<long> ProjectAsync(long type)
            => (await OkAsync<ID_Indetails.api.DTO.Response.Projects.ProjectResponse>(Client.PostJsonAsync("/api/projects", new
            {
                title = $"Project {Guid.NewGuid():N}"[..20], billingType = "client", domainCode = DomainCodes.Design, clientId = client.Id, projectTypeId = type,
            }, s.SuperAdmin.AccessToken))).Id;
        var towerProject = await ProjectAsync(tower);
        for (var i = 0; i < 3; i++) await ProjectAsync(tower);
        var kioskProject = await ProjectAsync(kiosk);

        var (towerPost, kioskPost) = (await PublishedAsync(s), await PublishedAsync(s));
        await using (var scope = _api.Services.CreateAsyncScope())
        {
            // each post shows a project through its campaign, went out ten days ago, and did equally well on Facebook
            var db = scope.ServiceProvider.GetRequiredService<IdIndetailsDbContext>();
            foreach (var (postId, projectId) in new[] { (towerPost.Id, towerProject), (kioskPost.Id, kioskProject) })
            {
                var campaign = new SocialCampaign { Name = $"Campaign {tag}", ProjectId = projectId, CreatedById = s.SuperAdmin.User.Id, CreatedAt = DateTime.UtcNow };
                db.SocialCampaigns.Add(campaign);
                await db.SaveChangesAsync();
                var post = await db.SocialPosts.Include(p => p.Targets).SingleAsync(p => p.Id == postId);
                post.CampaignId = campaign.Id;
                post.PublishedAt = DateTime.UtcNow.AddDays(-10);
                foreach (var target in post.Targets)
                {
                    target.PublishedAt = DateTime.UtcNow.AddDays(-10);
                    var item = new SocialPublishedItem
                    {
                        AccountId = target.AccountId, ExternalId = target.ExternalId!, TargetId = target.Id, Format = SocialItemFormat.Picture,
                        PublishedAt = target.PublishedAt.Value, CreatedAt = DateTime.UtcNow,
                    };
                    db.SocialPublishedItems.Add(item);
                    await db.SaveChangesAsync();
                    db.SocialPostMetrics.Add(new SocialPostMetric
                    {
                        ItemId = item.Id, Day = DateOnly.FromDateTime(DateTime.UtcNow), Reach = 50_000_000, Likes = 9_000_000, FetchedAt = DateTime.UtcNow,
                    });
                }
            }

            await db.SaveChangesAsync();
        }

        var answer = await OkAsync<SocialBoostSuggestionsResponse>(Client.GetAsync($"{Ads}/suggestions", s.SuperAdmin.AccessToken));

        var towerType = answer.Mark.Single(t => t.TypeId == tower);
        towerType.Projects.ShouldBe(4);
        towerType.Countries.ShouldBe(["AE"]);
        answer.Mark.Single(t => t.TypeId == kiosk).Share.ShouldBeLessThan(towerType.Share);
        var first = answer.Posts.First(p => p.PostId == towerPost.Id);
        (first.ProjectId, first.TypeName).ShouldBe((towerProject, $"Tower {tag}"));
        first.Countries.ShouldBe(["AE"]);
        first.Reasons.ShouldContain(r => r.StartsWith($"Tower {tag}: "));
        var kioskIndex = answer.Posts.ToList().FindIndex(p => p.PostId == kioskPost.Id);
        if (kioskIndex >= 0)
        {
            kioskIndex.ShouldBeGreaterThan(answer.Posts.ToList().FindIndex(p => p.PostId == towerPost.Id));
        }

        // a suggestion is the super admins' like the ads themselves
        (await Client.GetAsync($"{Ads}/suggestions", s.Staff.AccessToken)).StatusCode.ShouldBeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.NotFound);
    }
}
