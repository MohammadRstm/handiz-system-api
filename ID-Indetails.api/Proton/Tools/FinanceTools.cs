using System.ComponentModel;
using ID_Indetails.api.Business.Billing;
using ID_Indetails.api.Business.Proton;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Controllers;
using ID_Indetails.api.DTO.Request.Billing;
using ID_Indetails.api.DTO.Request.Finance;
using ID_Indetails.api.DTO.Response.Billing;
using ID_Indetails.api.DTO.Response.Company;
using ID_Indetails.api.DTO.Response.Expenses;
using ID_Indetails.api.DTO.Response.Finance;
using ID_Indetails.api.DTO.Response.Projects;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Proton.Actions;
using ID_Indetails.api.Proton.Analysis;
using ID_Indetails.api.Proton.Ui;
using ID_Indetails.api.Services.Billing.Abstraction;
using ID_Indetails.api.Services.Common.Abstraction;
using ID_Indetails.api.Services.Company.Abstraction;
using ID_Indetails.api.Services.MoneySummaries.Abstraction;
using ID_Indetails.api.Validators.Finance;

namespace ID_Indetails.api.Proton.Tools;

public sealed record DomainFinanceInput
{
    public required ProtonDomain Domain { get; init; }

    [Description("Default this_quarter.")]
    public ProtonPeriod? Period { get; init; }

    public DateOnly? From { get; init; }

    public DateOnly? To { get; init; }
}

/// <summary>The billing position as of today, in USD, TVA included, as the client is billed.</summary>
/// <param name="AgreedWithTva">What the client projects it covers are agreed to pay, TVA included.</param>
public sealed record BillingPosition(
    decimal AgreedWithTva,
    decimal Invoiced,
    int IssuedCount,
    decimal Received,
    decimal OnAccount,
    decimal Outstanding,
    decimal Overdue,
    int OverdueCount,
    int? OldestOverdueDays,
    decimal NotYetInvoiced,
    decimal Drafts,
    int PaymentCount)
{
    public static BillingPosition Of(BillingPositionResponse b) => new(
        b.Value, b.Invoiced, b.IssuedCount, b.Received, b.OnAccount, b.Outstanding, b.Overdue, b.OverdueCount, b.OldestOverdueDays,
        b.NotYetInvoiced, b.Drafts, b.PaymentCount);
}

/// <summary>The period's money, cash basis.</summary>
/// <param name="SoFar">The period runs to today: its figures are so far.</param>
/// <param name="Received">The client payments of the period less the TVA in them: revenue, net.</param>
/// <param name="TvaCollected">The TVA inside those payments: collected for the state, never revenue.</param>
/// <param name="ExpectedRevenue">Agreed in the period (a contract set or raised, an Execution BOQ agreed), not a forecast.</param>
/// <param name="PeriodCashProfit">Received less the period's cost.</param>
/// <param name="Unconverted">Costs of the period left out of the USD figures for want of an exchange rate, in their own currency.</param>
public sealed record DomainFinancePeriod(
    DateOnly From,
    DateOnly To,
    bool SoFar,
    decimal Received,
    decimal TvaCollected,
    decimal ExpectedRevenue,
    PeriodCost Cost,
    decimal PeriodCashProfit,
    int? CashMarginPct,
    IReadOnlyList<string>? Unconverted,
    decimal LabourHours);

/// <summary>The period's cost in USD, by source.</summary>
public sealed record PeriodCost(decimal Labour, decimal Expenses, decimal SiteExpenses, decimal GroundLabour, decimal Total)
{
    public static PeriodCost Of(PeriodCostResponse c) => new(c.Labour, c.Expenses, c.Materials, c.GroundLabour, c.Total);
}

/// <param name="StillToEarn">Client projects' agreed revenue not received yet, each project's never below zero.</param>
/// <param name="UnpricedLabourHours">All time: hours of people with no pay record, left out of the labour cost.</param>
public sealed record DomainFinanceToday(BillingPosition Billing, decimal StillToEarn, decimal UnpricedLabourHours);

/// <summary>All time, against the agreed amounts.</summary>
/// <param name="AgreedProfit">Client projects' agreed revenue less their cost so far.</param>
public sealed record DomainFinanceAllTime(int ClientProjects, int InternalProjects, decimal AgreedRevenue, decimal AgreedProfit, decimal InternalCost);

public sealed record DomainFinance(string Domain, DomainFinancePeriod Period, DomainFinanceToday AsOfToday, DomainFinanceAllTime AllTime, string Note);

/// <summary>
/// A domain's money for a period, as GET /api/finance/{domain}/summary returns it, split into what belongs to the period
/// (cash), what is true today, and the all-time agreed figures, so the model never reads one for another.
/// </summary>
public sealed class GetDomainFinanceTool(IDomainFinanceService finance) : ProtonReadTool<DomainFinanceInput>
{
    public override string Name => "get_domain_finance";

    public override string Description =>
        "A domain's money for a period, in USD. The period is cash: money received less its TVA, the TVA collected, " +
        "expected revenue (agreed in the period), cost by source and period cash profit (received − cost). Also today's billing " +
        "position, TVA included (invoiced, received, outstanding, overdue, not yet invoiced), and the all-time agreed " +
        "revenue and profit against it.";

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.Of<FinanceController>(nameof(FinanceController.Summary));

    protected override ProtonShown ShownOf(DomainFinanceInput input, ProtonToolOutput output, ProtonToolContext context)
        => ProtonShown.On(ProtonResultPlace.ForDays(ProtonPage.Financials, output.Period, input.Domain.Code(), spot: ProtonSpot.FinancialsFigures));

    protected override async Task<ProtonToolOutput> RunAsync(DomainFinanceInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var range = context.Period(input.Period, input.From, input.To, ProtonPeriod.ThisQuarter, maxDays: 3 * 366);
        var query = new FinancePeriodQuery { From = range.From, To = range.To };
        await context.ValidateAsync(query, cancellationToken);
        var s = await finance.SummaryAsync(input.Domain.Code(), query, cancellationToken);
        var result = new DomainFinance(
            s.Domain,
            new DomainFinancePeriod(
                s.From, s.To, s.To >= context.Today, s.Revenue, s.TvaCollected, s.ExpectedRevenue, PeriodCost.Of(s.Cost), s.Profit, ProtonAnalysis.Pct(s.Margin),
                s.Unconverted.Count > 0 ? ProtonAnalysis.Unconverted(s.Unconverted) : null, ProtonText.Hours(s.LabourMinutes)),
            new DomainFinanceToday(BillingPosition.Of(s.Billing), s.StillToEarn, ProtonText.Hours(s.UnpricedLabourMinutes)),
            new DomainFinanceAllTime(s.ClientProjects, s.InternalProjects, s.AllTimeClientRevenue, s.AllTimeClientProfit, s.AllTimeInternalCost),
            "period is cash: what arrived and what was spent in it; its received leaves the TVA out (tva_collected). " +
            "as_of_today is today's position whatever the period, as the client is billed: TVA included. " +
            "all_time is against the agreed amounts, net of TVA, not cash.");
        return new ProtonToolOutput(result, [], new DayRange(s.From, s.To));
    }
}

