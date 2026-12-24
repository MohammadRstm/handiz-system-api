using ID_Indetails.api.Business.Proton;
using Shouldly;

namespace ID_Indetails.UnitTests.Proton;

/// <summary>What the app says itself when the model never wrote the answer: only what is known, and never as a finding.</summary>
public class ProtonPartialAnswerTests
{
    [Fact]
    public void It_names_what_was_read_says_there_is_no_conclusion_and_offers_to_carry_on()
    {
        var answer = ProtonPartialAnswer.Write(null, ["Projects", "Work entries", "Projects"], [], changed: false);

        answer.ShouldContain("I don't have a conclusion to give you yet");
        answer.ShouldContain("What I read: Projects, Work entries.");
        answer.ShouldContain("Ask me to carry on");
        answer.ShouldNotContain("noted on the way");
    }

    [Fact]
    public void Notes_with_figures_are_passed_on_as_unchecked_and_narration_is_left_out()
    {
        var answer = ProtonPartialAnswer.Write(null, ["Invoices"],
            ["Let me check the invoices next.", "Three invoices of 109,490 USD went out in October.\nNone since."], changed: false);

        answer.ShouldContain("not checked yet:\n- Three invoices of 109,490 USD went out in October. None since.");
        answer.ShouldNotContain("Let me check");
    }

    [Fact]
    public void Long_lists_and_notes_are_cut()
    {
        var answer = ProtonPartialAnswer.Write(null, Enumerable.Range(1, 11).Select(i => $"Tool {i}"),
            Enumerable.Range(1, 5).Select(i => $"Note {i} " + new string('x', 500)), changed: false);

        answer.ShouldContain("Tool 8 and 3 more.");
        answer.ShouldNotContain("Note 2 ");
        answer.ShouldContain("Note 3 ");
        answer.Length.ShouldBeLessThan(1_700);
    }

    [Fact]
    public void An_answer_cut_off_is_kept_and_said_to_be_unfinished()
        => ProtonPartialAnswer.Write("Design made less because ", ["Invoices"], ["Note 1"], changed: false)
            .ShouldBe("Design made less because…\n\nI was cut off here, so this answer isn't finished. Ask me to carry on and I'll pick it up from what I've already read.");

    [Fact]
    public void Changes_are_never_said_to_have_failed()
    {
        var answer = ProtonPartialAnswer.Write(null, ["Projects"], [], changed: true);

        answer.ShouldContain("is shown with it");
        answer.ShouldNotContain("couldn't do");
    }

    [Fact]
    public void With_nothing_read_there_is_nothing_to_tell()
        => ProtonPartialAnswer.Write(null, [], ["Note 1"], changed: false).ShouldBe(ProtonPartialAnswer.Nothing);
}
