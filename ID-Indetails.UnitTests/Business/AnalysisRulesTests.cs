using ID_Indetails.api.Business.Finance.Intelligence;
using ID_Indetails.api.Business.Projects;
using ID_Indetails.api.Business.Proton;
using ID_Indetails.api.Business.WorkEntries;
using ID_Indetails.api.DTO.Response.Projects;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Proton.Tools;
using Shouldly;

namespace ID_Indetails.UnitTests.Business;

/// <summary>The rules behind Proton's flexible analysis: cutting a period up, comparing projects fairly, what-ifs and unusual hours.</summary>
public class AnalysisRulesTests
{
    private static DateOnly D(int month, int day, int year = 2026) => new(year, month, day);

    // --- periods cut up ---

    [Fact]
    public void A_period_is_cut_into_months_with_its_cut_ones_marked()
    {
        var (slices, denial) = ProtonIntervals.Cut(new DayRange(D(1, 10), D(3, 31)), ProtonInterval.Month, DayOfWeek.Monday);

        denial.ShouldBeNull();
        slices.Select(s => (s.Label, s.From, s.To, s.Whole)).ShouldBe(
        [
            ("2026-01", D(1, 10), D(1, 31), false),
            ("2026-02", D(2, 1), D(2, 28), true),
            ("2026-03", D(3, 1), D(3, 31), true),
        ]);
    }

    [Theory]
    [InlineData(ProtonInterval.Quarter, "2026 Q1", 4)]
    [InlineData(ProtonInterval.Year, "2026", 1)]
    [InlineData(ProtonInterval.Week, "week of 2025-12-29", 53)]
    [InlineData(ProtonInterval.None, null, 0)]
    public void Every_day_of_a_year_falls_in_exactly_one_slice(ProtonInterval interval, string? first, int count)
    {
        var (slices, _) = ProtonIntervals.Cut(new DayRange(D(1, 1), D(12, 31)), interval, DayOfWeek.Monday);

        slices.Count.ShouldBe(count);
        slices.FirstOrDefault()?.Label.ShouldBe(first);
        if (count > 0)
        {
            slices.Sum(s => s.To.DayNumber - s.From.DayNumber + 1).ShouldBe(365);
            slices.Zip(slices.Skip(1)).ShouldAllBe(p => p.First.To.AddDays(1) == p.Second.From);
        }
    }

    [Fact]
    public void Too_many_slices_are_refused_not_cut_short()
    {
        var (slices, denial) = ProtonIntervals.Cut(new DayRange(D(1, 1, 2024), D(12, 31)), ProtonInterval.Week, DayOfWeek.Monday);

        slices.ShouldBeEmpty();
        denial!.Message.ShouldContain("longer interval");
    }

    // --- projects like for like ---

    [Theory]
    [InlineData(100, 50, false, 200)]
    [InlineData(100, 5, false, 2000)]
    [InlineData(100, 4, false, null)]
    [InlineData(100, 0, false, null)]
    [InlineData(100, 80, true, 100)]
    public void A_running_project_is_taken_to_where_it_is_heading_and_a_finished_one_as_it_is(int soFar, int progress, bool done, int? expected)
        => ProjectComparison.AtCompletion(soFar, progress, done).ShouldBe(expected);

    [Fact]
    public void Projects_of_the_same_type_are_the_peers_when_there_are_any()
    {
        var subject = new ProjectComparison.Profile(1, "Villa", 500, 100_000, 12);
        var peers = ProjectComparison.PeersOf(subject,
        [
            subject,
            new(2, "villa", 5_000, 900_000, 40),
            new(3, "Villa", 600, 120_000, 10),
            new(4, "Office", 500, 100_000, 12),
        ]);

        // the one also like it in size and price first; the office never, whatever its size
        peers.Select(p => p.ProjectId).ShouldBe([3, 2]);
        peers[0].AlikeBy.ShouldBe([ProjectAttribute.Type, ProjectAttribute.Area, ProjectAttribute.Price, ProjectAttribute.Duration]);
        peers[1].AlikeBy.ShouldBe([ProjectAttribute.Type]);
    }