public sealed record MoneyByMonthInput
{
    [Description("design or execution. May be left out only when the user sees one of them.")]
    public ProtonDomain? Domain { get; init; }

    [Description("Months to return, ending with this one, 2 to 36 (default 12).")]
    public int? Months { get; init; }
}

/// <param name="SoFar">The month isn't over: its figures are so far.</param>
/// <param name="PeriodCashProfit">Received less the month's cost.</param>
/// <param name="Unconverted">Costs of the month left out of the USD figures for want of an exchange rate, in their own currency.</param>
public sealed record MoneyMonthRow(
    DateOnly Month,
    bool SoFar,
    decimal Received,
    decimal ExpectedRevenue,
    decimal Labour,
    decimal Expenses,
    decimal SiteExpenses,
    decimal GroundLabour,
    decimal Cost,
    decimal PeriodCashProfit,
    IReadOnlyList<string>? Unconverted);

public sealed record MoneyByMonth(string Domain, IReadOnlyList<MoneyMonthRow> Months, string Note);

/// <summary>
/// A domain's money month by month, as GET /api/finance/{domain}/monthly returns it: what was received, the revenue
/// expected, cost by source and profit, in USD.
/// </summary>
public sealed class GetMoneyByMonthTool(IDomainFinanceService finance) : ProtonReadTool<MoneyByMonthInput>
{
    public const int DefaultMonths = 12;

    /// <summary>The most months the Financials page's own chart has, whatever its period.</summary>
    private const int MostMonthsCharted = 13;

    public override string Name => "get_money_by_month";

    public override string Description =>
        "A domain's money month by month, oldest first, in USD: money received, expected revenue (agreed in the month), " +
        "cost by source (labour, expenses, site expenses, ground labour) and period cash profit (received − cost). Use it for monthly " +
        "trends of money received, cost or profit, and for money charts by month. By quarter or year, or by client: analyze_money.";

    public override bool Heavy => true;

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.Of<FinanceController>(nameof(FinanceController.Monthly));

    protected override ProtonShown ShownOf(MoneyByMonthInput input, ProtonToolOutput output, ProtonToolContext context)
        => ProtonShown.On(ProtonResultPlace.ForDays(
            ProtonPage.Financials, output.Period, context.DomainOf(input.Domain), ProtonPageTab.Overview, ProtonSpot.FinancialsTrend))
            .NearWhen((output.Data as MoneyByMonth)?.Months.Count > MostMonthsCharted, $"the chart has at most {MostMonthsCharted} months");

    protected override async Task<ProtonToolOutput> RunAsync(MoneyByMonthInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var domain = context.DomainOf(input.Domain);
        var query = new FinanceMonthsQuery { Months = Math.Clamp(input.Months ?? DefaultMonths, 2, FinanceMonthsQueryValidator.MaxMonths) };
        await context.ValidateAsync(query, cancellationToken);
        var months = await finance.MonthlyAsync(domain, query, cancellationToken);
        var thisMonth = new DateOnly(context.Today.Year, context.Today.Month, 1);
        var rows = months.Select(m => new MoneyMonthRow(
            m.Month, m.Month == thisMonth, m.Revenue, m.ExpectedRevenue, m.Labour, m.Expenses, m.Materials, m.GroundLabour, m.Cost, m.Profit,
            m.Unconverted.Count > 0 ? ProtonAnalysis.Unconverted(m.Unconverted) : null)).ToList();
        var period = rows.Count == 0 ? null : new DayRange(rows[0].Month, rows[^1].SoFar ? context.Today : rows[^1].Month.AddMonths(1).AddDays(-1));
        return new ProtonToolOutput(
            new MoneyByMonth(domain, rows,
                "Received: payments on the day they arrived. Expected revenue: whole contract prices set or changed that month; " +
                "it can be years of work, so never call it what the month earned or a forecast. Cost: every " +
                "cost dated in the month, in USD at the rate of its day; costs with no rate are listed apart, not counted. Period cash profit is " +
                "received less cost, so it swings with when clients pay."),
            [],
            period)
        {
            Datasets = Datasets(rows, period),
        };
    }

    private static IReadOnlyList<Ui.ProtonDataset> Datasets(IReadOnlyList<MoneyMonthRow> rows, DayRange? period)
    {
        var usd = (string key, string label) => Ui.ProtonDatasets.Figure(key, label, Ui.ProtonUnit.Usd);
        var month = Ui.ProtonDatasets.Label("month", "Month", Ui.ProtonColumnKind.Month);
        var words = period is null ? null : Ui.ProtonDatasets.Period(period);
        IReadOnlyList<string>? notes = rows.Any(r => r.Unconverted is not null)
            ? [$"Left out for want of an exchange rate: {string.Join("; ", rows.Where(r => r.Unconverted is not null).Select(r => $"{r.Month:MMM yyyy} {string.Join(", ", r.Unconverted!)}"))}."]
            : null;
        var money = new Ui.ProtonDataset(
            "Money by month",
            [month, usd("received", "Received"), usd("expected_revenue", "Expected revenue"), usd("cost", "Cost"), usd("period_cash_profit", "Profit (received − cost)")],
            rows.Select(r => new Ui.ProtonDataRow(
                [Ui.ProtonCell.Of(r.Month), Ui.ProtonCell.Of(r.Received), Ui.ProtonCell.Of(r.ExpectedRevenue), Ui.ProtonCell.Of(r.Cost), Ui.ProtonCell.Of(r.PeriodCashProfit)],
                Partial: r.SoFar)).ToList(),
            words,
            Notes: notes);
        var cost = new Ui.ProtonDataset(
            "Cost by source, by month",
            [month, usd("labour", "Labour"), usd("expenses", "Expenses"), usd("site_expenses", "Site expenses"), usd("ground_labour", "Ground labour")],
            rows.Select(r => new Ui.ProtonDataRow(
                [Ui.ProtonCell.Of(r.Month), Ui.ProtonCell.Of(r.Labour), Ui.ProtonCell.Of(r.Expenses), Ui.ProtonCell.Of(r.SiteExpenses), Ui.ProtonCell.Of(r.GroundLabour)],
                Partial: r.SoFar)).ToList(),
            words,
            Notes: notes);
        return Ui.ProtonDatasets.WithRows(money, cost);
    }
}

