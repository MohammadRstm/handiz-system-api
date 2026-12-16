using ID_Indetails.api.Business.Finance.Intelligence;
using Shouldly;
using static ID_Indetails.api.Business.Finance.Intelligence.CashForecastRules;

namespace ID_Indetails.UnitTests.Business;

public class CashForecastRulesTests
{
    private static readonly DateOnly Today = new(2026, 12, 15);

    private const decimal Overhead = 600m;

    private static readonly Settings Rules = new(ReceiptsMonths: 3, CostMonths: 3, CautiousIncome: 0.7m, WorseIncome: 0.4m, CautiousOverdueDays: 90);

    // three full months and December so far
    private static readonly PastMonth[] Months =
    [
        new(new DateOnly(2026, 9, 1), 10_000m, 4_000m, 2_000m, 500m, 100m),
        new(new DateOnly(2026, 10, 1), 12_000m, 4_000m, 2_600m, 500m, 100m),
        new(new DateOnly(2026, 11, 1), 14_000m, 4_000m, 1_400m, 600m, 100m),
        new(new DateOnly(2026, 12, 1), 5_000m, 2_000m, 1_000m, 600m, 50m),
    ];

    private static readonly OpenInvoice[] Open =
    [
        new(new DateOnly(2026, 8, 1), 3_000m),   // 136 days overdue
        new(new DateOnly(2026, 12, 1), 1_000m),  // 14 days overdue
        new(new DateOnly(2027, 1, 20), 2_000m),  // falls due in January
        new(new DateOnly(2027, 6, 1), 500m),     // after the forecast
        new(null, 700m),
    ];

    [Fact]
    public void The_pace_is_the_full_months_average_and_overhead_is_the_one_in_force()
    {
        var pace = Of(Months, Open, Today, 2, salaries: true, Overhead, Rules).Pace;

        pace.Received.ShouldBe(12_000m);
        pace.Payroll.ShouldBe(4_000m);
        pace.ProjectCosts.ShouldBe(2_000m);
        pace.Overhead.ShouldBe(600m);
        pace.Advertising.ShouldBe(100m);
        pace.Out(salaries: true).ShouldBe(6_700m);
        pace.Out(salaries: false).ShouldBe(2_700m);
    }

    [Fact]
    public void A_new_overhead_line_counts_in_the_months_ahead_though_no_past_month_had_it()
    {
        var result = Of(Months, Open, Today, 1, salaries: true, 900m, Rules);

        result.Pace.Overhead.ShouldBe(900m);
        result.Ahead.Single().Overhead.ShouldBe(900m);
        result.Ahead.Single().Expected.Out.ShouldBe(7_000m);
    }

    [Fact]
    public void This_month_lands_at_what_happened_plus_the_rest_of_it_at_each_cases_pace()
    {
        var month = Of(Months, Open, Today, 2, salaries: true, Overhead, Rules).ThisMonth;

        month.ShareLeft.ShouldBe(0.5161m);
        month.ReceivedToDate.ShouldBe(5_000m);
        month.OutToDate.ShouldBe(3_650m);
        month.Expected.ShouldBe(new Figures(11_193.20m, 7_107.87m, 4_085.33m, 2_735.33m));
        month.Cautious.In.ShouldBe(9_335.24m);
        month.Cautious.Cumulative.ShouldBe(877.37m);
        month.Worse.In.ShouldBe(7_477.28m);
        month.Worse.Cumulative.ShouldBe(-980.59m);
    }

    [Fact]
    public void Each_month_ahead_scales_money_in_by_its_case_while_costs_go_on_and_the_total_runs_from_today()
    {
        var ahead = Of(Months, Open, Today, 2, salaries: true, Overhead, Rules).Ahead;

        ahead.Select(m => m.Month).ShouldBe([new DateOnly(2027, 1, 1), new DateOnly(2027, 2, 1)]);
        var january = ahead[0];
        january.Expected.ShouldBe(new Figures(12_000m, 6_700m, 5_300m, 8_035.33m));
        january.Cautious.ShouldBe(new Figures(8_400m, 6_700m, 1_700m, 2_577.37m));
        january.Worse.ShouldBe(new Figures(4_800m, 6_700m, -1_900m, -2_880.59m));
        ahead[1].Worse.Cumulative.ShouldBe(-4_780.59m);
        // what falls due is shown beside the money in, never added to it
        january.InvoicedDue.ShouldBe(2_000m);
        ahead[1].InvoicedDue.ShouldBe(0m);
    }

    [Fact]
    public void What_clients_owe_is_split_by_age_and_each_case_takes_its_share_as_at_risk()
    {
        var owed = Of(Months, Open, Today, 2, salaries: true, Overhead, Rules).Owed;

        owed.Overdue.ShouldBe(4_000m);
        owed.OverdueLong.ShouldBe(3_000m);
        owed.DueAhead.ShouldBe(2_000m);
        owed.DueLater.ShouldBe(1_200m);
        owed.AtRiskCautious.ShouldBe(3_000m);
        owed.AtRiskWorse.ShouldBe(4_000m);
    }

    [Fact]
    public void Without_salaries_no_pay_is_in_any_figure()
    {
        var result = Of(Months, Open, Today, 1, salaries: false, Overhead, Rules);

        result.SalariesIncluded.ShouldBeFalse();
        result.Pace.Payroll.ShouldBe(0m);
        result.ThisMonth.OutToDate.ShouldBe(1_650m);
        result.Ahead.Single().Payroll.ShouldBe(0m);
        result.Ahead.Single().Expected.Out.ShouldBe(2_700m);
    }

    [Fact]
    public void A_company_with_no_full_month_yet_forecasts_nothing_but_what_happened()
    {
        var result = Of([Months[^1]], [], Today, 1, salaries: true, 0m, Rules);

        result.Pace.ReceiptsMonths.ShouldBe(0);
        result.Pace.Received.ShouldBe(0m);
        result.ThisMonth.Expected.In.ShouldBe(5_000m);
        result.Ahead.Single().Expected.Net.ShouldBe(0m);
    }
}
