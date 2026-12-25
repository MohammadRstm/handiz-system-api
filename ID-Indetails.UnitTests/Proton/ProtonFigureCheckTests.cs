using ID_Indetails.api.Business.Proton;
using Shouldly;

namespace ID_Indetails.UnitTests.Proton;

/// <summary>An answer's figures come from a lookup, the question, or a sum of what the answer shows.</summary>
public class ProtonFigureCheckTests
{
    private const string Given =
        """{"invoices":[{"number":"INV-031","balance":6560.00,"days_overdue":63},{"number":"INV-039","balance":64351.16,"days_overdue":31}],"hours":2937.5,"margin_pct":59.83,"received":113366.21}""";

    private static ProtonFigures Of(string answer) => ProtonFigureCheck.Of(answer, [Given]);

    [Theory]
    [InlineData("INV-031 has $6.6k left, 63 days late.", 2)]
    [InlineData("The margin is 59.8%, on $113k received.", 2)]
    [InlineData("It needs about 2,940 hours in all.", 1)]
    [InlineData("The balance is 6,560.00 USD.", 1)]
    [InlineData("They owe $70.9k across two invoices: $6.6k, 63 days late, and $64.4k.", 4)]
    [InlineData("One is $57.8k more than the other: $64.4k against $6.6k.", 3)]
    public void A_figure_that_was_given_or_adds_up_is_traced(string answer, int figures)
        => Of(answer).ShouldBe(new ProtonFigures(figures, 0));

    [Theory]
    [InlineData("INV-031 has $7.9k left.")]
    [InlineData("The margin is 57.2%.")]
    [InlineData("It needs about 2,980 hours in all.")]
    [InlineData("They received $131k.")]
    public void A_figure_nothing_holds_is_counted(string answer) => Of(answer).ShouldBe(new ProtonFigures(1, 1));

    [Fact]
    public void Dates_codes_years_times_and_small_counts_are_not_figures()
        => Of("On 23 October 2026 at 14:30, invoice INV-777 and 9 others were due; 28–31 Dec and 2027-03-31 come next, then October 2027.")
            .ShouldBe(new ProtonFigures(0, 0));

    [Fact]
    public void What_the_user_said_counts_as_given()
        => ProtonFigureCheck.Of("A $45k budget leaves 1,500 hours.", ["Could we do 1,500 hours for 45k?"]).ShouldBe(new ProtonFigures(2, 0));
}
