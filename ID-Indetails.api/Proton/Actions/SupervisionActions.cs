using System.ComponentModel;
using ID_Indetails.api.Business.Execution;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Controllers;
using ID_Indetails.api.DTO.Request.Execution;
using ID_Indetails.api.DTO.Response.Execution;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Exceptions.Base;
using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Proton.Ui;
using ID_Indetails.api.Services.Execution.Abstraction;
using ID_Indetails.api.Services.Projects.Abstraction;

namespace ID_Indetails.api.Proton.Actions;

/// <param name="Step">"record" or "remove".</param>
/// <param name="TakenBefore">The site's supervision taken when proposed, when the user sees it: if it changed since, the card's figures no longer hold.</param>
public sealed record SupervisionTakenArgs(
    string Step, long ProjectId, string Title, TakeSupervisionRequest? Take, long? WithdrawalId, decimal? TakenBefore);

public sealed record SupervisionTakenInput : ProtonActionInput
{
    public required long ProjectId { get; init; }

    [Description("record (the company took some of the site's supervision out of its account) or remove (one recorded by mistake).")]
    public required string Step { get; init; }

    [Description("record: USD taken, as the user gave it.")]
    public decimal? Amount { get; init; }

    [Description("record: the day it was taken, today or earlier; today when the user named none.")]
    public DateOnly? TakenOn { get; init; }

    [Description("record: a note, in the user's words.")]
    public string? Note { get; init; }

    [Description("remove: the id of the supervision taken, as get_site_account lists it.")]
    public long? WithdrawalId { get; init; }
}

