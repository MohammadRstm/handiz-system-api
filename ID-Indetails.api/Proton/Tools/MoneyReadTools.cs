using System.ComponentModel;
using ID_Indetails.api.Business.Proton;
using ID_Indetails.api.Business.Reports;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Controllers;
using ID_Indetails.api.DTO.Request.Billing;
using ID_Indetails.api.DTO.Request.Clients;
using ID_Indetails.api.DTO.Request.Finance;
using ID_Indetails.api.DTO.Response.Finance;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Proton.Actions;
using ID_Indetails.api.Proton.Ui;
using ID_Indetails.api.Services.Billing.Abstraction;
using ID_Indetails.api.Services.Boa.Abstraction;
using ID_Indetails.api.Services.Clients.Abstraction;
using ID_Indetails.api.Services.Company.Abstraction;
using ID_Indetails.api.Services.Expenses.Abstraction;
using ID_Indetails.api.Services.MoneySummaries.Abstraction;
using ID_Indetails.api.Services.Projects.Abstraction;
using ID_Indetails.api.Validators.Finance;

namespace ID_Indetails.api.Proton.Tools;

public sealed record BlockedChangeIdInput
{
    [Description("The refused change's id: on the change blocked notification (get_my_notifications), or given by the user.")]
    public required long ChangeId { get; init; }
}

/// <param name="Summary">What the change was, in words.</param>
/// <param name="ProfitNow">The project's profit today: what forcing it would cut into.</param>
public sealed record BlockedChangeRead(
    long Id,
    long ProjectId,
    string ProjectTitle,
    string Domain,
    BlockedChangeKind Kind,
    string Summary,
    BlockedChangeStatus Status,
    string RequestedBy,
    DateTime RequestedAt,
    string? DecidedBy,
    DateTime? DecidedAt,
    decimal ProfitNow,
    string Note);

/// <summary>
/// One change the profit floor refused, as GET /api/blocked-changes/{id} returns it. A held pay change is left out: pay
/// never reaches Proton. There is no list endpoint: the refused changes are found from their notifications.
/// </summary>
public sealed class GetBlockedChangeTool(IBlockedChangeService changes) : ProtonReadTool<BlockedChangeIdInput>
{
    public override string Name => "get_blocked_change";

    public override string Description =>
        "One change the profit floor refused (a cost, a payment change, a Design VO, hours waiting for a department...): " +
        "what it was, on which project, who asked and when, whether it is still waiting, was forced or dismissed, and the " +
        "project's profit today. Its id is on the change blocked notification. A held pay change can't be read here.";

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.Of<BlockedChangesController>(nameof(BlockedChangesController.Get));

    protected override ProtonShown ShownOf(BlockedChangeIdInput input, ProtonToolOutput output, ProtonToolContext context)
        => ProtonShown.On(ProtonResultPlace.Of(ProtonRefType.BlockedChange, input.ChangeId));

    protected override async Task<ProtonToolOutput> RunAsync(BlockedChangeIdInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var c = await changes.GetAsync(input.ChangeId, cancellationToken);
        if (c.Kind == BlockedChangeKind.PayChange)
        {
            throw new ProtonToolInputException("A held pay change is seen and decided in the app by a super admin: pay never reaches Proton.");
        }

        return ProtonToolOutput.Of(
            new BlockedChangeRead(
                c.Id, c.ProjectId, c.ProjectTitle, c.Domain, c.Kind, c.Summary, c.Status, c.RequestedBy.Name, c.RequestedAt,
                c.DecidedBy?.Name, c.DecidedAt, c.ProfitNow,
                "Pending changes wait for someone with financial access to force them (once) or dismiss them: propose_blocked_change."),
            new ProtonRef(ProtonRefType.Project, c.ProjectId, c.ProjectTitle, c.Domain));
    }
}