    [Fact]
    public void Without_a_type_a_near_size_or_price_makes_a_peer_and_a_like_duration_alone_does_not()
    {
        var subject = new ProjectComparison.Profile(1, null, null, 100_000, 12);
        var peers = ProjectComparison.PeersOf(subject,
        [
            new(2, null, null, 200_000, null),
            new(3, "Villa", 400, 201_000, 12),
            new(4, null, null, 90_000, 12),
            new(5, null, null, null, 12),
        ]);

        // half to twice, both included; 3 is just past twice, 5 has only its duration
        peers.Select(p => p.ProjectId).ShouldBe([4, 2]);
        ProjectComparison.NotRecorded(subject).ShouldBe([ProjectAttribute.Type, ProjectAttribute.Area]);
    }

    [Fact]
    public void Nothing_in_common_gives_no_peers()
        => ProjectComparison.PeersOf(new(1, null, null, null, 12), [new(2, "Villa", 300, 100_000, 12)]).ShouldBeEmpty();

    [Fact]
    public void The_median_is_the_middle_of_what_is_known()
    {
        ProjectComparison.Median([3m, null, 1m, 10m]).ShouldBe(3m);
        ProjectComparison.Median([1m, 2m, 4m, 100m]).ShouldBe(3m);
        ProjectComparison.Median([null]).ShouldBeNull();
    }

    // --- what-ifs over many projects ---

    [Fact]
    public void Labour_up_ten_percent_counts_from_now_only_on_the_labour_still_to_come()
    {
        // half done: 1,000 of labour and 200 of expenses so far, 2,000 and 400 when done
        var result = BusinessScenarioRules.Of(new(1, "Villa", false, 50, 5_000, 1_000, 200), new(0, 0.10m, 0));

        result.SoFar.ShouldBe(new(5_000, 1_200));
        result.SoFarChanged.Cost.ShouldBe(1_300);
        result.AtCompletion!.Cost.ShouldBe(2_400);
        result.AtCompletionFromNow!.Cost.ShouldBe(2_500);
        result.AtCompletionFromStart!.Cost.ShouldBe(2_600);
        result.AtCompletionFromStart.Profit.ShouldBe(2_400);
        result.AtCompletionFromStart.Margin.ShouldBe(0.48m);
    }

    [Fact]
    public void A_finished_project_has_no_cost_to_come_so_a_change_from_now_leaves_it_alone()
    {
        var result = BusinessScenarioRules.Of(new(1, "Villa", true, 100, 5_000, 1_000, 200), new(0, 0.10m, 0.50m));

        result.AtCompletionFromNow!.ShouldBe(result.AtCompletion);
        result.AtCompletionFromStart!.Cost.ShouldBe(1_400);
    }

    [Fact]
    public void A_project_too_early_to_project_has_only_its_figures_so_far()
    {
        var result = BusinessScenarioRules.Of(new(1, "Villa", false, 4, 5_000, 100, 0), new(-0.10m, 0, 0));

        result.SoFarChanged.ShouldBe(new(4_500, 100));
        result.AtCompletion.ShouldBeNull();
        result.AtCompletionFromNow.ShouldBeNull();
        result.AtCompletionFromStart.ShouldBeNull();
    }

    [Fact]
    public void Pocket_money_is_in_a_sites_profit_and_no_change_moves_it()
    {
        // 1,000 agreed, 600 spent at 80%, 50 moved to the pocket: heading for 750 and a profit of 200
        var result = BusinessScenarioRules.Of(new(1, "Site", false, 80, 1_000, 0, 600, -50), new(0, 0, 0.10m));

        result.SoFar.Profit.ShouldBe(350);
        result.AtCompletion!.Profit.ShouldBe(200);
        result.AtCompletionFromStart!.Profit.ShouldBe(125);
        BusinessScenarioRules.Money.Sum([result.SoFar, result.SoFar]).Profit.ShouldBe(700);
    }

    // --- unusual hours ---

    private static HourAnomalyRules.Day Day(int day, int hours, int expected = 8, bool off = false) => new(D(12, day), hours * 60, expected * 60, off);

    [Fact]
    public void A_long_day_is_ten_hours_or_more_and_past_the_persons_own_schedule()
        => HourAnomalyRules.LongDays([Day(1, 9), Day(2, 10), Day(3, 10, expected: 10), Day(4, 12, expected: 10)])
            .Select(d => d.Date.Day).ShouldBe([2, 4]);

    [Fact]
    public void Work_on_a_day_off_a_holiday_or_a_weekend_is_told()
        => HourAnomalyRules.DaysOffWorked([Day(1, 8), Day(2, 1, off: true), Day(3, 2, expected: 0), Day(4, 0, off: true)])
            .Select(d => d.Date.Day).ShouldBe([2, 3]);

