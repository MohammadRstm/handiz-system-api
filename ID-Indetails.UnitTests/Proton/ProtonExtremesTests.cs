using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Proton.Ui;
using Shouldly;

namespace ID_Indetails.UnitTests.Proton;

/// <summary>The most and the least of each figure in a list, worked out by the app: what "biggest" and "lowest" may rest on.</summary>
public class ProtonExtremesTests
{
    private static ProtonDataset Costs(params (string Name, decimal? Cost)[] rows) => new(
        "Cost by project",
        [ProtonDatasets.Label("project", "Project"), ProtonDatasets.Figure("cost", "Cost", ProtonUnit.Usd)],
        rows.Select(r => ProtonDatasets.Row(null, ProtonCell.Of(r.Name), ProtonCell.Of(r.Cost))).ToList());

    [Fact]
    public void The_most_and_the_least_of_a_figure_are_named_with_their_values()
        => ProtonExtremes.Of(Costs(("Alpha", 10m), ("Beta", 4_200.5m), ("Gamma", 900m), ("Delta", 40m), ("No figure", null)))
            .ShouldBe(["cost: most Beta 4,200.5 USD, then Gamma 900 USD, then Delta 40 USD; least Alpha 10 USD"]);

    [Fact]
    public void What_several_share_is_not_given_to_one()
        => ProtonExtremes.Of(Costs(("Alpha", 0m), ("Beta", 0m), ("Gamma", 900m), ("Delta", 0m)))
            .ShouldBe(["cost: most Gamma 900 USD; least 0 USD, shared by 3"]);

    [Fact]
    public void Nothing_is_ranked_among_a_few_or_when_all_are_the_same()
    {
        ProtonExtremes.Of(Costs(("Alpha", 1m), ("Beta", 2m), ("Gamma", 3m))).ShouldBeNull();
        ProtonExtremes.Of(Costs(("Alpha", 1m), ("Beta", 1m), ("Gamma", 1m), ("Delta", 1m))).ShouldBeNull();
        ProtonExtremes.Of(Costs(("Alpha", 1m), ("Beta", 2m), ("Gamma", 3m), ("Delta", 4m)) with { Compared = true }).ShouldBeNull();
    }

    [Fact]
    public void A_list_that_was_cut_says_the_ranking_is_only_of_what_is_there()
        => ProtonExtremes.Of(Costs(("Alpha", 1m), ("Beta", 2m), ("Gamma", 3m), ("Delta", 4m)) with { TotalRows = 30 })!
            [0].ShouldBe("Only among the 4 rows given here, not all 30");

    [Fact]
    public void A_month_that_is_not_over_is_never_the_lowest()
    {
        var months = new ProtonDataset(
            "Revenue by month",
            [ProtonDatasets.Label("month", "Month", ProtonColumnKind.Month), ProtonDatasets.Figure("revenue", "Revenue", ProtonUnit.Usd)],
            Enumerable.Range(0, 5).Select(i => new ProtonDataRow(
                [ProtonCell.Of(new DateOnly(2026, 8, 1).AddMonths(i)), ProtonCell.Of(i == 4 ? 1m : 100m + i)], Partial: i == 4)).ToList());

        ProtonExtremes.Of(months).ShouldBe(
        [
            "Left out, not over yet: Dec 2026",
            "revenue: most Nov 2026 103 USD, then Oct 2026 102 USD, then Sep 2026 101 USD; least Aug 2026 100 USD",
        ]);
    }
}
