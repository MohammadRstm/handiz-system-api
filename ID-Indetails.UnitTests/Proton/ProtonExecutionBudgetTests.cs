using ID_Indetails.api.Business.Proton;
using Shouldly;

namespace ID_Indetails.UnitTests.Proton;

/// <summary>
/// How far a question may go: ordinary questions keep their small limits, one that is getting somewhere grows into an
/// investigation once, nothing goes round in circles, and there is always room left to write the answer.
/// </summary>
public class ProtonExecutionBudgetTests
{
    private static readonly ProtonStageLimits Ordinary = new(12, 8, 4, 2, TimeSpan.FromSeconds(120));
    private static readonly ProtonStageLimits Investigation = new(24, 12, 8, 4, TimeSpan.FromSeconds(240));

    private static ProtonExecutionBudget Budget(ProtonStageLimits? investigation = null, decimal maxCost = 0.25m, bool mayGrow = true, int sums = 30)
        => ProtonExecutionBudget.ForQuestion(Ordinary, mayGrow ? investigation ?? Investigation : null, TimeSpan.FromSeconds(30), maxCost, sums);

    private static TimeSpan At(int seconds) => TimeSpan.FromSeconds(seconds);

    /// <summary>One round of lookups, each finding something new unless told otherwise; false when one was refused.</summary>
    private static bool Look(ProtonExecutionBudget budget, int round, int lookups, int seconds = 5, bool ok = true, string? same = null)
    {
        for (var i = 0; i < lookups; i++)
        {
            if (budget.Admit(false, 0, round, At(seconds)) is not null)
            {
                return false;
            }

            budget.Record("list_work_entries", same ?? $"round {round} call {i}", ok);
        }

        budget.EndRound();
        return true;
    }

    [Fact]
    public void A_question_answered_within_the_ordinary_limits_never_grows()
    {
        var budget = Budget();

        budget.StopBefore(1, At(0)).ShouldBeNull();
        Look(budget, 1, 3).ShouldBeTrue();
        budget.StopBefore(2, At(10)).ShouldBeNull();

        budget.Stage.ShouldBe(ProtonBudgetStage.Ordinary);
        budget.Escalation.ShouldBeNull();
        budget.Limits.ShouldBe(Ordinary);
    }

    [Fact]
    public void Reaching_a_limit_keeps_the_tools_and_only_asking_for_more_grows_the_budget()
    {
        var budget = Budget();
        Look(budget, 1, 12).ShouldBeTrue();

        // at the limit with its tools still on: an answer here is an ordinary answer
        budget.StopBefore(2, At(20)).ShouldBeNull();
        budget.Stage.ShouldBe(ProtonBudgetStage.Ordinary);

        Look(budget, 2, 1, seconds: 21).ShouldBeTrue();
        budget.Stage.ShouldBe(ProtonBudgetStage.Investigation);
        budget.Escalation.ShouldBe(new ProtonEscalation(ProtonStop.ToolCalls, 12, 2, At(21)));
        budget.Limits.ShouldBe(Investigation);
    }

    [Fact]
    public void An_investigation_ends_at_its_own_limit_of_lookups()
    {
        var budget = Budget();
        for (var round = 1; round <= 6; round++)
        {
            budget.StopBefore(round, At(round * 5)).ShouldBeNull();
            Look(budget, round, 4).ShouldBeTrue();
        }

        // the figures it read can still be worked out; one more lookup is refused, and asking for it ends the tools
        budget.Lookups.ShouldBe(24);
        budget.StopBefore(7, At(40)).ShouldBeNull();
        budget.OnlySumsLeft.ShouldBeTrue();
        budget.AdmitCalculation(7, At(41)).ShouldBeNull();
        budget.Admit(false, 0, 7, At(41)).ShouldBe(ProtonStop.ToolCalls);
        budget.OnlySumsLeft.ShouldBeFalse();
        budget.StopBefore(8, At(45)).ShouldBe(ProtonStop.ToolCalls);
        budget.Lookups.ShouldBe(24);
    }

    [Fact]
    public void Sums_use_no_lookups_and_never_grow_the_budget_by_their_number()
    {
        var budget = Budget();
        Look(budget, 1, 11).ShouldBeTrue();

        for (var i = 0; i < 20; i++)
        {
            budget.AdmitCalculation(2, At(10)).ShouldBeNull();
        }

        budget.EndRound();
        (budget.Lookups, budget.Calculations).ShouldBe((11, 20));
        budget.Stage.ShouldBe(ProtonBudgetStage.Ordinary);
        // a round of sums alone is neither a find nor a wasted round
        budget.Stalled.ShouldBeFalse();
        Look(budget, 3, 1).ShouldBeTrue();
        budget.Stage.ShouldBe(ProtonBudgetStage.Ordinary);
    }

