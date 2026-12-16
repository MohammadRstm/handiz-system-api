using ID_Indetails.api.Business.Finance.Intelligence;
using ID_Indetails.api.Enums;

namespace ID_Indetails.api.DTO.Response.Insights;

/// <summary>A case's money in, out and left for a month, in USD; <c>cumulative</c> counts from today.</summary>
public sealed record ForecastFiguresResponse(decimal In, decimal Out, decimal Net, decimal Cumulative)
{
    public static ForecastFiguresResponse Of(CashForecastRules.Figures f) => new(f.In, f.Out, f.Net, f.Cumulative);
}

/// <summary>The recent pace each month ahead is taken from, in USD a month. <c>payroll</c> is null without salaries.</summary>
public sealed record ForecastPaceResponse(decimal Received, decimal? Payroll, decimal ProjectCosts, decimal Overhead, decimal Advertising,
    int ReceiptsMonths, int CostMonths);

/// <summary>This month: what already happened, and where it lands with the rest of it at the pace.</summary>
/// <param name="ShareLeft">The part of the month still to come, a fraction.</param>
public sealed record ForecastThisMonthResponse(DateOnly Month, decimal ReceivedToDate, decimal OutToDate, decimal ShareLeft,
    ForecastFiguresResponse Expected, ForecastFiguresResponse Cautious, ForecastFiguresResponse Worse);

/// <param name="InvoicedDue">What open invoices fall due in the month: already part of the money in, never added to it.</param>
public sealed record ForecastMonthResponse(DateOnly Month, decimal? Payroll, decimal ProjectCosts, decimal Overhead, decimal Advertising,
    decimal InvoicedDue, ForecastFiguresResponse Expected, ForecastFiguresResponse Cautious, ForecastFiguresResponse Worse);

/// <summary>What clients owe today on open invoices, TVA included, and what each case takes as at risk.</summary>
public sealed record ForecastOwedResponse(decimal Overdue, decimal OverdueLong, int LongDays, decimal DueAhead, decimal DueLater,
    decimal AtRiskCautious, decimal AtRiskWorse);

/// <summary>How each case differs from the recent pace.</summary>
/// <param name="Income">Money in as a share of the recent pace.</param>
public sealed record ForecastCaseResponse(ForecastCase Case, decimal Income, string Means);

/// <param name="SalariesIncluded">Whether the company's salary total is in the money out: only for holders of salary:view.</param>
/// <param name="Country">The country whose economy, news and security decide which case to expect.</param>
public sealed record CashForecastResponse(
    DateOnly Today,
    int Months,
    bool SalariesIncluded,
    string Country,
    ForecastPaceResponse Pace,
    ForecastThisMonthResponse ThisMonth,
    IReadOnlyList<ForecastMonthResponse> Ahead,
    ForecastOwedResponse Owed,
    IReadOnlyList<ForecastCaseResponse> Cases,
    InsightBasisResponse Basis);
