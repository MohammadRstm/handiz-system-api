using System.Globalization;
using System.Text;
using ID_Indetails.api.Authorization;
using ID_Indetails.api.Business.Auth;
using ID_Indetails.api.Business.Billing;
using ID_Indetails.api.Business.Clients;
using ID_Indetails.api.Business.Finance;
using ID_Indetails.api.Business.Projects;
using ID_Indetails.api.Business.WorkEntries;
using ID_Indetails.api.Constants;
using ID_Indetails.api.DTO.Request.Finance;
using ID_Indetails.api.DTO.Response.Expenses;
using ID_Indetails.api.DTO.Response.Finance;
using ID_Indetails.api.DTO.Response.Projects;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Exceptions.Base;
using ID_Indetails.api.Models;
using ID_Indetails.api.Repositories.Finance.Abstraction;
using ID_Indetails.api.Repositories.MoneySummaries.Abstraction;
using ID_Indetails.api.Repositories.WorkEntries.Abstraction;
using ID_Indetails.api.Services.Auth.Abstraction;
using ID_Indetails.api.Services.Common.Abstraction;
using ID_Indetails.api.Services.Common.Implementation;
using ID_Indetails.api.Services.Finance.Abstraction;
using ID_Indetails.api.Services.MoneySummaries.Abstraction;
using ID_Indetails.api.Services.WorkEntries.Implementation;

namespace ID_Indetails.api.Services.MoneySummaries.Implementation;