    [Fact]
    public void Sums_have_a_limit_of_their_own_at_either_stage()
    {
        var budget = Budget(sums: 2);
        Look(budget, 1, 1);
        budget.AdmitCalculation(2, At(5)).ShouldBeNull();
        budget.AdmitCalculation(2, At(5)).ShouldBeNull();
        budget.AdmitCalculation(2, At(5)).ShouldBe(ProtonStop.Calculations);

        Look(budget, 3, 12).ShouldBeTrue();
        budget.Stage.ShouldBe(ProtonBudgetStage.Investigation);
        budget.AdmitCalculation(4, At(20)).ShouldBe(ProtonStop.Calculations);
        budget.Calculations.ShouldBe(2);

        // and with none left, the last lookup ends the tools at once
        Look(budget, 4, 11).ShouldBeTrue();
        budget.StopBefore(5, At(30)).ShouldBe(ProtonStop.ToolCalls);
    }

    [Fact]
    public void Sums_still_end_with_the_model_calls_and_the_time()
    {
        var alone = Budget();
        for (var call = 1; call <= 7; call++)
        {
            alone.StopBefore(call, At(call)).ShouldBeNull();
            alone.AdmitCalculation(call, At(call)).ShouldBeNull();
            alone.EndRound();
        }

        // sums alone found nothing, so they can't turn a question into an investigation
        alone.StopBefore(8, At(8)).ShouldBe(ProtonStop.ModelCalls);
        alone.AdmitCalculation(8, At(8)).ShouldBe(ProtonStop.ModelCalls);

        var late = Budget();
        Look(late, 1, 1);
        late.AdmitCalculation(2, At(211)).ShouldBe(ProtonStop.Time);
    }

    [Fact]
    public void Asking_for_more_on_the_last_ordinary_model_call_grows_it_and_the_last_call_of_all_is_for_the_answer()
    {
        var budget = Budget();
        for (var round = 1; round <= 7; round++)
        {
            Look(budget, round, 1).ShouldBeTrue();
        }

        budget.StopBefore(8, At(30)).ShouldBeNull();
        Look(budget, 8, 1).ShouldBeTrue();
        budget.Escalation!.Reason.ShouldBe(ProtonStop.ModelCalls);

        for (var round = 9; round <= 11; round++)
        {
            budget.StopBefore(round, At(40)).ShouldBeNull();
            Look(budget, round, 1).ShouldBeTrue();
        }

        budget.StopBefore(12, At(60)).ShouldBe(ProtonStop.ModelCalls);
    }

    [Fact]
    public void A_closing_line_after_the_last_ordinary_call_is_written_without_growing()
    {
        var budget = Budget();
        for (var round = 1; round <= 7; round++)
        {
            Look(budget, round, 1);
        }

        // call 8 answered and only added its buttons
        budget.StopBefore(9, At(40)).ShouldBe(ProtonStop.ModelCalls);
        budget.Stage.ShouldBe(ProtonBudgetStage.Ordinary);
    }

    [Fact]
    public void One_larger_analysis_too_many_grows_it_too()
    {
        var budget = Budget();
        budget.Admit(true, 0, 1, At(1)).ShouldBeNull();
        budget.Record("review_project", "{}", true);

        budget.Admit(true, 4, 2, At(5)).ShouldBeNull();

        budget.Escalation!.Reason.ShouldBe(ProtonStop.HeavyToolCalls);
        budget.Limits.HeavyToolCalls.ShouldBe(8);
    }

    [Theory]
    [InlineData(false, null)]          // every lookup failed
    [InlineData(true, "the same one")] // the same thing asked again and again
    public void A_question_going_in_circles_never_grows(bool ok, string? same)
    {
        var budget = Budget();
        Look(budget, 1, 1, same: "the same one").ShouldBeTrue();
        Look(budget, 2, 5, ok: ok, same: same).ShouldBeTrue();
        Look(budget, 3, 6, ok: ok, same: same).ShouldBeTrue();

        budget.Stalled.ShouldBeTrue();
        budget.StopBefore(4, At(20)).ShouldBe(ProtonStop.ToolCalls);
        budget.Admit(false, 0, 4, At(20)).ShouldBe(ProtonStop.ToolCalls);
        budget.Stage.ShouldBe(ProtonBudgetStage.Ordinary);
        budget.Repeated.ShouldBe(ok ? 11 : 0);
    }

    [Fact]
    public void An_investigation_that_stops_finding_anything_writes_its_answer()
    {
        var budget = Budget();
        Look(budget, 1, 13).ShouldBeTrue();
        budget.Stage.ShouldBe(ProtonBudgetStage.Investigation);

        Look(budget, 2, 1, same: "round 1 call 0").ShouldBeTrue();
        budget.StopBefore(3, At(20)).ShouldBeNull();
        Look(budget, 3, 1, ok: false).ShouldBeTrue();

        budget.StopBefore(4, At(25)).ShouldBe(ProtonStop.NoProgress);
    }