/// <param name="Amount">USD, net of TVA: a Design project's agreed payment, an Execution site's project fee.</param>
/// <param name="PreviousAmount">Empty for the payment agreed at the start.</param>
public sealed record PaymentChangeRow(
    DateTime ChangedAt,
    decimal Amount,
    decimal? PreviousAmount,
    decimal? TvaPct,
    decimal? PreviousTvaPct,
    decimal? SupervisionPct,
    decimal? PreviousSupervisionPct,
    decimal? Permits,
    decimal? PreviousPermits,
    string Description,
    string? ChangedBy);

public sealed record PaymentHistory(long ProjectId, string Title, string Domain, IReadOnlyList<PaymentChangeRow> Changes, string Note);

/// <summary>Every change of a project's agreed payment, as GET /api/projects/{id}/payment-changes returns it, newest first.</summary>
public sealed class GetPaymentHistoryTool(IProjectService projects) : ProtonReadTool<ProjectIdInput>
{
    public const int MaxRows = 50;

    public override string Name => "get_payment_history";

    public override string Description =>
        "The history of a project's price: every change of its agreed payment, newest first, with the amount before and after (USD, net " +
        "of TVA), the TVA rate, on Execution sites the supervision rate and permits, why it changed, who changed it and when. Use it for " +
        "\"has the price changed\", \"what was agreed at first\", \"who raised the fee\".";

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.Of<ProjectsController>(nameof(ProjectsController.PaymentChanges));

    protected override ProtonShown ShownOf(ProjectIdInput input, ProtonToolOutput output, ProtonToolContext context)
        => ProtonShown.On(ProtonResultPlace.OnSurface(
            ProtonSurface.PaymentHistory, input.ProjectId, domain: output.ProjectDomain(input.ProjectId, context)));

    protected override async Task<ProtonToolOutput> RunAsync(ProjectIdInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var project = await projects.GetAsync(input.ProjectId, cancellationToken);
        var changes = await projects.PaymentChangesAsync(project.Id, cancellationToken);
        var rows = changes.Take(MaxRows).Select(c => new PaymentChangeRow(
            c.ChangedAt, c.Amount, c.PreviousAmount, MoneyReadText.Pct(c.TvaRate), MoneyReadText.Pct(c.PreviousTvaRate),
            MoneyReadText.Pct(c.SupervisionRate), MoneyReadText.Pct(c.PreviousSupervisionRate), c.Permits, c.PreviousPermits,
            c.Description, c.ChangedBy?.Name)).ToList();
        var note = project.Domain == DomainCodes.Design
            ? "A Design project's agreed payment is typed in; each change says why."
            : "An Execution site's work price is set by agreeing its BOQ and VOs; these rows are its fee, supervision rate, TVA and permits.";
        return ProtonToolOutput.Of(
            new PaymentHistory(project.Id, project.Title, project.Domain, rows,
                changes.Count > MaxRows ? $"{note} The {MaxRows} latest of {changes.Count} changes." : note),
            new ProtonRef(ProtonRefType.Project, project.Id, project.Title, project.Domain));
    }
}

public sealed record BillingOverviewInput
{
    public required ProtonDomain Domain { get; init; }

    [Description("Months of invoiced against collected, ending with this one, 2 to 36 (default 12).")]
    public int? Months { get; init; }
}

public sealed record BillingMonthRow(DateOnly Month, decimal Invoiced, decimal Collected);

public sealed record ClientBillingRow(long ClientId, string Client, decimal AgreedWithTva, decimal Invoiced, decimal Received, decimal Outstanding, decimal Overdue);

public sealed record OpenInvoiceRow(long InvoiceId, string? Number, long ProjectId, string Project, string Client, DateOnly? DueOn, decimal Balance, int DaysOverdue);

public sealed record BillingOverview(
    string Domain,
    BillingPosition Position,
    IReadOnlyList<AgingResponse> Aging,
    IReadOnlyList<BillingMonthRow> Monthly,
    IReadOnlyList<ClientBillingRow> ByClient,
    IReadOnlyList<MethodTotalResponse> ByMethod,
    IReadOnlyList<OpenInvoiceRow> OpenInvoices,
    IReadOnlyList<UnconvertedInvoicesResponse> UnconvertedInvoices,
    string Note);

