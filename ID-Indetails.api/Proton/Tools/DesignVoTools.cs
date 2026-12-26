using System.ComponentModel;
using ID_Indetails.api.Business.Proton;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Controllers;
using ID_Indetails.api.DTO.Response.Projects;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Proton.Actions;
using ID_Indetails.api.Proton.Ui;
using ID_Indetails.api.Services.Projects.Abstraction;

namespace ID_Indetails.api.Proton.Tools;

public sealed record DesignVosInput
{
    [Description("A Design client project: an id from find or another tool. Leave out for the variation orders of every project.")]
    public long? ProjectId { get; init; }

    [Description("Only those pending (waiting for the client), applied or cancelled.")]
    public DesignVoStatus? Status { get; init; }
}

public sealed record DesignVoLineRow(string Description, decimal Amount);

public sealed record DesignVoDepartmentRow(long DepartmentId, string Department, decimal Amount);

/// <param name="TotalUsd">Before TVA; below zero for less work.</param>
public sealed record DesignVoRow(
    long Id,
    string Number,
    string Title,
    DesignVoStatus Status,
    DesignVoSplit Split,
    decimal TotalUsd,
    decimal TvaUsd,
    decimal TotalWithTvaUsd,
    IReadOnlyList<DesignVoLineRow> Lines,
    IReadOnlyList<DesignVoDepartmentRow> Departments,
    int? OutsideScopeMinutes,
    DateOnly? OutsideScopeFrom,
    string CreatedBy,
    DateTime CreatedAt,
    DateTime? SentAt,
    DateTime? AppliedAt,
    DateTime? CancelledAt)
{
    public static DesignVoRow Of(DesignVoResponse v) => new(
        v.Id, v.Number, ProtonText.Cut(v.Title, 200)!, v.Status, v.Split, v.TotalUsd, v.TvaUsd, v.TotalWithTvaUsd,
        v.Lines.Select(l => new DesignVoLineRow(ProtonText.Cut(l.Description, 300)!, l.Amount)).ToList(),
        v.Allocations.Select(a => new DesignVoDepartmentRow(a.DepartmentId, a.Name, a.Amount)).ToList(),
        v.OutsideScopeMinutes, v.OutsideScopeFrom, v.CreatedBy.Name, v.CreatedAt, v.SentAt, v.AppliedAt, v.CancelledAt);
}

/// <param name="Share">A fraction (0.25 is 25%): what a VO split by the shares gives the department.</param>
public sealed record DesignVoDepartment(long DepartmentId, string Name, decimal? Share);

/// <param name="PriceUsd">The project's agreed price before TVA: the customer payment plus the applied VOs.</param>
/// <param name="OutsideScopeMinutes">Hours logged outside the agreed scope since <paramref name="OutsideScopeFrom"/>: what a new VO can show.</param>
public sealed record DesignVoList(
    decimal PriceUsd,
    decimal AppliedUsd,
    decimal PendingUsd,
    DateOnly OutsideScopeFrom,
    int OutsideScopeMinutes,
    IReadOnlyList<DesignVoDepartment> Departments,
    IReadOnlyList<DesignVoRow> Vos,
    string Note);

public sealed record ProjectVoRow(
    long Id, string Number, string Title, DesignVoStatus Status, long ProjectId, string Project, decimal TotalUsd, decimal TotalWithTvaUsd,
    DateTime CreatedAt, string CreatedBy, DateTime? SentAt, DateTime? AppliedAt, DateTime? CancelledAt);

/// <param name="Count">Every VO that matches; <paramref name="Vos"/> holds the newest of them.</param>
/// <param name="PendingUsd">Before TVA, over every pending VO that matches.</param>
public sealed record AllDesignVos(int Count, int Pending, decimal PendingUsd, int Applied, decimal AppliedUsd, IReadOnlyList<ProjectVoRow> Vos, string Note);

/// <summary>
/// A Design client project's variation orders and the hours outside the agreed scope, as GET /api/projects/{id}/design-vos and
/// /design-vos/outside-scope return them, or the variation orders of every project: for those who see the money.
/// </summary>
public sealed class ListDesignVosTool(IDesignVoService vos, IProjectService projects, IProjectDepartmentService departments) : ProtonReadTool<DesignVosInput>
{
    private const int MaxRows = 50;

    public override string Name => "list_design_vos";