    [Fact]
    public void Something_new_starts_the_count_again_and_rounds_of_buttons_dont_count()
    {
        var budget = Budget();
        Look(budget, 1, 13);
        Look(budget, 2, 1, ok: false);
        budget.EndRound();
        Look(budget, 3, 1);
        Look(budget, 4, 1, ok: false);

        budget.Stalled.ShouldBeFalse();
    }

    [Fact]
    public void Nothing_found_yet_means_no_growth_and_the_ordinary_time()
    {
        var budget = Budget();
        Look(budget, 1, 12, ok: false);

        budget.Learnt.ShouldBeFalse();
        budget.EndsAt.ShouldBe(At(120));
        budget.LookupsEndAt.ShouldBeNull();
        budget.StopBefore(2, At(10)).ShouldBe(ProtonStop.ToolCalls);
    }

    [Fact]
    public void The_time_grows_with_the_budget_and_the_end_of_it_is_kept_for_the_answer()
    {
        var budget = Budget();
        Look(budget, 1, 1);

        // it could still grow, so a call under way is not cut at the ordinary time
        budget.EndsAt.ShouldBe(At(240));
        budget.LookupsEndAt.ShouldBe(At(210));
        budget.StopBefore(2, At(89)).ShouldBeNull();
        budget.Stage.ShouldBe(ProtonBudgetStage.Ordinary);

        budget.StopBefore(3, At(91)).ShouldBeNull();
        budget.Escalation!.Reason.ShouldBe(ProtonStop.Time);

        budget.StopBefore(4, At(209)).ShouldBeNull();
        budget.StopBefore(5, At(210)).ShouldBe(ProtonStop.Time);
        budget.Admit(false, 0, 5, At(211)).ShouldBe(ProtonStop.Time);
    }

    [Fact]
    public void Where_the_time_cant_grow_lookups_end_with_a_third_of_it_left()
    {
        // the plain reply: 55 seconds whatever the stage, because of nginx
        var short55 = Ordinary with { Time = At(55) };
        var budget = ProtonExecutionBudget.ForQuestion(short55, Investigation with { Time = At(55) }, At(30), 0.25m, 30);
        Look(budget, 1, 1);

        budget.StopBefore(2, At(36)).ShouldBeNull();
        budget.StopBefore(3, At(37)).ShouldBe(ProtonStop.Time);
        budget.Stage.ShouldBe(ProtonBudgetStage.Ordinary);
    }

    [Fact]
    public void An_investigation_costs_no_more_than_a_question_holds_of_the_months_budget()
    {
        var spent = Budget();
        Look(spent, 1, 12);
        spent.Cost = 0.25m;
        spent.Admit(false, 0, 2, At(10)).ShouldBe(ProtonStop.ToolCalls);

        var spending = Budget();
        Look(spending, 1, 13);
        spending.Cost = 0.25m;
        spending.StopBefore(2, At(10)).ShouldBe(ProtonStop.Cost);

        var unheld = Budget(maxCost: 0);
        Look(unheld, 1, 13);
        unheld.Cost = 1m;
        unheld.StopBefore(2, At(10)).ShouldBeNull();
    }

    [Fact]
    public void Switched_off_every_question_keeps_the_ordinary_limits()
    {
        var budget = Budget(mayGrow: false);
        Look(budget, 1, 12);

        budget.StopBefore(2, At(10)).ShouldBeNull();
        budget.OnlySumsLeft.ShouldBeTrue();
        budget.Admit(false, 0, 2, At(10)).ShouldBe(ProtonStop.ToolCalls);
        budget.Stage.ShouldBe(ProtonBudgetStage.Ordinary);
        budget.EndsAt.ShouldBe(At(120));
        budget.LookupsEndAt.ShouldBe(At(90));
    }

    [Fact]
    public void An_investigation_is_never_less_than_an_ordinary_question()
    {
        var budget = Budget(new ProtonStageLimits(5, 3, 1, 1, At(20)));
        Look(budget, 1, 12);
        budget.StopBefore(2, At(10)).ShouldBeNull();
        budget.EndsAt.ShouldBe(At(120));
        budget.Admit(false, 0, 2, At(10)).ShouldBe(ProtonStop.ToolCalls);
    }

    [Fact]
    public void A_background_question_keeps_its_own_limits_to_the_end()
    {
        var budget = ProtonExecutionBudget.Fixed(new ProtonStageLimits(24, 12, 4, 4, At(180)), 30);
        Look(budget, 1, 24, seconds: 170).ShouldBeTrue();

        budget.ForChat.ShouldBeFalse();
        budget.LookupsEndAt.ShouldBeNull();
        budget.EndsAt.ShouldBe(At(180));
        budget.StopBefore(2, At(175)).ShouldBe(ProtonStop.ToolCalls);
        budget.Admit(false, 0, 2, At(175)).ShouldBe(ProtonStop.ToolCalls);
        budget.Escalation.ShouldBeNull();
    }
}
