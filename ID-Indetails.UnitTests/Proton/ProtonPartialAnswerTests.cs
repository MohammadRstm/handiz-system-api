using ID_Indetails.api.Business.Proton;
using Shouldly;

namespace ID_Indetails.UnitTests.Proton;

/// <summary>What the app says itself when the model never wrote the answer: only what is known, and never as a finding.</summary>
public class ProtonPartialAnswerTests
{
    [Fact]
    public void It_names_what_was_read_says_there_is_no_conclusion_and_offers_to_carry_on()
    {
        var answer = ProtonPartialAnswer.Write(null, ["Projects", "Work entries", "Projects"], [], became: []);

        answer.ShouldContain("I don't have a conclusion to give you yet");
        answer.ShouldContain("What I read: Projects, Work entries.");
        answer.ShouldContain("Ask me to carry on");
        answer.ShouldNotContain("noted on the way");
    }

    [Fact]
    public void Notes_with_figures_are_passed_on_as_unchecked_and_narration_is_left_out()
    {
        var answer = ProtonPartialAnswer.Write(null, ["Invoices"],
            ["Let me check the invoices next.", "Three invoices of 109,490 USD went out in October.\nNone since."], became: []);

        answer.ShouldContain("not checked yet:\n- Three invoices of 109,490 USD went out in October. None since.");
        answer.ShouldNotContain("Let me check");
    }

    [Fact]
    public void Long_lists_and_notes_are_cut()
    {
        var answer = ProtonPartialAnswer.Write(null, Enumerable.Range(1, 11).Select(i => $"Tool {i}"),
            Enumerable.Range(1, 5).Select(i => $"Note {i} " + new string('x', 500)), became: []);

        answer.ShouldContain("Tool 8 and 3 more.");
        answer.ShouldNotContain("Note 2 ");
        answer.ShouldContain("Note 3 ");
        answer.Length.ShouldBeLessThan(1_700);
    }

    [Fact]
    public void An_answer_cut_off_is_kept_and_said_to_be_unfinished()
        => ProtonPartialAnswer.Write("Design made less because ", ["Invoices"], ["Note 1"], became: [])
            .ShouldBe("Design made less because…\n\nI was cut off here, so this answer isn't finished. Ask me to carry on and I'll pick it up from what I've already read.");

    [Fact]
    public void What_became_of_each_change_comes_first_a_line_each()
    {
        var answer = ProtonPartialAnswer.Write(null, ["Projects"], ["Note 1"], became: ["Done: Added the\nrequirement.", "Waiting for your yes: \"Send it\"."]);

        answer.ShouldBe("I couldn't finish writing this answer. What became of each change:\n- Done: Added the requirement.\n- Waiting for your yes: \"Send it\"."
            + "\n\nI had also read: Projects. Ask me to carry on with the rest.");
        ProtonPartialAnswer.Write(null, [], [], became: ["Done: Added it."]).ShouldEndWith("- Done: Added it.");
    }

    [Fact]
    public void An_answer_cut_off_after_a_change_still_tells_what_became_of_it()
        => ProtonPartialAnswer.Write("I've started with ", [], [], became: ["Done: Added it."]).ShouldBe(
            "I've started with…\n\nI was cut off here, so this answer isn't finished. What became of each change:\n- Done: Added it.\n\n"
            + "Ask me to carry on and I'll pick it up from what I've already read.");

    [Fact]
    public void With_nothing_read_there_is_nothing_to_tell()
        => ProtonPartialAnswer.Write(null, [], ["Note 1"], became: []).ShouldBe(ProtonPartialAnswer.Nothing);
}