/// <summary>Financials' billing and collections tab, as GET /api/finance/{domain}/billing returns it, in USD.</summary>
public sealed class GetBillingOverviewTool(IDomainFinanceService finance) : ProtonReadTool<BillingOverviewInput>
{
    public const int MaxClients = 15;

    public const int MaxOpenInvoices = 25;

    public override string Name => "get_billing_overview";

    public override string Description =>
        "A domain's billing and collections today, in USD, TVA included as the client is billed: the billing position, " +
        "what clients owe by age past the due date, invoiced against collected by month, each client's billing (most " +
        "billed first), payments by method, and the open invoices soonest due first.";

    // every invoice and payment of the business: one of the few larger reads a question may make
    public override bool Heavy => true;

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.Of<FinanceController>(nameof(FinanceController.Billing));

    protected override ProtonShown ShownOf(BillingOverviewInput input, ProtonToolOutput output, ProtonToolContext context)
        => ProtonShown.On(ProtonResultPlace.OnPage(
            ProtonPage.Financials, input.Domain.Code(), ProtonPageTab.Billing, ProtonSpot.FinancialsBillingFigures));

    protected override async Task<ProtonToolOutput> RunAsync(BillingOverviewInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var query = new FinanceMonthsQuery { Months = Math.Clamp(input.Months ?? 12, 2, FinanceMonthsQueryValidator.MaxMonths) };
        await context.ValidateAsync(query, cancellationToken);
        var b = await finance.BillingAsync(input.Domain.Code(), query, cancellationToken);
        var clients = b.ByClient.Take(MaxClients)
            .Select(c => new ClientBillingRow(c.ClientId, c.Name, c.Value, c.Invoiced, c.Received, c.Outstanding, c.Overdue)).ToList();
        var open = b.OpenInvoices.Take(MaxOpenInvoices)
            .Select(i => new OpenInvoiceRow(i.Id, i.Number, i.ProjectId, i.ProjectTitle, i.ClientName, i.DueOn, i.Balance, i.DaysOverdue)).ToList();
        var notes = new List<string>
        {
            "Aging: from_days to to_days past the due date; to_days 0 is not yet due, an empty to_days is open-ended.",
        };
        if (b.ByClient.Count > MaxClients)
        {
            notes.Add($"The {MaxClients} clients billed most of {b.ByClient.Count}.");
        }

        if (b.OpenInvoices.Count > MaxOpenInvoices)
        {
            notes.Add($"The {MaxOpenInvoices} open invoices due soonest of {b.OpenInvoices.Count}.");
        }

        return ProtonToolOutput.Of(
            new BillingOverview(
                input.Domain.Code(), BillingPosition.Of(b.Position), b.Aging, b.Monthly.Select(m => new BillingMonthRow(m.Month, m.Invoiced, m.Collected)).ToList(),
                clients, b.ByMethod, open, b.UnconvertedInvoices, string.Join(" ", notes)),
            [.. clients.Select(c => new ProtonRef(ProtonRefType.Client, c.ClientId, c.Client)),
                .. open.DistinctBy(i => i.ProjectId).Select(i => new ProtonRef(ProtonRefType.Project, i.ProjectId, i.Project, input.Domain.Code()))]);
    }
}

public sealed record BigExpenseRow(long ExpenseId, long ProjectId, string Project, string Label, string Category, DateOnly SpentOn, decimal Amount, string Currency, decimal? Usd);

public sealed record CategoryCostRow(string Category, decimal Usd);

public sealed record DomainCosts(
    string Domain,
    DateOnly From,
    DateOnly To,
    bool SoFar,
    PeriodCost BySource,
    IReadOnlyList<CategoryCostRow> ExpensesByCategory,
    IReadOnlyList<BigExpenseRow> BiggestExpenses,
    IReadOnlyList<string>? Unconverted,
    string Note);

