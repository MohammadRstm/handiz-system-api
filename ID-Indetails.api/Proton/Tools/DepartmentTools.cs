using ID_Indetails.api.Controllers;
using ID_Indetails.api.DTO.Response.Projects;
using ID_Indetails.api.DTO.Response.WorkEntries;
using ID_Indetails.api.Proton.Actions;
using ID_Indetails.api.Proton.Ui;
using ID_Indetails.api.Services.Projects.Abstraction;

namespace ID_Indetails.api.Proton.Tools;

/// <summary>Who logged hours in a department: their minutes only. A person's cost beside their minutes is their hourly cost, which never reaches Proton.</summary>
public sealed record DepartmentPersonRow(string Person, int Minutes);

/// <param name="SharePercent">Its part of the price. Null without financial:view, like all the money here.</param>
/// <param name="ShareOfPrice">That part of the price in USD, plus its variation orders: what it earns the company, not a cost budget.</param>
/// <param name="LeftOfShare">The share less the cost; below zero when the labour has passed it.</param>
/// <param name="UnconvertedLabour">Labour with no exchange rate on its day, per currency: not in the cost or what is left.</param>
public sealed record DepartmentRow(
    long Id,
    string Name,
    decimal? SharePercent,
    decimal? ShareOfPrice,
    decimal? Cost,
    decimal? LeftOfShare,
    int? MinutesLogged,
    IReadOnlyList<CurrencyAmountResponse>? UnconvertedLabour,
    IReadOnlyList<DepartmentPersonRow>? People);

public sealed record DepartmentChangeRow(
    DateTime At, string ChangedBy, string Kind, string Before, string After, string? Reason);

/// <param name="Other">Hours by people in no department, or in one no longer on the project: they belong to no share.</param>
/// <param name="History">Newest first, the last 10; only for someone who may read it.</param>
/// <param name="MoreHistory">How many older changes there are than are listed.</param>
public sealed record ProjectDepartmentsCard(
    long ProjectId, string? FullFile, IReadOnlyList<DepartmentRow> Departments, DepartmentRow? Other, IReadOnlyList<DepartmentChangeRow>? History,
    int? MoreHistory);

/// <summary>
/// A Design project's departments, as GET /api/projects/{id}/departments shows them to this caller: who works on it
/// and, with financial:view, each one's share of the price, cost, hours and people. The history of the split only for whoever
/// may read it.
/// </summary>
public sealed class GetProjectDepartmentsTool(IProjectDepartmentService departments) : ProtonReadTool<ProjectIdInput>
{
    private const int MaxHistory = 10;

    private static readonly ProtonEndpoint HistoryEndpoint = ProtonEndpoint.Of<ProjectDepartmentsController>(nameof(ProjectDepartmentsController.History));

    public override string Name => "get_project_departments";

    public override string Description =>
        "A Design project's departments: which work on it, and, for someone who sees the money, each one's share of the price " +
        "(percentage and USD, with its variation orders), cost so far, what is left of the share, minutes logged, labour with " +
        "no exchange rate (listed, not counted) and who logged how many minutes (never a person's cost), plus " +
        "hours that belong to no share and the history of the split. A share of the price isn't a cost budget: that is " +
        "get_project_budget. Without money access only the department names. " +
        "Execution sites have no departments.";

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.Of<ProjectDepartmentsController>(nameof(ProjectDepartmentsController.Get));

    protected override ProtonShown ShownOf(ProjectIdInput input, ProtonToolOutput output, ProtonToolContext context)
        => ProtonShown.On(ProtonResultPlace.OnTab(input.ProjectId, ProtonProjectSection.Financials, ProtonSpot.ProjectDepartments));

    protected override async Task<ProtonToolOutput> RunAsync(ProjectIdInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var response = await departments.GetAsync(input.ProjectId, cancellationToken);
        IReadOnlyList<DepartmentChangeRow>? history = null;
        int? moreHistory = null;
        if (await context.CanCallAsync(HistoryEndpoint))
        {
            var changes = await departments.HistoryAsync(input.ProjectId, cancellationToken);
            moreHistory = Math.Max(0, changes.Count - MaxHistory);
            history = changes
                .Take(MaxHistory)
                .Select(c => new DepartmentChangeRow(
                    c.ChangedAt, c.ChangedBy.Name, c.Kind.ToString(), Split(c.Before), Split(c.After), c.Reason))
                .ToList();
        }

        var card = new ProjectDepartmentsCard(
            input.ProjectId, response.Name, response.Departments.Select(Row).ToList(),
            response.Other is { } other ? Row(0, "Other", null, other) : null, history, moreHistory);
        return new ProtonToolOutput(card, []);
    }

    private static DepartmentRow Row(ProjectDepartmentResponse d) => Row(d.Id, d.Name, d.Share, d.Money);

    private static DepartmentRow Row(long id, string name, decimal? share, DepartmentMoneyResponse? money)
        => new(id, name, share is { } s ? s * 100m : null, money?.Budget, money?.Cost, money?.Left, money?.Minutes, money?.Unconverted,
            money?.People.Select(p => new DepartmentPersonRow(p.Person.Name, p.Minutes)).ToList());

    private static string Split(IReadOnlyList<DepartmentShareResponse> split)
        => split.Count == 0 ? "none" : string.Join(", ", split.Select(s => $"{s.Name} {(s.Share * 100m).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)}%"));
}
