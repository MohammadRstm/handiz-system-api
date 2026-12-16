using ID_Indetails.api.Business.Social;
using ID_Indetails.api.DTO.Response.Social;
using ID_Indetails.api.Enums;
using Shouldly;

namespace ID_Indetails.UnitTests.Business;

public class SocialFindingRulesTests
{
    private static readonly DateOnly Today = new(2026, 12, 10);

    private static SocialKpiResponse Kpi(decimal? value, decimal? previous = null, decimal? percent = null) => new(value, previous, value - previous, percent);

    private static SocialPlatformOverviewResponse Platform(SocialKpiResponse reach, SocialReachKind kind = SocialReachKind.DailyAverage)
        => new(2, SocialPlatform.Instagram, "idindetails", Kpi(5400), reach, kind, Kpi(null), Kpi(null), Kpi(null), 0, SocialConfidence.NotEnough, Kpi(5, 4), []);

    private static SocialPostCardResponse Card(decimal? againstUsual, bool boosted = false, int daysAgo = 9, long? reach = 1200, SocialItemFormat format = SocialItemFormat.Reel)
        => new(
            7, 507, SocialPlatform.Instagram, SocialPlacement.Feed, format, DateTime.UtcNow, Today.AddDays(-daysAgo), daysAgo, "A courtyard", null, null, null,
            null, null, boosted, reach is null ? null : new SocialFiguresResponse(reach, null, 0, 0, 0, 0, 0), null,
            SocialStanding.Unknown, againstUsual, 1000, 9);

    private static SocialFormatPerformanceResponse Format(SocialItemFormat format, long? reach, int sample)
        => new(SocialPlatform.Instagram, format, sample, reach, null, null, sample, SocialInsightRules.Confidence(sample));

    private static SocialAccountPublishingResponse Account(int posts = 6, int? gap = 3, params SocialSlotResponse[] windows)
        => new(2, SocialPlatform.Instagram, "idindetails", 20, windows, windows, new SocialConsistencyResponse(posts, 1.5m, gap, []));

    [Fact]
    public void A_reach_that_moved_a_fifth_is_a_trend_and_a_smaller_move_is_not()
    {
        var down = SocialFindingRules.Trend(Platform(Kpi(1500, 2000, -25)))!;
        (down.Kind, down.Code, down.Action, down.Sample, down.Confidence).ShouldBe((SocialFindingKind.Trend, "reach_down", SocialFindingAction.OpenContent, null, null));
        down.What.ShouldBe("Instagram's average daily reach is down 25% against the span before.");
        down.Figures.Select(f => f.Value).ShouldBe(["1,500", "2,000", "-25%", "5 (was 4)"]);

        SocialFindingRules.Trend(Platform(Kpi(3000, 2000, 50), SocialReachKind.Period))!.What.ShouldBe("Instagram's reach is up 50% against the span before.");
        SocialFindingRules.Trend(Platform(Kpi(2100, 2000, 5))).ShouldBeNull();
    }

    [Fact]
    public void A_reach_that_grew_from_a_small_start_is_said_in_times_with_both_figures_as_bars()
    {
        var up = SocialFindingRules.Trend(Platform(Kpi(352, 22, 1500)))!;
        up.What.ShouldBe("Instagram's average daily reach is 16 times what it was the span before.");
        up.Bars!.Select(x => (x.Label, x.Value, x.Text)).ShouldBe([("This span", 352m, "352 a day"), ("The span before", 22m, "22 a day")]);

        // under twice what it was, a percentage still reads well
        SocialFindingRules.Trend(Platform(Kpi(3000, 2000, 50), SocialReachKind.Period))!.Bars!.Select(x => x.Text).ShouldBe(["3,000", "2,000"]);
    }

