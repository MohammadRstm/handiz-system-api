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

    /// <summary>Null stands for something other than text: a search, a lookup, its reasoning.</summary>
    [Theory]
    [InlineData(new[] { "Cement is ", "95 USD a ton", ", up 4%." }, "Cement is 95 USD a ton, up 4%.")]
    [InlineData(new[] { "I'll look.", null, "It is 95 USD." }, "I'll look.\n\nIt is 95 USD.")]
    [InlineData(new[] { null, "Costs:\n", "- cement\n", "- steel" }, "Costs:\n- cement\n- steel")]
    [InlineData(new[] { "First. ", null, " ", null, " Second." }, "First.\n\nSecond.")]
    [InlineData(new string?[] { null, null }, "")]
    public void Texts_side_by_side_are_one_and_what_was_done_between_them_starts_a_paragraph(string?[] blocks, string written)
        => ProtonAnswerRules.Written(blocks).ShouldBe(written);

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

    /// <summary>
    /// Regression (25 December 2026): the model wrote its whole answer beside a look at the user's follow-ups, then ended
    /// with "I'll keep my answer above as the summary", and that line was all the user got.
    /// </summary>
    [Fact]
    public void An_answer_written_beside_a_last_lookup_is_kept_when_only_a_closing_line_follows()
    {
        var draft = string.Join(" ", Enumerable.Repeat(Real, 6));
        const string pointer = "I've looked at the hours and I'll keep my answer above as the summary.";

        ProtonAnswerRules.Drafted(draft, pointer).ShouldBe(draft);
        ProtonAnswerRules.Join(draft, pointer).ShouldBe(draft);
        ProtonAnswerRules.Drafted(Real, pointer).ShouldBe(Real);
        ProtonAnswerRules.Drafted(draft, "Want me to open it?").ShouldBe(draft);
    }

    [Fact]
    public void An_answer_that_follows_a_lookup_replaces_what_was_written_on_the_way()
    {
        var onTheWay = string.Join(" ", Enumerable.Repeat("I'll check its hours next.", 20));

        ProtonAnswerRules.Drafted(onTheWay, string.Join(" ", Enumerable.Repeat(Real, 3))).ShouldBe("");
        ProtonAnswerRules.Drafted("I'll look at its hours and its budget next.", "It is 70% done.").ShouldBe("");
        ProtonAnswerRules.Drafted(onTheWay, "").ShouldBe("");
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