public enum FinanceProjectSort
{
    Revenue,
    Cost,
    Profit,
    Margin,
    Hours,
}

public sealed record FinanceProjectsInput
{
    public required ProtonDomain Domain { get; init; }

    [Description("What to rank by, highest first: revenue (agreed), cost, profit (against the agreed revenue), margin or hours. Default revenue.")]
    public FinanceProjectSort? Sort { get; init; }

    [Description("Lowest first instead.")]
    public bool Ascending { get; init; }

    [Description("Only these projects, e.g. the ones a previous answer listed.")]
    public IReadOnlyList<long>? ProjectIds { get; init; }

    [Description("Rows to return, 1 to 25 (default 10).")]
    public int? Limit { get; init; }
}

/// <summary>Where an open project's cost and profit are heading at its current progress.</summary>
public sealed record ProtonProjection(decimal Cost, decimal AgreedProfit, int? AgreedMarginPct)
{
    public static ProtonProjection? Of(ProjectProjectionResponse? p) => p is null ? null : new(p.Cost, p.Profit, ProtonAnalysis.Pct(p.Margin));
}

/// <param name="AgreedProfit">Agreed revenue less the cost so far.</param>
/// <param name="AgreedMarginPct">Agreed profit as a whole percentage of the agreed revenue; empty until known.</param>
public sealed record FinanceProjectRow(
    long ProjectId,
    string Title,
    string? Client,
    ProjectStatus Status,
    BillingType BillingType,
    decimal AgreedRevenue,
    decimal RecognisedToDate,
    decimal Hours,
    ProjectCostResponse Cost,
    decimal AgreedProfit,
    int? AgreedMarginPct,
    bool MarginKnown,
    ProtonProjection? Projected);

/// <summary>Every project of the domain together: client projects against their agreed revenue, internal ones cost only.</summary>
public sealed record FinanceProjectTotals(
    int ClientProjects, int InternalProjects, decimal AgreedRevenue, decimal ClientCost, decimal AgreedProfit, decimal InternalCost, decimal Cost,
    IReadOnlyList<string>? Unconverted);

public sealed record FinanceProjects(int Total, IReadOnlyList<FinanceProjectRow> Projects, FinanceProjectTotals AllProjects, string Note);

/// <summary>
/// Every project's money, as GET /api/finance/{domain}/projects returns it, ranked here. Cost per hour is left out:
/// on a one-person project it would be that person's rate.
/// </summary>
public sealed class GetFinanceProjectsTool(IDomainFinanceService finance) : ProtonReadTool<FinanceProjectsInput>
{
    public override string Name => "get_finance_projects";

    public override string Description =>
        "Rank a domain's projects, all time in USD, by agreed revenue (the contract value, not cash), cost, profit " +
        "against the agreed revenue, margin or hours: 'most profitable', 'highest cost', 'compare these projects'.";

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.Of<FinanceController>(nameof(FinanceController.Projects));

    protected override ProtonShown ShownOf(FinanceProjectsInput input, ProtonToolOutput output, ProtonToolContext context)
        => ProtonShown.On(ProtonResultPlace.OnPage(
            ProtonPage.Financials, input.Domain.Code(), ProtonPageTab.Projects, ProtonSpot.FinancialsProjectsTable));

    protected override async Task<ProtonToolOutput> RunAsync(FinanceProjectsInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var all = await finance.ProjectsAsync(input.Domain.Code(), cancellationToken);
        var matching = all.Projects
            .Where(p => input.ProjectIds is not { Count: > 0 } || input.ProjectIds.Contains(p.ProjectId))
            .ToList();
        var ranked = Rank(matching, input.Sort ?? FinanceProjectSort.Revenue, input.Ascending)
            .Take(ProtonText.Limit(input.Limit, 10, 25))
            .Select(p => new FinanceProjectRow(
                p.ProjectId, p.Title, p.ClientName, p.Status, p.BillingType, p.Revenue, p.RecognisedToDate,
                ProtonText.Hours(p.Hours), p.Cost, p.Profit, ProtonAnalysis.Pct(p.Margin), p.MarginKnown, ProtonProjection.Of(p.Projected)))
            .ToList();
        var domain = input.Domain.Code();
        var t = all.Totals;
        var totals = new FinanceProjectTotals(
            t.ClientProjects, t.InternalProjects, t.ClientRevenue, t.ClientCost, t.ClientProfit, t.InternalCost, t.Cost,
            t.Unconverted.Count > 0 ? ProtonAnalysis.Unconverted(t.Unconverted) : null);
        return new ProtonToolOutput(
            new FinanceProjects(matching.Count, ranked, totals,
                "All-time figures in USD, against the agreed revenue, not cash: get_project_financials has what each received. " +
                "Margins that aren't known yet rank last. Internal projects have cost but no revenue."),
            ranked.Select(p => new ProtonRef(ProtonRefType.Project, p.ProjectId, p.Title, domain)).ToList());
    }

    /// <summary>
    /// Ranked by <paramref name="sort"/>. Projects with no margin yet (too early, or internal) rank last either way:
    /// "the lowest margins" means the projects that have one.
    /// </summary>
    public static IEnumerable<FinanceProjectResponse> Rank(IEnumerable<FinanceProjectResponse> projects, FinanceProjectSort sort, bool ascending)
    {
        Func<FinanceProjectResponse, decimal> key = sort switch
        {
            FinanceProjectSort.Cost => p => p.Cost.Total,
            FinanceProjectSort.Profit => p => p.Profit,
            FinanceProjectSort.Margin => p => p.Margin ?? 0,
            FinanceProjectSort.Hours => p => p.Hours,
            _ => p => p.Revenue,
        };
        var unknownLast = projects.OrderBy(p => sort == FinanceProjectSort.Margin && p.Margin is null);
        return ascending ? unknownLast.ThenBy(key) : unknownLast.ThenByDescending(key);
    }
}

/// <param name="Amount">Overdue invoice: its balance. Finished but owed: what is outstanding. Cost warning: the cost.</param>
/// <param name="AgreedRevenue">Cost warning: the project's agreed revenue.</param>
/// <param name="CostOfAgreedPct">Cost warning: the cost as a whole percentage of the agreed revenue.</param>
public sealed record MoneyFollowUp(
    MoneyAttentionKind Kind, long ProjectId, string ProjectTitle, string? ClientName, string? InvoiceNumber, int? DaysOverdue,
    decimal? Amount, decimal? AgreedRevenue, int? CostOfAgreedPct);