    [Fact]
    public void Each_finding_reads_as_good_news_something_to_try_or_something_to_look_at()
    {
        SocialFindingRules.Trend(Platform(Kpi(3000, 2000, 50)))!.Tone.ShouldBe(SocialFindingTone.Good);
        SocialFindingRules.Trend(Platform(Kpi(1500, 2000, -25)))!.Tone.ShouldBe(SocialFindingTone.Look);
        SocialFindingRules.Boost(Card(1.8m), Today)!.Tone.ShouldBe(SocialFindingTone.Try);
        SocialFindingRules.Underperformance(Card(0.5m, reach: 500))!.Tone.ShouldBe(SocialFindingTone.Look);
        SocialFindingRules.Schedule(Account(gap: 12), 3)!.Tone.ShouldBe(SocialFindingTone.Look);
        SocialFindingRules.ToneOf("format_leads").ShouldBe(SocialFindingTone.Good);
        SocialFindingRules.ToneOf("best_window").ShouldBe(SocialFindingTone.Try);
    }

    [Fact]
    public void A_reach_with_nothing_before_it_is_no_trend()
    {
        SocialFindingRules.Trend(Platform(Kpi(1500))).ShouldBeNull();
        SocialFindingRules.Trend(Platform(Kpi(null, 2000))).ShouldBeNull();
    }

    [Fact]
    public void A_format_leads_only_against_another_with_enough_posts_and_carries_the_weaker_confidence()
    {
        var found = SocialFindingRules.Strategy(SocialPlatform.Instagram,
            [Format(SocialItemFormat.Reel, 4100, 16), Format(SocialItemFormat.Picture, 1200, 6), Format(SocialItemFormat.Carousel, 9000, 2)])!;
        // the carousel reached most, on two posts: it isn't compared
        found.What.ShouldBe("On Instagram, reels reach 3.4 times what pictures do.");
        (found.Sample, found.Confidence, found.Action).ShouldBe((6, SocialConfidence.EarlySignal, SocialFindingAction.PlanPosts));
        found.Figures[0].ShouldBe(new SocialFindingFigure("Reels: median reach", "4,100 (16 posts)"));

        SocialFindingRules.Strategy(SocialPlatform.Instagram, [Format(SocialItemFormat.Reel, 4100, 16), Format(SocialItemFormat.Picture, 1200, 4)]).ShouldBeNull();
        SocialFindingRules.Strategy(SocialPlatform.Instagram, [Format(SocialItemFormat.Reel, 1300, 16), Format(SocialItemFormat.Picture, 1200, 6)]).ShouldBeNull();
        SocialFindingRules.Strategy(SocialPlatform.Instagram, [Format(SocialItemFormat.Reel, 4100, 16), Format(SocialItemFormat.Picture, null, 6)]).ShouldBeNull();
    }

    [Fact]
    public void The_weakest_post_is_named_only_when_well_under_its_usual()
    {
        var found = SocialFindingRules.Underperformance(Card(0.5m, reach: 500))!;
        (found.Code, found.Action, found.PostId, found.TargetId, found.Sample, found.Confidence)
            .ShouldBe(("post_below", SocialFindingAction.OpenPost, 7, 507, 9, SocialConfidence.EarlySignal));
        found.What.ShouldBe("A reel from 1 December on Instagram reached 500, where reels usually reach 1,000 by the same age.");
        found.Bars!.Select(x => (x.Label, x.Text)).ShouldBe([("This post", "500"), ("Usual at its age", "1,000")]);

        SocialFindingRules.Underperformance(Card(0.9m)).ShouldBeNull();
        SocialFindingRules.Underperformance(Card(null)).ShouldBeNull();
        SocialFindingRules.Underperformance(Card(0.5m, reach: null)).ShouldBeNull();
    }

    [Fact]
    public void A_post_is_worth_boosting_when_well_over_its_usual_recent_and_not_boosted()
    {
        var found = SocialFindingRules.Boost(Card(1.8m), Today)!;
        (found.Kind, found.Action, found.PostId).ShouldBe((SocialFindingKind.Boost, SocialFindingAction.BoostPost, 7));
        found.What.ShouldBe("A reel from 1 December on Instagram reached 1.8 times its usual without being paid for.");

        SocialFindingRules.Boost(Card(1.8m, boosted: true), Today).ShouldBeNull();
        SocialFindingRules.Boost(Card(1.8m, daysAgo: 31), Today).ShouldBeNull();
        SocialFindingRules.Boost(Card(1.1m), Today).ShouldBeNull();
        // a story is gone in a day: nothing left to boost
        SocialFindingRules.Boost(Card(1.8m, format: SocialItemFormat.Story), Today).ShouldBeNull();
    }

