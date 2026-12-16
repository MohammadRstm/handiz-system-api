using ID_Indetails.api.Enums;

namespace ID_Indetails.api.Business.Finance.Intelligence;

/// <summary>
/// The company's cash over the months ahead, worked out from what it received and spent lately and what clients owe:
/// money in at the recent pace, money out at the recent pace with the overhead in force, in three cases. Nothing here
/// guesses the future: each case is the recent pace scaled by the owner's settings, so whoever reads it (Proton
/// included) only picks the case the outlook supports and never makes up a figure.
/// </summary>
public static class CashForecastRules
{
    /// <summary>A month as the company overview counts it, in USD.</summary>
    /// <param name="Payroll">Everything paid as salaries: Design's labour, fixed salaries, paid leave and the overtime premium.</param>
    /// <param name="ProjectCosts">Project costs that aren't salaries: expenses, site expenses and ground labour.</param>
    public sealed record PastMonth(DateOnly Month, decimal Received, decimal Payroll, decimal ProjectCosts, decimal Overhead, decimal Advertising);

    /// <param name="Balance">What is still owed on it, in USD.</param>
    public sealed record OpenInvoice(DateOnly? DueOn, decimal Balance);

    /// <param name="CautiousIncome">Money in, in the cautious case, as a share of the recent pace (0.7 is 70%).</param>
    /// <param name="CautiousOverdueDays">In the cautious case, invoices overdue longer than this are taken as at risk.</param>
    public sealed record Settings(int ReceiptsMonths, int CostMonths, decimal CautiousIncome, decimal WorseIncome, int CautiousOverdueDays);

    public sealed record Pace(decimal Received, decimal Payroll, decimal ProjectCosts, decimal Overhead, decimal Advertising, int ReceiptsMonths, int CostMonths)
    {
        public decimal Out(bool salaries) => (salaries ? Payroll : 0) + ProjectCosts + Overhead + Advertising;
    }

    public sealed record Figures(decimal In, decimal Out, decimal Net, decimal Cumulative);

    public sealed record ThisMonth(DateOnly Month, decimal ReceivedToDate, decimal OutToDate, decimal ShareLeft, Figures Expected, Figures Cautious, Figures Worse);

    public sealed record AheadMonth(DateOnly Month, decimal Payroll, decimal ProjectCosts, decimal Overhead, decimal Advertising, decimal InvoicedDue,
        Figures Expected, Figures Cautious, Figures Worse);

    /// <param name="Overdue">Past its due day today.</param>
    /// <param name="OverdueLong">Overdue longer than the cautious case's days.</param>
    /// <param name="DueLater">Falling due after the last month forecast, or with no due day.</param>
    public sealed record Owed(decimal Overdue, decimal OverdueLong, decimal DueAhead, decimal DueLater, decimal AtRiskCautious, decimal AtRiskWorse);

    public sealed record Result(Pace Pace, ThisMonth ThisMonth, IReadOnlyList<AheadMonth> Ahead, Owed Owed, bool SalariesIncluded);

    /// <summary>The average of the last <paramref name="count"/> full months before this one that the app has; 0 with none.</summary>
    public static decimal Average(IEnumerable<PastMonth> full, int count, Func<PastMonth, decimal> of)
    {
        var last = full.OrderByDescending(m => m.Month).Take(count).ToList();
        return last.Count == 0 ? 0 : Math.Round(last.Sum(of) / last.Count, 2);
    }

    public static decimal IncomeShare(ForecastCase @case, Settings settings) => @case switch
    {
        ForecastCase.Cautious => settings.CautiousIncome,
        ForecastCase.Worse => settings.WorseIncome,
        _ => 1m,
    };