public sealed record MoneyAttentionInput
{
    public required ProtonDomain Domain { get; init; }

    [Description("Items to return, 1 to 25 (default 10).")]
    public int? Limit { get; init; }

    [Description("Items to skip: next_offset of the call before, to read the rest. Default 0.")]
    public int? Offset { get; init; }
}

/// <param name="Total">How many follow-ups there are, listed or not.</param>
/// <param name="Totals">All of them added up by kind: how many, what is owed, the longest one late.</param>
/// <param name="Truncated">This isn't the whole list.</param>
/// <param name="NextOffset">The offset the rest starts at; empty when nothing is left.</param>
public sealed record MoneyAttention(
    int Total, IReadOnlyList<ProtonSignalTotal> Totals, IReadOnlyList<MoneyFollowUp> Items, bool Truncated, int? NextOffset, string Note);

/// <summary>
/// The money follow-ups of a domain: all of them, where GET /api/finance/{domain}/attention, whose policies these are,
/// returns the few a dashboard has room for.
/// </summary>
public sealed class GetMoneyAttentionTool(IDomainFinanceService finance) : ProtonReadTool<MoneyAttentionInput>
{
    public override string Name => "get_money_attention";

    public override string Description =>
        "Money that needs attention in a domain: overdue invoices, finished projects still owed money, active client " +
        "projects with no agreed revenue set yet, and (Design) projects whose cost is close to their agreed revenue (not " +
        "their cost budget: get_budget_overview). totals counts all of them with the USD owed; the rest of a long list is " +
        "read with offset.";

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.Of<FinanceController>(nameof(FinanceController.Attention));

    protected override ProtonShown ShownOf(MoneyAttentionInput input, ProtonToolOutput output, ProtonToolContext context)
        => input.Domain == ProtonDomain.Design
            ? ProtonShown.Near(
                "listed among the dashboard's other follow-ups",
                ProtonResultPlace.OnPage(ProtonPage.Dashboard, DomainCodes.Design, spot: ProtonSpot.DashboardNeedsAttention))
            : ProtonShown.Near("the page lists only the overdue invoices", BillingPlaces.Invoices(input.Domain.Code(), overdue: true));

    protected override async Task<ProtonToolOutput> RunAsync(MoneyAttentionInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var domain = input.Domain.Code();
        var all = (await finance.EveryAttentionAsync(domain, cancellationToken))
            .OrderBy(i => i.Kind)
            .ThenByDescending(i => i.Kind == MoneyAttentionKind.OverdueInvoice
                ? Business.Finance.MoneyAttention.OverdueWeight(i.Amount ?? 0, i.DaysOverdue ?? 0)
                : 0)
            .ToList();
        var offset = Math.Max(0, input.Offset ?? 0);
        var items = all.Skip(offset).Take(ProtonText.Limit(input.Limit, 10, 25)).ToList();
        var followUps = items.Select(i => new MoneyFollowUp(
            i.Kind, i.ProjectId, i.ProjectTitle, i.ClientName, i.InvoiceNumber, i.DaysOverdue, i.Amount, i.Revenue, i.UsedPct)).ToList();
        return new ProtonToolOutput(
            new MoneyAttention(
                all.Count,
                ProtonSignals.Totals(ProtonAnalysisService.MoneySignals(all, domain)),
                followUps,
                items.Count < all.Count,
                ProtonAttention.Next(offset, items.Count, all.Count),
                "Amounts in USD. Overdue invoices first, by the amount × the days late, then finished projects still owed, projects " +
                "with no agreed revenue, and costs past 85% of it. " +
                (ProtonAttention.Part(offset, items.Count, all.Count, "follow-ups") ?? "The whole list.")),
            items.Select(i => new ProtonRef(ProtonRefType.Project, i.ProjectId, i.ProjectTitle, domain)).Distinct().ToList());
    }
}

public sealed record InvoicesInput
{
    public long? ProjectId { get; init; }

    public long? ClientId { get; init; }

    [Description("draft, sent, partial, paid or void.")]
    public InvoiceStatus? Status { get; init; }

    public bool? Overdue { get; init; }

    public ProtonDomain? Domain { get; init; }

    [Description("Only invoices issued in this period (drafts have no issue date). Leave out for any date.")]
    public ProtonPeriod? IssuedIn { get; init; }

    [Description("First day, with issued_in custom.")]
    public DateOnly? From { get; init; }

    [Description("Last day, with issued_in custom.")]
    public DateOnly? To { get; init; }

    [Description("Rows to return, 1 to 25 (default 15): newest first, or the largest balance first with overdue. The dataset holds up to 100, for add_up and present_data.")]
    public int? Limit { get; init; }

    [Description("Rows to skip: next_offset of the call before, to read the rest. Default 0.")]
    public int? Offset { get; init; }
}

/// <param name="DaysOverdue">Days past its due date, while it is overdue.</param>
public sealed record InvoiceRow(
    long Id,
    string? Number,
    string Domain,
    ProtonNamed Project,
    ProtonNamed Client,
    InvoiceStatus Status,
    bool? Overdue,
    string Currency,
    decimal Total,
    decimal? PaidUsd,
    decimal? Balance,
    DateTime? IssuedAt,
    DateOnly? DueOn,
    int? DaysOverdue,
    DateOnly? ScheduledFor);

/// <summary>What is left to pay on issued invoices that aren't void, in one currency.</summary>
/// <param name="Overdue">The part of <paramref name="Unpaid"/> on invoices past their due date.</param>
public sealed record InvoiceBalance(string Currency, decimal Unpaid, int UnpaidInvoices, decimal Overdue, int OverdueInvoices);

/// <param name="Total">How many invoices match, listed or not.</param>
/// <param name="Order">The order the invoices are listed in, in words.</param>
/// <param name="Balances">What is left to pay on every match, by currency; empty when there are too many to add up here.</param>
/// <param name="Truncated">These aren't all the matches.</param>
/// <param name="NextOffset">The offset the rest starts at; empty when nothing is left.</param>
public sealed record InvoiceList(
    int Total,
    int Shown,
    string Order,
    IReadOnlyList<InvoiceBalance>? Balances,
    IReadOnlyList<InvoiceRow> Invoices,
    bool Truncated,
    int? NextOffset,
    string? Note);

