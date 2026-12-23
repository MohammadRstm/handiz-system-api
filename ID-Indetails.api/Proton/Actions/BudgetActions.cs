using System.ComponentModel;
using ID_Indetails.api.Business.Projects;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Controllers;
using ID_Indetails.api.DTO.Request.Projects;
using ID_Indetails.api.DTO.Response.Projects;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Exceptions.Base;
using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Proton.Ui;
using ID_Indetails.api.Services.Projects.Abstraction;

namespace ID_Indetails.api.Proton.Actions;

public sealed record BudgetLineInput
{
    [Description("A Design department's line: its id (department_id from get_project_budget, or from get_project_departments).")]
    public long? DepartmentId { get; init; }

    [Description("A category line instead: expenses (Design); an expense category or ground_labour (Execution), as get_project_budget names them.")]
    public string? Category { get; init; }

    [Description("What the line may cost, in USD net of TVA, exactly as the user gave it. Leave out with remove.")]
    public decimal? Amount { get; init; }

    [Description("True to take the line out of the budget.")]
    public bool Remove { get; init; }
}

/// <param name="Version">The budget version the card was made from (0 for none): if another was set since, the card is stale.</param>
public sealed record ProjectBudgetArgs(long ProjectId, string ProjectTitle, int Version, SetProjectBudgetRequest Request);

public sealed record ProjectBudgetInput : ProtonActionInput
{
    public required long ProjectId { get; init; }

    [Description("Only the lines that change: a new amount, a new line, or one taken out. The other lines of the current version stay as they are.")]
    public required IReadOnlyList<BudgetLineInput> Lines { get; init; }

    [Description("Why the budget is set or changed, in the user's words. Required: ask when not given.")]
    public required string Reason { get; init; }

    [Description("The day it counts from, today or earlier. Default today.")]
    public DateOnly? EffectiveFrom { get; init; }
}

