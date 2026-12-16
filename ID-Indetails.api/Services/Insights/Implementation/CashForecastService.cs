using ID_Indetails.api.Authorization;
using ID_Indetails.api.Business.Auth;
using ID_Indetails.api.Business.Finance.Intelligence;
using ID_Indetails.api.Configuration.Options;
using ID_Indetails.api.Constants;
using ID_Indetails.api.DTO.Request.Finance;
using ID_Indetails.api.DTO.Request.Insights;
using ID_Indetails.api.DTO.Response.Insights;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Services.Auth.Abstraction;
using ID_Indetails.api.Services.Common.Abstraction;
using ID_Indetails.api.Services.Company.Abstraction;
using ID_Indetails.api.Services.Insights.Abstraction;
using ID_Indetails.api.Services.MoneySummaries.Abstraction;
using ID_Indetails.api.Validators.Insights;
using Microsoft.Extensions.Options;

namespace ID_Indetails.api.Services.Insights.Implementation;

/// <summary>
/// The company's cash ahead. Its past months come from the company overview (the same figures as the overview page),
/// what clients owe from each business's billing, and the arithmetic from <see cref="CashForecastRules"/>. The
/// company's salary total is in it only for holders of salary:view; never a person's pay.
/// </summary>
public sealed class CashForecastService(
    ICurrentUser currentUser,
    IPermissionService permissions,
    ICompanyOverviewService overview,
    IDomainFinanceService finance,
    IClock clock,
    IOptions<ProtonOptions> options) : ICashForecastService
{
    private static string Business(string domain) => domain == DomainCodes.Design ? "Design" : "Execution";

    public async Task<CashForecastResponse> ForecastAsync(CashForecastQuery query, CancellationToken cancellationToken = default)
    {
        var access = (await permissions.GetAccessAsync(currentUser.Id, cancellationToken))
            .Require(PermissionCodes.FinancialView)
            .Require(PermissionCodes.CompanyView);
        var settings = options.Value.Forecast;
        var monthsAhead = query.Months ?? CashForecastQueryValidator.DefaultMonths;
        var salaries = access.Has(PermissionCodes.SalaryView);
        var today = clock.CompanyToday;

        var rows = await overview.MonthlyAsync(Math.Max(settings.ReceiptsMonths, settings.CostMonths) + 1, cancellationToken);
        var past = rows.Select(r => new CashForecastRules.PastMonth(
            r.Month, r.Revenue, r.Labour + r.FixedSalaries + r.PaidLeave + r.OvertimePremium, r.Expenses + r.Materials + r.GroundLabour,
            r.Overhead, r.Advertising)).ToList();

        var month = new DateOnly(today.Year, today.Month, 1);
        var overhead = await overview.OverheadAsync(month, month.AddMonths(1).AddDays(-1), cancellationToken);
        var open = new List<CashForecastRules.OpenInvoice>();
        var leftOut = new List<string>
        {
            "One-off company expenses and written-off salary advances: they don't repeat month to month.",
            "The cash book's balance: the forecast says what comes in and goes out, not what is in the bank.",
        };
        foreach (var domain in DomainCodes.Businesses)
        {
            if (!access.CanSee(domain))
            {
                leftOut.Add($"What clients of {Business(domain)} owe: you can't see that business.");
                continue;
            }

            var billing = await finance.BillingAsync(domain, new FinanceMonthsQuery { Months = 2 }, cancellationToken);
            open.AddRange(billing.OpenInvoices.Select(i => new CashForecastRules.OpenInvoice(i.DueOn, i.Balance)));
            leftOut.AddRange(billing.UnconvertedInvoices.Select(u =>
                $"{u.Count} open {Business(domain)} invoice(s) in {u.Currency} ({u.Amount:0.##}) with no exchange rate on their day."));
        }

        leftOut.AddRange(overhead.Unconverted.Select(u => $"Overhead lines in {u.Currency} ({u.Total:0.##} a month) with no exchange rate this month."));
        if (!salaries)
        {
            leftOut.Add("Salaries: only people who can see Salaries get the company's salary total in the forecast.");
        }

        var rules = new CashForecastRules.Settings(settings.ReceiptsMonths, settings.CostMonths, settings.CautiousIncome, settings.WorseIncome,
            settings.CautiousOverdueDays);
        var result = CashForecastRules.Of(past, open, today, monthsAhead, salaries, overhead.Usd, rules);
        var pace = result.Pace;
        var t = result.ThisMonth;
        var o = result.Owed;

        return new CashForecastResponse(
            today,
            monthsAhead,
            salaries,
            settings.Country,
            new ForecastPaceResponse(pace.Received, salaries ? pace.Payroll : null, pace.ProjectCosts, pace.Overhead, pace.Advertising,
                pace.ReceiptsMonths, pace.CostMonths),
            new ForecastThisMonthResponse(t.Month, t.ReceivedToDate, t.OutToDate, t.ShareLeft,
                ForecastFiguresResponse.Of(t.Expected), ForecastFiguresResponse.Of(t.Cautious), ForecastFiguresResponse.Of(t.Worse)),
            result.Ahead.Select(m => new ForecastMonthResponse(m.Month, salaries ? m.Payroll : null, m.ProjectCosts, m.Overhead, m.Advertising,
                m.InvoicedDue, ForecastFiguresResponse.Of(m.Expected), ForecastFiguresResponse.Of(m.Cautious), ForecastFiguresResponse.Of(m.Worse))).ToList(),
            new ForecastOwedResponse(o.Overdue, o.OverdueLong, settings.CautiousOverdueDays, o.DueAhead, o.DueLater, o.AtRiskCautious, o.AtRiskWorse),
            [
                new ForecastCaseResponse(ForecastCase.Expected, 1m, "Money comes in at the recent pace and clients pay as they have lately."),
                new ForecastCaseResponse(ForecastCase.Cautious, settings.CautiousIncome,
                    $"Less work and slower payments: money in at {settings.CautiousIncome:P0} of the recent pace, and invoices overdue over {settings.CautiousOverdueDays} days taken as lost."),
                new ForecastCaseResponse(ForecastCase.Worse, settings.WorseIncome,
                    $"A hard turn (the economy, security): money in at {settings.WorseIncome:P0} of the recent pace, and every overdue invoice taken as lost."),
            ],
            new InsightBasisResponse(
                "Money in: the average received over the last full months, scaled by each case. Money out: the average of the last full months' " +
                "project costs and advertising, this month's overhead from the lines in force, and the company's salary total when included. " +
                "This month: what already happened, plus the rest of the month at the pace.",
                [
                    $"Money in is averaged over {pace.ReceiptsMonths} full month(s), costs over {pace.CostMonths}.",
                    "Costs are the same in every case: salaries, overhead and running projects go on whatever comes in.",
                    "What open invoices fall due each month is shown beside the money in, already counted in its pace, never added to it.",
                    "Money in is as the company overview counts it; what clients owe is TVA included, as they are billed.",
                ],
                leftOut));
    }
}
