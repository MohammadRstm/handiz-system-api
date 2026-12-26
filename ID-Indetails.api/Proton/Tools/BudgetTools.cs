using System.ComponentModel;
using ID_Indetails.api.Business.Projects;
using ID_Indetails.api.Business.Proton;
using ID_Indetails.api.Controllers;
using ID_Indetails.api.DTO.Response.Projects;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Proton.Actions;
using ID_Indetails.api.Proton.Ui;
using ID_Indetails.api.Services.Projects.Abstraction;

namespace ID_Indetails.api.Proton.Tools;

/// <summary>A line of a project's cost budget against what was spent on it so far.</summary>
/// <param name="DepartmentId">A Design department's line; null for a category.</param>
/// <param name="Category">expenses, a site expense category or ground_labour; null for a department.</param>
/// <param name="UsedPct">The cost so far as a percentage of the amount, to one decimal; empty on an amount of 0.</param>
/// <param name="WhenDone">Where a running project's line is heading (get_budget_overview).</param>
public sealed record BudgetLineRow(
    string Name, long? DepartmentId, string? Category, decimal Amount, decimal Cost, decimal Left, decimal? UsedPct, BudgetStanding Standing,
    BudgetHeading? WhenDone = null)
{
    public static BudgetLineRow Of(ProjectBudgetLineResponse l)
        => new(l.Name, l.TeamId, l.Category, l.Amount, l.Cost, l.Left, BudgetRules.UsedPct(l.Amount, l.Cost), BudgetRules.StandingOf(l.Amount, l.Cost));
}

/// <summary>What a budget, or a line of it, is heading for when the project is done: the cost so far ÷ its progress.</summary>
/// <param name="Left">Below zero when it is heading over.</param>
public sealed record BudgetHeading(decimal Cost, decimal Left, decimal? UsedPct, BudgetStanding Standing)
{
    /// <summary>Null for a finished project, whose cost is what it is, and for one too early to project.</summary>
    public static BudgetHeading? Of(decimal amount, decimal cost, ProjectWithBudgetResponse p)
    {
        if (!ProtonProjects.IsRunning(p.Status) || ProjectComparison.AtCompletion(cost, p.ProgressPct, false) is not { } projected)
        {
            return null;
        }

        var whenDone = Math.Round(projected, 2, MidpointRounding.AwayFromZero);
        return new BudgetHeading(whenDone, amount - whenDone, BudgetRules.UsedPct(amount, whenDone), BudgetRules.StandingOf(amount, whenDone));
    }
}

/// <summary>A project's whole budget against all its cost so far.</summary>
/// <param name="Cost">Every line's cost and the cost no line holds.</param>
public sealed record BudgetWhole(decimal Budget, decimal Cost, decimal Left, decimal? UsedPct, BudgetStanding Standing)
{
    /// <summary>Null while the project has no budget: there is nothing to measure its cost against.</summary>
    public static BudgetWhole? Of(ProjectBudgetResponse b)
    {
        if (b.Current is not { } current)
        {
            return null;
        }

        var cost = b.Lines.Sum(l => l.Cost) + b.Uncovered;
        return new(current.Total, cost, current.Total - cost, BudgetRules.UsedPct(current.Total, cost), BudgetRules.StandingOf(current.Total, cost));
    }
}

/// <summary>A version of the budget. It doesn't say who set it: no one is named beside an amount.</summary>
public sealed record BudgetVersionRow(int Version, DateOnly EffectiveFrom, string Reason, DateTime SetAt, decimal Total);

/// <summary>A project's cost budget, as GET /api/projects/{id}/budget returns it, without who set each version.</summary>
/// <param name="Current">The latest version; empty while the project has no budget.</param>
/// <param name="Overall">All the project's cost so far against the whole budget; empty while it has none.</param>
/// <param name="Uncovered">Cost so far on things with no line in the current version (all of it while there is none).</param>
/// <param name="Unconverted">Costs with no exchange rate on their day, in their own currency: in no figure here.</param>
/// <param name="Versions">Every version, the current one included, newest first.</param>
public sealed record ProjectCostBudget(
    long ProjectId,
    string Domain,
    BudgetVersionRow? Current,
    BudgetWhole? Overall,
    IReadOnlyList<BudgetLineRow> Lines,
    decimal Uncovered,
    IReadOnlyList<string>? Unconverted,
    IReadOnlyList<BudgetVersionRow> Versions,
    string Note);

