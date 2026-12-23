using System.ComponentModel;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Controllers;
using ID_Indetails.api.DTO.Response.Projects;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Exceptions.Base;
using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Proton.Ui;
using ID_Indetails.api.Services.Projects.Abstraction;

namespace ID_Indetails.api.Proton.Actions;

public enum ProtonBlockedChangeStep
{
    Force,
    Dismiss,
}

/// <param name="Summary">The change in words as the card showed it: it never changes, so a different one means a different change.</param>
public sealed record BlockedChangeArgs(ProtonBlockedChangeStep Step, long ChangeId, string Summary);

public sealed record BlockedChangeInput : ProtonActionInput
{
    [Description("A refused change waiting for a decision. Its id is on the change blocked or log department blocked notification (get_my_notifications); otherwise the user gives it.")]
    public required long BlockedChangeId { get; init; }

    [Description("force: make the refused change anyway, past the profit floor; for hours waiting for their logger's department, approve " +
                 "these hours alone, without adding the department. dismiss: drop it (waiting hours are turned down). Only when the user said which. " +
                 "Hours logged on a day of someone's time off are decided in the app, never here.")]
    public required ProtonBlockedChangeStep Step { get; init; }
}

/// <summary>
/// Decides a change the profit floor refused, through POST /api/blocked-changes/{id}/force or /dismiss once confirmed.
/// Forcing makes a change that takes the project's profit to zero or below, once: a person's deliberate call, so the user
/// types the project's name. Dismissing drops it. Hours logged by someone whose department isn't on the project wait the
/// same way: forcing approves these hours alone, without adding the department (they count outside the project's
/// departments), dismissing turns them down, and adding the department instead lets every hour waiting for it through
/// (docs/projects.md, "Departments").
/// </summary>
public sealed class ProposeBlockedChangeTool(IBlockedChangeService changes) : ProtonActionTool<BlockedChangeInput, BlockedChangeArgs>
{
    public override string Name => "propose_blocked_change";

    public override string Description =>
        "Propose forcing through, or dropping, a change the profit floor refused (it would take a project's profit to zero or " +
        "below), such as a cost, a payment change or a Design VO that lowers the price. Forcing makes it anyway, once, and the user " +
        "checks the project's name on the card before confirming; dropping keeps the profit as it is. Hours waiting because their logger's department " +
        "isn't on the project are approved by forcing (these hours alone go through, counted outside the project's departments, and the department " +
        "isn't added) or turned down by dropping; to let every hour from that department through, add the department instead " +
        "(propose_project_departments). Only when the user asked for one of these.";

    public override ProtonActionRisk Risk => ProtonActionRisk.Medium;

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.OfWrite<BlockedChangesController>(nameof(BlockedChangesController.Force));

    private static readonly ProtonEndpoint Dismiss = ProtonEndpoint.OfWrite<BlockedChangesController>(nameof(BlockedChangesController.Dismiss));

    public override IReadOnlyList<ProtonEndpoint> StepEndpoints => [Endpoint, Dismiss];

    protected override ProtonEndpoint StepOf(BlockedChangeArgs args) => args.Step == ProtonBlockedChangeStep.Force ? Endpoint : Dismiss;