/// <summary>
/// Financials' costs tab, as GET /api/finance/{domain}/costs returns it, without its labour by person: a person's labour
/// cost is their pay.
/// </summary>
public sealed class GetDomainCostsTool(IDomainFinanceService finance) : ProtonReadTool<DomainFinanceInput>
{
    public override string Name => "get_domain_costs";

    public override string Description =>
        "A domain's costs for a period, in USD: by source (labour, expenses, site expenses, ground labour), expenses by " +
        "category, and the 12 biggest expenses with their project (list_domain_expenses has them all). Labour is one total: what each person cost isn't available.";

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.Of<FinanceController>(nameof(FinanceController.Costs));

    protected override ProtonShown ShownOf(DomainFinanceInput input, ProtonToolOutput output, ProtonToolContext context)
        => ProtonShown.On(ProtonResultPlace.ForDays(
            ProtonPage.Financials, output.Period, input.Domain.Code(), ProtonPageTab.Costs, ProtonSpot.FinancialsCostCharts));

    protected override async Task<ProtonToolOutput> RunAsync(DomainFinanceInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var range = context.Period(input.Period, input.From, input.To, ProtonPeriod.ThisQuarter, maxDays: 3 * 366);
        var query = new FinancePeriodQuery { From = range.From, To = range.To };
        await context.ValidateAsync(query, cancellationToken);
        var c = await finance.CostsAsync(input.Domain.Code(), query, cancellationToken);
        var biggest = c.BiggestExpenses
            .Select(e => new BigExpenseRow(e.Id, e.ProjectId, e.ProjectTitle, e.Label, e.Category, e.SpentOn, e.Amount, e.Currency, e.Usd)).ToList();
        return new ProtonToolOutput(
            new DomainCosts(
                input.Domain.Code(), c.From, c.To, c.To >= context.Today, PeriodCost.Of(c.BySource),
                c.ExpensesByCategory.Select(e => new CategoryCostRow(e.Category, e.Usd)).ToList(), biggest,
                c.Unconverted.Count > 0 ? ProtonAnalysis.Unconverted(c.Unconverted) : null,
                "Each cost is in USD at the rate of its day; costs with no rate are listed apart, not counted. An expense's usd is empty when its day has no rate. " +
                "biggest_expenses are only the 12 biggest: list_domain_expenses has every one, by category or project."),
            biggest.DistinctBy(e => e.ProjectId).Select(e => new ProtonRef(ProtonRefType.Project, e.ProjectId, e.Project, input.Domain.Code())).ToList(),
            new DayRange(c.From, c.To));
    }
}

public sealed record ClientsOverviewInput
{
    [Description("design or execution. Leave out for every domain the user sees.")]
    public ProtonDomain? Domain { get; init; }
}

public sealed record ClientAddedRow(long ClientId, string Name, DateTime AddedAt);

/// <param name="Total">Clients on the books at the end of the month, archived ones included.</param>
public sealed record ClientGrowthRow(DateOnly Month, int Total, IReadOnlyList<ClientAddedRow> Added);

/// <param name="Clients">Clients not archived.</param>
/// <param name="WithActiveWork">With an active or on-hold project.</param>
public sealed record ClientsOverview(
    string? Domain,
    int Clients,
    int Archived,
    int WithActiveWork,
    int WithoutProjects,
    int AddedThisMonth,
    ClientAddedRow? Newest,
    IReadOnlyList<ClientGrowthRow> Growth);

/// <summary>The client list's header figures and growth by month, as GET /api/clients/overview returns them.</summary>
public sealed class GetClientsOverviewTool(IClientService clients) : ProtonReadTool<ClientsOverviewInput>
{
    public override string Name => "get_clients_overview";

    public override string Description =>
        "How many clients the company has (archived apart), how many have work going on or no project at all, how many " +
        "were added this month, the newest, and the clients on the books month by month with who was added in each.";

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.Of<ClientsController>(nameof(ClientsController.Overview));