/// <summary>
/// Every figure comes from the shared finance calculator and is in USD at the rate of its day; anything with no rate
/// is listed as unconverted. Company overhead is never charged to a domain.
/// </summary>
public sealed class DomainFinanceService(
    ICurrentUser currentUser,
    IPermissionService permissions,
    IMoneySummaryRepository summaries,
    IMoneyRollupService rollups,
    IProjectFinanceService finance,
    IProjectFinanceRepository financeSources,
    IWorkEntryRepository people,
    IClock clock) : IDomainFinanceService
{
    public const int LabourPeople = 10;
    public const int BiggestExpenses = 12;

    public async Task<FinanceOverviewResponse> OverviewAsync(string domain, FinanceOverviewQuery query, CancellationToken cancellationToken = default)
    {
        var loaded = await LoadAsync(domain, cancellationToken);
        var agreed = await AgreedAsync(loaded.Projects, cancellationToken);
        return new FinanceOverviewResponse(
            SummaryOf(domain, loaded, agreed, Period(new FinancePeriodQuery { From = query.From, To = query.To })),
            MonthlyOf(loaded, agreed, query.Months),
            ProjectsOf(loaded),
            BillingOf(loaded, query.Months),
            AttentionOf(domain, loaded),
            ClientsOf(loaded, await summaries.DomainClientsAsync(domain, cancellationToken)));
    }

    public async Task<FinanceSummaryResponse> SummaryAsync(string domain, FinancePeriodQuery query, CancellationToken cancellationToken = default)
    {
        var loaded = await LoadAsync(domain, cancellationToken);
        return SummaryOf(domain, loaded, await AgreedAsync(loaded.Projects, cancellationToken), Period(query));
    }

    private static FinanceSummaryResponse SummaryOf(
        string domain,
        Loaded loaded,
        IReadOnlyList<ExpectedRevenue.Agreed> agreed,
        (DateOnly From, DateOnly To) period)
    {
        var (projects, rollup) = loaded;
        var (from, to) = period;

        // revenue is the money received: it moves as soon as a payment is recorded, whatever the project's progress
        var figures = PeriodMoney.Of(ReceivedOn(projects, rollup), projects.SelectMany(p => rollup.Costs(p.Id)), from, to);
        var clientWork = projects.Where(p => p.BillingType == BillingType.Client).Select(p => rollup.Money(p.Id).Summary).ToList();
        var labourMinutes = projects.SelectMany(p => rollup.Work(p.Id)).Where(w => w.Day >= from && w.Day <= to).Sum(w => w.Minutes);

        return new FinanceSummaryResponse(
            domain,
            from,
            to,
            figures.Received,
            ExpectedRevenue.In(agreed, from, to),
            PeriodCost(figures.Cost),
            figures.Profit,
            figures.Margin,
            UnconvertedOf(PeriodMoney.Unconverted(projects.SelectMany(p => rollup.Unconverted(p.Id)), from, to)),
            projects.Sum(p => rollup.Money(p.Id).UnpricedLabourMinutes),
            clientWork.Count,
            projects.Count - clientWork.Count,
            clientWork.Sum(s => s.Revenue),
            clientWork.Sum(s => s.Profit),
            projects.Where(p => p.BillingType == BillingType.Internal).Sum(p => rollup.Money(p.Id).Summary.Cost),
            projects.Where(p => p.BillingType == BillingType.Client)
                .Sum(p => Math.Max(0, rollup.Money(p.Id).Summary.Revenue - rollup.Payments.Where(x => x.ProjectId == p.Id).Sum(x => x.NetUsd))),
            rollup.Position(rollup.Billing(projects)),
            labourMinutes,
            // the TVA clients paid in the period: collected for the state, never revenue
            PeriodMoney.Received(rollup.Payments.Where(p => projects.Any(x => x.Id == p.ProjectId)).Select(p => (p.ReceivedOn, p.TvaUsd)), from, to));
    }

    public async Task<IReadOnlyList<FinanceMonthResponse>> MonthlyAsync(string domain, FinanceMonthsQuery query, CancellationToken cancellationToken = default)
    {
        var loaded = await LoadAsync(domain, cancellationToken);
        return MonthlyOf(loaded, await AgreedAsync(loaded.Projects, cancellationToken), query.Months);
    }

    private IReadOnlyList<FinanceMonthResponse> MonthlyOf(Loaded loaded, IReadOnlyList<ExpectedRevenue.Agreed> agreed, int months)
    {
        var (projects, rollup) = loaded;
        var received = ReceivedOn(projects, rollup);
        var costs = projects.SelectMany(p => rollup.Costs(p.Id)).ToList();
        var unconverted = projects.SelectMany(p => rollup.Unconverted(p.Id)).ToList();

        return Months(months)
            .Select(month =>
            {
                var end = month.AddMonths(1).AddDays(-1);
                var period = PeriodMoney.Of(received, costs, month, end);
                var cost = PeriodCost(period.Cost);
                return new FinanceMonthResponse(
                    month, period.Received, ExpectedRevenue.In(agreed, month, end), cost.Labour, cost.Expenses, cost.Materials, cost.GroundLabour,
                    cost.Total, period.Profit, UnconvertedOf(PeriodMoney.Unconverted(unconverted, month, end)));
            })
            .ToList();
    }

    /// <summary>
    /// What the client projects agreed, dated: payments and fees as they were set or changed (an Execution site's fee, set
    /// by agreeing a BOQ, with its supervision on top at the rate it has now; its permits as they are).
    /// </summary>
    private async Task<IReadOnlyList<ExpectedRevenue.Agreed>> AgreedAsync(IReadOnlyCollection<Project> projects, CancellationToken cancellationToken)
    {
        var client = projects.Where(p => p.BillingType == BillingType.Client).ToDictionary(p => p.Id);
        var ids = client.Keys.ToList();
        decimal WithSupervision(AgreedChangeRow change, decimal amount)
            => change.Kind == ActivityEventKinds.ProjectFeeSet ? amount * (1 + (client[change.ProjectId].SupervisionRate ?? 0)) : amount;
        var agreed = (await summaries.AgreedChangesAsync(ids, cancellationToken))
            .Select(c => ExpectedRevenue.Change(
                clock.ToCompanyDate(c.OccurredAt),
                WithSupervision(c, c.Amount),
                c.PrevAmount is { } previous ? WithSupervision(c, previous) : null))
            .ToList();

        return agreed;
    }

    /// <summary>The domain's live payments as dated USD amounts, for revenue.</summary>
    private static IReadOnlyList<(DateOnly Day, decimal Usd)> ReceivedOn(IReadOnlyCollection<Project> projects, MoneyRollup rollup)
    {
        var ids = projects.Select(p => p.Id).ToHashSet();
        return rollup.Payments.Where(p => ids.Contains(p.ProjectId)).Select(p => (p.ReceivedOn, p.NetUsd)).ToList();
    }

    public async Task<(string FileName, string Csv)> ExportProjectsAsync(
        string domain,
        FinancePeriodQuery query,
        CancellationToken cancellationToken = default)
    {
        var loaded = await LoadAsync(domain, cancellationToken);
        var projects = ProjectsOf(loaded);
        var period = SummaryOf(domain, loaded, await AgreedAsync(loaded.Projects, cancellationToken), Period(query));
        static string Pct(decimal? margin) => margin is { } m ? (m * 100).ToString("0.0", CultureInfo.InvariantCulture) : string.Empty;

        var csv = new StringBuilder();
        Csv.Line(csv, "Project", "Code", "Client", "Status", "Billing", "Revenue", "Currency", "Hours", "Labour cost", "Expenses", "Site expenses",
            "Ground labour", "Total cost", "Profit", "Margin %");
        foreach (var p in projects.Projects)
        {
            Csv.Line(
                csv,
                p.Title,
                p.Code,
                p.ClientName ?? "Internal",
                p.Status.ToString().ToLowerInvariant(),
                p.BillingType == BillingType.Client ? "Client" : "Internal",
                Csv.Money(p.Revenue),
                PaymentRules.BaseCurrency,
                p.Hours.ToString("0.00", CultureInfo.InvariantCulture),
                Csv.Money(p.Cost.Labour),
                Csv.Money(p.Cost.Expenses),
                Csv.Money(p.Cost.SiteExpenses),
                Csv.Money(p.Cost.GroundLabour),
                Csv.Money(p.Cost.Total),
                Csv.Money(p.Profit),
                p.MarginKnown ? Pct(p.Margin) : string.Empty);
        }

        csv.AppendLine();
        Csv.Line(csv, "Period", $"{period.From:yyyy-MM-dd} to {period.To:yyyy-MM-dd}");
        Csv.Line(csv, "Revenue received", Csv.Money(period.Revenue));
        Csv.Line(csv, "Total cost", Csv.Money(period.Cost.Total));
        Csv.Line(csv, "Net profit", Csv.Money(period.Profit));
        Csv.Line(csv, "Margin %", Pct(period.Margin));

        return ($"financials-{domain}-{period.From:yyyy-MM-dd}-to-{period.To:yyyy-MM-dd}.csv", csv.ToString());
    }

    public async Task<FinanceProjectsResponse> ProjectsAsync(string domain, CancellationToken cancellationToken = default)
        => ProjectsOf(await LoadAsync(domain, cancellationToken));

    private static FinanceProjectsResponse ProjectsOf(Loaded loaded)
    {
        var (projects, rollup) = loaded;
        var rows = projects
            .Select(p =>
            {
                var money = rollup.Money(p.Id);
                var s = money.Summary;
                return new FinanceProjectResponse(
                    p.Id,
                    p.Title,
                    ProjectCodeRules.Full(p.ProjectCode, p.BuildingCode),
                    ClientName(p),
                    p.Status,
                    p.BillingType,
                    s.Revenue,
                    s.RecognisedToDate,
                    MoneyRollup.Hours(money.LabourMinutes),
                    MoneyRollup.CostOf(money.Costs, money.UnpricedLabourMinutes),
                    s.Profit,
                    s.Margin,
                    s.MarginKnown,
                    s.Projected is { } x ? new ProjectProjectionResponse(x.Cost, x.Profit, x.Margin) : null,
                    s.CostPerHour);
            })
            .OrderByDescending(r => r.Profit)
            .ToList();

        var client = rows.Where(r => r.BillingType == BillingType.Client).ToList();
        return new FinanceProjectsResponse(
            rows,
            new FinanceProjectTotalsResponse(
                client.Count,
                rows.Count - client.Count,
                client.Sum(r => r.Revenue),
                client.Sum(r => r.Cost.Total),
                client.Sum(r => r.Profit),
                rows.Where(r => r.BillingType == BillingType.Internal).Sum(r => r.Cost.Total),
                rows.Sum(r => r.Cost.Total),
                Unconverted(projects.SelectMany(p => rollup.Money(p.Id).Costs.Unconverted))));
    }

    public async Task<FinanceBillingResponse> BillingAsync(string domain, FinanceMonthsQuery query, CancellationToken cancellationToken = default)
        => BillingOf(await LoadAsync(domain, cancellationToken), query.Months);

    private FinanceBillingResponse BillingOf(Loaded loaded, int months)
    {
        var (projects, rollup) = loaded;
        var byId = projects.ToDictionary(p => p.Id);
        var today = rollup.Today;

        var issued = rollup.Invoices.Where(i => i.IsIssued && !i.IsVoided).ToList();
        var monthly = Months(months)
            .Select(month => new BillingMonthResponse(
                month,
                issued.Where(i => Recognition.MonthOf(clock.ToCompanyDate(rollup.InvoiceRow(i.Id).IssuedAt!.Value)) == month).Sum(i => i.Total),
                rollup.Payments.Where(p => Recognition.MonthOf(p.ReceivedOn) == month).Sum(p => p.AmountUsd)))
            .ToList();

        var byClient = projects
            .Where(p => p.ClientId is not null)
            .GroupBy(p => p.ClientId!.Value)
            .Select(g => (Client: g.First(), Billing: rollup.Billing(g)))
            .Where(x => x.Billing.Invoiced > 0 || x.Billing.Drafts > 0)
            .Select(x => new ClientBillingResponse(
                x.Client.ClientId!.Value, ClientName(x.Client)!, x.Billing.Revenue, x.Billing.Invoiced, x.Billing.Received,
                x.Billing.Outstanding, x.Billing.Overdue))
            .OrderByDescending(c => c.Outstanding)
            .ToList();

        var open = rollup.Invoices
            .Where(i => i.IsOpen)
            .OrderBy(i => i.DueOn)
            .Select(i => new OpenInvoiceResponse(
                i.Id,
                rollup.InvoiceRow(i.Id).Number,
                i.ProjectId,
                byId[i.ProjectId].Title,
                ClientName(byId[i.ProjectId]) ?? string.Empty,
                i.DueOn,
                i.Balance,
                i.IsOverdue(today),
                i.DueOn is { } due && due < today ? today.DayNumber - due.DayNumber : 0))
            .ToList();

        return new FinanceBillingResponse(
            rollup.Position(rollup.Billing(projects)),
            ProjectBilling.Aging(rollup.Invoices, today).Select(a => new AgingResponse(a.FromDays, a.ToDays, a.Amount, a.Count)).ToList(),
            monthly,
            byClient,
            rollup.Payments.GroupBy(p => p.Method).Select(g => new MethodTotalResponse(g.Key, g.Sum(p => p.AmountUsd)))
                .OrderByDescending(m => m.Amount).ToList(),
            open,
            rollup.UnconvertedInvoices());
    }

    public async Task<IReadOnlyList<FinanceClientResponse>> ClientsAsync(string domain, CancellationToken cancellationToken = default)
    {
        var loaded = await LoadAsync(domain, cancellationToken);
        return ClientsOf(loaded, await summaries.DomainClientsAsync(domain, cancellationToken));
    }

    private static IReadOnlyList<FinanceClientResponse> ClientsOf(Loaded loaded, IReadOnlyList<Client> clients)
    {
        var (projects, rollup) = loaded;
        var byClient = projects.Where(p => p.ClientId is not null).ToLookup(p => p.ClientId!.Value);

        return clients
            .Where(c => byClient[c.Id].Any())
            .Select(c => new FinanceClientResponse(
                c.Id, ClientRules.DisplayName(c.Name, c.Organisation), c.Label, c.ArchivedAt is not null, rollup.ClientMoney(byClient[c.Id].ToList())))
            .OrderByDescending(c => c.Money.Revenue)
            .ToList();
    }

    public async Task<FinanceCostsResponse> CostsAsync(string domain, FinancePeriodQuery query, CancellationToken cancellationToken = default)
    {
        var (from, to) = Period(query);
        var (projects, rollup) = await LoadAsync(domain, cancellationToken);
        var ids = projects.Select(p => p.Id).ToList();
        var titles = projects.ToDictionary(p => p.Id, p => p.Title);
        var rates = new ExchangeRateTable(await financeSources.ExchangeRatesAsync(cancellationToken));

        var work = (await financeSources.WorkEntriesAsync(ids, cancellationToken))
            .Where(e => clock.ToCompanyDate(e.StartedAt) is var day && day >= from && day <= to)
            .Select(e => new WorkRow(e.Id, e.UserId, e.ProjectId, e.StartedAt, e.StartedAt.AddMinutes(e.Minutes), e.Minutes, e.StartedAt))
            .ToList();
        var pricer = await LabourPricer.LoadAsync(financeSources, finance, work, clock, cancellationToken);
        var names = (await people.PeopleAsync(work.Select(w => w.UserId).Distinct().ToList(), cancellationToken)).ToDictionary(p => p.Id, p => p.Name);
        var labour = work
            .GroupBy(w => w.UserId)
            .Select(g => (UserId: g.Key, Cost: pricer.Price(g), Minutes: g.Sum(w => w.Minutes)))
            .ToList();

        var expenses = (await summaries.ExpensesAsync(ids, from, to, cancellationToken))
            .Select(x => new ExpenseItemResponse(
                x.Id, x.ProjectId, titles[x.ProjectId], x.Label, x.Category, x.SpentOn, x.Amount, x.Currency, rates.ToUsd(x.Amount, x.Currency, x.SpentOn)))
            .ToList();

        return new FinanceCostsResponse(
            from,
            to,
            PeriodCost(PeriodMoney.Costs(projects.SelectMany(p => rollup.Costs(p.Id)), from, to)),
            labour
                .OrderByDescending(l => l.Cost.Usd)
                .Take(LabourPeople)
                .Select(l => new PersonCostResponse(
                    l.UserId,
                    names.GetValueOrDefault(l.UserId, string.Empty),
                    l.Cost.Usd,
                    l.Cost.Unconverted.Select(u => new CurrencyTotalResponse(u.Currency, u.Amount)).ToList(),
                    l.Minutes))
                .ToList(),
            expenses
                .Where(x => x.Usd is not null)
                .GroupBy(x => x.Category)
                .Select(g => new CategoryCostResponse(g.Key, g.Sum(x => x.Usd!.Value)))
                .OrderByDescending(c => c.Usd)
                .ToList(),
            expenses.OrderByDescending(x => x.Usd ?? -1).Take(BiggestExpenses).ToList(),
            UnconvertedOf(PeriodMoney.Unconverted(projects.SelectMany(p => rollup.Unconverted(p.Id)), from, to)));
    }

    public async Task<IReadOnlyList<MoneyAttentionResponse>> AttentionAsync(string domain, CancellationToken cancellationToken = default)
        => AttentionOf(domain, await LoadAsync(domain, cancellationToken));

    public async Task<IReadOnlyList<ExpenseEntryResponse>> ExpenseEntriesAsync(
        string domain,
        DateOnly? from,
        DateOnly to,
        CancellationToken cancellationToken = default)
    {
        (await permissions.GetAccessAsync(currentUser.Id, cancellationToken)).Require(PermissionCodes.FinancialView);
        await CheckDomainAsync(domain, cancellationToken);
        var titles = (await summaries.DomainProjectsAsync(domain, cancellationToken)).ToDictionary(p => p.Id, p => p.Title);
        var rates = new ExchangeRateTable(await financeSources.ExchangeRatesAsync(cancellationToken));
        var first = from ?? DateOnly.MinValue;
        var entries = domain == DomainCodes.Design
            ? (await summaries.ExpensesAsync(titles.Keys, first, to, cancellationToken)).Select(x => new ExpenseEntryResponse(
                x.Id, x.ProjectId, titles[x.ProjectId], x.Label, x.Category, x.SpentOn, x.Amount, x.Currency,
                rates.ToUsd(x.Amount, x.Currency, x.SpentOn), x.Note))
            : (await summaries.SiteExpensesAsync(titles.Keys, first, to, cancellationToken)).Select(x => new ExpenseEntryResponse(
                x.Id, x.ProjectId, titles[x.ProjectId], x.Name, x.Category, x.SpentOn, x.Total, x.Currency,
                rates.ToUsd(x.Total, x.Currency, x.SpentOn), x.Note));
        return entries.OrderByDescending(e => e.Usd).ThenByDescending(e => e.SpentOn).ThenBy(e => e.Id).ToList();
    }

    public async Task<IReadOnlyList<MoneyAttentionResponse>> EveryAttentionAsync(string domain, CancellationToken cancellationToken = default)
        => EveryAttentionOf(domain, await LoadAsync(domain, cancellationToken));

    private static IReadOnlyList<MoneyAttentionResponse> AttentionOf(string domain, Loaded loaded)
        => EveryAttentionOf(domain, loaded).Take(MoneyAttention.MaxItems).ToList();

    private static IReadOnlyList<MoneyAttentionResponse> EveryAttentionOf(string domain, Loaded loaded)
    {
        var rollup = loaded.Rollup;
        var projects = loaded.Projects.OrderBy(p => p.StartDate).ThenBy(p => p.Id).ToList();
        var byId = projects.ToDictionary(p => p.Id);
        var facts = projects
            .Select(p =>
            {
                var summary = rollup.Money(p.Id).Summary;
                var billing = rollup.Billing([p]);
                return new MoneyAttention.Project(
                    p.Id, p.Status, p.BillingType == BillingType.Client, summary.Revenue, summary.Cost, billing.Outstanding, billing.Overdue);
            })
            .ToList();

        return MoneyAttention.All(facts, rollup.Invoices, rollup.Today, MoneyAttention.WarnsOnCost(domain))
            .Select(i => new MoneyAttentionResponse(
                i.Kind,
                i.ProjectId,
                byId[i.ProjectId].Title,
                ClientName(byId[i.ProjectId]),
                i.InvoiceId,
                i.InvoiceId is { } id ? rollup.InvoiceRow(id).Number : null,
                i.DaysOverdue,
                i.Amount,
                i.Revenue,
                i.UsedPct))
            .ToList();
    }

    public async Task<FinanceProjectPeriodsResponse> ProjectPeriodsAsync(
        string domain,
        IReadOnlyList<FinancePeriodQuery> periods,
        CancellationToken cancellationToken = default)
    {
        var ranges = periods.Select(Period).ToList();
        var (projects, rollup) = await LoadAsync(domain, cancellationToken);
        var agreed = await AgreedAsync(projects, cancellationToken);
        var payments = rollup.Payments.ToLookup(p => p.ProjectId);

        // the same figures as SummaryAsync, per project: payments on the day they arrived, costs dated in the period
        FinanceProjectPeriodMoneyResponse MoneyOf(Project project, DateOnly from, DateOnly to)
        {
            var period = PeriodMoney.Of(payments[project.Id].Select(p => (p.ReceivedOn, p.NetUsd)), rollup.Costs(project.Id), from, to);
            return new FinanceProjectPeriodMoneyResponse(
                from, to, period.Received, PeriodCost(period.Cost), period.Profit, PeriodMoney.Unconverted(rollup.Unconverted(project.Id), from, to).Count > 0);
        }

        var received = ReceivedOn(projects, rollup);
        var costs = projects.SelectMany(p => rollup.Costs(p.Id)).ToList();
        var unconverted = projects.SelectMany(p => rollup.Unconverted(p.Id)).ToList();
        return new FinanceProjectPeriodsResponse(
            domain,
            ranges
                .Select(r =>
                {
                    var period = PeriodMoney.Of(received, costs, r.From, r.To);
                    return new FinanceDomainPeriodResponse(
                        r.From, r.To, period.Received, ExpectedRevenue.In(agreed, r.From, r.To), PeriodCost(period.Cost), period.Profit, period.Margin,
                        UnconvertedOf(PeriodMoney.Unconverted(unconverted, r.From, r.To)));
                })
                .ToList(),
            projects
                .OrderBy(p => p.Title, StringComparer.OrdinalIgnoreCase)
                .Select(p => new FinanceProjectPeriodResponse(
                    p.Id, p.Title, p.Status, p.BillingType, ranges.Select(r => MoneyOf(p, r.From, r.To)).ToList()))
                .ToList());
    }

    /// <summary>A domain's projects and their money, loaded once for every figure a call returns.</summary>
    private sealed record Loaded(IReadOnlyList<Project> Projects, MoneyRollup Rollup);

    private async Task<Loaded> LoadAsync(string domain, CancellationToken cancellationToken)
    {
        (await permissions.GetAccessAsync(currentUser.Id, cancellationToken)).Require(PermissionCodes.FinancialView);
        await CheckDomainAsync(domain, cancellationToken);
        var projects = await summaries.DomainProjectsAsync(domain, cancellationToken);
        return new Loaded(projects, await rollups.LoadAsync(projects, cancellationToken));
    }

    /// <summary>Money is shown per domain; a domain the caller can't see is not found.</summary>
    private async Task CheckDomainAsync(string domain, CancellationToken cancellationToken)
    {
        var actor = await permissions.GetAccessAsync(currentUser.Id, cancellationToken);
        if (!DomainCodes.IsBusiness(domain) || !actor.CanSee(domain))
        {
            throw new NotFoundException("Domain not found.");
        }
    }

    private (DateOnly From, DateOnly To) Period(FinancePeriodQuery query)
    {
        var today = clock.CompanyToday;
        var to = query.To is { } t && t < today ? t : today;
        var from = query.From ?? WorkStats.QuarterStartOf(to);
        return (from > to ? to : from, to);
    }

    /// <summary>The given number of months, oldest first, ending with this one.</summary>
    private IReadOnlyList<DateOnly> Months(int count)
    {
        var current = Recognition.MonthOf(clock.CompanyToday);
        return Enumerable.Range(0, count).Select(i => current.AddMonths(i - count + 1)).ToList();
    }

    private static string? ClientName(Project p) => p.Client is { } c ? ClientRules.DisplayName(c.Name, c.Organisation) : null;

    private static PeriodCostResponse PeriodCost(PeriodMoney.CostTotals c)
        => new(Rounded(c.Labour), Rounded(c.Expenses), Rounded(c.SiteExpenses), Rounded(c.GroundLabour), Rounded(c.Total));

    private static decimal Rounded(decimal amount) => PeriodMoney.Round(amount);

    private static IReadOnlyList<UnconvertedCostResponse> Unconverted(IEnumerable<ProjectFinance.UnconvertedCost> costs)
        => UnconvertedOf(costs
            .GroupBy(u => (u.Source, Currency: u.Currency.ToUpperInvariant()))
            .Select(g => new ProjectFinance.UnconvertedCost(g.Key.Source, g.Key.Currency, g.Sum(u => u.Amount))));

    private static IReadOnlyList<UnconvertedCostResponse> UnconvertedOf(IEnumerable<ProjectFinance.UnconvertedCost> costs)
        => costs.Select(u => new UnconvertedCostResponse(u.Source, u.Currency, u.Amount)).ToList();
}