    /// <param name="months">The company overview's months, up to and including the current one.</param>
    /// <param name="monthsAhead">How many whole months after this one to forecast.</param>
    /// <param name="overheadInForce">This whole month's overhead, from the lines in force: the next months charge the same.</param>
    public static Result Of(IReadOnlyList<PastMonth> months, IReadOnlyList<OpenInvoice> open, DateOnly today, int monthsAhead,
        bool salaries, decimal overheadInForce, Settings settings)
    {
        var current = new DateOnly(today.Year, today.Month, 1);
        var full = months.Where(m => m.Month < current).ToList();
        var receiptsMonths = Math.Min(settings.ReceiptsMonths, full.Count);
        var costMonths = Math.Min(settings.CostMonths, full.Count);
        var pace = new Pace(
            Average(full, settings.ReceiptsMonths, m => m.Received),
            salaries ? Average(full, settings.CostMonths, m => m.Payroll) : 0,
            Average(full, settings.CostMonths, m => m.ProjectCosts),
            overheadInForce,
            Average(full, settings.CostMonths, m => m.Advertising),
            receiptsMonths, costMonths);
        var outPerMonth = pace.Out(salaries);

        // this month: what already happened, and the rest of it at the pace
        var row = months.FirstOrDefault(m => m.Month == current);
        var receivedToDate = row?.Received ?? 0;
        var outToDate = row is null ? 0 : (salaries ? row.Payroll : 0) + row.ProjectCosts + row.Overhead + row.Advertising;
        var daysInMonth = DateTime.DaysInMonth(today.Year, today.Month);
        var shareLeft = Math.Round((decimal)(daysInMonth - today.Day) / daysInMonth, 4);
        Figures Landing(ForecastCase @case)
        {
            var @in = Math.Round(receivedToDate + pace.Received * IncomeShare(@case, settings) * shareLeft, 2);
            var @out = Math.Round(outToDate + outPerMonth * shareLeft, 2);
            // the running total counts from today: only the rest of this month
            var rest = Math.Round((pace.Received * IncomeShare(@case, settings) - outPerMonth) * shareLeft, 2);
            return new Figures(@in, @out, @in - @out, rest);
        }

        var thisMonth = new ThisMonth(current, receivedToDate, outToDate, shareLeft, Landing(ForecastCase.Expected), Landing(ForecastCase.Cautious), Landing(ForecastCase.Worse));

        var ahead = new List<AheadMonth>();
        var running = new Dictionary<ForecastCase, decimal>
        {
            [ForecastCase.Expected] = thisMonth.Expected.Cumulative,
            [ForecastCase.Cautious] = thisMonth.Cautious.Cumulative,
            [ForecastCase.Worse] = thisMonth.Worse.Cumulative,
        };
        for (var i = 1; i <= monthsAhead; i++)
        {
            var month = current.AddMonths(i);
            Figures Month(ForecastCase @case)
            {
                var @in = Math.Round(pace.Received * IncomeShare(@case, settings), 2);
                running[@case] += @in - outPerMonth;
                return new Figures(@in, outPerMonth, @in - outPerMonth, running[@case]);
            }

            var due = open.Where(o => o.DueOn is { } d && d >= today && d.Year == month.Year && d.Month == month.Month).Sum(o => o.Balance);
            ahead.Add(new AheadMonth(month, pace.Payroll, pace.ProjectCosts, pace.Overhead, pace.Advertising, due,
                Month(ForecastCase.Expected), Month(ForecastCase.Cautious), Month(ForecastCase.Worse)));
        }

        var end = current.AddMonths(monthsAhead + 1);
        var overdue = open.Where(o => o.DueOn is { } d && d < today).ToList();
        var overdueLong = overdue.Where(o => today.DayNumber - o.DueOn!.Value.DayNumber > settings.CautiousOverdueDays).Sum(o => o.Balance);
        var dueAhead = open.Where(o => o.DueOn is { } d && d >= today && d < end).Sum(o => o.Balance);
        var dueLater = open.Where(o => o.DueOn is null || o.DueOn >= end).Sum(o => o.Balance);
        var owed = new Owed(overdue.Sum(o => o.Balance), overdueLong, dueAhead, dueLater, overdueLong, overdue.Sum(o => o.Balance));

        return new Result(pace, thisMonth, ahead, owed, salaries);
    }
}