    protected override async Task<(BlockedChangeArgs, ProtonPreview, ProtonRef?)> ProposeAsync(
        BlockedChangeInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        await context.RequireAsync(input.Step == ProtonBlockedChangeStep.Force ? Endpoint : Dismiss);
        var change = await changes.GetAsync(input.BlockedChangeId, cancellationToken);
        if (change.Status != BlockedChangeStatus.Pending)
        {
            throw new ProtonToolInputException("That change was already forced through or dismissed.");
        }

        var by = change.RequestedBy.Name;
        var target = new ProtonRef(ProtonRefType.Project, change.ProjectId, change.ProjectTitle, change.Domain);
        if (change.Kind == BlockedChangeKind.PayChange)
        {
            throw new ProtonToolInputException("A held pay change is decided in the app by a super admin: pay never reaches Proton.");
        }

        if (change.Kind == BlockedChangeKind.WorkEntryTimeOff)
        {
            throw new ProtonToolInputException(
                "Hours logged on a day of someone's time off are approved (as overtime or normal hours) or turned down in the app by a super admin: time off isn't covered by Proton yet.");
        }

        var waiting = change.Kind == BlockedChangeKind.WorkEntryDepartment;
        if (waiting && input.Step == ProtonBlockedChangeStep.Force)
        {
            return (new BlockedChangeArgs(input.Step, change.Id, change.Summary),
                new ProtonPreview($"Approve {by}'s hours on {change.ProjectTitle}",
                    [new ProtonChange("Hours waiting", change.Summary, "logged")],
                    $"Logged by {by}, whose department isn't one of {change.ProjectTitle}'s. Approving logs these hours alone, without adding the " +
                    "department: they count outside the project's departments, with no share of its price. A change is decided once.",
                    Irreversible: true),
                target);
        }

        if (input.Step == ProtonBlockedChangeStep.Dismiss)
        {
            return (new BlockedChangeArgs(input.Step, change.Id, change.Summary),
                new ProtonPreview($"Drop the refused change on {change.ProjectTitle}",
                    [new ProtonChange("Refused change", change.Summary, "dropped")],
                    waiting
                        ? $"Logged by {by}. The hours are turned down: dropped and never counted, even if the department is added later, and {by} is told; a change is decided once."
                        : $"Asked by {by}. Nothing is made and the project's profit stays as it is; a change is decided once.",
                    Irreversible: true),
                target);
        }

        return (new BlockedChangeArgs(input.Step, change.Id, change.Summary),
            new ProtonPreview($"Force a refused change on {change.ProjectTitle}",
                [new ProtonChange("Refused change", change.Summary, "made anyway")],
                $"Asked by {by}. It was refused because it takes the project's profit to zero or below, and its profit is {MoneyText.Amount(change.ProfitNow, "USD")} now. " +
                "Forcing makes it once, as it was asked, and a change is decided once.",
                Confirm: ProtonConfirm.Typed, Phrase: change.ProjectTitle, Irreversible: true),
            target);
    }

    protected override object? RequestOf(BlockedChangeArgs args) => null;

    protected override async Task<ProtonActionDone> ExecuteAsync(BlockedChangeArgs args, ProtonToolContext context, CancellationToken cancellationToken)
    {
        // the user decided on the card they saw: it must still be that change, and still waiting
        var current = await changes.GetAsync(args.ChangeId, cancellationToken);
        if (current.Status != BlockedChangeStatus.Pending || current.Summary != args.Summary)
        {
            throw new BusinessRuleException(ErrorCodes.ProtonActionStale, "The refused change was decided or changed since Proton proposed this. Ask again.");
        }

        var target = new ProtonRef(ProtonRefType.Project, current.ProjectId, current.ProjectTitle, current.Domain);
        if (args.Step == ProtonBlockedChangeStep.Dismiss)
        {
            await changes.DismissAsync(args.ChangeId, cancellationToken);
            return new ProtonActionDone($"Dropped the refused change on {current.ProjectTitle}.", "blocked_change", args.ChangeId, [target]);
        }

        await changes.ForceAsync(args.ChangeId, cancellationToken: cancellationToken);
        return new ProtonActionDone($"Made the refused change on {current.ProjectTitle}.", "blocked_change", args.ChangeId, [target]);
    }

    // the refused change's own window, which now shows it decided (a forced change's effect is on the project, but a dropped one has none)
    protected override ProtonResultPlace PlaceOf(BlockedChangeArgs args, ProtonActionDone done)
        => ProtonResultPlace.OnSurface(ProtonSurface.BlockedChange, done.Refs[0].Id, args.ChangeId, done.Refs[0].Domain);
}