    protected override ProtonShown ShownOf(ClientsOverviewInput input, ProtonToolOutput output, ProtonToolContext context)
        => ProtonShown.PerBusiness(
            input.Domain, output, context, d => ProtonResultPlace.OnPage(ProtonPage.Clients, d, spot: ProtonSpot.ClientsFigures));

    protected override async Task<ProtonToolOutput> RunAsync(ClientsOverviewInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var domain = input.Domain?.Code();
        var o = await clients.OverviewAsync(new ClientOverviewQuery { Domain = domain }, cancellationToken);
        var newest = o.Newest is { } n ? new ClientAddedRow(n.Id, n.Name, n.AddedAt) : null;
        return ProtonToolOutput.Of(
            new ClientsOverview(
                domain, o.Clients, o.Archived, o.WithActiveWork, o.WithoutProjects, o.AddedThisMonth, newest,
                o.Growth.Select(g => new ClientGrowthRow(g.Month, g.Total, g.Added.Select(a => new ClientAddedRow(a.Id, a.Name, a.AddedAt)).ToList())).ToList()),
            newest is null ? [] : [new ProtonRef(ProtonRefType.Client, newest.ClientId, newest.Name)]);
    }
}

public sealed record CompanyCashInput
{
    [Description("The cash book's year, from 2027 (its first) to next year. Default: this year, or 2027 before it starts.")]
    public int? Year { get; init; }
}

public sealed record CashAdjustmentRow(long AdjustmentId, DateOnly Day, decimal Amount, string Reason, string By);

/// <param name="Opening">What the year starts with, in USD: the one set by hand, else last year's closing; empty when neither exists.</param>
/// <param name="LastClosing">Last year's closing balance; empty before the cash book's first year.</param>
/// <param name="Adjustments">Money put in (above zero) or taken out (below zero) that is neither income nor a cost.</param>
public sealed record CompanyCash(
    int Year,
    int FirstYear,
    decimal? Opening,
    bool OpeningSet,
    string? Reason,
    string? SetBy,
    DateTime? SetAt,
    decimal? LastClosing,
    IReadOnlyList<CashAdjustmentRow> Adjustments,
    string Note);

/// <summary>A year of the company's cash book, as GET /api/company/cash/{year} returns it: its opening and adjustments.</summary>
public sealed class GetCompanyCashTool(ICompanyCashService cash) : ProtonReadTool<CompanyCashInput>
{
    public override string Name => "get_company_cash";

    public override string Description =>
        "A year of the company's cash book (from 2027), in USD: what the year opens with (set by hand with a reason, or " +
        "last year's closing balance) and the money put in or taken out by hand, each with its day, reason and who " +
        "recorded it. Money in and out month by month is in the annual report, not here.";

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.Of<CompanyCashController>(nameof(CompanyCashController.Year));

    protected override ProtonShown ShownOf(CompanyCashInput input, ProtonToolOutput output, ProtonToolContext context)
        => ProtonShown.On(ProtonResultPlace.InSettings(ProtonSettingsSection.Finance))
            .NearWhen(input.Year is { } year && year != context.Today.Year, "it opens on this year");

    protected override async Task<ProtonToolOutput> RunAsync(CompanyCashInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var year = input.Year ?? Math.Max(context.Today.Year, CompanyCashRules.FirstYear);
        if (year < CompanyCashRules.FirstYear || year > context.Today.Year + 1)
        {
            throw new ProtonToolInputException($"The cash book runs from {CompanyCashRules.FirstYear} to next year.");
        }

        var y = await cash.YearAsync(year, cancellationToken);
        return ProtonToolOutput.Of(
            new CompanyCash(
                y.Year, y.FirstYear, y.Opening, y.OpeningSet, y.Reason, y.SetBy, y.SetAt, y.LastClosing,
                y.Adjustments.Select(a => new CashAdjustmentRow(a.Id, a.Day, a.Amount, a.Reason, a.By)).ToList(),
                "Money in: Design's client payments, supervision taken from sites, advances paid back in cash, money put in. Money out: " +
                "salaries handed over, overhead, one-off expenses, advances given, Design's project expenses, money taken out. " +
                "Execution sites' own accounts are left out."));
    }
}