/// <summary>Where invoices and payments show: a business's billing tab, or one project's own payments.</summary>
internal static class BillingPlaces
{
    /// <summary>A business's invoice register, on its overdue ones when <paramref name="overdue"/>.</summary>
    public static ProtonResultPlace Invoices(string domain, bool overdue) => ProtonResultPlace.ForDays(
        ProtonPage.Financials, null, domain, ProtonPageTab.Billing, ProtonSpot.FinancialsInvoices, option: overdue ? ProtonOpenOption.Overdue : null);

    public static ProtonResultPlace InvoicesOf(long projectId, string? domain) => ProtonResultPlace.OfProject(
        projectId, domain, (ProtonProjectSection.Payments, ProtonSpot.ProjectInvoices), (ProtonProjectPart.Payments, ProtonSpot.SiteInvoices));

    public static ProtonResultPlace PaymentsOf(long projectId, string? domain) => ProtonResultPlace.OfProject(
        projectId, domain, (ProtonProjectSection.Payments, ProtonSpot.ProjectPaymentsReceived), (ProtonProjectPart.Payments, ProtonSpot.SitePaymentsReceived));
}

/// <summary>Invoices and payments as datasets: every matching row up to a table's worth, for add_up and present_data.</summary>
internal static class BillingDatasets
{
    /// <summary>
    /// The total column is what was invoiced, as the app counts it: a draft or a voided invoice has none, and only USD
    /// amounts go in a USD column (an invoice in another currency is named in the notes instead).
    /// </summary>
    public static Ui.ProtonDataset Invoices(IReadOnlyList<InvoiceSummaryResponse> rows, int total, DayRange? issued, IClock clock)
    {
        static bool Invoiced(InvoiceSummaryResponse i) => i.Status is not InvoiceStatus.Draft and not InvoiceStatus.Void && i.Currency == "USD";
        var other = rows.Count(i => i.Currency != "USD");
        var notes = new List<string>();
        if (rows.Any(i => i.Status is InvoiceStatus.Draft or InvoiceStatus.Void))
        {
            notes.Add("Drafts and voided invoices aren't invoiced: they have no total or balance here.");
        }

        if (other > 0)
        {
            notes.Add($"{other} invoice(s) in another currency have no total or balance here.");
        }

        var usd = (string key, string label) => Ui.ProtonDatasets.Figure(key, label, Ui.ProtonUnit.Usd);
        return new Ui.ProtonDataset(
            "Invoices",
            [Ui.ProtonDatasets.Label("invoice", "Invoice"), Ui.ProtonDatasets.Label("project", "Project"), Ui.ProtonDatasets.Label("client", "Client"),
                Ui.ProtonDatasets.Label("status", "Status"), Ui.ProtonDatasets.Label("issued", "Issued", Ui.ProtonColumnKind.Date),
                Ui.ProtonDatasets.Label("due", "Due", Ui.ProtonColumnKind.Date), usd("total", "Total"), usd("paid", "Paid"), usd("balance", "Balance"),
                Ui.ProtonDatasets.Figure("days_overdue", "Days overdue", Ui.ProtonUnit.Days)],
            rows.Take(Ui.ProtonDatasets.MaxRows).Select(i => Ui.ProtonDatasets.Row(
                new ProtonRef(ProtonRefType.Project, i.Project.Id, i.Project.Title, i.Domain),
                Ui.ProtonCell.Of(i.Number ?? "Draft"), Ui.ProtonCell.Of(i.Project.Title), Ui.ProtonCell.Of(i.Client.DisplayName),
                Ui.ProtonCell.Of(i.Status.ToString()), Ui.ProtonCell.Of(i.IssuedAt is { } at ? clock.ToCompanyDate(at) : null), Ui.ProtonCell.Of(i.DueOn),
                Ui.ProtonCell.Of(Invoiced(i) ? i.Total : null), Ui.ProtonCell.Of(i.Paid), Ui.ProtonCell.Of(Invoiced(i) ? i.Balance : null),
                Ui.ProtonCell.Of(i.IsOverdue == true && i.DueOn is { } due ? clock.CompanyToday.DayNumber - due.DayNumber : (decimal?)null))).ToList(),
            issued is null ? null : Ui.ProtonDatasets.Period(issued),
            total,
            Notes: notes.Count > 0 ? notes : null);
    }

    public static Ui.ProtonDataset Payments(IReadOnlyList<PaymentResponse> rows, int total, DayRange? received)
        => new(
            "Payments",
            [Ui.ProtonDatasets.Label("received", "Received", Ui.ProtonColumnKind.Date), Ui.ProtonDatasets.Label("project", "Project"),
                Ui.ProtonDatasets.Label("client", "Client"), Ui.ProtonDatasets.Label("invoice", "Invoice"), Ui.ProtonDatasets.Label("method", "Method"),
                Ui.ProtonDatasets.Figure("amount_usd", "Amount (USD)", Ui.ProtonUnit.Usd)],
            rows.Take(Ui.ProtonDatasets.MaxRows).Select(p => Ui.ProtonDatasets.Row(
                new ProtonRef(ProtonRefType.Project, p.Project.Id, p.Project.Title, p.Domain),
                Ui.ProtonCell.Of(p.ReceivedOn), Ui.ProtonCell.Of(p.Project.Title), Ui.ProtonCell.Of(p.Client.DisplayName),
                Ui.ProtonCell.Of(p.InvoiceNumber ?? "On account"), Ui.ProtonCell.Of(p.Method.ToString()), Ui.ProtonCell.Of(p.AmountUsd))).ToList(),
            received is null ? null : Ui.ProtonDatasets.Period(received),
            total);
}

/// <summary>
/// Invoices, as GET /api/invoices returns them. Paid is in USD; the balance is in the invoice's own currency.
/// </summary>
public sealed class ListInvoicesTool(IInvoiceService invoices, IClock clock) : ProtonReadTool<InvoicesInput>
{
    public override string Name => "list_invoices";

    public override string Description =>
        "Invoices with their status, totals, paid amount, balance, due dates and days overdue, filtered by project, client, " +
        "status, overdue or the period they were issued in. Total and balance are in the invoice's currency; paid_usd is in " +
        "USD. balances adds up what is unpaid and overdue on every match, not only the rows listed; to total anything else, " +
        "use add_up on the dataset. A long list goes on with offset.";

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.Of<InvoicesController>(nameof(InvoicesController.List));

