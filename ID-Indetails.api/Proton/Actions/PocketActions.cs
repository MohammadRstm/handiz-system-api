using System.ComponentModel;
using ID_Indetails.api.Business.Execution;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Controllers;
using ID_Indetails.api.DTO.Request.Execution;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Exceptions.Base;
using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Proton.Ui;
using ID_Indetails.api.Services.Execution.Abstraction;
using ID_Indetails.api.Services.Projects.Abstraction;

namespace ID_Indetails.api.Proton.Actions;

/// <param name="Before">The site's profit when proposed: if it changed since, the move is refused (a round-off would no longer round).</param>
public sealed record PocketContributionArgs(PocketContributionRequest Request, string Title, decimal Before);

public sealed record PocketContributionInput : ProtonActionInput
{
    public required long ProjectId { get; init; }

    [Description("USD, as the user gave it. Leave it out with round_off.")]
    public decimal? Amount { get; init; }

    [Description("Move what is over the site's last whole thousand of profit, so it is left with a round number ($243,459 leaves $243,000 by moving $459).")]
    public bool RoundOff { get; init; }

    public string? Note { get; init; }
}

/// <summary>
/// Moves part of an Execution client site's money into the pocket money (POST /api/execution/pocket/contributions) once
/// confirmed: an amount the user gave, or the round-off that leaves the site's profit a whole thousand. Either way the
/// user checks the amount on the card. It lowers the site's profit, never what the client owes.
/// </summary>
public sealed class ProposePocketContributionTool(IProjectService projects, IPocketService pocket)
    : ProtonActionTool<PocketContributionInput, PocketContributionArgs>
{
    public override string Name => "propose_pocket_contribution";

    public override string Description =>
        "Propose moving part of an Execution client site's money into the pocket money: an amount the user gave, or round_off, " +
        "which moves what is over the site's last whole thousand of profit so it is left with a round number. It lowers the " +
        "site's profit, never what the client owes, and never takes the profit to zero. The user checks the amount on the card before confirming.";

    // the pocket money's moves, where the money now shows
    protected override ProtonResultPlace PlaceOf(PocketContributionArgs args, ProtonActionDone done)
        => ProtonResultPlace.OnPage(ProtonPage.Pocket, DomainCodes.Execution, ProtonPageTab.Transactions);

    public override ProtonActionRisk Risk => ProtonActionRisk.Medium;

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.OfWrite<PocketController>(nameof(PocketController.Contribute));

    protected override async Task<(PocketContributionArgs, ProtonPreview, ProtonRef?)> ProposeAsync(
        PocketContributionInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        if (input.RoundOff == input.Amount.HasValue)
        {
            throw new ProtonToolInputException("Give either the amount the user named or round_off, not both.");
        }

        MoneyText.RequireGiven(context, input.Amount);
        var site = await projects.GetAsync(input.ProjectId, cancellationToken);
        if (site.Domain != DomainCodes.Execution || site.BillingType != BillingType.Client)
        {
            throw new ProtonToolInputException("Only an Execution client site moves money into the pocket money.");
        }

        var money = site.Money ?? throw new ProtonToolInputException("The user can't see this site's money.");
        var amount = input.Amount ?? PocketRules.RoundOff(money.Profit);
        if (amount <= 0)
        {
            throw new ProtonToolInputException(input.RoundOff
                ? money.Profit < PocketRules.RoundTo
                    ? $"The site's profit is {MoneyText.Amount(money.Profit, money.Currency)}, under a whole thousand: there is nothing to round off."
                    : $"The site's profit is already a round {MoneyText.Amount(money.Profit, money.Currency)}."
                : "The amount must be more than zero.");
        }

        if (PocketRules.CheckContribution(amount, money.Profit) is { } denial)
        {
            throw new ProtonToolInputException(denial.Message);
        }

        var request = new PocketContributionRequest { ProjectId = site.Id, Amount = amount, Note = MoneyText.Clean(input.Note) };
        var changes = new List<ProtonChange>
        {
            new("Site profit", MoneyText.Amount(money.Profit, money.Currency), MoneyText.Amount(money.Profit - amount, money.Currency)),
        };
        if (request.Note is { } note)
        {
            changes.Add(new ProtonChange("Note", null, note));
        }

        return (new PocketContributionArgs(request, site.Title, money.Profit),
            new ProtonPreview($"Move {MoneyText.Amount(amount, money.Currency)} from {site.Title} to the pocket money", changes,
                (input.RoundOff ? "It leaves the site's profit a whole thousand. " : "") + "What the client owes doesn't change.",
                Confirm: ProtonConfirm.Typed, Phrase: MoneyText.Phrase(amount)),
            ProjectText.Ref(site));
    }

    protected override object? RequestOf(PocketContributionArgs args) => args.Request;

    protected override async Task<ProtonActionDone> ExecuteAsync(PocketContributionArgs args, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var site = await projects.GetAsync(args.Request.ProjectId, cancellationToken);
        if (site.Money is null || site.Money.Profit != args.Before)
        {
            throw new BusinessRuleException(ErrorCodes.ProtonActionStale, "The site's profit changed since Proton proposed this. Ask again.");
        }

        await pocket.ContributeAsync(args.Request, cancellationToken);
        return new ProtonActionDone($"Moved {MoneyText.Amount(args.Request.Amount, "USD")} from {args.Title} to the pocket money.", "project", site.Id, [ProjectText.Ref(site)]);
    }
}

