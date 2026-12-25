using ID_Indetails.api.Business.Proton;
using ID_Indetails.api.Proton.Usage;
using Shouldly;

namespace ID_Indetails.UnitTests.Proton;

public class ProtonBudgetHoldTests
{
    [Theory]
    [InlineData(1.00, 0.00, 0.25, true)]
    [InlineData(1.00, 0.75, 0.25, true)]
    [InlineData(1.00, 0.80, 0.25, false)]
    [InlineData(0.10, 0.00, 0.25, false)]
    public void A_question_may_hold_only_what_the_budget_still_covers(decimal remaining, decimal held, decimal amount, bool allowed)
        => ProtonUsageRules.CanHold(remaining, held, amount).ShouldBe(allowed);

    [Fact]
    public void Holds_add_up_while_questions_are_answered_and_go_once_each_is_done()
    {
        var holds = new ProtonBudgetHolds();
        var first = holds.Add(0.25m);
        var second = holds.Add(0.25m);
        holds.Held.ShouldBe(0.50m);

        first.Dispose();
        first.Dispose();
        holds.Held.ShouldBe(0.25m);

        second.Dispose();
        holds.Held.ShouldBe(0m);
    }

    [Fact]
    public void A_question_that_goes_on_with_a_dearer_model_holds_more_and_lets_all_of_it_go()
    {
        var holds = new ProtonBudgetHolds();
        var question = holds.Add(0.25m);
        using var other = holds.Add(0.25m);

        question.RaiseTo(1m);
        question.RaiseTo(0.50m);
        (question.Amount, holds.Held).ShouldBe((1m, 1.25m));

        question.Dispose();
        holds.Held.ShouldBe(0.25m);
    }
}