/// <summary>What the budget tools say of a cost budget, in the same words.</summary>
internal static class ProtonBudgets
{
    /// <summary>A project's budget on its own page: on a Design project's financials tab, a site's overview.</summary>
    public static ProtonResultPlace PlaceOf(long projectId, string? domain) => ProtonResultPlace.OfProject(
        projectId, domain, (ProtonProjectSection.Financials, ProtonSpot.ProjectBudget), (ProtonProjectPart.Overview, ProtonSpot.SiteBudget));

    public static string StandingRule { get; } =
        $"over: cost so far above the amount; used_up: exactly at it, nothing left and not over; near: past {BudgetRules.NearShare * 100:0}% of it; " +
        "within: the rest. A line has its own standing and the whole budget another: a line can be over while the project is within its budget";

    public const string HeadingRule =
        "when_done: the cost so far ÷ the project's progress, a straight line, from 5% progress on; rough before half-way, and off for a line whose " +
        "work comes mostly early or late (a research department can have done its part)";

    public const string CostRule =
        "Each line's cost is the project's cost so far on what it holds, from the shared calculator, net of TVA, " +
        "converted at each day's rate: a department's labour, the project's expenses, a site's expenses of the category, its ground labour.";

    /// <summary>What a cost budget isn't, so no answer passes one figure off as another.</summary>
    public const string NotProfit =
        "A cost budget is what someone set the project may cost. It isn't a department's share of the price, and it says nothing about " +
        "profit: a project over a budget line can still be profitable (get_project_financial_summary).";
}

/// <summary>
/// A project's cost budget: each line (a Design department or expenses; a site's expense categories and ground labour)
/// with its amount, the cost so far and what is left, the cost no line holds, and every version with its reason.
/// </summary>
public sealed class GetProjectBudgetTool(IProjectBudgetService budgets) : ProtonReadTool<ProjectIdInput>
{
    public override string Name => "get_project_budget";

    public override string Description =>
        "A project's cost budget, in USD net of TVA: the current version's lines (a Design project's departments and its " +
        "expenses; a site's expense categories, materials, contractor, equipment, fees and other, and its ground labour), " +
        "each with its amount, the cost so far, what is left, the percentage used and its standing (over, used_up, near, " +
        "within); the same for the whole budget; the cost no line holds; and every version with its date and reason. This is " +
        "the cost budget someone set, not a department's share of the price (get_project_departments), and it isn't profit. " +
        "Use it for \"what is its budget\", \"is it over budget\", \"how much is left\" on one project; for several or all " +
        "projects, get_budget_overview.";

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.Of<ProjectBudgetsController>(nameof(ProjectBudgetsController.Get));

    protected override ProtonShown ShownOf(ProjectIdInput input, ProtonToolOutput output, ProtonToolContext context)
        => ProtonShown.On(ProtonBudgets.PlaceOf(input.ProjectId, (output.Data as ProjectCostBudget)?.Domain));