    [Fact]
    public void Three_silent_working_days_are_a_gap_and_days_off_neither_count_nor_break_it()
    {
        // Thu and Fri silent, the weekend, Monday silent: three working days in a row
        HourAnomalyRules.Silent([Day(3, 8), Day(4, 0), Day(5, 0), Day(6, 0, expected: 0), Day(7, 0, off: true), Day(8, 0), Day(9, 8)])
            .ShouldBe([(D(12, 4), D(12, 8), 3)]);
        HourAnomalyRules.Silent([Day(1, 0), Day(2, 0), Day(3, 8), Day(4, 0), Day(5, 0)]).ShouldBeEmpty();
        HourAnomalyRules.Silent([Day(1, 0, off: true), Day(2, 0, off: true), Day(3, 0, off: true)]).ShouldBeEmpty();
        // before they joined, or in a month excused whole, nothing is missing, and work logged then is no work on a day off
        HourAnomalyRules.Day[] before = [.. Enumerable.Range(1, 4).Select(d => Day(d, 0) with { Due = false }), Day(5, 7) with { Due = false }];
        HourAnomalyRules.Silent(before).ShouldBeEmpty();
        HourAnomalyRules.DaysOffWorked(before).ShouldBeEmpty();
    }

    [Fact]
    public void A_blank_day_or_two_is_told_apart_and_a_day_nobody_logged_is_no_ones_gap()
    {
        HourAnomalyRules.Day[] days = [Day(1, 0), Day(2, 8), Day(3, 0), Day(4, 0), Day(5, 8), Day(6, 0, off: true), Day(7, 0, expected: 0), Day(8, 0), Day(9, 0), Day(10, 0), Day(11, 8)];
        // the 8th to the 10th are a run of three, so an item of their own
        HourAnomalyRules.ShortBlanks(days, new HashSet<DateOnly>()).Select(d => d.Day).ShouldBe([1, 3, 4]);
        HourAnomalyRules.ShortBlanks(days, new HashSet<DateOnly> { D(12, 1), D(12, 4) }).Select(d => d.Day).ShouldBe([3]);
        // three in a row stay one item, even when nobody logged on one of them
        HourAnomalyRules.ShortBlanks(days, new HashSet<DateOnly> { D(12, 9) }).Select(d => d.Day).ShouldBe([1, 3, 4]);
        HourAnomalyRules.ShortBlanks([Day(1, 0) with { Due = false }, Day(2, 8)], new HashSet<DateOnly>()).ShouldBeEmpty();
    }

    [Fact]
    public void What_moved_between_two_intervals_is_worked_out_only_between_whole_ones()
    {
        MoneySliceRow Of(string name, bool whole, decimal labour, decimal expenses)
            => new(name, D(1, 1), D(3, 31), whole, 10m, labour + expenses, labour, expenses, 10m - labour - expenses);

        var first = Of("Q1", true, 100m, 20m);
        first.After(null).SinceTheOneBefore.ShouldBeNull();
        Of("Q2", true, 90m, 35m).After(first).SinceTheOneBefore.ShouldBe(new MoneyMove(0m, 5m, -10m, 15m));
        Of("Q2", false, 90m, 35m).After(first).SinceTheOneBefore.ShouldBeNull();
        Of("Q2", true, 90m, 35m).After(Of("Q1", false, 100m, 20m)).SinceTheOneBefore.ShouldBeNull();
    }

    // --- where a budget is heading ---

    [Theory]
    // half done at 60% of it: heading for 120%
    [InlineData(ProjectStatus.Active, 50, 600, 1200, BudgetStanding.Over)]
    [InlineData(ProjectStatus.Hold, 50, 400, 800, BudgetStanding.Within)]
    // too early to say, and a finished one is what it is
    [InlineData(ProjectStatus.Active, 4, 600, null, null)]
    [InlineData(ProjectStatus.Completed, 100, 600, null, null)]
    public void A_budget_is_heading_where_the_cost_so_far_and_the_progress_take_it(
        ProjectStatus status, int progress, int cost, int? whenDone, BudgetStanding? standing)
    {
        var heading = BudgetHeading.Of(1_000, cost, new ProjectWithBudgetResponse(1, "Villa", "design", status, progress, null));

        heading?.Cost.ShouldBe(whenDone!.Value);
        heading?.Standing.ShouldBe(standing!.Value);
        (heading is null).ShouldBe(whenDone is null);
        heading?.Left.ShouldBe(1_000 - heading.Cost);
    }
}
