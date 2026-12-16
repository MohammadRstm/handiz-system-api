using ID_Indetails.api.Business.Proton;
using Shouldly;

namespace ID_Indetails.UnitTests.Proton;

/// <summary>The user sees only the answer's text: a line that points at an answer "above" is dropped when nothing is above it.</summary>
public class ProtonAnswerRulesTests
{
    private const string Real = "Villa Mounir's cost was 1,500 USD in the last 7 days. The data doesn't show why.";

    [Fact]
    public void The_answer_before_the_buttons_keeps_its_closing_line()
        => ProtonAnswerRules.Join("Library fit-out is 12 days late.", "Want me to open it?")
            .ShouldBe("Library fit-out is 12 days late.\n\nWant me to open it?");

    [Theory]
    [InlineData("The summary is above. I can also pull the money received.")]
    [InlineData("I've written the answer above.")]
    public void A_pointer_written_before_the_real_answer_is_dropped(string pointer)
        => ProtonAnswerRules.Join(pointer, Real).ShouldBe(Real);

    [Theory]
    [InlineData("I've written the answer above. ")]
    [InlineData("The full answer is above.\n\n")]
    public void An_answer_never_opens_by_pointing_above(string pointer)
        => ProtonAnswerRules.Join("", pointer + Real).ShouldBe(Real);

    [Fact]
    public void A_reply_that_is_only_the_pointer_is_left_as_it_is()
        => ProtonAnswerRules.Join("", "The summary is above.").ShouldBe("The summary is above.");

    [Fact]
    public void An_answer_written_again_after_the_buttons_is_shown_once()
    {
        const string first = "I can't help with that one, Rana. I don't have access to salaries or pay, for anyone. The Salaries page in "
            + "ID InDetails has them for people who are allowed to see it. Want me to open it for you?";
        const string again = "I can't look up Anna Khoury's salary, Rana. I have no access to salaries or pay for anyone. The Salaries page "
            + "in ID InDetails shows them to people who are allowed to see it. I can open that page for you, or open Anna's profile.";
        ProtonAnswerRules.Join(first, again).ShouldBe(first);
    }

    [Fact]
    public void A_closing_text_that_says_something_new_is_kept()
    {
        const string first = "Villa Mounir logged 30.0 h in the last 7 days, up from 4.0 h the week before.";
        const string more = "The chart shows the rise started on 10 Dec 2026, when both Anna Khoury and Ben Saad began logging on it, and "
            + "most of the new time sits in the mornings. Nothing in the records says what changed in the brief.";
        ProtonAnswerRules.Join(first, more).ShouldBe($"{first}\n\n{more}");
    }

    [Theory]
    [InlineData("The floor above the garage is 40 m2 larger than the plan allows, so the permit needs a variance.")]
    [InlineData("Cost is above 85% of the agreed revenue on Showroom Hamra.")]
    public void An_answer_that_only_uses_the_word_is_kept(string answer)
    {
        ProtonAnswerRules.Join("", answer).ShouldBe(answer);
        ProtonAnswerRules.Join(answer, "Want me to open it?").ShouldBe($"{answer}\n\nWant me to open it?");
    }
}