    protected override async Task<ProtonToolOutput> RunAsync(ProjectIdInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var b = await budgets.GetAsync(input.ProjectId, cancellationToken);
        var budget = new ProjectCostBudget(
            b.ProjectId,
            b.Domain,
            b.Current is null ? null : VersionOf(b.Current),
            BudgetWhole.Of(b),
            b.Lines.Select(BudgetLineRow.Of).ToList(),
            b.Uncovered,
            b.Unconverted.Count > 0 ? ProtonInsights.Amounts(b.Unconverted) : null,
            b.History.Select(VersionOf).ToList(),
            b.Current is null
                ? "The project has no cost budget yet: every cost so far is uncovered. Don't call anything over budget."
                : "All time, in USD net of TVA. A line's cost is what the project's money counts on it; left = amount − cost, " +
                  "below zero when it is over. overall counts all the cost, uncovered (cost no line holds) included. " +
                  $"{ProtonBudgets.NotProfit} Never work out one person's cost from a department's line.");

        return new ProtonToolOutput(budget, [])
        {
            Basis = new ProtonBasis(
                $"Cost budget of project #{b.ProjectId}",
                null,
                null,
                false,
                null,
                $"project #{b.ProjectId}, all time",
                [
                    ProtonBudgets.CostRule,
                    $"A line is over budget when its cost so far is above its amount. {ProtonBudgets.StandingRule}.",
                ],
                b.Unconverted.Count > 0
                    ? new[] { $"Costs with no exchange rate on their day: {string.Join(", ", ProtonInsights.Amounts(b.Unconverted))}." }
                    : Array.Empty<string>()),
            Datasets = Datasets(b),
        };
    }

    private static BudgetVersionRow VersionOf(ProjectBudgetVersionResponse v) => new(v.Version, v.EffectiveFrom, v.Reason, v.SetAt, v.Total);

    private static IReadOnlyList<ProtonDataset> Datasets(ProjectBudgetResponse b)
    {
        if (b.Current is null)
        {
            return [];
        }

        var usd = (string key, string label) => ProtonDatasets.Figure(key, label, ProtonUnit.Usd);
        var lines = new ProtonDataset(
            $"Cost budget, version {b.Current.Version}",
            [ProtonDatasets.Label("line", "Line"), usd("amount", "Budget"), usd("cost", "Cost so far"), usd("left", "Left")],
            b.Lines.Select(l => ProtonDatasets.Row(null, ProtonCell.Of(l.Name), ProtonCell.Of(l.Amount), ProtonCell.Of(l.Cost), ProtonCell.Of(l.Left))).ToList(),
            "All time",
            Notes:
            [
                $"Net of TVA. Budgeted {ProtonInsights.Usd(b.Current.Total)} in all; cost no line holds: {ProtonInsights.Usd(b.Uncovered)}.",
            ]);
        return ProtonDatasets.WithRows(lines);
    }
}

public sealed record BudgetOverviewInput
{
    [Description("design or execution. Leave out for every business the user sees.")]
    public ProtonDomain? Domain { get; init; }

    [Description("Projects to return, most pressing first, 1 to 25 (default 12).")]
    public int? Limit { get; init; }

    [Description("Projects to skip: next_offset of the call before, to read the rest. Default 0.")]
    public int? Offset { get; init; }
}

/// <summary>A business's cost budgets counted, every project included whatever part of the list was shown.</summary>
/// <param name="OverInTotal">Projects whose whole cost is above their whole budget.</param>
/// <param name="WithALineOver">Projects with at least one line over, whether or not the whole is.</param>
/// <param name="OverOnLines">How far those lines are over, added up, in USD.</param>
/// <param name="LinesUsedUpOrNear">Lines spent to the cent or past 85% of their amount, and not over.</param>
/// <param name="HeadingOver">Running projects not over yet whose whole cost is heading above their budget when done.</param>
/// <param name="LinesHeadingOver">Lines not over yet that are heading over when their project is done.</param>
/// <param name="WithoutBudget">Projects no one set a budget for: they are neither within nor over one.</param>
public sealed record BudgetTotals(
    string Domain, int WithBudget, int OverInTotal, int WithALineOver, int LinesOver, decimal OverOnLines, int LinesUsedUpOrNear, int HeadingOver,
    int LinesHeadingOver, decimal OverOnLinesWhenDone, IReadOnlyList<BudgetLineProjects> ByLine, int WithoutBudget);

/// <param name="Over">The projects whose line of this name is over now: count them here.</param>
/// <param name="HeadingOver">The ones not over yet that are heading over when done.</param>
public sealed record BudgetLineProjects(string Line, IReadOnlyList<string> Over, IReadOnlyList<string> HeadingOver);

