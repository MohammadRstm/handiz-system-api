using System.ComponentModel;
using ID_Indetails.api.Business.Finance.Intelligence;
using ID_Indetails.api.Business.Projects;
using ID_Indetails.api.Business.Proton;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Controllers;
using ID_Indetails.api.DTO.Request.Reports;
using ID_Indetails.api.DTO.Response.Finance;
using ID_Indetails.api.DTO.Response.Projects;
using ID_Indetails.api.DTO.Response.Reports;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Exceptions.Base;
using ID_Indetails.api.Proton.Actions;
using ID_Indetails.api.Proton.Analysis;
using ID_Indetails.api.Proton.Ui;
using ID_Indetails.api.Services.Reports.Abstraction;

namespace ID_Indetails.api.Proton.Tools;

public enum MoneyBy
{
    None,
    Project,
    Client,
    Status,
    Type,
}

public enum MoneyFigure
{
    Received,
    Cost,
    Profit,
}

public sealed record AnalyzeMoneyInput
{
    [Description("design or execution. May be left out only when the user sees one of them.")]
    public ProtonDomain? Domain { get; init; }

    [Description("Default this_year. A custom period can be up to 5 years.")]
    public ProtonPeriod? Period { get; init; }

    public DateOnly? From { get; init; }

    public DateOnly? To { get; init; }

    [Description("What each row is. Default client.")]
    public MoneyBy? GroupBy { get; init; }

    [Description("Follows the money over time, in total and on each row. Default none.")]
    public ProtonInterval? Interval { get; init; }

    [Description("What the rows are ordered by. Default received.")]
    public MoneyFigure? Sort { get; init; }

    [Description("The smallest first instead.")]
    public bool LowestFirst { get; init; }

    [Description("Rows to return, 1 to 30 (default 12).")]
    public int? Limit { get; init; }
}

/// <param name="Whole">False when the period cuts it, or it is still running: not comparable with a whole one.</param>
/// <param name="SinceTheOneBefore">What moved from the interval before; empty on the first, and where either isn't whole.</param>
public sealed record MoneySliceRow(
    string Interval, DateOnly From, DateOnly To, bool Whole, decimal Received, decimal Cost, decimal Labour, decimal Expenses, decimal CashProfit,
    MoneyMove? SinceTheOneBefore = null)
{
    public MoneySliceRow After(MoneySliceRow? before)
        => before is { Whole: true } && Whole
            ? this with { SinceTheOneBefore = new(Received - before.Received, Cost - before.Cost, Labour - before.Labour, Expenses - before.Expenses) }
            : this;
}

/// <summary>Differences: below zero is less than in the interval before.</summary>
public sealed record MoneyMove(decimal Received, decimal Cost, decimal Labour, decimal Expenses);

/// <param name="Projects">How many projects it covers that had money in the period.</param>
/// <param name="CashProfit">Received − cost in these days: cash, not the profit agreed on the project.</param>
/// <param name="ReceivedByInterval">In each of <c>intervals</c>, in the same order; the same for the other two.</param>
public sealed record MoneyGroupRow(
    long? Id, string Name, int Projects, decimal Received, int ReceivedSharePct, decimal Cost, decimal CashProfit,
    IReadOnlyList<decimal>? ReceivedByInterval, IReadOnlyList<decimal>? CostByInterval, IReadOnlyList<decimal>? CashProfitByInterval);

/// <param name="Total">How many rows there are; <paramref name="Rows"/> holds the first ones.</param>
public sealed record MoneyAnalysis(
    decimal Received,
    decimal Cost,
    decimal CashProfit,
    MoneyBy GroupedBy,
    IReadOnlyList<MoneySliceRow>? Intervals,
    int Total,
    IReadOnlyList<MoneyGroupRow> Rows,
    bool Truncated,
    IReadOnlyList<string>? Unconverted,
    string Note);

/// <summary>
/// A domain's money received, cost and cash profit by project, client, status or type, over any period and followed over
/// time. The same figures as the Financials summary, worked out for each interval from one load.
/// </summary>
public sealed class AnalyzeMoneyTool(ProtonAnalysisService analysis) : ProtonReadTool<AnalyzeMoneyInput>
{
    private const int MaxDays = 5 * 366;

    public override string Name => "analyze_money";

    public override string Description =>
        "A domain's money over any period up to 5 years: received, cost and cash profit (received − cost) by client, project, status " +
        "or project type, and followed by month, quarter or year, with the shares and what labour and expenses moved from one to the " +
        "next already worked out. Use it for \"which client paid us most this quarter\", \"how did our costs move by quarter, and was it " +
        "labour\", \"money from Atlas by quarter\". What was agreed (price, profit, margin) " +
        "over a project's whole life is compare_projects; two periods side by side with the biggest movers, compare_money. In USD.";

    public override bool Heavy => true;

    public override bool Analyzes => true;

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.Of<FinanceController>(nameof(FinanceController.Summary));

    protected override ProtonShown ShownOf(AnalyzeMoneyInput input, ProtonToolOutput output, ProtonToolContext context)
        => ProtonShown.Sources(
            "grouped here; the page has the period's totals",
            ProtonResultPlace.ForDays(ProtonPage.Financials, output.Period, context.DomainOf(input.Domain), spot: ProtonSpot.FinancialsFigures));