public sealed record CompanyByMonthInput
{
    [Description("Months to return, ending with this one, 2 to 36 (default 12). Leave out when a year is given.")]
    public int? Months { get; init; }

    [Description("A calendar year instead: its months, up to this month in the current year.")]
    public int? Year { get; init; }
}

/// <param name="Received">Client payments of the month: the overview's revenue.</param>
/// <param name="SiteExpenses">Execution site expenses.</param>
/// <param name="Overhead">Recurring company expenses charged to the month.</param>
/// <param name="OneOffExpenses">One-off company expenses spent in the month.</param>
/// <param name="Advertising">What the company's ads spent in the month.</param>
/// <param name="AiMedia">What Higgsfield charged for media for social posts in the month.</param>
/// <param name="ProfitBeforeOverhead">Received less project cost.</param>
/// <param name="ProfitAfterOverhead">After overhead and one-off expenses only.</param>
public sealed record CompanyMonthRow(
    DateOnly Month,
    bool SoFar,
    decimal Received,
    decimal Labour,
    decimal Expenses,
    decimal SiteExpenses,
    decimal GroundLabour,
    decimal Overhead,
    decimal OneOffExpenses,
    decimal Advertising,
    decimal AiMedia,
    decimal ProfitBeforeOverhead,
    decimal ProfitAfterOverhead);

public sealed record CompanyByMonth(IReadOnlyList<CompanyMonthRow> Months, string Note);

/// <summary>
/// The company's money month by month, both domains together, as GET /api/company/overview/monthly returns it, without
/// the fixed salaries, paid leave, the overtime premium, advance write-offs and the net profit that would give them away.
/// </summary>
public sealed class GetCompanyByMonthTool(ICompanyOverviewService overview) : ProtonReadTool<CompanyByMonthInput>
{
    public override string Name => "get_company_by_month";

    public override string Description =>
        "The whole company's money month by month, both domains together, in USD: money received, project cost by source, " +
        "the overhead charged to the month, one-off company expenses, advertising, AI media (what Higgsfield charged), profit before overhead and profit after " +
        "overhead and one-off expenses. Salaries and net profit aren't available here.";

    // both businesses' money, month after month, like get_money_by_month for one of them
    public override bool Heavy => true;

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.Of<CompanyOverviewController>(nameof(CompanyOverviewController.Monthly));

    protected override ProtonShown ShownOf(CompanyByMonthInput input, ProtonToolOutput output, ProtonToolContext context)
        => ProtonShown.Near(
            "the chart has one calendar year, and opens on this one", ProtonResultPlace.OnPage(ProtonPage.CompanyExpenses, spot: ProtonSpot.ExpensesCharts));

    protected override async Task<ProtonToolOutput> RunAsync(CompanyByMonthInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        if (input.Year is { } year && (year < 2000 || year > context.Today.Year))
        {
            throw new ProtonToolInputException("Choose a year up to this one.");
        }

        var months = input.Year is { } y
            ? await overview.YearAsync(y, cancellationToken)
            : await overview.MonthlyAsync(Math.Clamp(input.Months ?? 12, 2, CompanyOverviewController.MaxMonths), cancellationToken);
        var thisMonth = new DateOnly(context.Today.Year, context.Today.Month, 1);
        var rows = months.Select(m => new CompanyMonthRow(
            m.Month, m.Month == thisMonth, m.Revenue, m.Labour, m.Expenses, m.Materials, m.GroundLabour, m.Overhead, m.OneOffExpenses,
            m.Advertising, m.AiMedia, m.ProfitBeforeOverhead, m.ProfitAfterOverhead)).ToList();
        var period = rows.Count == 0 ? null : new DayRange(rows[0].Month, rows[^1].SoFar ? context.Today : rows[^1].Month.AddMonths(1).AddDays(-1));
        return new ProtonToolOutput(
            new CompanyByMonth(rows,
                "The Company overview page calls received \"revenue\". Salaries, paid leave, the overtime premium, advance write-offs " +
                "and net profit are not available to Proton; that page shows them."),
            [],
            period);
    }
}

