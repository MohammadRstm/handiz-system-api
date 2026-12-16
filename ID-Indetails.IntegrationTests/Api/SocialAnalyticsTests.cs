using ID_Indetails.api.Business.Social;
using ID_Indetails.api.Constants;
using ID_Indetails.api.DTO.Response.Auth;
using ID_Indetails.api.DTO.Response.Social;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Services.Social.Abstraction;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace ID_Indetails.IntegrationTests.Api;

/// <summary>
/// The figures the platforms report, read into Hourline and shown from its own tables
/// (docs/social-media.md, "Analytics"). The accounts and the calendar of every test class are shared, so each test
/// follows its own posts and the readings it made itself.
/// </summary>
public class SocialAnalyticsTests : IClassFixture<SocialPublishingApiFactory>
{
    private const string Posts = "/api/social/posts";
    private const string Analytics = "/api/social/analytics";

    private readonly SocialPublishingApiFactory _api;
    private readonly AuthTestSteps _steps;
    private readonly SocialTestSteps _social;

    public SocialAnalyticsTests(SocialPublishingApiFactory api)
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
        return new Setup(
            superAdmin, staff,
            connection.Accounts.Single(a => a is { Platform: SocialPlatform.Facebook, Status: SocialAccountStatus.Ok }).Id,
            connection.Accounts.Single(a => a is { Platform: SocialPlatform.Instagram, Status: SocialAccountStatus.Ok }).Id);
    }

    /// <summary>A post with one picture, out on Facebook and Instagram.</summary>
    private async Task<SocialPostResponse> PublishedAsync(Setup s, string caption)
    {
        var pool = await _social.PictureAsync(s.Staff, "pool.jpg");
        var draft = await OkAsync<SocialPostResponse>(Client.PostJsonAsync(Posts, new
        {
            caption,
            pillar = "Projects",
            media = new object[] { new { assetId = pool.Id } },
            targets = new object[] { new { accountId = s.Facebook, placement = "feed" }, new { accountId = s.Instagram, placement = "feed" } },
        }, s.Staff.AccessToken));
        await OkAsync<SocialPostResponse>(Client.PostEmptyAsync($"{Posts}/{draft.Id}/publish", s.SuperAdmin.AccessToken));
        await _social.PublishDueAsync();
        var post = await OkAsync<SocialPostResponse>(Client.GetAsync($"{Posts}/{draft.Id}", s.Staff.AccessToken));
        post.Status.ShouldBe(SocialPostStatus.Published);
        return post;
    }

    private async Task<int> ReadFiguresAsync()
    {
        await using var scope = _api.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ISocialInsightsReader>().ReadAsync();
    }

    [Fact]
    public async Task The_platforms_figures_are_read_once_a_day_and_shown_by_post_and_account()
    {
        var s = await ReadyAsync();
        var post = await PublishedAsync(s, "A villa above the sea.");
        var onFacebook = post.Targets.Single(t => t.Platform == SocialPlatform.Facebook);
        var onInstagram = post.Targets.Single(t => t.Platform == SocialPlatform.Instagram);

        // before the first reading a post is listed with no figures yet
        var before = await OkAsync<SocialAnalyticsResponse>(Client.GetAsync(Analytics, s.Staff.AccessToken));
        before.Configured.ShouldBeTrue();
        before.Posts.Where(p => p.PostId == post.Id).ShouldAllBe(p => p.Figures == null);

        _api.Meta.PostFigures = new MetaPostFigures(120, 300, 14, 3, 2, 5);
        _api.Meta.PageFigures = new MetaAccountFigures(1500, 800, null);
        _api.Meta.InstagramFigures = new MetaAccountFigures(2400, 1900, null);
        (await ReadFiguresAsync()).ShouldBeGreaterThanOrEqualTo(4);

        var report = await OkAsync<SocialAnalyticsResponse>(Client.GetAsync(Analytics, s.Staff.AccessToken));

        report.LastReadAt.ShouldNotBeNull();
        var mine = report.Posts.Where(p => p.PostId == post.Id).ToList();
        mine.Select(p => p.Platform).ShouldBe([SocialPlatform.Facebook, SocialPlatform.Instagram], ignoreOrder: true);
        mine.ShouldAllBe(p => p.Caption == "A villa above the sea." && p.Pillar == "Projects" && p.ThumbnailUrl != null && p.Permalink != null);
        mine.ShouldAllBe(p => p.Figures == new SocialFiguresResponse(120, 300, 14, 3, 2, 5, 24));
        // the totals add every post of the span up, and the accounts stand where the platforms say
        report.Totals.Select(t => t.Platform).ShouldBe([SocialPlatform.Facebook, SocialPlatform.Instagram]);
        report.Totals.ShouldAllBe(t => t.Posts >= 1 && t.Reach >= 120 && t.Interactions >= 24);
        report.Accounts.Single(a => a.AccountId == s.Facebook).Followers.ShouldBe(1500);
        var instagram = report.Accounts.Single(a => a.AccountId == s.Instagram);
        (instagram.Followers, instagram.Reach).ShouldBe((2400, 1900));
        instagram.Series.ShouldNotBeEmpty();

        // a later reading the same day replaces the day's, so a figure is never counted twice
        _api.Meta.FiguresOf[await ExternalIdAsync(onInstagram.Id)] = new MetaPostFigures(500, 900, 60, 9, 7, 11);
        await ReadFiguresAsync();
        var detail = await OkAsync<SocialPostAnalyticsResponse>(Client.GetAsync($"{Analytics}/posts/{post.Id}", s.Staff.AccessToken));
        var instagramDetail = detail.Targets.Single(t => t.TargetId == onInstagram.Id);
        instagramDetail.Latest.ShouldBe(new SocialFiguresResponse(500, 900, 60, 9, 7, 11, 87));
        instagramDetail.History.ShouldHaveSingleItem();
        detail.Targets.Single(t => t.TargetId == onFacebook.Id).Latest!.Interactions.ShouldBe(24);
        // and the post people did most with comes first among the top ones that are ours
        var top = (await OkAsync<SocialAnalyticsResponse>(Client.GetAsync(Analytics, s.Staff.AccessToken))).Top;
        top.ShouldContain(p => p.TargetId == onInstagram.Id);
        top.Select(p => p.Figures!.Interactions).ShouldBeInOrder(SortDirection.Descending);

        // yesterday's reading stays, so the days can be told apart
        await using (var db = _api.Database.CreateContext())
        {
            var yesterday = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-3);
            var item = await db.SocialPublishedItems.SingleAsync(i => i.TargetId == onInstagram.Id);
            await db.SocialPostMetrics.Where(m => m.ItemId == item.Id).ExecuteUpdateAsync(set => set.SetProperty(m => m.Day, yesterday));
        }

        await ReadFiguresAsync();
        (await OkAsync<SocialPostAnalyticsResponse>(Client.GetAsync($"{Analytics}/posts/{post.Id}", s.Staff.AccessToken)))
            .Targets.Single(t => t.TargetId == onInstagram.Id).History.Count.ShouldBe(2);
    }

    [Fact]
    public async Task The_reading_keeps_the_wider_figures_the_day_s_splits_and_a_weekly_picture_of_the_audience()
    {
        var s = await ReadyAsync();
        var post = await PublishedAsync(s, "Stone, light and a long table.");
        var onInstagram = post.Targets.Single(t => t.Platform == SocialPlatform.Instagram);
        await using (var db = _api.Database.CreateContext())
        {
            await db.SocialAudienceSnapshots.Where(a => a.AccountId == s.Facebook || a.AccountId == s.Instagram).ExecuteDeleteAsync();
        }

        _api.Meta.FiguresOf[await ExternalIdAsync(onInstagram.Id)] = new MetaPostFigures(500, 900, 60, 9, 7, 11) { Reposts = 4, ProfileVisits = 31, Follows = 2 };
        _api.Meta.InstagramFigures = new MetaAccountFigures(2400, 1900, 5200) { Interactions = 340, AccountsEngaged = 210, FollowsGained = 12, Unfollows = 4 };
        _api.Meta.PageFigures = new MetaAccountFigures(1500, 800, 2100) { PageViews = 55, Reach7d = 3100 };
        _api.Meta.PartsOf["reach/follow_type"] = [new MetaPart("FOLLOWER", 700), new MetaPart("NON_FOLLOWER", 1200)];
        _api.Meta.PartsOf["views/media_product_type"] = [new MetaPart("REEL", 3000), new MetaPart("POST", 2200)];
        _api.Meta.PartsOf["follower_demographics/country"] = [new MetaPart("LB", 1800), new MetaPart("AE", 300)];
        _api.Meta.PartsOf["engaged_audience_demographics/age,gender"] = [new MetaPart("25-34.F", 90)];
        _api.Meta.PartsOf["page_follows_city"] = [new MetaPart("Beirut, Lebanon", 640)];
        await ReadFiguresAsync();

        // the company's day, as the API dates a reading (from 22:00 UTC it is already tomorrow in Beirut)
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTime.UtcNow, "Asia/Beirut"));
        await using (var db = _api.Database.CreateContext())
        {
            var item = await db.SocialPublishedItems.SingleAsync(i => i.TargetId == onInstagram.Id);
            var reading = await db.SocialPostMetrics.SingleAsync(m => m.ItemId == item.Id);
            (reading.Reposts, reading.ProfileVisits, reading.Follows, reading.Plays).ShouldBe((4, 31, 2, null));
            var instagram = await db.SocialAccountMetrics.Where(m => m.AccountId == s.Instagram).OrderByDescending(m => m.Day).FirstAsync();
            (instagram.Views, instagram.Interactions, instagram.AccountsEngaged, instagram.FollowsGained, instagram.Unfollows).ShouldBe((5200, 340, 210, 12, 4));
            var page = await db.SocialAccountMetrics.Where(m => m.AccountId == s.Facebook).OrderByDescending(m => m.Day).FirstAsync();
            (page.PageViews, page.Reach7d, page.Reach28d).ShouldBe((55, 3100, null));

            var splits = await db.SocialAccountBreakdowns.Where(b => b.AccountId == s.Instagram && b.Day == instagram.Day).ToListAsync();
            splits.Select(b => (b.Metric, b.Dimension, b.Key, b.Value)).ShouldBe(
            [
                (SocialBreakdownMetric.Reach, SocialBreakdownDimension.FollowType, "FOLLOWER", 700),
                (SocialBreakdownMetric.Reach, SocialBreakdownDimension.FollowType, "NON_FOLLOWER", 1200),
                (SocialBreakdownMetric.Views, SocialBreakdownDimension.ContentType, "REEL", 3000),
                (SocialBreakdownMetric.Views, SocialBreakdownDimension.ContentType, "POST", 2200),
            ], ignoreOrder: true);
            // the Page's day isn't split, and what a platform didn't give has no row: never a zero
            (await db.SocialAccountBreakdowns.AnyAsync(b => b.AccountId == s.Facebook)).ShouldBeFalse();

            var audience = await db.SocialAudienceSnapshots.Where(a => a.AccountId == s.Facebook || a.AccountId == s.Instagram).ToListAsync();
            audience.Select(a => (a.AccountId, a.Audience, a.Dimension, a.Key, a.Value)).ShouldBe(
            [
                (s.Instagram, SocialAudience.Followers, SocialAudienceDimension.Country, "LB", 1800),
                (s.Instagram, SocialAudience.Followers, SocialAudienceDimension.Country, "AE", 300),
                (s.Instagram, SocialAudience.Engaged, SocialAudienceDimension.AgeGender, "25-34.F", 90),
                (s.Facebook, SocialAudience.Followers, SocialAudienceDimension.City, "Beirut, Lebanon", 640),
            ], ignoreOrder: true);
        }

        // the Audience tab: the snapshot as shares of the parts listed, and followers against everyone else
        var reached = await OkAsync<SocialAudienceResponse>(Client.GetAsync($"{Analytics}/audience", s.Staff.AccessToken));
        reached.Accounts.Select(a => a.Platform).ShouldBe([SocialPlatform.Facebook, SocialPlatform.Instagram]);
        var who = reached.Accounts.Single(a => a.AccountId == s.Instagram);
        (who.Followers, who.FollowersNeeded, who.SnapshotDay, who.NextSnapshotDay).ShouldBe((2400, 100, today, today.AddDays(7)));
        var followers = who.Groups.Single(g => g.Audience == SocialAudience.Followers);
        followers.Countries.ShouldBe([new SocialShareResponse("LB", 1800, 85.7m), new SocialShareResponse("AE", 300, 14.3m)]);
        (followers.Cities.Count, followers.Ages.Count).ShouldBe((0, 0));
        who.Groups.Single(g => g.Audience == SocialAudience.Engaged).Ages.ShouldBe([new SocialAgeBandResponse("25-34", 90, 0, 0, 100m)]);
        who.Groups.ShouldNotContain(g => g.Audience == SocialAudience.Reached);
        var discovery = who.Discovery.ShouldNotBeNull();
        // one day read: its average is itself, and reach is never a total
        (discovery.DaysRead, discovery.Reach).ShouldBe((1, new SocialFollowSplitResponse(700, 1200, 63.2m)));
        // views weren't split by followers: unknown, never zero
        discovery.Views.ShouldBe(new SocialFollowSplitResponse(null, null, null));
        discovery.ViewsByType.ShouldBe([new SocialShareResponse("REEL", 3000, 57.7m), new SocialShareResponse("POST", 2200, 42.3m)]);
        // the Page: followers by city, and nothing split by followers
        var page1 = reached.Accounts.Single(a => a.AccountId == s.Facebook);
        page1.Groups.Single().Cities.ShouldBe([new SocialShareResponse("Beirut, Lebanon", 640, 100m)]);
        page1.Discovery.ShouldBeNull();
        (await OkAsync<SocialAudienceResponse>(Client.GetAsync($"{Analytics}/audience?platform=facebook", s.Staff.AccessToken)))
            .Accounts.ShouldAllBe(a => a.Platform == SocialPlatform.Facebook);

        // read again the same day: the day's splits are replaced, and the audience waits for its week
        _api.Meta.PartsOf["reach/follow_type"] = [new MetaPart("FOLLOWER", 750)];
        _api.Meta.PartsOf["follower_demographics/country"] = [new MetaPart("LB", 1900)];
        await ReadFiguresAsync();
        await using (var db = _api.Database.CreateContext())
        {
            var day = await db.SocialAccountBreakdowns.Where(b => b.AccountId == s.Instagram).MaxAsync(b => b.Day);
            (await db.SocialAccountBreakdowns.Where(b => b.AccountId == s.Instagram && b.Day == day && b.Metric == SocialBreakdownMetric.Reach).ToListAsync())
                .Select(b => (b.Key, b.Value)).ShouldBe([("FOLLOWER", 750L)]);
            (await db.SocialAudienceSnapshots.CountAsync(a => a.AccountId == s.Instagram)).ShouldBe(3);

            // a week on, the audience is read again and both pictures are kept
            await db.SocialAudienceSnapshots.Where(a => a.AccountId == s.Instagram)
                .ExecuteUpdateAsync(set => set.SetProperty(a => a.Day, today.AddDays(-8)));
        }

        await ReadFiguresAsync();
        await using (var db = _api.Database.CreateContext())
        {
            var country = await db.SocialAudienceSnapshots
                .Where(a => a.AccountId == s.Instagram && a.Dimension == SocialAudienceDimension.Country && a.Key == "LB").ToListAsync();
            country.Select(a => a.Value).ShouldBe([1800, 1900], ignoreOrder: true);
        }
    }

    [Fact]
    public async Task The_overview_and_content_set_each_account_beside_the_span_before_and_each_post_against_its_usual()
    {
        var s = await ReadyAsync();
        var post = await PublishedAsync(s, "A courtyard in the afternoon.");
        var onInstagram = post.Targets.Single(t => t.Platform == SocialPlatform.Instagram);
        var onFacebook = post.Targets.Single(t => t.Platform == SocialPlatform.Facebook);
        _api.Meta.FiguresOf[await ExternalIdAsync(onInstagram.Id)] = new MetaPostFigures(400, 900, 60, 9, 7, 4) { Reposts = 3, ProfileVisits = 21 };
        _api.Meta.FiguresOf[await ExternalIdAsync(onFacebook.Id)] = new MetaPostFigures(null, 300, 10, 1, 0, null) { Clicks = 12 };
        _api.Meta.InstagramFigures = new MetaAccountFigures(2400, 1900, 5200);
        await ReadFiguresAsync();

        // out today: its figures are still moving, so it is shown and never judged
        var content = await OkAsync<SocialContentResponse>(Client.GetAsync($"{Analytics}/content", s.Staff.AccessToken));
        var card = content.Posts.Single(p => p.TargetId == onInstagram.Id);
        (card.Format, card.AgeDays, card.Standing, card.AgainstUsual).ShouldBe((SocialItemFormat.Picture, 0, SocialStanding.Settling, null));
        (card.Figures, card.InteractionRate).ShouldBe((new SocialFiguresResponse(400, 900, 60, 9, 7, 4, 80), 20m));
        (card.Caption, card.Pillar, card.Boosted).ShouldBe(("A courtyard in the afternoon.", "Projects", false));
        card.ThumbnailUrl.ShouldNotBeNull();
        // no reach, no rate: what Facebook didn't give is unknown, never zero
        var facebookCard = content.Posts.Single(p => p.TargetId == onFacebook.Id);
        (facebookCard.Figures!.Reach, facebookCard.InteractionRate, facebookCard.Standing).ShouldBe((null, null, SocialStanding.Settling));

        // five days on it is set against the posts like it, when enough of them say what usual is
        await using (var db = _api.Database.CreateContext())
        {
            var item = await db.SocialPublishedItems.SingleAsync(i => i.TargetId == onInstagram.Id);
            var wentOut = DateTime.UtcNow.AddDays(-5);
            await db.SocialPublishedItems.Where(i => i.Id == item.Id).ExecuteUpdateAsync(set => set.SetProperty(i => i.PublishedAt, wentOut));
            await db.SocialPostTargets.Where(t => t.Id == onInstagram.Id).ExecuteUpdateAsync(set => set.SetProperty(t => t.PublishedAt, wentOut));
            await db.SocialPostMetrics.Where(m => m.ItemId == item.Id).ExecuteUpdateAsync(set => set.SetProperty(m => m.AgeDays, 5));
        }

        content = await OkAsync<SocialContentResponse>(Client.GetAsync($"{Analytics}/content?platform=instagram", s.Staff.AccessToken));
        content.Posts.ShouldAllBe(p => p.Platform == SocialPlatform.Instagram);
        card = content.Posts.Single(p => p.TargetId == onInstagram.Id);
        card.AgeDays.ShouldBe(5);
        if (card.UsualSample >= SocialInsightRules.EarlySignalFrom && card.UsualReach > 0)
        {
            card.AgainstUsual.ShouldBe(Math.Round(400m / card.UsualReach!.Value, 2));
            card.Standing.ShouldBeOneOf(SocialStanding.Above, SocialStanding.Usual, SocialStanding.Below);
        }
        else
        {
            (card.AgainstUsual, card.Standing).ShouldBe((null, SocialStanding.Unknown));
        }

        // formats and pillars are compared platform by platform, each with the posts behind it
        var pictures = content.Formats.Single(f => f.Format == SocialItemFormat.Picture);
        pictures.Posts.ShouldBeGreaterThanOrEqualTo(1);
        pictures.Sample.ShouldBeInRange(1, pictures.Posts);
        pictures.Confidence.ShouldBe(SocialInsightRules.Confidence(pictures.Sample));
        pictures.MedianReach.ShouldNotBeNull();
        content.Pillars.ShouldContain(p => p.Pillar == "Projects" && p.Posts >= 1);
        content.Formats.ShouldAllBe(f => f.Platform == SocialPlatform.Instagram);

        // the overview: each account on its own, beside the span of the same length before it
        var overview = await OkAsync<SocialOverviewResponse>(Client.GetAsync($"{Analytics}/overview", s.Staff.AccessToken));
        (overview.To.DayNumber - overview.From.DayNumber, overview.PreviousTo, overview.Stale).ShouldBe((29, overview.From.AddDays(-1), false));
        overview.PreviousTo.DayNumber.ShouldBe(overview.PreviousFrom.DayNumber + 29);
        overview.Platforms.Select(p => p.Platform).ShouldBe([SocialPlatform.Facebook, SocialPlatform.Instagram]);
        var instagram = overview.Platforms.Single(p => p.AccountId == s.Instagram);
        (instagram.Followers.Value, instagram.ReachKind).ShouldBe((2400, SocialReachKind.DailyAverage));
        instagram.Posts.Value!.Value.ShouldBeGreaterThanOrEqualTo(1);
        instagram.Interactions.Value!.Value.ShouldBeGreaterThanOrEqualTo(80);
        instagram.RateSample.ShouldBeGreaterThanOrEqualTo(1);
        instagram.Days.Count.ShouldBe(30);
        instagram.Days.Sum(d => d.Posts).ShouldBe((int)instagram.Posts.Value.Value);
        // a day nothing was read on has no figure: never a zero
        instagram.Days[0].Followers.ShouldBeNull();
        instagram.Days[^1].Followers.ShouldBe(2400);
        overview.Best.ShouldNotBeNull();

        // the Publishing tab: the post sits in its weekday and block of hours, and the span's weeks hold it
        var publishing = await OkAsync<SocialPublishingResponse>(Client.GetAsync($"{Analytics}/publishing?platform=instagram", s.Staff.AccessToken));
        (publishing.SlotHours, publishing.SlotsFrom, publishing.Accounts.Count).ShouldBe((3, publishing.To.AddDays(-365), 1));
        var times = publishing.Accounts.Single();
        times.AccountId.ShouldBe(s.Instagram);
        times.Slots.Sum(x => x.Posts).ShouldBeGreaterThanOrEqualTo(times.Consistency.Posts);
        times.Slots.ShouldAllBe(x => x.Hour % 3 == 0 && x.Sample <= x.Posts && x.Confidence == SocialInsightRules.Confidence(x.Sample));
        times.Slots.Sum(x => x.Sample).ShouldBe(times.Compared);
        // a window is never recommended on fewer than five compared posts
        times.Windows.ShouldAllBe(w => w.Sample >= SocialInsightRules.EarlySignalFrom && w.MedianAgainstUsual >= 1);
        times.Consistency.Posts.ShouldBeGreaterThanOrEqualTo(1);
        times.Consistency.Weeks.Sum(w => w.Posts).ShouldBe(times.Consistency.Posts);
        times.Consistency.Weeks.ShouldAllBe(w => w.WeekStart.DayOfWeek == DayOfWeek.Monday);
        times.Consistency.PostsPerWeek.ShouldBe(SocialPublishingRules.PostsPerWeek(times.Consistency.Posts, 30));

        // by campaign: every post of the span is in exactly one row, the ones in no campaign gathered last
        var campaigns = await OkAsync<SocialCampaignAnalyticsResponse>(Client.GetAsync($"{Analytics}/campaigns", s.Staff.AccessToken));
        var all = await OkAsync<SocialContentResponse>(Client.GetAsync($"{Analytics}/content", s.Staff.AccessToken));
        campaigns.Campaigns.Sum(c => c.PostsOut).ShouldBe(all.Posts.Count);
        var mine = campaigns.Campaigns.Single(c => c.Posts.Any(p => p.TargetId == onInstagram.Id));
        mine.Posts.ShouldAllBe(p => p.CampaignId == mine.CampaignId);
        (mine.Sample <= mine.PostsOut, mine.Confidence).ShouldBe((true, SocialInsightRules.Confidence(mine.Sample)));
        campaigns.Campaigns.SkipLast(1).ShouldAllBe(c => c.CampaignId != null);

        // the findings stand on those same answers: at most five, each with its three lines and what it stands on
        var findings = await OkAsync<SocialFindingsResponse>(Client.GetAsync($"{Analytics}/findings", s.Staff.AccessToken));
        (findings.From, findings.To, findings.Configured).ShouldBe((all.From, all.To, true));
        findings.Findings.Count.ShouldBeLessThanOrEqualTo(SocialFindingRules.Most);
        findings.Findings.ShouldAllBe(f => f.What.Length > 0 && f.Why.Length > 0 && f.Do.Length > 0 && f.Figures.Count > 0);
        findings.Findings.Where(f => f.Action is SocialFindingAction.OpenPost or SocialFindingAction.BoostPost).ShouldAllBe(f => f.PostId != null);
        findings.Findings.ShouldAllBe(f => f.Tone == SocialFindingRules.ToneOf(f.Code) && (f.Bars.Count == 0 || f.Bars.Count == 2));
        // a span nobody posted in still says so, for each account
        var quiet = await OkAsync<SocialFindingsResponse>(Client.GetAsync($"{Analytics}/findings?from=2020-01-01&to=2020-01-31", s.Staff.AccessToken));
        quiet.Findings.ShouldAllBe(f => f.Code == "nothing_out" || f.Code == "best_window");

        // one post opened: what its kind adds, and its curve beside the usual
        var detail = await OkAsync<SocialPostAnalyticsResponse>(Client.GetAsync($"{Analytics}/posts/{post.Id}", s.Staff.AccessToken));
        var place = detail.Targets.Single(t => t.TargetId == onInstagram.Id);
        (place.Format, place.AgeDays, place.InteractionRate, place.Boosted).ShouldBe((SocialItemFormat.Picture, 5, 20m, false));
        (place.Detail!.Reposts, place.Detail.ProfileVisits, place.Detail.Plays).ShouldBe((3, 21, null));
        place.Curve!.Select(c => c.AgeDays).ShouldBe([1, 3, 7, 28]);
        // read at day 5 only: it says where it stood by then, and nothing of days it hasn't lived
        place.Curve!.Select(c => c.Reach).ShouldBe([null, null, null, null]);
        detail.Targets.Single(t => t.TargetId == onFacebook.Id).Detail!.Clicks.ShouldBe(12);

        await (await Client.GetAsync($"{Analytics}/overview?from=2026-12-10&to=2026-12-01", s.Staff.AccessToken)).ShouldFailWithAsync(400, ErrorCodes.ValidationFailed);
    }

    [Fact]
    public async Task A_post_the_platform_no_longer_answers_for_is_passed_over_and_an_unreachable_platform_stops_the_reading()
    {
        var s = await ReadyAsync();
        var post = await PublishedAsync(s, "Removed on Instagram since.");
        _api.Meta.Refuses.Add(nameof(IMetaClient.GetInstagramMediaFiguresAsync));

        await ReadFiguresAsync();

        var detail = await OkAsync<SocialPostAnalyticsResponse>(Client.GetAsync($"{Analytics}/posts/{post.Id}", s.Staff.AccessToken));
        detail.Targets.Single(t => t.Platform == SocialPlatform.Facebook).Latest.ShouldNotBeNull();
        detail.Targets.Single(t => t.Platform == SocialPlatform.Instagram).Latest.ShouldBeNull();

        // nothing is read while the platform can't be reached, and nothing fails
        _api.Meta.Refuses.Clear();
        _api.Meta.Down = true;
        (await ReadFiguresAsync()).ShouldBe(0);
    }

    [Fact]
    public async Task The_figures_are_read_again_on_request_but_not_every_minute()
    {
        var s = await ReadyAsync();
        await PublishedAsync(s, "Fresh figures, please.");

        var refreshed = await OkAsync<SocialAnalyticsRefreshResponse>(Client.PostEmptyAsync($"{Analytics}/refresh", s.Staff.AccessToken));

        refreshed.Read.ShouldBeGreaterThanOrEqualTo(4);
        refreshed.LastReadAt.ShouldNotBeNull();
        await (await Client.PostEmptyAsync($"{Analytics}/refresh", s.Staff.AccessToken)).ShouldFailWithAsync(422, ErrorCodes.SocialFiguresJustRead);
    }

    [Fact]
    public async Task Which_figures_the_platforms_give_is_learnt_by_asking_for_one_of_each()
    {
        var s = await ReadyAsync();
        await PublishedAsync(s, "Something to ask the platforms about.");
        _api.Meta.RefusedMetrics["reels_skip_rate"] = "No such figure.";
        _api.Meta.RefusedMetrics["page_follows_city"] = "(#100) The value must be a valid insights metric";
        _api.Meta.EmptyMetrics.Add("follower_demographics");

        // asking the platforms is for those who publish; reading what they said is for anyone with the figures
        await (await Client.PostEmptyAsync($"{Analytics}/metric-checks/run", s.Staff.AccessToken)).ShouldFailWithAsync(403, ErrorCodes.Forbidden);
        var found = await OkAsync<SocialMetricChecksResponse>(Client.PostEmptyAsync($"{Analytics}/metric-checks/run", s.SuperAdmin.AccessToken));

        found.Configured.ShouldBeTrue();
        found.CheckedAt.ShouldNotBeNull();
        found.Metrics.Select(m => (m.Level, m.Metric)).ShouldBe(SocialMetricCatalog.All.Select(p => (p.Level, p.Metric)));
        found.Metrics.Single(m => m is { Level: SocialMetricLevel.InstagramAccount, Metric: "reach" })
            .ShouldBe(new SocialMetricCheckResponse(SocialMetricLevel.InstagramAccount, SocialPlatform.Instagram, "reach", SocialMetricStatus.Answers, null));
        found.Metrics.Single(m => m.Metric == "follower_demographics").Status.ShouldBe(SocialMetricStatus.Empty);
        var city = found.Metrics.Single(m => m.Metric == "page_follows_city");
        (city.Platform, city.Status, city.Note).ShouldBe((SocialPlatform.Facebook, SocialMetricStatus.Refused, "(#100) The value must be a valid insights metric"));
        // the post that just went out is what its level was asked about
        found.Metrics.Where(m => m.Level is SocialMetricLevel.InstagramPost or SocialMetricLevel.FacebookPost).ShouldAllBe(m => m.Status == SocialMetricStatus.Answers);
        // a level nothing went out for was never asked, and says so
        found.Metrics.Where(m => m.Status == SocialMetricStatus.NotAsked).ShouldAllBe(m => m.Note == SocialMetricCatalog.NothingToAsk);
        // the Page's own figures are asked with the Page's own token, Instagram's with the configured one
        _api.Meta.MetricsAsked.ShouldAllBe(a => a.AsPage == (SocialMetricCatalog.PlatformOf(a.Probe.Level) == SocialPlatform.Facebook));
        _api.Meta.MetricsAsked.Where(a => a.Probe.Level == SocialMetricLevel.FacebookPage).ShouldAllBe(a => a.ObjectId == "111");
        _api.Meta.MetricsAsked.Where(a => a.Probe.Level == SocialMetricLevel.InstagramAccount).ShouldAllBe(a => a.ObjectId == "222");

        var kept = await OkAsync<SocialMetricChecksResponse>(Client.GetAsync($"{Analytics}/metric-checks", s.Staff.AccessToken));
        kept.Metrics.ShouldBe(found.Metrics);
        // not every minute: the platforms' allowance is shared with publishing
        await (await Client.PostEmptyAsync($"{Analytics}/metric-checks/run", s.SuperAdmin.AccessToken)).ShouldFailWithAsync(422, ErrorCodes.SocialFiguresJustRead);

        // a later check replaces each figure's finding; a platform that can't be reached fails it and loses nothing
        ((MemoryCache)_api.Services.GetRequiredService<IMemoryCache>()).Clear();
        _api.Meta.RefusedMetrics.Clear();
        var again = await OkAsync<SocialMetricChecksResponse>(Client.PostEmptyAsync($"{Analytics}/metric-checks/run", s.SuperAdmin.AccessToken));
        again.Metrics.Single(m => m.Metric == "page_follows_city").Status.ShouldBe(SocialMetricStatus.Answers);
        again.Metrics.Count.ShouldBe(found.Metrics.Count);

        ((MemoryCache)_api.Services.GetRequiredService<IMemoryCache>()).Clear();
        _api.Meta.Down = true;
        await (await Client.PostEmptyAsync($"{Analytics}/metric-checks/run", s.SuperAdmin.AccessToken)).ShouldFailWithAsync(503, ErrorCodes.SocialUnavailable);
        _api.Meta.Down = false;
        (await OkAsync<SocialMetricChecksResponse>(Client.GetAsync($"{Analytics}/metric-checks", s.Staff.AccessToken))).Metrics.Count.ShouldBe(found.Metrics.Count);
    }

    [Fact]
    public async Task The_span_is_checked_and_the_figures_are_for_those_given_them()
    {
        var s = await ReadyAsync();
        var (_, _, designAdmin) = await _steps.InviteAndAcceptAsync(s.SuperAdmin, RoleCodes.Admin, DomainCodes.Design);

        await (await Client.GetAsync($"{Analytics}?from=2026-06-01&to=2026-05-01", s.Staff.AccessToken)).ShouldFailWithAsync(400, ErrorCodes.ValidationFailed);
        await (await Client.GetAsync($"{Analytics}?from=2025-01-01&to=2026-06-01", s.Staff.AccessToken)).ShouldFailWithAsync(400, ErrorCodes.ValidationFailed);
        var month = await OkAsync<SocialAnalyticsResponse>(Client.GetAsync($"{Analytics}?from=2020-01-01&to=2020-01-31", s.Staff.AccessToken));
        (month.From, month.To, month.Posts.Count).ShouldBe((new DateOnly(2020, 1, 1), new DateOnly(2020, 1, 31), 0));

        await (await Client.GetAsync(Analytics)).ShouldFailWithAsync(401, ErrorCodes.Unauthenticated);
        await (await Client.GetAsync(Analytics, designAdmin.AccessToken)).ShouldFailWithAsync(403, ErrorCodes.Forbidden);
        await (await Client.GetAsync($"{Analytics}/overview", designAdmin.AccessToken)).ShouldFailWithAsync(403, ErrorCodes.Forbidden);
        await (await Client.GetAsync($"{Analytics}/content", designAdmin.AccessToken)).ShouldFailWithAsync(403, ErrorCodes.Forbidden);
        await (await Client.GetAsync($"{Analytics}/audience", designAdmin.AccessToken)).ShouldFailWithAsync(403, ErrorCodes.Forbidden);
        await (await Client.GetAsync($"{Analytics}/publishing", designAdmin.AccessToken)).ShouldFailWithAsync(403, ErrorCodes.Forbidden);
        await (await Client.GetAsync($"{Analytics}/campaigns", designAdmin.AccessToken)).ShouldFailWithAsync(403, ErrorCodes.Forbidden);
        await (await Client.GetAsync($"{Analytics}/findings", designAdmin.AccessToken)).ShouldFailWithAsync(403, ErrorCodes.Forbidden);
        await (await Client.GetAsync($"{Analytics}/paid", designAdmin.AccessToken)).ShouldFailWithAsync(403, ErrorCodes.Forbidden);
        // the social admin reads the figures but not the money
        await (await Client.GetAsync($"{Analytics}/paid", s.Staff.AccessToken)).ShouldFailWithAsync(403, ErrorCodes.Forbidden);
        // seeing the area isn't seeing its figures
        var grant = await Client.PutJsonAsync(
            $"/api/users/{designAdmin.User.Id}/permissions",
            new { changes = new[] { new { code = PermissionCodes.SocialView, action = "grant", reason = "Integration test" } } },
            s.SuperAdmin.AccessToken);
        grant.IsSuccessStatusCode.ShouldBeTrue(await grant.Content.ReadAsStringAsync());
        await (await Client.GetAsync(Analytics, designAdmin.AccessToken)).ShouldFailWithAsync(403, ErrorCodes.Forbidden);
        await (await Client.PostEmptyAsync($"{Analytics}/refresh", designAdmin.AccessToken)).ShouldFailWithAsync(403, ErrorCodes.Forbidden);
        await (await Client.GetAsync($"{Analytics}/metric-checks", designAdmin.AccessToken)).ShouldFailWithAsync(403, ErrorCodes.Forbidden);
        await (await Client.GetAsync($"{Analytics}/posts/987654321", s.Staff.AccessToken)).ShouldFailWithAsync(404, ErrorCodes.NotFound);
    }

    private async Task<string> ExternalIdAsync(long targetId)
    {
        await using var db = _api.Database.CreateContext();
        return (await db.SocialPostTargets.AsNoTracking().SingleAsync(t => t.Id == targetId)).ExternalId!;
    }
}