    protected override ProtonShown ShownOf(InvoicesInput input, ProtonToolOutput output, ProtonToolContext context)
        => (input switch
        {
            { ProjectId: { } project } => ProtonShown.On(BillingPlaces.InvoicesOf(project, output.ProjectDomain(project, context)))
                .NearWhen(input.Overdue is not null, ProtonShown.WithoutFilter),
            { ClientId: { } client } => ProtonShown.On(ProtonResultPlace.Of(ProtonRefType.Client, client, spot: ProtonSpot.ClientBilling))
                .NearWhen(input.Overdue is not null, ProtonShown.WithoutFilter),
            _ => ProtonShown.PerBusiness(input.Domain, output, context, d => BillingPlaces.Invoices(d, input.Overdue == true)),
        }).NearWhen(input.Status is not null || output.Period is not null, ProtonShown.WithoutFilter);

    protected override async Task<ProtonToolOutput> RunAsync(InvoicesInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var issued = input.IssuedIn is null ? null : context.Period(input.IssuedIn, input.From, input.To, ProtonPeriod.ThisMonth, maxDays: 3 * 366);
        // a table's worth is read so add_up can total every match; the model is shown a few of them, from the offset on
        var offset = Math.Max(0, input.Offset ?? 0);
        var query = new InvoiceListQuery
        {
            ProjectId = input.ProjectId,
            ClientId = input.ClientId,
            Status = input.Status,
            Overdue = input.Overdue,
            Domain = input.Domain.Code(),
            IssuedFrom = issued?.From,
            IssuedTo = issued?.To,
            Page = offset / Ui.ProtonDatasets.MaxRows + 1,
            PageSize = Ui.ProtonDatasets.MaxRows,
        };
        await context.ValidateAsync(query, cancellationToken);
        var page = await invoices.ListAsync(query, cancellationToken);
        var whole = page.TotalCount <= Ui.ProtonDatasets.MaxRows;
        int? DaysOf(InvoiceSummaryResponse i) => i.IsOverdue == true && i.DueOn is { } due ? context.Today.DayNumber - due.DayNumber : null;
        // the order is told with the list: a reader who has to guess it calls any long list "largest first"
        var byBalance = whole && input.Overdue == true;
        var ordered = byBalance ? page.Items.OrderByDescending(i => i.Balance ?? 0).ToList() : page.Items;

        var rows = ordered.Skip(offset % Ui.ProtonDatasets.MaxRows).Take(ProtonText.Limit(input.Limit, 15, 25)).Select(i => new InvoiceRow(
            i.Id, i.Number, i.Domain,
            new ProtonNamed(i.Project.Id, i.Project.Title),
            new ProtonNamed(i.Client.Id, i.Client.DisplayName),
            i.Status, i.IsOverdue, i.Currency, i.Total, i.Paid,
            i.Balance,
            i.IssuedAt, i.DueOn, DaysOf(i), i.SendOn)).ToList();
        return new ProtonToolOutput(
            new InvoiceList(
                page.TotalCount, rows.Count, byBalance ? "largest balance first" : "newest first", whole ? Balances(page.Items) : null, rows,
                rows.Count < page.TotalCount,
                ProtonAttention.Next(offset, rows.Count, page.TotalCount), Note(offset, rows.Count, page.TotalCount, whole)),
            rows.Select(r => new ProtonRef(ProtonRefType.Project, r.Project.Id, r.Project.Name, r.Domain))
                .Concat(rows.Select(r => new ProtonRef(ProtonRefType.Client, r.Client.Id, r.Client.Name, r.Domain)))
                .Distinct()
                .ToList(),
            issued)
        {
            Datasets = Ui.ProtonDatasets.WithRows(BillingDatasets.Invoices(ordered, page.TotalCount, issued, clock)),
        };
    }

    private static IReadOnlyList<InvoiceBalance> Balances(IEnumerable<InvoiceSummaryResponse> matches)
        => matches
            .Where(i => i.Status is not InvoiceStatus.Draft and not InvoiceStatus.Void && i.Balance > 0)
            .GroupBy(i => i.Currency)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new InvoiceBalance(
                g.Key, g.Sum(i => i.Balance ?? 0), g.Count(),
                g.Where(i => i.IsOverdue == true).Sum(i => i.Balance ?? 0), g.Count(i => i.IsOverdue == true)))
            .ToList();

    private static string? Note(int offset, int shown, int total, bool whole)
    {
        var part = ProtonAttention.Part(offset, shown, total, "invoices");
        return whole
            ? part is null ? null : $"{part} The balances cover every match."
            : $"{part} There are too many matches to add up here: narrow them down for a total.";
    }
}

public sealed record PaymentsInput
{
    public long? ProjectId { get; init; }

    public long? ClientId { get; init; }

    public long? InvoiceId { get; init; }

    public bool IncludeVoided { get; init; }

    public ProtonDomain? Domain { get; init; }

    [Description("Only payments received in this period. Leave out for any date.")]
    public ProtonPeriod? ReceivedIn { get; init; }

    [Description("First day, with received_in custom.")]
    public DateOnly? From { get; init; }

    [Description("Last day, with received_in custom.")]
    public DateOnly? To { get; init; }

    [Description("Rows to return, 1 to 25 (default 15), newest first. The dataset holds up to 100, for add_up and present_data.")]
    public int? Limit { get; init; }
}

/// <param name="FxRate">Units of <paramref name="Currency"/> per US dollar the payment was converted at, fixed when recorded.</param>
/// <param name="IsInitial">An Execution site's initial payment.</param>
/// <param name="AccountLabel">The account label it is filed under; null for none.</param>
public sealed record PaymentRow(
    long Id,
    string Domain,
    ProtonNamed Project,
    ProtonNamed Client,
    string? InvoiceNumber,
    decimal Amount,
    string Currency,
    decimal AmountUsd,
    DateOnly ReceivedOn,
    PaymentMethod Method,
    string? Reference,
    string? Note,
    bool Voided,
    string? VoidReason,
    decimal FxRate,
    bool IsInitial,
    string? AccountLabel)
{
    public static PaymentRow Of(PaymentResponse p) => new(
        p.Id, p.Domain,
        new ProtonNamed(p.Project.Id, p.Project.Title),
        new ProtonNamed(p.Client.Id, p.Client.DisplayName),
        p.InvoiceNumber, p.Amount, p.Currency, p.AmountUsd, p.ReceivedOn, p.Method,
        p.Reference, ProtonText.Cut(p.Note, 200), p.VoidedAt is not null, ProtonText.Cut(p.VoidReason, 200), p.FxRate, p.IsInitial,
        p.AccountLabel?.Name);
}

public sealed record PaymentList(int Total, int Shown, IReadOnlyList<PaymentRow> Payments);

public sealed class ListPaymentsTool(IPaymentService payments) : ProtonReadTool<PaymentsInput>
{
    public override string Name => "list_payments";