/// <param name="Step">"approve" or "deny".</param>
/// <param name="Balance">What the pocket held when proposed: if it changed since, an approval is refused (the card's figures no longer hold).</param>
public sealed record PocketDecisionArgs(
    string Step, long RequestId, long ProjectId, string Title, ApprovePocketRequestRequest? Approve, DenyPocketRequestRequest? Deny, decimal Balance);

public sealed record PocketDecisionInput : ProtonActionInput
{
    [Description("The id of a request waiting for a decision, as get_pocket_money lists it.")]
    public required long RequestId { get; init; }

    [Description("approve (pays the amount from the pocket money to the site) or deny.")]
    public required string Decision { get; init; }

    [Description("approve only: USD to pay the site, as the user gave it. The request's suggestion is never taken on its own.")]
    public decimal? Amount { get; init; }

    public string? Note { get; init; }
}

/// <summary>
/// Decides one request a site made to the pocket money once confirmed: approves it, paying the amount the user gave from
/// the pocket to the site (POST /api/execution/pocket/requests/{id}/approve), or denies it (…/deny). A request is
/// decided once, and a payout is never edited, so neither can be undone. Paying a site raises its profit, never what
/// the client owes.
/// </summary>
public sealed class ProposePocketDecisionTool(IProjectService projects, IPocketService pocket)
    : ProtonActionTool<PocketDecisionInput, PocketDecisionArgs>
{
    private const string Approve = "approve";
    private const string Deny = "deny";

    private static readonly ProtonEndpoint DenyEndpoint = ProtonEndpoint.OfWrite<PocketController>(nameof(PocketController.Deny));

    public override string Name => "propose_pocket_decision";

    public override string Description =>
        "Propose deciding a site's request for pocket money (request_id from get_pocket_money): approve pays the amount " +
        "the user gave from the pocket money to the site, at most what the pocket holds; deny turns it down. A request is " +
        "decided once and can't be undone. Paying a site raises its profit, never what the client owes. The user checks " +
        "the amount on the card before confirming.";

    // a payout is a move in the pocket's transactions; a denial leaves the waiting requests, on its overview
    protected override ProtonResultPlace PlaceOf(PocketDecisionArgs args, ProtonActionDone done)
        => ProtonResultPlace.OnPage(ProtonPage.Pocket, DomainCodes.Execution, args.Approve is null ? ProtonPageTab.Overview : ProtonPageTab.Transactions);

    public override ProtonActionRisk Risk => ProtonActionRisk.Medium;

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.OfWrite<PocketController>(nameof(PocketController.Approve));

    public override IReadOnlyList<ProtonEndpoint> StepEndpoints => [Endpoint, DenyEndpoint];

    protected override ProtonEndpoint? StepOf(PocketDecisionArgs args) => args.Step == Approve ? Endpoint : DenyEndpoint;

    protected override async Task<(PocketDecisionArgs, ProtonPreview, ProtonRef?)> ProposeAsync(
        PocketDecisionInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var step = input.Decision.Trim().ToLowerInvariant();
        if (step is not (Approve or Deny))
        {
            throw new ProtonToolInputException("The decision is approve or deny.");
        }

        if (step == Deny && input.Amount is not null)
        {
            throw new ProtonToolInputException("A denied request pays nothing: leave the amount out.");
        }

        var state = await pocket.GetAsync(cancellationToken);
        var request = state.Pending.FirstOrDefault(r => r.Id == input.RequestId)
            ?? throw new ProtonToolInputException(
                "No request with that id is waiting for a decision: it may have been decided already. get_pocket_money lists the requests waiting.");
        var site = await projects.GetAsync(request.Project.Id, cancellationToken);
        var note = MoneyText.Clean(input.Note);
        var asked = request.SuggestedNow ?? request.SuggestedAmount;
        var changes = new List<ProtonChange>();
        if (step == Deny)
        {
            changes.Add(new ProtonChange("Request", "Waiting", "Denied"));
            if (note is not null)
            {
                changes.Add(new ProtonChange("Note", null, note));
            }

            return (new PocketDecisionArgs(step, request.Id, site.Id, site.Title, null, new DenyPocketRequestRequest { Note = note }, state.Balance),
                new ProtonPreview($"Deny {site.Title}'s request for pocket money", changes,
                    $"It suggested {MoneyText.Amount(asked, state.Currency)}. Nothing is paid, and a request is decided once.", Irreversible: true),
                ProjectText.Ref(site));
        }

        MoneyText.RequireGiven(context, input.Amount);
        var amount = input.Amount ?? throw new ProtonToolInputException("Give the amount the user wants to pay the site.");
        if (amount <= 0)
        {
            throw new ProtonToolInputException("The amount must be more than zero.");
        }

        if (PocketRules.CheckBalance(amount, state.Balance) is { } denial)
        {
            throw new ProtonToolInputException(denial.Message);
        }

        changes.Add(new ProtonChange("Pocket money", MoneyText.Amount(state.Balance, state.Currency), MoneyText.Amount(state.Balance - amount, state.Currency)));
        if (request.CashProfit is { } cash)
        {
            changes.Add(new ProtonChange("Site cash profit", MoneyText.Amount(cash, state.Currency), MoneyText.Amount(cash + amount, state.Currency)));
        }

        if (note is not null)
        {
            changes.Add(new ProtonChange("Note", null, note));
        }

        return (new PocketDecisionArgs(step, request.Id, site.Id, site.Title, new ApprovePocketRequestRequest { Amount = amount, Note = note }, null, state.Balance),
            new ProtonPreview($"Pay {MoneyText.Amount(amount, state.Currency)} from the pocket money to {site.Title}", changes,
                $"The site asked; the suggestion is {MoneyText.Amount(asked, state.Currency)}. What the client owes doesn't change, and a request is decided once.",
                Confirm: ProtonConfirm.Typed, Phrase: MoneyText.Phrase(amount), Irreversible: true),
            ProjectText.Ref(site));
    }

    protected override object? RequestOf(PocketDecisionArgs args) => (object?)args.Approve ?? args.Deny;

    protected override async Task<ProtonActionDone> ExecuteAsync(PocketDecisionArgs args, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var state = await pocket.GetAsync(cancellationToken);
        if (state.Pending.All(r => r.Id != args.RequestId) || (args.Approve is not null && state.Balance != args.Balance))
        {
            throw new BusinessRuleException(ErrorCodes.ProtonActionStale, "The request or the pocket money changed since Proton proposed this. Ask again.");
        }

        var site = await projects.GetAsync(args.ProjectId, cancellationToken);
        if (args.Approve is { } approve)
        {
            await pocket.ApproveAsync(args.RequestId, approve, cancellationToken);
            return new ProtonActionDone($"Paid {MoneyText.Amount(approve.Amount, state.Currency)} from the pocket money to {args.Title}.", "project", site.Id, [ProjectText.Ref(site)]);
        }

        await pocket.DenyAsync(args.RequestId, args.Deny!, cancellationToken);
        return new ProtonActionDone($"Denied {args.Title}'s request for pocket money.", "project", site.Id, [ProjectText.Ref(site)]);
    }
}