public sealed record BoaRow(DateOnly Date, string? Receipts, string? Submissions, string? Minutes, string? ClientComments, bool OutsideScope, string? UpdatedBy);

/// <param name="Receipts">Rows with something received from the client.</param>
/// <param name="Meetings">Rows with meeting minutes.</param>
/// <param name="OutsideScope">Rows marked outside the project's original scope.</param>
public sealed record ProjectBoa(
    long ProjectId,
    string Title,
    int Rows,
    int Receipts,
    int Submissions,
    int Meetings,
    int OutsideScope,
    IReadOnlyList<BoaRow> Latest,
    string Note);

/// <summary>A Design project's BOA, as GET /api/projects/{id}/boa returns it, read only: it is the CEO's own record, typed on its tab.</summary>
public sealed class GetProjectBoaTool(IProjectService projects, IBoaService boa) : ProtonReadTool<ProjectIdInput>
{
    public const int MaxRows = 40;

    private const int MaxText = 400;

    public override string Name => "get_project_boa";

    public override string Description =>
        "A Design project's BOA, newest day first: by day, what was received from the client, what was submitted to them, " +
        "meeting minutes, the client's comments, and whether it was outside the original scope. Read only: it is written " +
        "on the project's BOA tab.";

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.Of<BoaController>(nameof(BoaController.List));

    protected override ProtonShown ShownOf(ProjectIdInput input, ProtonToolOutput output, ProtonToolContext context)
        => ProtonShown.On(ProtonResultPlace.OnTab(input.ProjectId, ProtonProjectSection.Boa));

    protected override async Task<ProtonToolOutput> RunAsync(ProjectIdInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var project = await projects.GetAsync(input.ProjectId, cancellationToken);
        var b = await boa.ListAsync(project.Id, cancellationToken);
        var latest = b.Entries.OrderByDescending(e => e.Date).ThenByDescending(e => e.Id).Take(MaxRows)
            .Select(e => new BoaRow(
                e.Date, ProtonText.Cut(e.Receipts, MaxText), ProtonText.Cut(e.Submissions, MaxText), ProtonText.Cut(e.Minutes, MaxText),
                ProtonText.Cut(e.ClientComments, MaxText), e.OutsideScope, e.UpdatedBy)).ToList();
        return ProtonToolOutput.Of(
            new ProjectBoa(
                project.Id, project.Title, b.Entries.Count, b.Receipts, b.Submissions, b.Meetings, b.OutsideScope, latest,
                b.Entries.Count > MaxRows ? $"The {MaxRows} latest days of {b.Entries.Count}; long texts are cut." : "Long texts are cut."),
            new ProtonRef(ProtonRefType.Project, project.Id, project.Title, project.Domain));
    }
}

internal static class MoneyReadText
{
    /// <summary>A stored rate (0.11) as a percentage (11).</summary>
    public static decimal? Pct(decimal? rate) => rate is { } r ? Math.Round(r * 100, 2) : null;
}

public sealed record ExpenseCategoriesInput
{
    [Description("design or execution: each business keeps its own categories.")]
    public required ProtonDomain Domain { get; init; }
}

/// <param name="Code">What an expense is filed under: it stays the same when the category is renamed.</param>
/// <param name="Removable">Only for those who may change the list: false while an expense uses it, and always for "Other".</param>
public sealed record ExpenseCategoryRow(long Id, string Code, string Name, bool? Removable);

/// <summary>
/// A business's expense categories in their order, as GET /api/expense-categories returns them: anyone who sees the
/// business reads them (the expense forms list them), and its service answers 404 for a business the user can't see.
/// </summary>
public sealed class ListExpenseCategoriesTool(IExpenseCategoryService categories) : ProtonReadTool<ExpenseCategoriesInput>
{
    public override string Name => "list_expense_categories";

