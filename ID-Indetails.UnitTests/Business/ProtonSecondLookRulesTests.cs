using ID_Indetails.api.Business.Proton;
using Shouldly;

namespace ID_Indetails.UnitTests.Business;

public class ProtonSecondLookRulesTests
{
    private const string Answer =
        "Atlas is your biggest client at 462,000, and Al Shafa has paid 209,000, the most paid of the five. Together the other four projects took 183 h. " +
        "Atlas still owes 96,000, which is 22 days late, so it is the one to call first this week.";

    private static readonly string[] Given = ["""{"agreed":462000,"received":300000,"overdue":96000,"days":22}""", """{"received":209000,"hours":[90,66.5,65.5,61]}"""];

    private static string Edits(params (string Find, string Replace)[] edits)
        => System.Text.Json.JsonSerializer.Serialize(new { edits = edits.Select(e => new { find = e.Find, replace = e.Replace }) });

    [Fact]
    public void Only_an_answer_with_figures_that_says_more_than_a_line_is_worth_a_look()
    {
        ProtonSecondLookRules.IsWorthALook(Answer).ShouldBeTrue();
        ProtonSecondLookRules.IsWorthALook("Atlas owes 96,000.").ShouldBeFalse();
        ProtonSecondLookRules.IsWorthALook(new string('a', 400)).ShouldBeFalse();
    }

    [Fact]
    public void Doubts_are_read_with_or_without_a_fence_and_one_that_changes_nothing_is_none()
    {
        const string reply = """
            ```json
            {"wrong":[{"says":"the most paid of the five","right":"the second most paid","shown_by":"Atlas received 300,000"},
                      {"says":"22 days late","right":" 22 days late "},{"says":"","right":"x"},null]}
            ```
            """;

        ProtonSecondLookRules.DoubtsIn(reply).ShouldBe([new ProtonDoubt("the most paid of the five", "the second most paid", "Atlas received 300,000")]);
    }

    [Theory]
    [InlineData("""{"wrong":[]}""")]
    [InlineData("""{"wrong":null}""")]
    [InlineData("""{"wrong":[{"says":""")]
    [InlineData("""{"wrong":"everything"}""")]
    [InlineData("Everything checks out.")]
    [InlineData("")]
    public void A_reply_that_says_nothing_or_cant_be_read_doubts_nothing(string reply)
        => ProtonSecondLookRules.DoubtsIn(reply).ShouldBeEmpty();

    [Fact]
    public void A_correction_replaces_the_words_where_they_stand_and_nothing_else()
    {
        var (answer, made) = ProtonSecondLookRules.Correct(Answer, Edits(("the most paid of the five", "the second most paid of the five"), ("took 183 h", "took 283 h")), Given);

        answer.ShouldBe(Answer.Replace("the most paid of the five", "the second most paid of the five").Replace("took 183 h", "took 283 h"));
        made.Count.ShouldBe(2);
    }

    /// <summary>A model that corrects can make a figure up as well as one that answers.</summary>
    [Fact]
    public void A_correction_that_brings_in_a_figure_no_lookup_holds_isnt_made()
    {
        var (answer, made) = ProtonSecondLookRules.Correct(Answer, Edits(("462,000", "517,400"), ("the most paid of the five", "the second most paid")), Given);

        answer.ShouldBe(Answer.Replace("the most paid of the five", "the second most paid"));
        made.ShouldHaveSingleItem().Replace.ShouldBe("the second most paid");
    }

    [Fact]
    public void Words_that_arent_there_once_leave_the_answer_as_it_was()
        => ProtonSecondLookRules.Correct(Answer, Edits(("Atlas", "Ripple"), ("the least paid", "the most paid")), Given).ShouldSatisfyAllConditions(
            r => r.Answer.ShouldBe(Answer), r => r.Made.ShouldBeEmpty());

    [Fact]
    public void It_corrects_words_and_never_writes_another_answer()
    {
        ProtonSecondLookRules.Correct(Answer, Edits((Answer, "All is well.")), Given).Answer.ShouldBe(Answer);
        ProtonSecondLookRules.Correct(Answer, Edits(("Atlas is your biggest client", new string('a', 700))), Given).Answer.ShouldBe(Answer);
        // so many at once is a different answer, not a check of this one
        ProtonSecondLookRules.Correct(Answer, Edits([.. Answer.Split(' ').Distinct().Take(7).Select(w => (w, "x"))]), Given).Answer.ShouldBe(Answer);
    }
}
