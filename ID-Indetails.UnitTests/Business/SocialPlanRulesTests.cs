using ID_Indetails.api.Business.Social;
using ID_Indetails.api.Enums;
using Shouldly;

namespace ID_Indetails.UnitTests.Business;

public class SocialPlanRulesTests
{
    private static readonly DateOnly Today = new(2026, 12, 10);

    [Fact]
    public void A_period_starts_tomorrow_at_the_earliest_and_spans_at_most_31_days()
    {
        SocialPlanRules.PeriodProblem(Today.AddDays(1), Today.AddDays(31), Today).ShouldBeNull();
        SocialPlanRules.PeriodProblem(Today.AddDays(1), Today.AddDays(1), Today).ShouldBeNull();

        SocialPlanRules.PeriodProblem(Today, Today.AddDays(5), Today).ShouldNotBeNull().ShouldContain("tomorrow");
        SocialPlanRules.PeriodProblem(Today.AddDays(-3), Today.AddDays(5), Today).ShouldNotBeNull().ShouldContain("tomorrow");
        SocialPlanRules.PeriodProblem(Today.AddDays(5), Today.AddDays(4), Today).ShouldNotBeNull().ShouldContain("before");
        SocialPlanRules.PeriodProblem(Today.AddDays(1), Today.AddDays(32), Today).ShouldNotBeNull().ShouldContain("31 days");
    }

    [Fact]
    public void The_estimate_is_the_median_campaign_times_the_campaigns()
    {
        var estimate = SocialPlanRules.EstimateOf([0.10m, 0.30m, 0.20m], 3, 3, 0.12m);
        estimate.Usd.ShouldBe(0.60m);
        estimate.BasedOnRuns.ShouldBe(3);

        // an even count takes the middle two
        SocialPlanRules.EstimateOf([0.10m, 0.20m, 0.30m, 0.40m], 2, 3, 0.12m).Usd.ShouldBe(0.50m);
    }

    [Fact]
    public void Too_few_planned_campaigns_fall_back_to_the_configured_figure()
    {
        var estimate = SocialPlanRules.EstimateOf([0.50m, 0m, 0.40m], 4, 3, 0.12m);
        estimate.Usd.ShouldBe(0.48m);
        estimate.BasedOnRuns.ShouldBe(0);
    }

    [Fact]
    public void A_run_is_done_only_when_every_campaign_was_planned()
    {
        SocialPlanRules.Outcome([SocialPlanCampaignStatus.Done, SocialPlanCampaignStatus.Done]).ShouldBe(SocialPlanRunStatus.Done);
        SocialPlanRules.Outcome([SocialPlanCampaignStatus.Done, SocialPlanCampaignStatus.Failed]).ShouldBe(SocialPlanRunStatus.Failed);
        SocialPlanRules.Outcome([SocialPlanCampaignStatus.Done, SocialPlanCampaignStatus.Skipped]).ShouldBe(SocialPlanRunStatus.Failed);
        SocialPlanRules.Outcome([]).ShouldBe(SocialPlanRunStatus.Failed);
    }

    [Fact]
    public void A_run_shows_as_current_while_it_goes_on_and_for_12_hours_after()
    {
        var now = new DateTime(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc);
        SocialPlanRules.IsCurrent(SocialPlanRunStatus.Running, null, now).ShouldBeTrue();
        SocialPlanRules.IsCurrent(SocialPlanRunStatus.Done, now.AddHours(-11), now).ShouldBeTrue();
        SocialPlanRules.IsCurrent(SocialPlanRunStatus.Failed, now.AddHours(-13), now).ShouldBeFalse();
    }

    [Fact]
    public void Kept_text_is_trimmed_and_cut()
    {
        SocialPlanRules.Cut("  ", 10).ShouldBeNull();
        SocialPlanRules.Cut(null, 10).ShouldBeNull();
        SocialPlanRules.Cut(" short ", 10).ShouldBe("short");
        var cut = SocialPlanRules.Cut(new string('a', 2500), SocialPlanRules.MaxSummaryLength)!;
        cut.Length.ShouldBe(SocialPlanRules.MaxSummaryLength);
        cut.ShouldEndWith("…");
    }

    [Fact]
    public void The_request_names_the_campaign_its_id_and_the_period()
    {
        var request = SocialPlanRules.Request("Villa Hassan", 42, new DateOnly(2027, 1, 4), new DateOnly(2027, 1, 31));
        request.ShouldContain("\"Villa Hassan\" (campaign_id 42)");
        request.ShouldContain("Monday 4 January 2027");
        request.ShouldContain("Sunday 31 January 2027");
        request.ShouldContain("schedule_social_campaign and campaign_id 42");
    }

    [Fact]
    public void A_campaign_takes_two_questions_when_the_run_has_money_for_media()
    {
        SocialPlanRules.QuestionsPerCampaign(withMedia: false).ShouldBe(1);
        SocialPlanRules.QuestionsPerCampaign(withMedia: true).ShouldBe(2);
    }

    [Fact]
    public void The_media_request_names_the_campaign_and_what_is_left_and_schedules_nothing()
    {
        var request = SocialPlanRules.MediaRequest("Villa Rizk", 7, new DateOnly(2027, 1, 4), new DateOnly(2027, 1, 10), 1.5m);
        request.ShouldContain("\"Villa Rizk\" (campaign_id 7)");
        request.ShouldContain("1.50 USD left for media");
        request.ShouldContain("make_social_media");
        request.ShouldContain("Don't schedule or draft posts in this step");
    }

    [Fact]
    public void The_plan_is_told_what_is_ready_to_use_and_what_is_not()
    {
        SocialPlanRules.MediaNote([]).ShouldBeNull();

        var note = SocialPlanRules.MediaNote([
            new SocialPlanRules.MadeMedia("a short video", 10, 55, "made"),
            new SocialPlanRules.MadeMedia("the picture in another light", 11, null, "still being made"),
        ])!;
        note.ShouldContain("library item 55 (a short video, from library picture 10)");
        note.ShouldContain("Not ready, so not to be used: the picture in another light from library picture 11 (still being made)");
        note.ShouldContain("never captioned as built work");

        var request = SocialPlanRules.Request("Villa Rizk", 7, new DateOnly(2027, 1, 4), new DateOnly(2027, 1, 10), note);
        request.ShouldEndWith(note);
    }
}