    public override string Description =>
        "A business's expense categories, in their order, by name and code: what a Design project's expense or an Execution " +
        "site's expense can be filed under. Read it before proposing an expense when the user's category isn't one you know, " +
        "and before changing the list (propose_expense_category).";

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.OfRuleBased<ExpenseCategoriesController>(nameof(ExpenseCategoriesController.List));

    protected override ProtonShown ShownOf(ExpenseCategoriesInput input, ProtonToolOutput output, ProtonToolContext context)
        => ProtonShown.On(ProtonResultPlace.InSettings(ProtonSettingsSection.Finance, input.Domain.Code()));

    protected override async Task<ProtonToolOutput> RunAsync(ExpenseCategoriesInput input, ProtonToolContext context, CancellationToken cancellationToken)
        => ProtonToolOutput.Of((await categories.ListAsync(input.Domain.Code(), cancellationToken))
            .Select(c => new ExpenseCategoryRow(c.Id, c.Code, c.Name, c.Removable)).ToList());
}

public sealed record ExchangeRatesInput
{
    [Description("One currency (ISO code, e.g. LBP); leave out for all of them.")]
    public string? Currency { get; init; }
}

/// <param name="Automatic">Added by the daily feed, not by a person.</param>
public sealed record ExchangeRateRow(DateOnly From, decimal RatePerUsd, bool Automatic);

/// <param name="RatePerUsd">In force today, the newest one (none is dated ahead): how many units one US dollar buys.</param>
/// <param name="Rates">Newest first.</param>
public sealed record CurrencyRates(string Currency, decimal RatePerUsd, DateOnly Since, int Count, IReadOnlyList<ExchangeRateRow> Rates);

public sealed record ExchangeRates(IReadOnlyList<CurrencyRates> Currencies, string Note);

/// <summary>The company's exchange rates, as GET /api/exchange-rates returns them: the one in force and the ones before it.</summary>
public sealed class ListExchangeRatesTool(IBillingSettingsService settings) : ProtonReadTool<ExchangeRatesInput>
{
    public const int MaxRates = 20;

    public override string Name => "list_exchange_rates";

    public override string Description =>
        "The company's exchange rates against the US dollar, by currency (the Lebanese pound, LBP): the rate in force today and since when, and the " +
        "earlier ones with their days, each added by the daily feed or by a person. What costs, overhead and invoices in another currency " +
        "are converted at. propose_exchange_rate adds one.";

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.Of<BillingSettingsController>(nameof(BillingSettingsController.ListExchangeRates));

    protected override ProtonShown ShownOf(ExchangeRatesInput input, ProtonToolOutput output, ProtonToolContext context)
        => ProtonShown.On(ProtonResultPlace.InSettings(ProtonSettingsSection.Finance));

    protected override async Task<ProtonToolOutput> RunAsync(ExchangeRatesInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var query = new ExchangeRateListQuery { Currency = string.IsNullOrWhiteSpace(input.Currency) ? null : input.Currency.Trim() };
        await context.ValidateAsync(query, cancellationToken);
        var rates = await settings.ListExchangeRatesAsync(query, cancellationToken);
        var currencies = rates.GroupBy(r => r.Currency).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g =>
        {
            var newest = g.OrderByDescending(r => r.EffectiveFrom).ThenByDescending(r => r.Id).ToList();
            return new CurrencyRates(g.Key, newest[0].RatePerUsd, newest[0].EffectiveFrom, newest.Count,
                newest.Take(MaxRates).Select(r => new ExchangeRateRow(r.EffectiveFrom, r.RatePerUsd, r.Automatic)).ToList());
        }).ToList();
        return ProtonToolOutput.Of(new ExchangeRates(currencies,
            currencies.Count == 0
                ? "No rate is set for this currency: amounts in it can't be converted."
                : "Units of the currency for one US dollar. Each day's amounts convert at the rate in force that day; the US dollar itself needs none."
                    + (currencies.Any(c => c.Count > MaxRates) ? $" Listed are a currency's {MaxRates} newest rates; count is all of them." : "")));
    }
}