    public override string Description =>
        "Variation orders (VOs) of Design client projects, newest first. With no project: every project's, with how many wait for the " +
        "client and what they come to, in one call. With one: number, title, status (pending, applied or cancelled), lines, total " +
        "before and with TVA, how it is split between departments, and when it was sent, applied or cancelled; the project's price and " +
        "what the VOs make of it; the hours logged outside the agreed scope since the last applied VO; and the project's departments " +
        "with their shares. The ids are what propose_design_vo needs. Execution sites have BOQ variation orders (list_boqs).";

    public override string? OnlyInDomain => DomainCodes.Design;

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.Of<DesignVosController>(nameof(DesignVosController.List));

    protected override ProtonShown ShownOf(DesignVosInput input, ProtonToolOutput output, ProtonToolContext context)
        => input.ProjectId is { } project
            ? ProtonShown.On(ProtonResultPlace.OnTab(project, ProtonProjectSection.Vos, ProtonSpot.ProjectVos))
                .NearWhen(input.Status is not null, ProtonShown.WithoutFilter)
            : output.Refs is [var first, ..]
                ? ProtonShown.Sources(
                    "no page lists every project's; each project's tab has its own", ProtonResultPlace.OnTab(first.Id, ProtonProjectSection.Vos, ProtonSpot.ProjectVos))
                : ProtonShown.Nowhere("no page lists every project's variation orders");

    protected override async Task<ProtonToolOutput> RunAsync(DesignVosInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        if (input.ProjectId is not { } projectId)
        {
            return await AllAsync(input.Status, cancellationToken);
        }

        var list = await vos.ListAsync(projectId, cancellationToken);
        var outside = await vos.OutsideScopeAsync(projectId, cancellationToken);
        var project = await projects.GetAsync(projectId, cancellationToken);
        var shares = await departments.GetAsync(projectId, cancellationToken);
        var rows = list.Where(v => input.Status is null || v.Status == input.Status).Select(DesignVoRow.Of).ToList();
        return ProtonToolOutput.Of(
            new DesignVoList(
                project.Money?.Revenue ?? 0,
                list.Where(v => v.Status == DesignVoStatus.Applied).Sum(v => v.TotalUsd),
                list.Where(v => v.Status == DesignVoStatus.Pending).Sum(v => v.TotalUsd),
                outside.From, outside.Minutes,
                shares.Departments.Select(d => new DesignVoDepartment(d.Id, d.Name, d.Share)).ToList(),
                rows,
                "Amounts are in USD before TVA. Only applied VOs are part of the price; a pending one waits for the client to confirm."),
            new ProtonRef(ProtonRefType.Project, project.Id, project.Title, project.Domain));
    }

    private async Task<ProtonToolOutput> AllAsync(DesignVoStatus? status, CancellationToken cancellationToken)
    {
        var all = await vos.ListAllAsync(status, cancellationToken);
        List<DesignVoResponse> Of(DesignVoStatus wanted) => all.Select(v => v.Vo).Where(v => v.Status == wanted).ToList();
        var (pending, applied) = (Of(DesignVoStatus.Pending), Of(DesignVoStatus.Applied));
        var rows = all.Take(MaxRows).Select(v => new ProjectVoRow(
            v.Vo.Id, v.Vo.Number, ProtonText.Cut(v.Vo.Title, 200)!, v.Vo.Status, v.Vo.ProjectId, v.ProjectTitle, v.Vo.TotalUsd, v.Vo.TotalWithTvaUsd,
            v.Vo.CreatedAt, v.Vo.CreatedBy.Name, v.Vo.SentAt, v.Vo.AppliedAt, v.Vo.CancelledAt)).ToList();
        return new ProtonToolOutput(
            new AllDesignVos(
                all.Count, pending.Count, pending.Sum(v => v.TotalUsd), applied.Count, applied.Sum(v => v.TotalUsd), rows,
                "Amounts are in USD before TVA unless named with it. A pending VO waits for the client and isn't part of the price yet. Ask with a " +
                "project for its lines and departments." + (all.Count > rows.Count ? $" Listed are the newest {rows.Count} of {all.Count}; the counts and totals cover them all." : "")),
            rows.Select(r => new ProtonRef(ProtonRefType.Project, r.ProjectId, r.Project, DomainCodes.Design)).Distinct().ToList());
    }
}