    protected override async Task<ProtonToolOutput> RunAsync(AnalyzeMoneyInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var domain = context.DomainOf(input.Domain);
        var grouping = input.GroupBy ?? MoneyBy.Client;
        var range = ProtonPivot.UpToToday(context.Period(input.Period, input.From, input.To, ProtonPeriod.ThisYear, MaxDays), context.Today);
        var slices = ProtonPivot.Slices(range, input.Interval, context.FirstDayOfWeek);
        if (grouping is MoneyBy.Client or MoneyBy.Type && !await context.CanCallAsync(ProtonAnalysisService.ProjectList))
        {
            throw new ProtonToolInputException("This user can't see projects, so money can't be put by client or type: group_by project or status.");
        }

        var money = await analysis.MoneyAsync(domain, [range, .. slices.Select(s => new DayRange(s.From, s.To))], cancellationToken);
        var known = grouping is MoneyBy.Client or MoneyBy.Type
            ? (await analysis.ProjectsAsync(domain, cancellationToken)).ToDictionary(p => p.Id)
            : [];
        var total = money.Totals[0];
        var sort = input.Sort ?? MoneyFigure.Received;
        var all = grouping == MoneyBy.None ? [] : money.Projects
            .Where(p => p.Periods[0].Received != 0 || p.Periods[0].Cost.Total != 0)
            .GroupBy(p => KeyOf(p, grouping, known).Key)
            .Select(g => RowOf(KeyOf(g.First(), grouping, known), g.ToList(), slices.Count, total.Received))
            .ToList();
        decimal Value(MoneyGroupRow r) => sort switch { MoneyFigure.Cost => r.Cost, MoneyFigure.Profit => r.CashProfit, _ => r.Received };
        var rows = (input.LowestFirst ? all.OrderBy(Value) : all.OrderByDescending(Value)).ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ToList();
        var shown = rows.Take(ProtonText.Limit(input.Limit, 12, 30)).ToList();
        var unconverted = total.Unconverted.Count > 0 ? ProtonAnalysis.Unconverted(total.Unconverted) : null;
        var result = new MoneyAnalysis(
            total.Received,
            total.Cost.Total,
            total.Profit,
            grouping,
            slices.Count == 0 ? null : Moves(slices.Select((s, i) => SliceOf(s, money.Totals[i + 1], context.Today)).ToList()),
            rows.Count,
            shown,
            shown.Count < rows.Count,
            unconverted,
            "In USD, net of TVA: payments on the day they arrived, costs on their day. cash_profit is cash of these days, not the profit agreed on the work: " +
            "a client who paid early or late moves it. " +
            (grouping == MoneyBy.Type && rows.Any(r => r.Name == NoType) ? $"\"{NoType}\" are projects whose type nobody recorded: never guess it. " : "") +
            (shown.Count < rows.Count ? $"{shown.Count} of {rows.Count} rows; the totals cover them all." : "Every row is listed."));

        var refType = grouping switch { MoneyBy.Project => ProtonRefType.Project, MoneyBy.Client => ProtonRefType.Client, _ => (ProtonRefType?)null };
        ProtonRef? Link(MoneyGroupRow r) => refType is { } type && r.Id is { } id ? new ProtonRef(type, id, r.Name, domain) : null;
        var name = ProtonInsights.DomainName(domain);
        return new ProtonToolOutput(result, shown.Select(Link).OfType<ProtonRef>().ToList(), range)
        {
            Basis = new ProtonBasis(
                $"{name} money analysed", range, null, range.To >= context.Today, null, $"every {name} project with money in the period",
                ["received: payments on the day they arrived; cost: every cost dated in the period, in USD at the rate of its day; cash profit: received − cost"],
                [
                    "company costs no project carries: overhead, admins' salaries, paid leave",
                    .. unconverted is null ? Array.Empty<string>() : [ProtonAnalysis.UnconvertedLeftOut],
                ]),
            Datasets = Datasets(result, rows, slices, grouping, input.Interval, range, Link),
        };
    }

    private const string NoType = "No type recorded";

    private static (string Key, long? Id, string Name) KeyOf(
        FinanceProjectPeriodResponse p, MoneyBy grouping, IReadOnlyDictionary<long, ProjectSummaryResponse> known)
    {
        var project = known.GetValueOrDefault(p.ProjectId);
        return grouping switch
        {
            MoneyBy.Client => project?.Client is { } client ? ($"{client.Id}", client.Id, client.DisplayName) : ("", null, "Internal work"),
            MoneyBy.Type => project?.Type is { } type ? ($"{type.Id}", type.Id, type.Name) : ("", null, NoType),
            MoneyBy.Status => ($"{p.Status}", null, ProtonProjects.StatusName(p.Status)),
            _ => ($"{p.ProjectId}", p.ProjectId, p.Title),
        };
    }

    private static MoneyGroupRow RowOf((string Key, long? Id, string Name) key, IReadOnlyList<FinanceProjectPeriodResponse> projects, int slices, decimal received)
    {
        IReadOnlyList<decimal>? Follow(Func<FinanceProjectPeriodMoneyResponse, decimal> figure)
            => slices == 0 ? null : Enumerable.Range(1, slices).Select(i => projects.Sum(p => figure(p.Periods[i]))).ToList();
        var all = projects.Sum(p => p.Periods[0].Received);
        return new MoneyGroupRow(
            key.Id, key.Name, projects.Count, all, ProtonTrends.SharePct(all, received), projects.Sum(p => p.Periods[0].Cost.Total), projects.Sum(p => p.Periods[0].Profit),
            Follow(m => m.Received), Follow(m => m.Cost.Total), Follow(m => m.Profit));
    }

    private static List<MoneySliceRow> Moves(IReadOnlyList<MoneySliceRow> intervals)
        => intervals.Select((s, i) => s.After(i > 0 ? intervals[i - 1] : null)).ToList();

    private static MoneySliceRow SliceOf(ProtonSlice s, FinanceDomainPeriodResponse m, DateOnly today)
        => new(
            s.Label, s.From, s.To, s.Whole && s.To < today, m.Received, m.Cost.Total, m.Cost.Labour + m.Cost.GroundLabour, m.Cost.Expenses + m.Cost.Materials, m.Profit);

    private static IReadOnlyList<ProtonDataset> Datasets(
        MoneyAnalysis a, IReadOnlyList<MoneyGroupRow> rows, IReadOnlyList<ProtonSlice> slices, MoneyBy grouping, ProtonInterval? interval, DayRange range,
        Func<MoneyGroupRow, ProtonRef?> link)
    {
        IReadOnlyList<ProtonColumn> figures =
        [
            ProtonDatasets.Figure("received", "Received", ProtonUnit.Usd), ProtonDatasets.Figure("cost", "Cost", ProtonUnit.Usd),
            ProtonDatasets.Figure("cash_profit", "Received − cost", ProtonUnit.Usd),
        ];
        var overTime = a.Intervals is null ? null : new ProtonDataset(
            $"Money by {interval.ToString()!.ToLowerInvariant()}",
            [ProtonPivot.Column(interval!.Value), .. figures],
            a.Intervals.Select((s, i) => new ProtonDataRow(
                [ProtonPivot.Cell(slices[i], interval.Value), ProtonCell.Of((decimal?)s.Received), ProtonCell.Of((decimal?)s.Cost), ProtonCell.Of((decimal?)s.CashProfit)],
                Partial: !s.Whole)).ToList(),
            ProtonDatasets.Period(range));
        var groups = rows.Count == 0 ? null : new ProtonDataset(
            $"Money by {grouping.ToString().ToLowerInvariant()}",
            [ProtonDatasets.Label(grouping.ToString().ToLowerInvariant(), grouping.ToString()), .. figures],
            rows.Take(ProtonDatasets.MaxRows).Select(r => ProtonDatasets.Row(
                link(r), ProtonCell.Of(r.Name), ProtonCell.Of((decimal?)r.Received), ProtonCell.Of((decimal?)r.Cost), ProtonCell.Of((decimal?)r.CashProfit))).ToList(),
            ProtonDatasets.Period(range),
            rows.Count);
        return ProtonDatasets.WithRows(overTime, groups);
    }
}

