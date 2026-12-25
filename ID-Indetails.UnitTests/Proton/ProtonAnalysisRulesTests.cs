using ID_Indetails.api.Business.Proton;
using ID_Indetails.api.Configuration.Options;
using Microsoft.Extensions.Configuration;
using Shouldly;

namespace ID_Indetails.UnitTests.Proton;

public class ProtonAnalysisRulesTests
{
    [Theory]
    [InlineData(false, 0, null)]
    [InlineData(false, 3, null)]
    [InlineData(false, 4, ProtonAnalysisReason.Lookups)]
    [InlineData(true, 0, null)]
    [InlineData(true, 1, ProtonAnalysisReason.AnalysisTool)]
    [InlineData(true, 9, ProtonAnalysisReason.AnalysisTool)]
    public void A_question_is_analysis_by_what_it_used_or_how_much_it_put_together(bool analysed, int found, ProtonAnalysisReason? reason)
        => ProtonAnalysisRules.ReasonFor(analysed, found, afterLookups: 4).ShouldBe(reason);

    [Theory]
    [InlineData(0, 5, true)]
    [InlineData(4.9, 5, true)]
    [InlineData(5, 5, false)]
    [InlineData(0, 0, false)]
    public void Only_a_question_soon_after_an_analysis_starts_with_its_model(double minutesLater, int minutes, bool follows)
    {
        var at = new DateTime(2026, 12, 25, 9, 0, 0, DateTimeKind.Utc);
        ProtonAnalysisRules.FollowsOn(at, at.AddMinutes(minutesLater), minutes).ShouldBe(follows);
        ProtonAnalysisRules.FollowsOn(null, at, minutes).ShouldBeFalse();
    }

    [Theory]
    [InlineData(50, 39.99, true)]
    [InlineData(50, 40, false)]
    [InlineData(50, 60, false)]
    [InlineData(0, 0, false)]
    public void The_last_part_of_the_budget_is_kept_for_the_everyday_model(decimal limit, decimal used, bool may)
        => ProtonAnalysisRules.MaySpend(new ProtonAllowance(limit, used), maxBudgetUsedPct: 80).ShouldBe(may);

    [Fact]
    public void A_setting_changed_on_its_own_leaves_the_analysis_models_other_prices_alone()
    {
        var options = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Proton:Analysis:Prices:OutputPerMillion"] = "12", ["Proton:Analysis:Effort"] = "high" })
            .Build().GetSection(ProtonOptions.SectionName).Get<ProtonOptions>()!;

        var prices = options.Analysis.Prices;
        (prices.InputPerMillion, prices.OutputPerMillion, prices.CacheReadPerMillion, prices.CacheWritePerMillion).ShouldBe((2m, 12m, 0.10m, 2.50m));
        // one rate card for any length, unlike the everyday model
        prices.LongPromptAboveTokens.ShouldBe(0);
        options.Analysis.Effort.ShouldBe("high");
        options.Prices.InputPerMillion.ShouldBe(0.10m);
    }
}
