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
    public void A_row_listed_by_its_day_is_told_by_what_it_is_about()
    {
        var payments = new ProtonDataset(
            "Payments",
            [ProtonDatasets.Label("received", "Received", ProtonColumnKind.Date), ProtonDatasets.Figure("amount_usd", "Amount (USD)", ProtonUnit.Usd)],
            Enumerable.Range(1, 4).Select(i => ProtonDatasets.Row(
                new ProtonRef(ProtonRefType.Project, i, $"Site {i}"), ProtonCell.Of(new DateOnly(2026, 12, i)), ProtonCell.Of(i * 100m))).ToList());

        ProtonExtremes.Of(payments).ShouldBe(
        [
            "amount_usd: most 4 Dec 2026 (Site 4) 400 USD, then 3 Dec 2026 (Site 3) 300 USD, then 2 Dec 2026 (Site 2) 200 USD; least 1 Dec 2026 (Site 1) 100 USD",
            "received: earliest 1 Dec 2026 Site 1; latest 4 Dec 2026 Site 4",
        ]);
    }

    /// <summary>Some rows of a list may be about no record: a company expense beside a project's.</summary>
    [Fact]
    public void A_row_about_no_record_is_told_by_its_day_alone()
    {
        var expenses = new ProtonDataset(
            "Expenses",
            [ProtonDatasets.Label("day", "Day", ProtonColumnKind.Date), ProtonDatasets.Figure("amount_usd", "Amount", ProtonUnit.Usd)],
            Enumerable.Range(1, 4).Select(i => ProtonDatasets.Row(
                i == 1 ? new ProtonRef(ProtonRefType.Project, i, $"Site {i}") : null, ProtonCell.Of(new DateOnly(2026, 12, i)), ProtonCell.Of(i * 100m))).ToList());

        ProtonExtremes.Of(expenses).ShouldBe(
        [
            "amount_usd: most 4 Dec 2026 400 USD, then 3 Dec 2026 300 USD, then 2 Dec 2026 200 USD; least 1 Dec 2026 (Site 1) 100 USD",
            "day: earliest 1 Dec 2026 Site 1; latest 4 Dec 2026",
        ]);
    }

    [Fact]
    public void Dates_have_an_earliest_and_a_latest()
    {
        var invoices = new ProtonDataset(
            "Invoices",
            [ProtonDatasets.Label("invoice", "Invoice"), ProtonDatasets.Label("due", "Due", ProtonColumnKind.Date), ProtonDatasets.Figure("days_overdue", "Days overdue", ProtonUnit.Days)],
            new[] { 5, 9, 9, 7 }.Select((day, i) => ProtonDatasets.Row(
                new ProtonRef(ProtonRefType.Project, i, $"Site {i}"), ProtonCell.Of($"INV-{i}"), ProtonCell.Of(new DateOnly(2026, 12, day)), ProtonCell.Of(20m - day))).ToList());

        ProtonExtremes.Of(invoices).ShouldBe(
        [
            "days_overdue: most INV-0 (Site 0) 15 days, then INV-3 (Site 3) 13 days; least 11 days, shared by 2",
            "due: earliest 5 Dec 2026 INV-0 (Site 0); latest 9 Dec 2026 shared by 2",
        ]);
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