public sealed record PocketRequestArgs(CreatePocketRequestRequest Request, string Title);

public sealed record PocketRequestInput : ProtonActionInput
{
    public required long ProjectId { get; init; }

    [Description("Why the site needs money, in the user's words.")]
    public string? Note { get; init; }
}

/// <summary>
/// Asks the pocket money for money for an Execution client site that is running short, once confirmed
/// (POST /api/execution/pocket/requests). A request names no amount: the app suggests what brings the site back to a
/// 10% margin, and whoever decides it chooses the amount. A site has at most one request waiting.
/// </summary>
public sealed class ProposePocketRequestTool(IProjectService projects, IPocketService pocket)
    : ProtonActionTool<PocketRequestInput, PocketRequestArgs>
{
    public override string Name => "propose_pocket_request";

    public override string Description =>
        "Propose asking the pocket money for money for an Execution client site that is running short. The request names " +
        "no amount: the app suggests what brings the site back to a 10% margin, and whoever approves it chooses the amount " +
        "(propose_pocket_decision). A site has at most one request waiting.";

    // the pocket money's overview, where the waiting request is listed; else the site's own overview
    protected override ProtonResultPlace PlaceOf(PocketRequestArgs args, ProtonActionDone done)
        => ProtonResultPlace.Either(
            ProtonResultPlace.OnPage(ProtonPage.Pocket, DomainCodes.Execution, ProtonPageTab.Overview),
            ProtonResultPlace.Of(done.Refs[0], ProtonProjectSection.Financials, ProtonProjectPart.Overview));

    public override ProtonActionRisk Risk => ProtonActionRisk.Medium;

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.OfWrite<PocketController>(nameof(PocketController.Ask));

    protected override async Task<(PocketRequestArgs, ProtonPreview, ProtonRef?)> ProposeAsync(
        PocketRequestInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var site = await projects.GetAsync(input.ProjectId, cancellationToken);
        if (site.Domain != DomainCodes.Execution || site.BillingType != BillingType.Client)
        {
            throw new ProtonToolInputException("Only an Execution client site asks the pocket money for money.");
        }

        var state = await pocket.GetAsync(cancellationToken);
        if (state.Pending.FirstOrDefault(r => r.Project.Id == site.Id) is { } waiting)
        {
            throw new ProtonToolInputException(
                $"{site.Title} already has a request waiting (request {waiting.Id}). It is decided with propose_pocket_decision.");
        }

        var request = new CreatePocketRequestRequest { ProjectId = site.Id, Note = MoneyText.Clean(input.Note) };
        var changes = new List<ProtonChange> { new("Request", null, "Waiting for a decision") };
        if (site.Money is { } money)
        {
            changes.Add(new ProtonChange("Site profit", null, MoneyText.Amount(money.Profit, money.Currency)));
        }

        if (request.Note is { } note)
        {
            changes.Add(new ProtonChange("Note", null, note));
        }

        return (new PocketRequestArgs(request, site.Title),
            new ProtonPreview($"Ask the pocket money for money for {site.Title}", changes,
                "The request names no amount: the app suggests one, and whoever approves it chooses. Those who see Execution's money are told."),
            ProjectText.Ref(site));
    }

    protected override object? RequestOf(PocketRequestArgs args) => args.Request;

    protected override async Task<ProtonActionDone> ExecuteAsync(PocketRequestArgs args, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var made = await pocket.RequestAsync(args.Request, cancellationToken);
        var site = await projects.GetAsync(args.Request.ProjectId, cancellationToken);
        return new ProtonActionDone($"Asked the pocket money for money for {args.Title} (request {made.Id}).", "project", site.Id, [ProjectText.Ref(site)]);
    }
}
