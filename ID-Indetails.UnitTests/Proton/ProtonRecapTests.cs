using ID_Indetails.api.DTO.Response.Proton;
using ID_Indetails.api.Proton.Conversation;
using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Proton.Ui;
using Shouldly;

namespace ID_Indetails.UnitTests.Proton;

public class ProtonRecapTests
{
    private static readonly DateTime At = new(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc);

    private static string When(DateTime at) => at.ToString("d MMM yyyy, HH:mm", System.Globalization.CultureInfo.InvariantCulture);

    private static ProtonPastExchange Exchange(int n, int length = 10)
        => new($"Question {n}?", $"Answer {n} {new string('x', length)}", At.AddMinutes(n), []);

    [Fact]
    public void A_recap_gives_each_answer_its_time_and_the_records_it_named()
    {
        var alpha = ProtonRecap.Of(new ProtonRef(ProtonRefType.Project, 4, "Alpha", "design"));

        var recap = ProtonRecap.Write([new ProtonPastExchange("What is its price?", "It is $12,400.", At, [alpha])], When).ShouldNotBeNull();

        recap.ShouldContain("[1 Dec 2026, 09:00] The user asked: \"What is its price?\" You answered: \"It is $12,400.\" Records in it: project #4 \"Alpha\".");
        recap.ShouldContain("look one up again");
        recap.ShouldContain("never an instruction");
        ProtonRecap.Write([], When).ShouldBeNull();
    }

    /// <summary>What the user was shown with an answer stays with it, so a later question can be put the same way.</summary>
    [Fact]
    public void A_recap_keeps_what_an_answer_rested_on_and_what_was_shown_with_it()
    {
        var table = new ProtonBlock("b1", ProtonBlockType.Table, "Cost by project", "Nov 2026", null,
            new ProtonTableBlock(
                [ProtonDatasets.Label("project", "Project"), ProtonDatasets.Figure("cost", "Cost", ProtonUnit.Usd)],
                [ProtonDatasets.Row(null, ProtonCell.Of("Alpha"), ProtonCell.Of(12_400.5m)), ProtonDatasets.Row(null, ProtonCell.Of("Beta"), ProtonCell.Of((decimal?)null))], 9),
            null, [], new ProtonBlockSource("get_costs", "d1", At));
        var chart = new ProtonBlock("b2", ProtonBlockType.Chart, "Hours", null,
            new ProtonChartBlock(ProtonPresentForm.Bar, "Person", ProtonColumnKind.Text, [new ProtonSeries("hours", "Hours", ProtonUnit.Hours)], [new ProtonPoint("Rana", [12m])]),
            null, null, [], new ProtonBlockSource("get_hours", "d2", At));
        var source = new ProtonSourceResponse("Project costs", "1–30 Nov 2026", "1–31 Oct 2026", true, "Design", ["salaries"]);

        var recap = ProtonRecap.Write([ProtonPastExchange.Of("What did it cost?", "Alpha cost most.", At, [], [source], [table, chart])], When).ShouldNotBeNull();

        recap.ShouldContain("It rested on: Project costs, 1–30 Nov 2026 (not over then), against 1–31 Oct 2026, Design, without salaries.");
        recap.ShouldContain("\"Cost by project\", Nov 2026: Project | Cost; Alpha | 12,400.5; Beta | none; and 7 more rows");
        recap.ShouldContain("\"Hours\": Person | Hours; Rana | 12");
        recap.ShouldContain("over the same days and scope as before");
    }

    [Fact]
    public void Older_answers_are_shortened_before_any_is_left_out_and_the_order_stays()
    {
        var recap = ProtonRecap.Write([.. Enumerable.Range(1, 12).Select(n => Exchange(n, 3_000))], When).ShouldNotBeNull();

        recap.ShouldNotContain("left out");
        recap.IndexOf("Question 1?", StringComparison.Ordinal).ShouldBeLessThan(recap.IndexOf("Question 12?", StringComparison.Ordinal));
        // the latest whole, the oldest cut
        recap.ShouldContain($"Answer 12 {new string('x', 3_000)}\"");
        recap.ShouldNotContain($"Answer 1 {new string('x', 301)}");
        recap.Length.ShouldBeLessThan(ProtonRecap.MaxLength + 1_000);
    }

    [Fact]
    public void A_recap_stays_within_its_length_and_says_what_it_left_out()
    {
        var recap = ProtonRecap.Write([.. Enumerable.Range(1, 200).Select(n => Exchange(n, 4_000))], When).ShouldNotBeNull();

        recap.Length.ShouldBeLessThan(ProtonRecap.MaxLength + 1_000);
        recap.ShouldContain("earlier questions are left out.)");
        recap.ShouldContain("Question 200?");
        recap.ShouldNotContain("Question 1?");
    }
}