/// <summary>
/// Sets the next version of a project's cost budget, through PUT /api/projects/{id}/budget once confirmed: the current
/// version's lines with the user's changes, each new amount one they gave, with their reason. The card shows each line
/// before and after and the total, and names the project to confirm. Only the budget changes: no cost, price or profit.
/// </summary>
public sealed class ProposeProjectBudgetTool(IProjectService projects, IProjectBudgetService budgets, IProjectDepartmentService departments)
    : ProtonActionTool<ProjectBudgetInput, ProjectBudgetArgs>
{
    public override string Name => "propose_project_budget";

    public override string Description =>
        "Propose a new version of a project's cost budget, in USD net of TVA: a Design project's departments and expenses, a " +
        "site's expense categories and ground labour. Give only the lines that change (a new amount, a new line, or remove); " +
        "the rest of the current version stays. Each amount must be one the user gave, never worked out; the reason is the " +
        "user's, asked for when not given. Read the budget first (get_project_budget). It changes no cost, price or profit: " +
        "a department's share of a Design price is propose_department_shares. The user types the project's name on the card to confirm.";

    public override ProtonActionRisk Risk => ProtonActionRisk.Medium;

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.OfWrite<ProjectBudgetsController>(nameof(ProjectBudgetsController.Set));

    protected override async Task<(ProjectBudgetArgs, ProtonPreview, ProtonRef?)> ProposeAsync(
        ProjectBudgetInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        if (input.Lines.Count == 0)
        {
            throw new ProtonToolInputException("Say which lines change: a department or a category, with the amount the user gave.");
        }

        if (input.Lines.Any(l => (l.DepartmentId is null) == (MoneyText.Clean(l.Category) is null) || (l.Amount is null) != l.Remove))
        {
            throw new ProtonToolInputException("Each line is a department_id or a category, with an amount or remove: one of each.");
        }

        var project = await projects.GetAsync(input.ProjectId, cancellationToken);
        var budget = await budgets.GetAsync(project.Id, cancellationToken);
        MoneyText.RequireGiven(context, [.. input.Lines.Select(l => l.Amount)]);

        // the current version's lines, in their order, with the user's changes on top; a new line goes last
        var lines = budget.Lines.Select(l => new Line(l.TeamId, l.Category, l.Name, l.Amount, l.Amount)).ToList();
        var names = project.Domain == DomainCodes.Design
            ? (await departments.GetAsync(project.Id, cancellationToken)).Departments.ToDictionary(d => d.Id, d => d.Name)
            : new Dictionary<long, string>();
        foreach (var change in input.Lines)
        {
            var category = MoneyText.Clean(change.Category)?.ToLowerInvariant();
            var line = lines.FirstOrDefault(l => l.TeamId == change.DepartmentId && l.Category == category);
            if (change.Remove)
            {
                if (line is null)
                {
                    throw new ProtonToolInputException("That line isn't in the budget: nothing to remove.");
                }

                line.After = null;
                continue;
            }

            if (line is null)
            {
                var name = change.DepartmentId is { } teamId
                    ? names.GetValueOrDefault(teamId) ?? throw new ProtonToolInputException("That department doesn't work on this project: add it to the project first.")
                    : BudgetRules.NameOf(category!);
                lines.Add(new Line(change.DepartmentId, category, name, null, change.Amount));
            }
            else
            {
                line.After = change.Amount;
            }
        }

        var kept = lines.Where(l => l.After is not null).ToList();
        if (kept.Count == 0)
        {
            throw new ProtonToolInputException("A budget keeps at least one line.");
        }

        if (lines.All(l => l.Before == l.After))
        {
            throw new ProtonToolInputException("The budget is already this: say what should change.");
        }

        var request = new SetProjectBudgetRequest
        {
            Reason = input.Reason.Trim(),
            EffectiveFrom = input.EffectiveFrom,
            Lines = kept.Select(l => new ProjectBudgetLineRequest(l.TeamId, l.Category, l.After!.Value)).ToList(),
        };
        var changes = lines.Select(l => new ProtonChange(l.Name, l.Before is { } before ? Usd(before) : null, l.After is { } after ? Usd(after) : "removed")).ToList();
        changes.Add(new ProtonChange("Total", budget.Current is { } current ? Usd(current.Total) : null, Usd(kept.Sum(l => l.After!.Value))));
        changes.Add(new ProtonChange("Counts from", null, ProjectText.Date(input.EffectiveFrom ?? context.Today)));
        changes.Add(new ProtonChange("Reason", null, request.Reason));
        var version = budget.Current?.Version ?? 0;
        return (new ProjectBudgetArgs(project.Id, project.Title, version, request),
            new ProtonPreview($"Set version {version + 1} of {project.Title}'s cost budget", changes,
                "Only the budget changes: no cost, price or profit. The earlier versions are kept with their reasons.",
                Confirm: ProtonConfirm.Typed, Phrase: project.Title),
            ProjectText.Ref(project));
    }

    protected override object RequestOf(ProjectBudgetArgs args) => args.Request;

    protected override async Task<ProtonActionDone> ExecuteAsync(ProjectBudgetArgs args, ProtonToolContext context, CancellationToken cancellationToken)
    {
        if (((await budgets.GetAsync(args.ProjectId, cancellationToken)).Current?.Version ?? 0) != args.Version)
        {
            throw new BusinessRuleException(ErrorCodes.ProtonActionStale, "The budget changed since Proton proposed this. Ask again.");
        }

        var set = await budgets.SetAsync(args.ProjectId, args.Request, cancellationToken);
        return new ProtonActionDone($"Set version {set.Current!.Version} of {args.ProjectTitle}'s cost budget.", "project", args.ProjectId,
            [new ProtonRef(ProtonRefType.Project, args.ProjectId, args.ProjectTitle, set.Domain)]);
    }

    // the budget's versions, with the new one and its reason
    protected override ProtonResultPlace PlaceOf(ProjectBudgetArgs args, ProtonActionDone done)
        => ProtonResultPlace.OnSurface(ProtonSurface.BudgetHistory, args.ProjectId, domain: done.Refs[0].Domain);

    private static string Usd(decimal amount) => MoneyText.Amount(amount, "USD");

    private sealed class Line(long? teamId, string? category, string name, decimal? before, decimal? after)
    {
        public long? TeamId { get; } = teamId;

        public string? Category { get; } = category;

        public string Name { get; } = name;

        public decimal? Before { get; } = before;

        public decimal? After { get; set; } = after;
    }
}