    public override string Description =>
        "Client payments received, newest first, by project, client, invoice or the period they arrived in, with their " +
        "USD value, the rate they were converted at, the account label they are filed under, and why a voided one was voided. " +
        "Amounts are as received: say nothing about TVA in them unless the project's own figures show it bills TVA. " +
        "To total them, use add_up on the dataset.";

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.Of<PaymentsController>(nameof(PaymentsController.List));

    protected override ProtonShown ShownOf(PaymentsInput input, ProtonToolOutput output, ProtonToolContext context)
        => (input switch
        {
            { InvoiceId: { } invoice } => ProtonShown.On(ProtonResultPlace.Of(ProtonRefType.Invoice, invoice)),
            { ProjectId: { } project } => ProtonShown.On(BillingPlaces.PaymentsOf(project, output.ProjectDomain(project, context))),
            { ClientId: { } client } => ProtonShown.On(ProtonResultPlace.Of(ProtonRefType.Client, client, spot: ProtonSpot.ClientBilling)),
            _ => ProtonShown.PerBusiness(
                input.Domain, output, context, d => ProtonResultPlace.OnPage(ProtonPage.Financials, d, ProtonPageTab.Billing, ProtonSpot.FinancialsPayments))
                .NearWhen(true, "the page lists only the latest"),
        }).NearWhen(output.Period is not null, ProtonShown.WithoutFilter);

    protected override async Task<ProtonToolOutput> RunAsync(PaymentsInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var received = input.ReceivedIn is null ? null : context.Period(input.ReceivedIn, input.From, input.To, ProtonPeriod.ThisMonth, maxDays: 3 * 366);
        // a table's worth is read so add_up can total every match; the model is shown the first few
        var query = new PaymentListQuery
        {
            ProjectId = input.ProjectId,
            ClientId = input.ClientId,
            InvoiceId = input.InvoiceId,
            IncludeVoided = input.IncludeVoided,
            Domain = input.Domain.Code(),
            ReceivedFrom = received?.From,
            ReceivedTo = received?.To,
            PageSize = Ui.ProtonDatasets.MaxRows,
        };
        await context.ValidateAsync(query, cancellationToken);
        var page = await payments.ListAsync(query, cancellationToken);

        var rows = page.Items.Take(ProtonText.Limit(input.Limit, 15, 25)).Select(PaymentRow.Of).ToList();
        // a voided payment isn't money received: it stays out of what add_up can total
        var live = page.Items.Where(p => p.VoidedAt is null).ToList();
        return new ProtonToolOutput(
            new PaymentList(page.TotalCount, rows.Count, rows),
            rows.Select(r => new ProtonRef(ProtonRefType.Project, r.Project.Id, r.Project.Name, r.Domain)).Distinct().ToList(),
            received)
        {
            Datasets = Ui.ProtonDatasets.WithRows(BillingDatasets.Payments(live, page.TotalCount - (page.Items.Count - live.Count), received)),
        };
    }
}

public sealed record PaymentInput
{
    [Description("From list_payments.")]
    public required long PaymentId { get; init; }
}

/// <summary>One payment, as GET /api/payments/{id} returns it: what was received, how, and where it is filed.</summary>
public sealed class GetPaymentTool(IPaymentService payments) : ProtonReadTool<PaymentInput>
{
    public override string Name => "get_payment";

    public override string Description =>
        "One client payment: its amount and currency, the rate it was converted at and its USD value, the day received, how, " +
        "its reference and note, the invoice it pays (or on account), whether it is a site's initial payment, the account label " +
        "it is filed under, and whether and why it was voided.";

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.Of<PaymentsController>(nameof(PaymentsController.Get));

    protected override ProtonShown ShownOf(PaymentInput input, ProtonToolOutput output, ProtonToolContext context)
        => ProtonShown.On(ProtonResultPlace.Of(ProtonRefType.Payment, input.PaymentId));

    protected override async Task<ProtonToolOutput> RunAsync(PaymentInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var p = await payments.GetAsync(input.PaymentId, cancellationToken);
        return ProtonToolOutput.Of(PaymentRow.Of(p),
            new ProtonRef(ProtonRefType.Project, p.Project.Id, p.Project.Title, p.Domain),
            new ProtonRef(ProtonRefType.Client, p.Client.Id, p.Client.DisplayName, p.Domain));
    }
}

public sealed record InvoiceInput
{
    [Description("From list_invoices.")]
    public required long InvoiceId { get; init; }
}

public sealed record InvoiceLineRow(int Position, string Description, decimal Amount);

/// <param name="Reminder">An automatic reminder of an overdue invoice, sent by the app.</param>
public sealed record InvoiceDeliveryRow(DeliveryChannel Channel, string? Recipient, DateTime SentAt, string? SentBy, bool Reminder = false);

/// <param name="Total">In <paramref name="Currency"/>, TVA included, as the client is billed.</param>
/// <param name="PaidUsd">Live payments recorded against it.</param>
/// <param name="Balance">In <paramref name="Currency"/>.</param>
/// <param name="Notes">Printed on the invoice for the client.</param>
public sealed record InvoiceDetail(
    long Id,
    string? Number,
    string Domain,
    ProtonNamed Project,
    ProtonNamed Client,
    InvoiceStatus Status,
    bool? Overdue,
    string Currency,
    decimal Total,
    decimal? PaidUsd,
    decimal? Balance,
    DateTime? IssuedAt,
    DateOnly? DueOn,
    int TermsDays,
    DateOnly? SendOn,
    string? BillToName,
    string? Notes,
    DateTime? VoidedAt,
    string? VoidReason,
    string? CreatedBy,
    IReadOnlyList<InvoiceLineRow> Lines,
    IReadOnlyList<InvoiceDeliveryRow> Sent);

/// <summary>One invoice with its lines and deliveries, as GET /api/invoices/{id} returns it.</summary>
public sealed class GetInvoiceTool(IInvoiceService invoices) : ProtonReadTool<InvoiceInput>
{
    public override string Name => "get_invoice";

    public override string Description =>
        "One invoice in full: its lines, total (TVA included), paid and balance, status, dates and terms, who it is billed " +
        "to, the notes printed for the client, why it was voided, and each time it was sent.";

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.Of<InvoicesController>(nameof(InvoicesController.Get));

    protected override ProtonShown ShownOf(InvoiceInput input, ProtonToolOutput output, ProtonToolContext context)
        => ProtonShown.On(ProtonResultPlace.Of(ProtonRefType.Invoice, input.InvoiceId));