/// <param name="WhenDone">Where a running project's whole cost is heading.</param>
/// <param name="Lines">Only the lines that are over, used up, near or heading over, worst first.</param>
/// <param name="OtherLines">How many more lines the budget has, all within their amount.</param>
/// <param name="Uncovered">Cost so far no line holds: in the whole, on no line.</param>
/// <param name="Unconverted">Costs with no exchange rate on their day, in their own currency: in no figure here.</param>
public sealed record BudgetOverviewRow(
    ProtonNamed Project,
    string Domain,
    ProjectStatus ProjectStatus,
    int ProgressPct,
    BudgetWhole Overall,
    BudgetHeading? WhenDone,
    IReadOnlyList<BudgetLineRow> Lines,
    int OtherLines,
    decimal Uncovered,
    IReadOnlyList<string>? Unconverted);

/// <param name="Total">Projects with a budget, listed or not.</param>
/// <param name="Truncated">This isn't the whole list.</param>
/// <param name="NextOffset">The offset the rest starts at; empty when nothing is left.</param>
/// <param name="NoBudget">Active and on-hold projects without a budget, at most 25.</param>
public sealed record BudgetOverview(
    IReadOnlyList<BudgetTotals> Totals,
    int Total,
    IReadOnlyList<BudgetOverviewRow> Projects,
    bool Truncated,
    int? NextOffset,
    IReadOnlyList<ProtonNamed> NoBudget,
    string Note);

/// <summary>
/// The cost budgets of every project the caller may see, most pressing first, from one load: the same figures and rules
/// as <see cref="GetProjectBudgetTool"/>, so the two never disagree. It loads every budgeted project's money, so it is heavy.
/// </summary>
public sealed class GetBudgetOverviewTool(IProjectBudgetService budgets) : ProtonReadTool<BudgetOverviewInput>
{
    private const int MaxNoBudget = 25;

    public override string Name => "get_budget_overview";

    public override string Description =>
        "Every project's cost budget against its cost so far, in one call, in USD net of TVA, most pressing first: the whole " +
        "budget and each line that is over, used up or near its amount (past 85%), with the budget, the cost, what is left and " +
        "the percentage used; where each running project and line is heading when done, from its progress; how many are over, near " +
        "or heading over in all; and the projects with no budget. These are " +
        "the cost budgets someone set, not departments' shares of the price, and not profit. Use it for \"which projects are over " +
        "budget\", \"which will go over\", \"how are our budgets\"; get_project_budget has one project line by line.";

    public override bool Heavy => true;

    public override bool Analyzes => true;

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.Of<ProjectBudgetsController>(nameof(ProjectBudgetsController.Get));

    protected override ProtonShown ShownOf(BudgetOverviewInput input, ProtonToolOutput output, ProtonToolContext context)
        => output.Refs is [var worst, ..]
            ? ProtonShown.Sources("no page lists every budget; each project's page has its own", ProtonBudgets.PlaceOf(worst.Id, worst.Domain))
            : ProtonShown.Nowhere("no page lists every project's budget");