    [Fact]
    public void The_schedule_names_the_best_window_then_a_silent_span_then_a_long_gap()
    {
        var window = new SocialSlotResponse(DayOfWeek.Thursday, 18, 15, 15, 1.6m, SocialConfidence.Reliable);
        var best = SocialFindingRules.Schedule(Account(windows: window), 3)!;
        (best.Code, best.Sample, best.Confidence, best.Action).ShouldBe(("best_window", 15, SocialConfidence.Reliable, SocialFindingAction.OpenPublishing));
        best.What.ShouldBe("On Instagram, posts that went out on Thursdays, 18:00 to 21:00 reached 1.6 times their usual.");
        best.Bars!.Select(x => (x.Value, x.Text)).ShouldBe([(1.6m, "1.6 times"), (1m, "the usual")]);

        SocialFindingRules.Schedule(Account(posts: 0, gap: null), 3)!.Code.ShouldBe("nothing_out");
        var gap = SocialFindingRules.Schedule(Account(gap: 12), 3)!;
        (gap.Code, gap.What, gap.Action).ShouldBe(("long_gap", "Instagram went 12 days without a post in this span.", SocialFindingAction.PlanPosts));
        SocialFindingRules.Schedule(Account(gap: 4), 3).ShouldBeNull();
    }

    [Fact]
    public void At_most_five_findings_come_back_one_of_each_kind_before_a_second_of_any()
    {
        var instagram = Platform(Kpi(1500, 2000, -25));
        var facebook = instagram with { AccountId = 1, Platform = SocialPlatform.Facebook };
        var overview = new SocialOverviewResponse(Today.AddDays(-27), Today, Today.AddDays(-55), Today.AddDays(-28), true, DateTime.UtcNow, false,
            [facebook, instagram], Card(1.8m), Card(0.5m, reach: 500), DateTime.UtcNow);
        var content = new SocialContentResponse(overview.From, overview.To, true, DateTime.UtcNow, false,
            [Format(SocialItemFormat.Reel, 4100, 16), Format(SocialItemFormat.Picture, 1200, 6)], [], [], DateTime.UtcNow);
        var publishing = new SocialPublishingResponse(overview.From, overview.To, Today.AddDays(-364), 3, true, DateTime.UtcNow, false,
            [Account(gap: 12), Account(gap: 12) with { Platform = SocialPlatform.Facebook }]);

        var found = SocialFindingRules.Of(overview, content, publishing);

        found.Count.ShouldBe(SocialFindingRules.Most);
        found.Select(f => f.Kind).ShouldBe(
            [SocialFindingKind.Trend, SocialFindingKind.Strategy, SocialFindingKind.Underperformance, SocialFindingKind.Boost, SocialFindingKind.Schedule]);
        // Instagram's trend and Facebook's gap gave way to one of each kind
        found[0].Platform.ShouldBe(SocialPlatform.Facebook);
    }

    [Fact]
    public void Figures_that_carry_nothing_give_no_finding()
    {
        var overview = new SocialOverviewResponse(Today.AddDays(-27), Today, Today.AddDays(-55), Today.AddDays(-28), true, DateTime.UtcNow, false,
            [Platform(Kpi(null))], null, null, DateTime.UtcNow);
        var content = new SocialContentResponse(overview.From, overview.To, true, DateTime.UtcNow, false, [], [], [], DateTime.UtcNow);
        var publishing = new SocialPublishingResponse(overview.From, overview.To, Today.AddDays(-364), 3, true, DateTime.UtcNow, false, [Account()]);

        SocialFindingRules.Of(overview, content, publishing).ShouldBeEmpty();
    }
}