    protected override async Task<ProtonToolOutput> RunAsync(InvoiceInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var i = await invoices.GetAsync(input.InvoiceId, cancellationToken);
        return ProtonToolOutput.Of(
            new InvoiceDetail(
                i.Id, i.Number, i.Domain, new ProtonNamed(i.Project.Id, i.Project.Title), new ProtonNamed(i.Client.Id, i.Client.DisplayName),
                i.Status, i.IsOverdue, i.Currency, i.Total, i.Paid, i.Balance, i.IssuedAt, i.DueOn, i.TermsDays, i.SendOn, i.BillToName,
                ProtonText.Cut(i.Notes, 1000), i.VoidedAt, i.VoidReason, i.CreatedBy?.Name,
                i.Lines.Select(l => new InvoiceLineRow(l.Position, ProtonText.Cut(l.Description, 300)!, l.Amount)).ToList(),
                i.Deliveries.Select(d => new InvoiceDeliveryRow(d.Channel, d.Recipient, d.SentAt, null, d.IsReminder)).ToList()),
            new ProtonRef(ProtonRefType.Project, i.Project.Id, i.Project.Title, i.Domain),
            new ProtonRef(ProtonRefType.Client, i.Client.Id, i.Client.DisplayName, i.Domain));
    }
}

public sealed record CompanyOverviewInput
{
    [Description("Default this_month. At most 366 days.")]
    public ProtonPeriod? Period { get; init; }

    public DateOnly? From { get; init; }

    public DateOnly? To { get; init; }
}

/// <summary>One domain in the overview's period, cash basis, in USD.</summary>
/// <param name="PeriodCashProfit">Received less the period's project cost.</param>
/// <param name="Invoiced">Issued in the period.</param>
/// <param name="Outstanding">Unpaid on issued invoices today, whatever the period.</param>
public sealed record DomainOverview(
    string Domain,
    decimal Received,
    decimal Cost,
    decimal PeriodCashProfit,
    int? CashMarginPct,
    int ProjectsWithActivity,
    int ActiveProjects,
    int People,
    int Loggers,
    int ClientsServed,
    int AllClients,
    decimal Invoiced,
    decimal Outstanding,
    IReadOnlyList<string>? UnconvertedCosts,
    IReadOnlyList<UnconvertedInvoicesResponse> UnconvertedInvoices)
{
    public static DomainOverview Of(DomainOverviewResponse d) => new(
        d.Domain, d.Revenue, d.Cost, d.Profit, ProtonAnalysis.Pct(d.Margin), d.ProjectsWithActivity, d.ActiveProjects, d.People, d.Loggers,
        d.ClientsServed, d.AllClients, d.Invoiced, d.Outstanding,
        d.UnconvertedCosts.Count > 0 ? ProtonAnalysis.Unconverted(d.UnconvertedCosts) : null, d.UnconvertedInvoices);
}

/// <param name="SoFar">The period runs to today: its figures are so far.</param>
/// <param name="PeriodCashProfit">Received less project cost, before overhead (the overview's gross profit).</param>
/// <param name="Overhead">Recurring company expenses charged to the period by calendar days, in USD.</param>
/// <param name="OneOffExpenses">One-off company expenses spent in the period, in full on their day, in USD.</param>
/// <param name="UnconvertedOneOffExpenses">One-off expenses with no exchange rate on their day, left out of <paramref name="OneOffExpenses"/>.</param>
/// <param name="Advertising">What the company's Facebook and Instagram ads spent in the period, each day at its rate, in USD: a company expense, never a project's.</param>
/// <param name="UnconvertedAdvertising">Ad spend with no exchange rate on its day, left out of <paramref name="Advertising"/>.</param>
/// <param name="AiMedia">What Higgsfield charged for the media it made for social posts in the period, in USD: a company expense, never a project's.</param>
public sealed record CompanyOverview(
    DateOnly From,
    DateOnly To,
    bool SoFar,
    decimal Received,
    decimal ProjectCost,
    decimal PeriodCashProfit,
    decimal Overhead,
    IReadOnlyList<CurrencyTotalResponse> UnconvertedOverhead,
    decimal OneOffExpenses,
    IReadOnlyList<CurrencyTotalResponse> UnconvertedOneOffExpenses,
    decimal Advertising,
    IReadOnlyList<CurrencyTotalResponse> UnconvertedAdvertising,
    decimal AiMedia,
    decimal Invoiced,
    decimal Outstanding,
    int ProjectsWithActivity,
    int ClientsServed,
    IReadOnlyList<DomainOverview> Domains,
    string Note);

/// <summary>
/// The company overview, as GET /api/company/overview returns it, without the fixed salaries — and therefore without
/// net profit and the total of expenses, which would give the salaries away (gross profit − overhead − one-off expenses
/// − net profit).
/// </summary>
public sealed class GetCompanyOverviewTool(ICompanyOverviewService overview) : ProtonReadTool<CompanyOverviewInput>
{
    public override string Name => "get_company_overview";

    public override string Description =>
        "The whole company's money for a period, in USD, per domain and in total: money received, project cost, cash " +
        "profit (received − project cost, the overview's gross profit), the recurring overhead charged to the period, the " +
        "one-off company expenses spent in it, what the company's ads spent (advertising), what Higgsfield charged for media for social posts (AI media), invoiced, and outstanding today. Net profit and the total of the company's " +
        "expenses (which include salaries) aren't available here.";

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.Of<CompanyOverviewController>(nameof(CompanyOverviewController.Get));

    protected override ProtonShown ShownOf(CompanyOverviewInput input, ProtonToolOutput output, ProtonToolContext context)
        => ProtonShown.On(ProtonResultPlace.ForDays(ProtonPage.CompanyOverview, output.Period));

    protected override async Task<ProtonToolOutput> RunAsync(CompanyOverviewInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var range = context.Period(input.Period, input.From, input.To, ProtonPeriod.ThisMonth);
        var o = await overview.GetAsync(range.From, range.To, cancellationToken);
        return new ProtonToolOutput(
            new CompanyOverview(
                o.From, o.To, o.To >= context.Today, o.Revenue, o.Cost, o.GrossProfit, o.Overhead, o.UnconvertedOverhead,
                o.OneOffExpenses, o.UnconvertedOneOffExpenses, o.Advertising, o.UnconvertedAdvertising, o.AiMedia, o.Invoiced, o.Outstanding, o.ProjectsWithActivity, o.ClientsServed, o.Domains.Select(DomainOverview.Of).ToList(),
                "The Company overview page calls received \"revenue\" and \"collected\", and period cash profit \"gross profit\". " +
                "Salaries, the total of expenses and net profit are not available to Proton; that page shows them."),
            [],
            new DayRange(o.From, o.To));
    }
}