    protected override async Task<ProtonToolOutput> RunAsync(BudgetOverviewInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var all = await budgets.OverviewAsync(input.Domain.Code(), cancellationToken);
        var ranked = all
            .Where(p => p.Budget is not null)
            .Select(RowOf)
            .OrderByDescending(p => p.Overall.Standing == BudgetStanding.Over)
            .ThenByDescending(p => OverOn(p.Lines))
            .ThenByDescending(p => p.WhenDone?.Standing == BudgetStanding.Over)
            .ThenByDescending(p => p.Lines.Count > 0)
            .ThenByDescending(p => p.Lines.Count > 0 ? p.Lines.Max(l => l.UsedPct) : p.Overall.UsedPct)
            .ThenBy(p => p.Project.Id)
            .ToList();
        var offset = Math.Max(0, input.Offset ?? 0);
        var shown = ranked.Skip(offset).Take(ProtonText.Limit(input.Limit, 12, 25)).ToList();
        var without = all.Where(p => p.Budget is null).ToList();
        var running = without.Where(p => p.Status is ProjectStatus.Active or ProjectStatus.Hold).ToList();
        var part = ProtonAttention.Part(offset, shown.Count, ranked.Count, "projects with a budget");
        var overview = new BudgetOverview(
            all.GroupBy(p => p.Domain).Select(g => TotalsOf(g.Key, ranked.Where(p => p.Domain == g.Key).ToList(), g.Count(p => p.Budget is null))).ToList(),
            ranked.Count,
            shown,
            shown.Count < ranked.Count,
            ProtonAttention.Next(offset, shown.Count, ranked.Count),
            running.Take(MaxNoBudget).Select(p => new ProtonNamed(p.ProjectId, p.Title)).ToList(),
            $"All time, in USD net of TVA. overall is all the project's cost so far against its whole budget; lines are parts of it. {ProtonBudgets.StandingRule}. " +
            $"{ProtonBudgets.HeadingRule}: say it is a projection. " +
            $"Say whether it is a line or the whole that is over. {ProtonBudgets.NotProfit} A project with no budget is neither within nor over one. " +
            (part is null ? "Every project with a budget is listed." : $"{part} The totals cover them all.") +
            (running.Count > MaxNoBudget ? $" {running.Count - MaxNoBudget} more running projects have no budget." : string.Empty));

        return new ProtonToolOutput(overview, shown.Select(p => new ProtonRef(ProtonRefType.Project, p.Project.Id, p.Project.Name, p.Domain)).ToList())
        {
            Basis = new ProtonBasis(
                "Cost budgets against the cost so far",
                null,
                null,
                false,
                null,
                $"{(input.Domain is null ? "every business you see" : ProtonInsights.DomainName(input.Domain.Code()!))}: projects with a cost budget, all time",
                [ProtonBudgets.CostRule, $"{ProtonBudgets.StandingRule}.", $"{ProtonBudgets.HeadingRule}."],
                without.Count > 0 ? [$"{without.Count} projects with no cost budget: nothing to measure them against."] : []),
            Datasets = Datasets(ranked),
        };
    }

    private static BudgetOverviewRow RowOf(ProjectWithBudgetResponse p)
    {
        var b = p.Budget!;
        var whole = BudgetWhole.Of(b)!;
        var lines = b.Lines
            .Select(l => BudgetLineRow.Of(l) with { WhenDone = BudgetHeading.Of(l.Amount, l.Cost, p) })
            .Where(l => l.Standing != BudgetStanding.Within || l.WhenDone?.Standing == BudgetStanding.Over)
            .OrderBy(l => l.Standing)
            .ThenByDescending(l => l.Standing == BudgetStanding.Over ? -l.Left : l.UsedPct ?? 0)
            .ToList();
        return new BudgetOverviewRow(
            new ProtonNamed(p.ProjectId, p.Title), p.Domain, p.Status, p.ProgressPct, whole,
            BudgetHeading.Of(whole.Budget, whole.Cost, p), lines, b.Lines.Count - lines.Count, b.Uncovered,
            b.Unconverted.Count > 0 ? ProtonInsights.Amounts(b.Unconverted) : null);
    }

