using ID_Indetails.api.Business.Proton;
using Shouldly;

namespace ID_Indetails.UnitTests.Proton;

public class ProtonContextRulesTests
{
    [Theory]
    [InlineData(20_000, false)]
    [InlineData(20_001, true)]
    public void A_chat_is_long_past_its_limit(int tokens, bool isLong) => ProtonContextRules.IsLong(tokens, 20_000).ShouldBe(isLong);

    [Fact]
    public void A_chat_starts_afresh_only_when_no_summary_can_shorten_it()
    {
        // a summary is due from the limit on, and has until three times that to come
        ProtonContextRules.MustStartAfresh(60_000, 20_000, summaries: true).ShouldBeFalse();
        ProtonContextRules.MustStartAfresh(60_001, 20_000, summaries: true).ShouldBeTrue();
        ProtonContextRules.MustStartAfresh(20_000, 20_000, summaries: false).ShouldBeFalse();
        ProtonContextRules.MustStartAfresh(20_001, 20_000, summaries: false).ShouldBeTrue();
        // no overflow at the largest limit a setting allows
        ProtonContextRules.MustStartAfresh(1_000_000, 900_000_000, summaries: true).ShouldBeFalse();
    }

    [Theory]
    // 30,000 tokens over 100 units, a quarter of 20,000 may stay: 5,000 tokens, 16 units
    [InlineData(new[] { 60, 25, 10, 5 }, 2)]
    [InlineData(new[] { 80, 20 }, 0)]
    [InlineData(new[] { 90, 10 }, 1)]
    // never all of them: there would be nothing to summarise
    [InlineData(new[] { 100 }, 0)]
    [InlineData(new[] { 0, 0, 0 }, 2)]
    public void The_latest_questions_stay_while_they_are_small(int[] lengths, int kept)
        => ProtonContextRules.QuestionsToKeep(30_000, lengths, 20_000).ShouldBe(kept);
}
