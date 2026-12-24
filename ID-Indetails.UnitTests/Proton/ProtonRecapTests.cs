using ID_Indetails.api.Proton.Conversation;
using ID_Indetails.api.Proton.Tools;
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