/// <summary>
/// Supervision taken on an Execution client site, once confirmed: records what the company took of its supervision out
/// of the project account (POST /api/projects/{id}/supervision-withdrawals), or removes one recorded by mistake
/// (DELETE /api/supervision-withdrawals/{id}). It is not a cost: the site's profit never changes, only the cash in its
/// account and what is left to take. A removal can't be undone from the app.
/// </summary>
public sealed class ProposeSupervisionTakenTool(
    IProjectService projects, ISupervisionWithdrawalService withdrawals, IAccountFiguresService figures)
    : ProtonActionTool<SupervisionTakenInput, SupervisionTakenArgs>
{
    private const string Record = "record";
    private const string Remove = "remove";

    private static readonly ProtonEndpoint RemoveEndpoint = ProtonEndpoint.OfWrite<SupervisionWithdrawalsController>(nameof(SupervisionWithdrawalsController.Delete));

    public override string Name => "propose_supervision_taken";

    public override string Description =>
        "Propose recording supervision the company took out of an Execution client site's account (the amount the user " +
        "gave, the day, a note), at most what is left of what is due, or removing one recorded by mistake (its id from " +
        "get_site_account), which can't be undone. It is not a cost: the site's profit doesn't change, only the cash in its account.";

    // the site's supervision part, where what was taken is listed
    protected override ProtonResultPlace PlaceOf(SupervisionTakenArgs args, ProtonActionDone done)
        => ProtonResultPlace.Of(done.Refs[0], ProtonProjectSection.Financials, ProtonProjectPart.Supervision);

    public override ProtonActionRisk Risk => ProtonActionRisk.Medium;

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.OfWrite<SupervisionWithdrawalsController>(nameof(SupervisionWithdrawalsController.Create));

    public override IReadOnlyList<ProtonEndpoint> StepEndpoints => [Endpoint, RemoveEndpoint];

    protected override ProtonEndpoint? StepOf(SupervisionTakenArgs args) => args.Step == Record ? Endpoint : RemoveEndpoint;

    protected override async Task<(SupervisionTakenArgs, ProtonPreview, ProtonRef?)> ProposeAsync(
        SupervisionTakenInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var step = input.Step.Trim().ToLowerInvariant();
        if (step is not (Record or Remove))
        {
            throw new ProtonToolInputException("The step is record or remove.");
        }

        var site = await projects.GetAsync(input.ProjectId, cancellationToken);
        if (SupervisionRules.CheckSite(site.Domain, site.BillingType) is not null)
        {
            throw new ProtonToolInputException("Supervision is taken only on an Execution client site.");
        }

        // the figures need financial:view; someone who only records payments gets the card without them
        var account = context.Access.Has(PermissionCodes.FinancialView) ? await figures.GetAsync(site.Id, cancellationToken) : null;
        return step == Record
            ? ProposeRecord(input, context, site.Id, site.Title, account, ProjectText.Ref(site))
            : await ProposeRemoveAsync(input, site.Id, site.Title, account, ProjectText.Ref(site), cancellationToken);
    }

    private static (SupervisionTakenArgs, ProtonPreview, ProtonRef?) ProposeRecord(
        SupervisionTakenInput input, ProtonToolContext context, long siteId, string title, AccountFiguresResponse? account, ProtonRef target)
    {
        if (input.WithdrawalId is not null)
        {
            throw new ProtonToolInputException("Recording takes no withdrawal_id: that is for removing one.");
        }

        MoneyText.RequireGiven(context, input.Amount);
        var amount = input.Amount ?? throw new ProtonToolInputException("Give the amount the user said was taken.");
        if (amount <= 0)
        {
            throw new ProtonToolInputException("The amount must be more than zero.");
        }

        var takenOn = input.TakenOn ?? context.Today;
        if (SupervisionRules.CheckTakenOn(takenOn, context.Today) is { } future)
        {
            throw new ProtonToolInputException(future.Message);
        }

        var changes = new List<ProtonChange> { new("Taken on", null, ProjectText.Date(takenOn)) };
        if (account is not null)
        {
            if (SupervisionRules.CheckAmount(amount, account.Supervision.LeftUsd) is { } tooMuch)
            {
                throw new ProtonToolInputException(tooMuch.Message);
            }

            changes.Add(new ProtonChange("Supervision taken", MoneyText.Amount(account.Supervision.TakenUsd, "USD"), MoneyText.Amount(account.Supervision.TakenUsd + amount, "USD")));
            changes.Add(new ProtonChange("Supervision left", MoneyText.Amount(account.Supervision.LeftUsd, "USD"), MoneyText.Amount(account.Supervision.LeftUsd - amount, "USD")));
            changes.Add(new ProtonChange("Cash in account", MoneyText.Amount(account.CashInAccountUsd, "USD"), MoneyText.Amount(account.CashInAccountUsd - amount, "USD")));
        }

        var request = new TakeSupervisionRequest { AmountUsd = amount, TakenOn = takenOn, Note = MoneyText.Clean(input.Note) };
        if (request.Note is { } note)
        {
            changes.Add(new ProtonChange("Note", null, note));
        }

        return (new SupervisionTakenArgs(Record, siteId, title, request, null, account?.Supervision.TakenUsd),
            new ProtonPreview($"Record {MoneyText.Amount(amount, "USD")} of supervision taken from {title}", changes,
                "Not a cost: the site's profit doesn't change." + (account is null ? " The app checks it is no more than what is left." : ""),
                Confirm: ProtonConfirm.Typed, Phrase: MoneyText.Phrase(amount)),
            target);
    }

    private async Task<(SupervisionTakenArgs, ProtonPreview, ProtonRef?)> ProposeRemoveAsync(
        SupervisionTakenInput input, long siteId, string title, AccountFiguresResponse? account, ProtonRef target, CancellationToken cancellationToken)
    {
        if (input.Amount is not null || input.TakenOn is not null)
        {
            throw new ProtonToolInputException("Removing takes only the withdrawal_id: leave the amount and day out.");
        }

        var id = input.WithdrawalId ?? throw new ProtonToolInputException("Give the id of the supervision taken to remove (get_site_account lists them).");
        var taken = (await withdrawals.ListAsync(siteId, cancellationToken)).FirstOrDefault(w => w.Id == id)
            ?? throw new ProtonToolInputException($"{title} has no supervision taken with that id: get_site_account lists them with their ids.");
        var changes = new List<ProtonChange> { new("Taken on", ProjectText.Date(taken.TakenOn), "removed") };
        if (account is not null)
        {
            changes.Add(new ProtonChange("Supervision taken", MoneyText.Amount(account.Supervision.TakenUsd, "USD"), MoneyText.Amount(account.Supervision.TakenUsd - taken.AmountUsd, "USD")));
            changes.Add(new ProtonChange("Supervision left", MoneyText.Amount(account.Supervision.LeftUsd, "USD"), MoneyText.Amount(account.Supervision.LeftUsd + taken.AmountUsd, "USD")));
        }

        if (taken.Note is { } note)
        {
            changes.Add(new ProtonChange("Note", note, "removed"));
        }

        return (new SupervisionTakenArgs(Remove, siteId, title, null, taken.Id, account?.Supervision.TakenUsd),
            new ProtonPreview($"Remove the {MoneyText.Amount(taken.AmountUsd, "USD")} of supervision taken on {ProjectText.Date(taken.TakenOn)} from {title}", changes,
                "It stays on record, marked removed, and can't be put back: record it again if it was taken after all.",
                Confirm: ProtonConfirm.Typed, Phrase: MoneyText.Phrase(taken.AmountUsd), Irreversible: true),
            target);
    }

    protected override object? RequestOf(SupervisionTakenArgs args) => args.Take;

    protected override async Task<ProtonActionDone> ExecuteAsync(SupervisionTakenArgs args, ProtonToolContext context, CancellationToken cancellationToken)
    {
        if (args.TakenBefore is { } before && (await figures.GetAsync(args.ProjectId, cancellationToken)).Supervision.TakenUsd != before)
        {
            throw new BusinessRuleException(ErrorCodes.ProtonActionStale, "The site's supervision taken changed since Proton proposed this. Ask again.");
        }

        var site = await projects.GetAsync(args.ProjectId, cancellationToken);
        if (args.Take is { } take)
        {
            await withdrawals.TakeAsync(args.ProjectId, take, cancellationToken);
            return new ProtonActionDone($"Recorded {MoneyText.Amount(take.AmountUsd, "USD")} of supervision taken from {args.Title}.", "project", site.Id, [ProjectText.Ref(site)]);
        }

        await withdrawals.RemoveAsync(args.WithdrawalId!.Value, cancellationToken);
        return new ProtonActionDone($"Removed the supervision taken from {args.Title}.", "project", site.Id, [ProjectText.Ref(site)]);
    }
}