public enum ProjectSet
{
    All,
    Running,
    Finished,
}

public enum ProjectMeasure
{
    Price,
    Profit,
    Margin,
    PricePerHour,
    Hours,
    Cost,
}

public enum ProjectGrouping
{
    Status,
    Client,
    Type,
}

public sealed record CompareProjectsInput
{
    [Description("design or execution. May be left out only when the user sees one of them.")]
    public ProtonDomain? Domain { get; init; }

    [Description("The projects to set side by side, 2 to 15 ids. Leave out for all of them.")]
    public IReadOnlyList<long>? ProjectIds { get; init; }

    [Description("Finds the projects most like this one (type, size, price, planned duration, whatever is recorded) and compares it with them. Not with project_ids.")]
    public long? ProjectId { get; init; }

    [Description("all, running (active or on hold) or finished. Default all.")]
    public ProjectSet? Projects { get; init; }

    [Description("What the groups are. Default status: finished against running.")]
    public ProjectGrouping? GroupBy { get; init; }

    [Description("What the rows are ordered by, when done. Default price.")]
    public ProjectMeasure? Sort { get; init; }

    [Description("The smallest first instead.")]
    public bool LowestFirst { get; init; }

    [Description("Projects to return, 1 to 25 (default 15).")]
    public int? Limit { get; init; }
}

/// <summary>A project once it is done: as recorded for a finished one, where it is heading for a running one. Only this compares like with like.</summary>
/// <param name="Projected">So far ÷ progress, a straight line: say it is a projection.</param>
/// <param name="Rough">Projected from less than half its progress.</param>
/// <param name="PricePerHour">The agreed price for each hour it takes: higher is better paid work.</param>
public sealed record ProjectWhenDone(
    bool Projected, bool? Rough, decimal? Hours, decimal? Cost, decimal? Profit, decimal? MarginPct, decimal? PricePerHour, decimal? HoursPerM2);

/// <param name="Hours">Logged so far.</param>
/// <param name="Cost">So far: on a running project, only part of what it will cost.</param>
/// <param name="CostIncomplete">Some of its cost couldn't be counted (no exchange rate, or work nobody priced), so it cost more than this. Empty when all of it is in.</param>
/// <param name="WhenDone">Empty while it is too early to project.</param>
/// <param name="Departments">Where its hours went.</param>
/// <param name="AlikeBy">With project_id: what it has in common with that project.</param>
public sealed record ComparedProject(
    long Id,
    string Title,
    ProjectStatus Status,
    string? Client,
    string? Type,
    decimal? AreaM2,
    DateOnly Start,
    DateOnly? TargetDate,
    int ProgressPct,
    int? People,
    decimal? Hours,
    decimal? Price,
    decimal? PricePerM2,
    decimal? Cost,
    bool? CostIncomplete,
    ProjectWhenDone? WhenDone,
    IReadOnlyList<HoursPart>? Departments,
    IReadOnlyList<ProjectAttribute>? AlikeBy);

/// <summary>Projects together. Every figure under <paramref name="WhenDone"/> is of the projects that are done or far enough along to project.</summary>
/// <param name="TooEarly">Projects left out of <paramref name="WhenDone"/>.</param>
public sealed record ProjectGroupRow(string Name, int Projects, decimal? Hours, decimal? Price, decimal? Cost, ProjectGroupWhenDone? WhenDone, int TooEarly);

/// <param name="Priced">How many have an agreed price. Price, cost, profit and margin are of these; with none, cost is of them all.</param>
/// <param name="MarginPct">Of all their prices together.</param>
public sealed record ProjectGroupWhenDone(
    int Projects, decimal? Hours, int? Priced, decimal? Price, decimal? Cost, decimal? Profit, decimal? MarginPct, decimal? MedianMarginPct, decimal? PricePerHour,
    decimal? MedianPricePerHour);

/// <summary>A project against the middle one of those like it, when done.</summary>
public sealed record PeerDifference(string Measure, decimal Project, decimal PeersMedian, decimal Difference, int? DifferencePct);

/// <param name="Total">How many projects there are; <paramref name="Projects"/> holds the first ones, <paramref name="Groups"/> covers them all.</param>
/// <param name="Subject">With project_id: the project the others are compared with.</param>
/// <param name="AgainstPeers">With project_id: how it differs from them.</param>
/// <param name="NotRecorded">What nobody recorded on any of these projects: nothing can be compared by it.</param>
public sealed record ProjectsCompared(
    ComparedProject? Subject,
    IReadOnlyList<PeerDifference>? AgainstPeers,
    int Total,
    IReadOnlyList<ComparedProject> Projects,
    bool Truncated,
    IReadOnlyList<ProjectGroupRow> Groups,
    IReadOnlyList<ProjectAttribute> NotRecorded,
    string Note);

/// <summary>
/// Projects side by side, over their whole life, with running ones where they are heading so they can be set against
/// finished ones. The money, the hours and the projections are the app's own; this only sets them side by side.
/// </summary>
public sealed class CompareProjectsTool(ProtonAnalysisService analysis, IWorkAnalysisService work) : ProtonReadTool<CompareProjectsInput>
{
    private const int MaxIds = 15;
    private const int MaxDepartments = 6;

    public override string Name => "compare_projects";

    public override string Description =>
        "Projects side by side over their whole life, like for like: price, cost, profit, margin, hours, price per hour, price and hours " +
        "per m², people and the departments the hours went to, with a running project shown where it is heading when done, so it can be " +
        "set against finished ones. For chosen projects, for all of them, or for the ones most like a given project (by what is " +
        "recorded: type, size, price, duration), with how it differs from them. Also totals and medians by status, client or type. " +
        "Use it for \"compare GLP and Ripple\", \"does this project take more hours than similar ones\", \"which work pays best per " +
        "hour\", \"are our margins getting better\", \"which type of project earns most\".";

    public override bool Heavy => true;

    public override bool Analyzes => true;

    public override ProtonEndpoint Endpoint { get; } = ProtonAnalysisService.ProjectList;