    private static BudgetTotals TotalsOf(string domain, IReadOnlyList<BudgetOverviewRow> projects, int withoutBudget)
    {
        var lines = projects.SelectMany(p => p.Lines).ToList();
        return new BudgetTotals(
            domain,
            projects.Count,
            projects.Count(p => p.Overall.Standing == BudgetStanding.Over),
            projects.Count(p => p.Lines.Any(l => l.Standing == BudgetStanding.Over)),
            lines.Count(l => l.Standing == BudgetStanding.Over),
            OverOn(lines),
            lines.Count(l => l.Standing is BudgetStanding.UsedUp or BudgetStanding.Near),
            projects.Count(p => p.Overall.Standing != BudgetStanding.Over && p.WhenDone?.Standing == BudgetStanding.Over),
            lines.Count(l => l.Standing != BudgetStanding.Over && l.WhenDone?.Standing == BudgetStanding.Over),
            lines.Sum(l => l.WhenDone is { Standing: BudgetStanding.Over } done ? -done.Left : l.Standing == BudgetStanding.Over ? -l.Left : 0),
            projects
                .SelectMany(p => p.Lines.Select(l => (Project: p.Project.Name, Line: l)))
                .Where(x => x.Line.Standing == BudgetStanding.Over || x.Line.WhenDone?.Standing == BudgetStanding.Over)
                .GroupBy(x => x.Line.Name)
                .Select(g => new BudgetLineProjects(
                    g.Key,
                    g.Where(x => x.Line.Standing == BudgetStanding.Over).Select(x => x.Project).ToList(),
                    g.Where(x => x.Line.Standing != BudgetStanding.Over).Select(x => x.Project).ToList()))
                .OrderByDescending(l => l.Over.Count)
                .ThenByDescending(l => l.HeadingOver.Count)
                .ToList(),
            withoutBudget);
    }

    /// <summary>How far the lines that are over are over, together.</summary>
    private static decimal OverOn(IEnumerable<BudgetLineRow> lines) => lines.Where(l => l.Standing == BudgetStanding.Over).Sum(l => -l.Left);

    /// <summary>Every budgeted project's whole budget, and the lines that are over, used up or near, whatever part was listed.</summary>
    private static IReadOnlyList<ProtonDataset> Datasets(IReadOnlyList<BudgetOverviewRow> ranked)
    {
        IReadOnlyList<ProtonColumn> Figures() =>
        [
            ProtonDatasets.Figure("budget", "Budget", ProtonUnit.Usd), ProtonDatasets.Figure("cost", "Cost so far", ProtonUnit.Usd),
            ProtonDatasets.Figure("left", "Left", ProtonUnit.Usd), ProtonDatasets.Figure("used", "Used", ProtonUnit.Percent),
        ];
        ProtonRef Link(BudgetOverviewRow p) => new(ProtonRefType.Project, p.Project.Id, p.Project.Name, p.Domain);
        var lines = ranked.SelectMany(p => p.Lines.Where(l => l.Standing != BudgetStanding.Within).Select(l => (Project: p, Line: l))).ToList();
        return ProtonDatasets.WithRows(
            new ProtonDataset(
                "Budget lines over, used up or near",
                [ProtonDatasets.Label("project", "Project"), ProtonDatasets.Label("line", "Line"), .. Figures()],
                lines.Take(ProtonDatasets.MaxRows).Select(x => ProtonDatasets.Row(
                    Link(x.Project), ProtonCell.Of(x.Project.Project.Name), ProtonCell.Of(x.Line.Name), ProtonCell.Of(x.Line.Amount),
                    ProtonCell.Of(x.Line.Cost), ProtonCell.Of(x.Line.Left), ProtonCell.Of(x.Line.UsedPct))).ToList(),
                "All time",
                lines.Count,
                Notes: ["Net of TVA. Lines of a cost budget, not the project's whole budget and not profit."]),
            new ProtonDataset(
                "Whole cost budgets",
                [ProtonDatasets.Label("project", "Project"), .. Figures(), ProtonDatasets.Figure("when_done", "Cost when done", ProtonUnit.Usd)],
                ranked.Take(ProtonDatasets.MaxRows).Select(p => ProtonDatasets.Row(
                    Link(p), ProtonCell.Of(p.Project.Name), ProtonCell.Of(p.Overall.Budget), ProtonCell.Of(p.Overall.Cost), ProtonCell.Of(p.Overall.Left),
                    ProtonCell.Of(p.Overall.UsedPct), ProtonCell.Of(p.WhenDone?.Cost))).ToList(),
                "All time",
                ranked.Count,
                Notes: ["Net of TVA. All of each project's cost so far against its whole budget. Cost when done: so far ÷ progress, for a running project."]));
    }
}