    protected override ProtonShown ShownOf(CompareProjectsInput input, ProtonToolOutput output, ProtonToolContext context)
        => ProtonShown.Sources(
            "compared here; the page lists the projects one by one",
            ProtonResultPlace.OnPage(ProtonPage.Financials, context.DomainOf(input.Domain), ProtonPageTab.Projects, ProtonSpot.FinancialsProjectsTable),
            ProtonResultPlace.OnPage(ProtonPage.Projects, context.DomainOf(input.Domain), spot: ProtonSpot.ProjectsList));

    protected override async Task<ProtonToolOutput> RunAsync(CompareProjectsInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var ids = input.ProjectIds?.Distinct().ToList();
        if (ids is { Count: < 2 or > MaxIds })
        {
            throw new ProtonToolInputException($"project_ids takes 2 to {MaxIds} projects. For one project against the ones like it, give it as project_id; for all, leave both out.");
        }

        if (ids is not null && input.ProjectId is not null)
        {
            throw new ProtonToolInputException("Give project_ids (the ones to compare) or project_id (one, against the ones like it), not both.");
        }

        var domain = context.DomainOf(input.Domain);
        if (!context.Access.CanSee(domain))
        {
            // the project list of a business they can't see is empty, which would read as "it has no projects"
            throw new NotFoundException("Domain not found.");
        }

        var known = await analysis.ProjectsAsync(domain, cancellationToken);
        var missing = (ids ?? [.. input.ProjectId is { } like ? new[] { like } : []]).Except(known.Select(p => p.Id)).ToList();
        if (missing.Count > 0)
        {
            throw new ProtonToolInputException($"No {domain} project #{string.Join(", #", missing)} this user can see: get the id with find.");
        }

        var omitted = new List<string>();
        var money = await context.CanCallAsync(ProtonAnalysisService.Money)
            ? (await analysis.FinanceProjectsAsync(domain, cancellationToken)).Projects.ToDictionary(p => p.ProjectId)
            : null;
        if (money is null)
        {
            omitted.Add(ProtonAnalysisService.NoMoney);
        }

        ILookup<long, WorkFactResponse>? hours = null;
        if (domain != DomainCodes.Design)
        {
            omitted.Add(ProtonAnalysisService.NoExecutionHours);
        }
        else if (await context.CanCallAsync(ProtonAnalysisService.Work))
        {
            hours = (await work.FactsAsync(new WorkReportQuery(), cancellationToken)).ToLookup(f => f.ProjectId);
        }
        else
        {
            omitted.Add(ProtonAnalysisService.NoHours);
        }

        var rows = known
            .Select(p => RowOf(p, money?.GetValueOrDefault(p.Id), hours is null ? null : hours[p.Id].ToList()))
            .ToDictionary(r => r.Id);
        var profiles = known.Select(p => new ProjectComparison.Profile(p.Id, p.Type?.Name, p.AreaM2, rows[p.Id].Price, MonthsOf(p))).ToList();

        ComparedProject? subject = null;
        List<ComparedProject> chosen;
        if (input.ProjectId is { } likeId)
        {
            subject = rows[likeId];
            chosen = ProjectComparison.PeersOf(profiles.Single(p => p.ProjectId == likeId), profiles.Where(p => In(rows[p.ProjectId], input.Projects)))
                .Select(p => rows[p.ProjectId] with { AlikeBy = p.AlikeBy })
                .ToList();
        }
        else
        {
            chosen = known.Where(p => ids is null || ids.Contains(p.Id)).Select(p => rows[p.Id]).Where(r => ids is not null || In(r, input.Projects)).ToList();
            decimal? Value(ComparedProject r) => (input.Sort ?? (money is null ? ProjectMeasure.Hours : ProjectMeasure.Price)) switch
            {
                ProjectMeasure.Profit => r.WhenDone?.Profit,
                ProjectMeasure.Margin => r.WhenDone?.MarginPct,
                ProjectMeasure.PricePerHour => r.WhenDone?.PricePerHour,
                ProjectMeasure.Hours => r.WhenDone?.Hours,
                ProjectMeasure.Cost => r.WhenDone?.Cost,
                _ => r.Price,
            };
            var sorted = chosen.OrderBy(r => Value(r) is null);
            chosen = (input.LowestFirst ? sorted.ThenBy(Value) : sorted.ThenByDescending(Value)).ThenBy(r => r.Title, StringComparer.OrdinalIgnoreCase).ToList();
        }

        var shown = chosen.Take(ProtonText.Limit(input.Limit, 15, 25)).ToList();
        var everyone = subject is null ? chosen : [subject, .. chosen];
        omitted.AddRange(ProtonProjects.CostsLeftOut(everyone.Select(r => money?.GetValueOrDefault(r.Id)).OfType<FinanceProjectResponse>()));
        var notRecorded = Enum.GetValues<ProjectAttribute>()
            .Where(a => (a != ProjectAttribute.Price || money is not null)
                && everyone.All(r => ProjectComparison.NotRecorded(profiles.Single(p => p.ProjectId == r.Id)).Contains(a)))
            .ToList();
        var result = new ProjectsCompared(
            subject,
            subject is null ? null : Against(subject, chosen),
            chosen.Count,
            shown,
            shown.Count < chosen.Count,
            GroupsOf(chosen, input.GroupBy ?? ProjectGrouping.Status),
            notRecorded,
            NoteOf(subject, chosen, shown.Count, notRecorded));

        return new ProtonToolOutput(result, everyone.Take(30).Select(r => new ProtonRef(ProtonRefType.Project, r.Id, r.Title, domain)).ToList())
        {
            Basis = new ProtonBasis(
                "Projects compared", null, null, everyone.Any(r => ProtonProjects.IsRunning(r.Status)), null,
                subject is null ? $"{chosen.Count} {ProtonInsights.DomainName(domain)} projects, over their whole life" : $"project #{subject.Id} and the {chosen.Count} most like it",
                [
                    "when done: a finished project as recorded; a running one so far ÷ progress, from 5% on, a straight line that is rough before half-way",
                    "price: the agreed revenue net of TVA; margin: profit ÷ price; price per hour: price ÷ the hours when done",
                    .. subject is null ? Array.Empty<string>() : ["alike: the same type where others have it; otherwise a size or price from half to twice the other's"],
                ],
                omitted),
            Datasets = Datasets(everyone, money is not null, hours is not null, domain),
        };
    }

    private static bool In(ComparedProject r, ProjectSet? set) => set switch
    {
        ProjectSet.Running => ProtonProjects.IsRunning(r.Status),
        ProjectSet.Finished => !ProtonProjects.IsRunning(r.Status),
        _ => true,
    };

    private static ComparedProject RowOf(ProjectSummaryResponse p, FinanceProjectResponse? money, IReadOnlyList<WorkFactResponse>? work)
    {
        var done = !ProtonProjects.IsRunning(p.Status);
        var client = p.BillingType == BillingType.Client;
        var minutes = work?.Sum(f => f.Minutes);
        var hours = minutes is { } logged ? logged / 60m : (decimal?)null;
        var price = client && money is { Revenue: > 0 } ? money.Revenue : (decimal?)null;
        var hoursDone = hours is { } h ? ProjectComparison.AtCompletion(h, p.ProgressPct, done) : null;
        var costDone = money is null ? null : done ? money.Cost.Total : money.Projected?.Cost ?? ProjectComparison.AtCompletion(money.Cost.Total, p.ProgressPct, false);
        // the profit is the app's own, pocket money in it
        var profit = price is { } agreed && costDone is { } cost ? (done ? money!.Profit : money!.Projected?.Profit ?? agreed - cost + ProtonProjects.PocketNet(money)) : (decimal?)null;
        return new ComparedProject(
            p.Id, p.Title, p.Status, p.Client?.DisplayName, p.Type?.Name, p.AreaM2, p.StartDate, p.TargetDate, p.ProgressPct,
            work?.Select(f => f.UserId).Distinct().Count(),
            hours is { } so ? ProtonText.Hours(so) : null,
            price,
            price is not null && p.AreaM2 is > 0 ? Round(price.Value / p.AreaM2.Value) : null,
            money?.Cost.Total,
            money is not null && ProtonProjects.CostIncomplete(money) ? true : null,
            hoursDone is null && costDone is null ? null : new ProjectWhenDone(
                !done,
                done ? null : p.ProgressPct < ProjectComparison.FirmProgress,
                hoursDone is { } total ? ProtonText.Hours(total) : null,
                costDone is { } c ? Round(c) : null,
                profit is { } made ? Round(made) : null,
                Pct(profit, price),
                price is not null && hoursDone is > 0 ? Round(price.Value / hoursDone.Value) : null,
                p.AreaM2 is > 0 && hoursDone is { } spent ? Round(spent / p.AreaM2.Value) : null),
            minutes is not > 0 ? null : work!
                .GroupBy(f => (f.TeamId, Name: f.Department ?? "No department"))
                .Select(g => (g.Key, Minutes: g.Sum(f => f.Minutes)))
                .OrderByDescending(d => d.Minutes)
                .Take(MaxDepartments)
                .Select(d => new HoursPart(d.Key.TeamId, d.Key.Name, ProtonText.Hours(d.Minutes), ProtonTrends.SharePct(d.Minutes, minutes.Value)))
                .ToList(),
            null);
    }

    private static List<ProjectGroupRow> GroupsOf(IReadOnlyList<ComparedProject> projects, ProjectGrouping grouping)
        => projects
            .GroupBy(p => grouping switch
            {
                ProjectGrouping.Client => p.Client ?? "Internal work",
                ProjectGrouping.Type => p.Type ?? "No type recorded",
                _ => ProtonProjects.IsRunning(p.Status) ? "running" : "finished",
            })
            .Select(g => GroupOf(g.Key, g.ToList()))
            .OrderByDescending(g => g.Price ?? 0)
            .ThenByDescending(g => g.Hours ?? 0)
            .ThenBy(g => g.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

    private static ProjectGroupRow GroupOf(string name, IReadOnlyList<ComparedProject> projects)
    {
        var done = projects.Where(p => p.WhenDone is not null).ToList();
        var priced = done.Where(p => p.WhenDone!.Profit is not null).ToList();
        var paid = done.Where(p => p.WhenDone!.PricePerHour is not null).ToList();
        var hours = Sum(paid.Select(p => p.WhenDone!.Hours));
        return new ProjectGroupRow(
            name,
            projects.Count,
            Sum(projects.Select(p => p.Hours)),
            Sum(projects.Select(p => p.Price)),
            Sum(projects.Select(p => p.Cost)),
            done.Count == 0 ? null : new ProjectGroupWhenDone(
                done.Count,
                Sum(done.Select(p => p.WhenDone!.Hours)),
                done.Any(p => p.WhenDone!.Cost is not null) ? priced.Count : null,
                Sum(priced.Select(p => p.Price)),
                Sum((priced.Count > 0 ? priced : done).Select(p => p.WhenDone!.Cost)),
                Sum(priced.Select(p => p.WhenDone!.Profit)),
                Pct(Sum(priced.Select(p => p.WhenDone!.Profit)), Sum(priced.Select(p => p.Price))),
                ProjectComparison.Median(priced.Select(p => p.WhenDone!.MarginPct)) is { } margin ? Math.Round(margin, 1) : null,
                hours is > 0 ? Round(paid.Sum(p => p.Price!.Value) / hours.Value) : null,
                ProjectComparison.Median(paid.Select(p => p.WhenDone!.PricePerHour)) is { } perHour ? Round(perHour) : null),
            projects.Count - done.Count);
    }

    /// <summary>The project against the middle one of its peers, on what both have.</summary>
    private static IReadOnlyList<PeerDifference> Against(ComparedProject subject, IReadOnlyList<ComparedProject> peers)
        => new (string Name, Func<ComparedProject, decimal?> Of)[]
            {
                ("price", p => p.Price),
                ("hours_when_done", p => p.WhenDone?.Hours),
                ("cost_when_done", p => p.WhenDone?.Cost),
                ("margin_pct_when_done", p => p.WhenDone?.MarginPct),
                ("price_per_hour", p => p.WhenDone?.PricePerHour),
                ("hours_per_m2", p => p.WhenDone?.HoursPerM2),
                ("price_per_m2", p => p.PricePerM2),
                ("people", p => p.People),
            }
            .Select(m => (m.Name, Mine: m.Of(subject), Theirs: ProjectComparison.Median(peers.Select(m.Of))))
            .Where(m => m.Mine is not null && m.Theirs is not null)
            .Select(m => (m.Name, Mine: m.Mine!.Value, Theirs: Round(m.Theirs!.Value)))
            .Select(m => new PeerDifference(m.Name, m.Mine, m.Theirs, m.Mine - m.Theirs, m.Theirs == 0 ? null : ProtonTrends.Change(m.Mine, m.Theirs).Pct))
            .ToList();

    private static string NoteOf(ComparedProject? subject, IReadOnlyList<ComparedProject> chosen, int shown, IReadOnlyList<ProjectAttribute> notRecorded)
    {
        var notes = new List<string>
        {
            "Compare projects on when_done, never a running one's cost, hours or profit so far with a finished one's. Say when a figure is projected, and rough where it says so. Price per hour is what the work earns for each hour, not what anyone is paid.",
        };
        if (subject is not null)
        {
            notes.Add(chosen.Count == 0
                ? "No other project has enough recorded in common with it to compare with: say so rather than picking one."
                : "alike_by says what each has in common with it. Say that, and that they may differ in ways nobody recorded.");
        }

        if (notRecorded.Contains(ProjectAttribute.Type) || notRecorded.Contains(ProjectAttribute.Area))
        {
            var names = notRecorded.Where(a => a is ProjectAttribute.Type or ProjectAttribute.Area).Select(a => a == ProjectAttribute.Type ? "type" : "area in m²");
            notes.Add($"No {string.Join(" or ", names)} is recorded on these projects, so nothing can be compared by it: say so, and never guess it from a name. It can be set on each project's form.");
        }

        if (chosen.Any(p => p.CostIncomplete == true) || subject?.CostIncomplete == true)
        {
            notes.Add("Where cost_incomplete is true, part of the cost couldn't be counted, so the real cost is higher and the margin lower: say so.");
        }

        if (shown < chosen.Count)
        {
            notes.Add($"{shown} of {chosen.Count} projects are listed; groups covers them all.");
        }

        return string.Join(" ", notes);
    }

    private static IReadOnlyList<ProtonDataset> Datasets(IReadOnlyList<ComparedProject> projects, bool money, bool hours, string domain)
    {
        var columns = new List<(ProtonColumn Column, Func<ComparedProject, decimal?> Of)>();
        if (money)
        {
            columns.Add((ProtonDatasets.Figure("price", "Price", ProtonUnit.Usd), p => p.Price));
            columns.Add((ProtonDatasets.Figure("cost", "Cost when done", ProtonUnit.Usd), p => p.WhenDone?.Cost));
            columns.Add((ProtonDatasets.Figure("profit", "Profit when done", ProtonUnit.Usd), p => p.WhenDone?.Profit));
            columns.Add((ProtonDatasets.Figure("margin", "Margin when done", ProtonUnit.Percent), p => p.WhenDone?.MarginPct));
        }

        if (hours)
        {
            columns.Add((ProtonDatasets.Figure("hours", "Hours when done", ProtonUnit.Hours), p => p.WhenDone?.Hours));
        }

        if (money && hours)
        {
            columns.Add((ProtonDatasets.Figure("per_hour", "Price per hour", ProtonUnit.Usd), p => p.WhenDone?.PricePerHour));
        }

        if (columns.Count == 0)
        {
            columns.Add((ProtonDatasets.Figure("progress", "Progress", ProtonUnit.Percent), p => p.ProgressPct));
        }

        return ProtonDatasets.WithRows(new ProtonDataset(
            "Projects compared",
            [ProtonDatasets.Label("project", "Project"), .. columns.Select(c => c.Column)],
            projects.Take(ProtonDatasets.MaxRows).Select(p => new ProtonDataRow(
                [ProtonCell.Of(p.Title), .. columns.Select(c => ProtonCell.Of(c.Of(p)))],
                new ProtonRef(ProtonRefType.Project, p.Id, p.Title, domain))).ToList(),
            "Over each project's whole life",
            projects.Count,
            Notes: projects.Any(p => p.WhenDone is { Projected: true }) ? ["A running project's figures are where it is heading: so far ÷ its progress."] : null));
    }

    /// <summary>The months it was planned for: the day a finished one ended isn't on the list.</summary>
    private static decimal? MonthsOf(ProjectSummaryResponse p)
        => p.TargetDate is { } target && target > p.StartDate ? (target.DayNumber - p.StartDate.DayNumber) / 30.4m : null;

    private static decimal? Sum(IEnumerable<decimal?> values)
    {
        var known = values.OfType<decimal>().ToList();
        return known.Count == 0 ? null : known.Sum();
    }

    private static decimal? Pct(decimal? part, decimal? whole) => part is { } p && whole is > 0 ? Math.Round(p / whole.Value * 100, 1, MidpointRounding.AwayFromZero) : null;

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}

public sealed record BusinessScenarioInput
{
    [Description("design or execution. May be left out only when the user sees one of them.")]
    public ProtonDomain? Domain { get; init; }

    [Description("running (default), finished or all.")]
    public ProjectSet? Projects { get; init; }

    [Description("Change of the agreed prices in percent: 10 is 10% more, -5 is 5% less.")]
    public decimal? PriceChangePct { get; init; }

    [Description("Change of the labour cost in percent.")]
    public decimal? LabourChangePct { get; init; }

    [Description("Change of every other project cost in percent: expenses, site expenses.")]
    public decimal? ExpensesChangePct { get; init; }

    [Description("What if we hadn't these clients: their ids.")]
    public IReadOnlyList<long>? WithoutClientIds { get; init; }

    [Description("What if we hadn't these projects: their ids.")]
    public IReadOnlyList<long>? WithoutProjectIds { get; init; }
}

/// <param name="PocketMoney">Execution: what pocket money paid to the projects less what was moved from them, part of the profit. Empty when none was.</param>
public sealed record ScenarioMoney(decimal Price, decimal Cost, decimal Profit, decimal? MarginPct, decimal? PocketMoney)
{
    public static ScenarioMoney Of(BusinessScenarioRules.Money m)
        => new(
            Round(m.Price), Round(m.Cost), Round(m.Profit), m.Margin is { } margin ? Math.Round(margin * 100, 1, MidpointRounding.AwayFromZero) : null,
            m.PocketNet == 0 ? null : Round(m.PocketNet));

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}

/// <param name="Changed">With the changes and without what was left out.</param>
public sealed record ScenarioSoFar(int Projects, ScenarioMoney Now, ScenarioMoney Changed, decimal ProfitChange);

/// <param name="FromNow">The cost changes on the cost still to come only.</param>
/// <param name="FromStart">The cost changes on all of the cost.</param>
/// <param name="TooEarly">Projects under 5% along: nothing can be projected for them, so they are in no figure here.</param>
public sealed record ScenarioWhenDone(
    int Projects, ScenarioMoney Now, ScenarioMoney FromNow, decimal FromNowProfitChange, ScenarioMoney FromStart, decimal FromStartProfitChange, IReadOnlyList<ProtonNamed> TooEarly);

/// <summary>What one project's row of a what-if is about.</summary>
public enum ScenarioRowBasis
{
    /// <summary>Its profit when done, with a cost change from now on.</summary>
    WhenDoneFromNow,

    /// <summary>Its profit on the work so far: it is too early to project.</summary>
    SoFar,
}

/// <param name="Basis">Which profit the figures are: read as profit so far, one when done was off by tens of thousands.</param>
/// <param name="AtALoss">It would end below zero. Never said of a project with no agreed price.</param>
public sealed record ScenarioProjectRow(ProtonNamed Project, ScenarioRowBasis Basis, decimal Profit, decimal ProfitChanged, decimal ProfitChange, bool AtALoss);

/// <param name="LeftOut">The projects taken out of the changed figures.</param>
/// <param name="NoPriceYet">Projects with no agreed price: their cost is in every figure with nothing against it. Empty when there are none.</param>
/// <param name="Affected">How many projects the change touches; <paramref name="MostAffected"/> lists the first ones.</param>
public sealed record BusinessScenario(
    ProjectSet Projects, IReadOnlyList<ProtonNamed> LeftOut, IReadOnlyList<ProtonNamed>? NoPriceYet, ScenarioSoFar SoFar, ScenarioWhenDone? WhenDone, int Affected,
    IReadOnlyList<ScenarioProjectRow> MostAffected, string Note);

/// <summary>What a change of prices or costs, or losing a client, would do to all of a business's projects together. Nothing is saved.</summary>
public sealed class SimulateBusinessScenarioTool(ProtonAnalysisService analysis) : ProtonReadTool<BusinessScenarioInput>
{
    private const int MaxAffected = 10;

    public override string Name => "simulate_business_scenario";

    public override string Description =>
        "What if, over a business's projects together: labour, other costs or prices up or down by a percentage, or without certain " +
        "clients or projects. Gives revenue, cost, profit and margin now and changed, on the work so far and where it is heading when " +
        "done (from now on, and as if from the start), and the projects it touches most. Use it for \"what if labour cost went up " +
        "10%\", \"where would we be without Atlas\". One project's scenario is simulate_project_financial_scenario. Nothing is saved.";

    public override bool Heavy => true;

    public override bool Analyzes => true;

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.Of<FinanceController>(nameof(FinanceController.Projects));

    protected override ProtonShown ShownOf(BusinessScenarioInput input, ProtonToolOutput output, ProtonToolContext context)
        => ProtonShown.Nowhere("a what-if worked out here");

    protected override async Task<ProtonToolOutput> RunAsync(BusinessScenarioInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var changes = new BusinessScenarioRules.Changes(Fraction(input.PriceChangePct), Fraction(input.LabourChangePct), Fraction(input.ExpensesChangePct));
        var withoutClients = input.WithoutClientIds ?? [];
        var withoutProjects = input.WithoutProjectIds ?? [];
        if (changes is { Price: 0, Labour: 0, Expenses: 0 } && withoutClients.Count == 0 && withoutProjects.Count == 0)
        {
            throw new ProtonToolInputException("Say what changes: price_change_pct, labour_change_pct, expenses_change_pct, without_client_ids or without_project_ids.");
        }

        var domain = context.DomainOf(input.Domain);
        var set = input.Projects ?? ProjectSet.Running;
        var money = (await analysis.FinanceProjectsAsync(domain, cancellationToken)).Projects;
        var clients = withoutClients.Count == 0 ? [] : await ClientsAsync(domain, context, cancellationToken);
        var internalWork = money.Count(p => p.BillingType == BillingType.Internal);
        var progress = (await analysis.ProjectsAsync(domain, cancellationToken)).ToDictionary(p => p.Id, p => p.ProgressPct);
        var chosen = money
            .Where(p => p.BillingType == BillingType.Client && set switch
            {
                ProjectSet.Running => ProtonProjects.IsRunning(p.Status),
                ProjectSet.Finished => !ProtonProjects.IsRunning(p.Status),
                _ => true,
            })
            .ToList();
        bool Without(FinanceProjectResponse p) => withoutProjects.Contains(p.ProjectId) || (clients.TryGetValue(p.ProjectId, out var client) && withoutClients.Contains(client));
        var leftOut = chosen.Where(Without).ToList();
        if ((withoutClients.Count > 0 || withoutProjects.Count > 0) && leftOut.Count == 0)
        {
            throw new ProtonToolInputException($"None of these {set.ToString().ToLowerInvariant()} {domain} projects are theirs: check the ids with find, or set projects to all.");
        }

        var results = chosen.Select(p => (Out: Without(p), Result: BusinessScenarioRules.Of(FactsOf(p, progress.GetValueOrDefault(p.ProjectId)), changes))).ToList();
        var kept = results.Where(r => !r.Out).Select(r => r.Result).ToList();
        var all = results.Select(r => r.Result).ToList();
        var before = BusinessScenarioRules.Money.Sum(all.Select(r => r.SoFar));
        var after = BusinessScenarioRules.Money.Sum(kept.Select(r => r.SoFarChanged));
        var affected = results.Select(r => RowOf(r.Result, r.Out)).Where(r => r.ProfitChange != 0).OrderByDescending(r => Math.Abs(r.ProfitChange)).ToList();
        var unpriced = chosen.Where(p => p.Revenue <= 0).Select(p => new ProtonNamed(p.ProjectId, p.Title)).ToList();
        var incomplete = ProtonProjects.CostsLeftOut(chosen);
        var result = new BusinessScenario(
            set,
            leftOut.Select(p => new ProtonNamed(p.ProjectId, p.Title)).ToList(),
            unpriced.Count > 0 ? unpriced : null,
            new ScenarioSoFar(chosen.Count, ScenarioMoney.Of(before), ScenarioMoney.Of(after), Math.Round(after.Profit - before.Profit, 2)),
            WhenDone(all, kept),
            affected.Count,
            affected.Take(MaxAffected).ToList(),
            "A calculation, nothing is saved or changed. In USD net of TVA. so_far is as if the change had been there from the start, on what was priced and spent up to now; " +
            "when_done is each project where it is heading (so far ÷ progress). It keeps everything else as it is: hours, prices, clients. " +
            "Say which of the figures you give, and that it is an estimate. " +
            "most_affected gives each project's profit on the basis its row names: when_done_from_now is its profit when done, not on the work so far." +
            (affected.Count > MaxAffected ? $" most_affected lists {MaxAffected} of the {affected.Count} it touches; the totals cover them all." : "") +
            (unpriced.Count > 0 ? $" {unpriced.Count} of the projects have no agreed price yet, so only their cost counts, and a price change does nothing to them: say so." : "") +
            (incomplete.Count > 0 ? " Part of the cost couldn't be counted (see omitted), so the real cost is higher: say so." : ""));

        var name = ProtonInsights.DomainName(domain);
        return new ProtonToolOutput(result, result.LeftOut.Concat(result.MostAffected.Select(p => p.Project)).Distinct().Select(p => new ProtonRef(ProtonRefType.Project, p.Id, p.Name, domain)).ToList())
        {
            Basis = new ProtonBasis(
                "What-if over the projects", null, null, set != ProjectSet.Finished, null, $"{chosen.Count} {set.ToString().ToLowerInvariant()} {name} client projects",
                [
                    "when done: a finished project as recorded; a running one so far ÷ progress, from 5% on",
                    "from now on: a cost change touches only the cost still to come; from the start: all of it",
                ],
                [
                    "company costs no project carries: overhead, admins' salaries, paid leave",
                    .. internalWork > 0 ? new[] { $"internal projects: {internalWork}, cost only" } : [],
                    .. incomplete,
                ]),
            Datasets = Datasets(result),
        };
    }

    private async Task<Dictionary<long, long>> ClientsAsync(string domain, ProtonToolContext context, CancellationToken cancellationToken)
        => await context.CanCallAsync(ProtonAnalysisService.ProjectList)
            ? (await analysis.ProjectsAsync(domain, cancellationToken)).Where(p => p.Client is not null).ToDictionary(p => p.Id, p => p.Client!.Id)
            : throw new ProtonToolInputException("This user can't see projects, so a client's can't be told apart.");

    private static BusinessScenarioRules.ProjectFacts FactsOf(FinanceProjectResponse p, int progress)
        => new(
            p.ProjectId, p.Title, !ProtonProjects.IsRunning(p.Status), progress, p.Revenue, p.Cost.Labour + p.Cost.GroundLabour, p.Cost.Expenses + p.Cost.SiteExpenses,
            ProtonProjects.PocketNet(p));

    private static ScenarioWhenDone? WhenDone(IReadOnlyList<BusinessScenarioRules.ProjectResult> all, IReadOnlyList<BusinessScenarioRules.ProjectResult> kept)
    {
        var projected = all.Where(r => r.AtCompletion is not null).ToList();
        if (projected.Count == 0)
        {
            return null;
        }

        var now = BusinessScenarioRules.Money.Sum(projected.Select(r => r.AtCompletion!));
        var fromNow = BusinessScenarioRules.Money.Sum(kept.Select(r => r.AtCompletionFromNow).OfType<BusinessScenarioRules.Money>());
        var fromStart = BusinessScenarioRules.Money.Sum(kept.Select(r => r.AtCompletionFromStart).OfType<BusinessScenarioRules.Money>());
        return new ScenarioWhenDone(
            projected.Count, ScenarioMoney.Of(now), ScenarioMoney.Of(fromNow), Math.Round(fromNow.Profit - now.Profit, 2),
            ScenarioMoney.Of(fromStart), Math.Round(fromStart.Profit - now.Profit, 2),
            all.Where(r => r.AtCompletion is null).Select(r => new ProtonNamed(r.Project.ProjectId, r.Project.Title)).ToList());
    }

    private static ScenarioProjectRow RowOf(BusinessScenarioRules.ProjectResult r, bool leftOut)
    {
        var now = (r.AtCompletion ?? r.SoFar).Profit;
        var changed = leftOut ? 0 : (r.AtCompletionFromNow ?? r.SoFarChanged).Profit;
        return new ScenarioProjectRow(
            new ProtonNamed(r.Project.ProjectId, r.Project.Title), r.AtCompletion is null ? ScenarioRowBasis.SoFar : ScenarioRowBasis.WhenDoneFromNow, Math.Round(now, 2), Math.Round(changed, 2), Math.Round(changed - now, 2), r.Project.Price > 0 && changed < 0);
    }

    private static IReadOnlyList<ProtonDataset> Datasets(BusinessScenario s)
    {
        IReadOnlyList<ProtonColumn> figures =
        [
            ProtonDatasets.Label("case", "Case"), ProtonDatasets.Figure("price", "Agreed price", ProtonUnit.Usd), ProtonDatasets.Figure("cost", "Cost", ProtonUnit.Usd),
            ProtonDatasets.Figure("profit", "Profit", ProtonUnit.Usd), ProtonDatasets.Figure("margin", "Margin", ProtonUnit.Percent),
        ];
        ProtonDataRow Row(string name, ScenarioMoney m) => ProtonDatasets.Row(
            null, ProtonCell.Of(name), ProtonCell.Of((decimal?)m.Price), ProtonCell.Of((decimal?)m.Cost), ProtonCell.Of((decimal?)m.Profit), ProtonCell.Of(m.MarginPct));
        return ProtonDatasets.WithRows(
            new ProtonDataset("What if, on the work so far", figures, [Row("As it is", s.SoFar.Now), Row("Changed", s.SoFar.Changed)]),
            s.WhenDone is not { } w ? null : new ProtonDataset(
                "What if, when the projects are done", figures, [Row("As it is heading", w.Now), Row("Changed from now on", w.FromNow), Row("Changed from the start", w.FromStart)]));
    }

    private static decimal Fraction(decimal? pct)
        => pct is < -100 or > 500 ? throw new ProtonToolInputException("A change is from -100 to 500 percent.") : (pct ?? 0) / 100m;
}

/// <summary>What the project tools say of a project in the same words.</summary>
internal static class ProtonProjects
{
    public static bool IsRunning(ProjectStatus status) => status is ProjectStatus.Active or ProjectStatus.Hold;

    public static string StatusName(ProjectStatus status) => status switch
    {
        ProjectStatus.Active => "Active",
        ProjectStatus.Hold => "On hold",
        ProjectStatus.Completed => "Completed",
        _ => "Archived",
    };

    /// <summary>What pocket money added to the profit of a client project (Execution): the app's profit is price − cost + this.</summary>
    public static decimal PocketNet(FinanceProjectResponse p) => p.BillingType == BillingType.Client ? p.Profit - (p.Revenue - p.Cost.Total) : 0;

    public static bool CostIncomplete(FinanceProjectResponse p) => p.Cost.Unconverted.Count > 0 || p.Cost.UnpricedLabourMinutes > 0;

    /// <summary>What of these projects' cost is in no figure, for basis.omitted.</summary>
    public static IReadOnlyList<string> CostsLeftOut(IEnumerable<FinanceProjectResponse> projects)
    {
        var all = projects.ToList();
        return
        [
            .. all.Any(p => p.Cost.Unconverted.Count > 0) ? new[] { ProtonAnalysis.UnconvertedLeftOut } : [],
            .. all.Any(p => p.Cost.UnpricedLabourMinutes > 0) ? new[] { "hours of people with no pay record: counted as hours, not in the labour cost" } : [],
        ];
    }
}
