using System.ComponentModel;
using System.Globalization;
using ID_Indetails.api.Business.Billing;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Controllers;
using ID_Indetails.api.DTO.Request.Billing;
using ID_Indetails.api.DTO.Response.Billing;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Exceptions.Base;
using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Proton.Ui;
using ID_Indetails.api.Services.Billing.Abstraction;
using ID_Indetails.api.Services.Company.Abstraction;
using ID_Indetails.api.Services.Projects.Abstraction;

namespace ID_Indetails.api.Proton.Actions;

public sealed record InvoiceLineInput
{
    public required string Description { get; init; }

    [Description("The line's amount in the invoice's currency, as the user gave it.")]
    public required decimal Amount { get; init; }
}

/// <param name="Before">The draft as it was when proposed, for an edit: if it changed since, the edit is refused.</param>
public sealed record InvoiceDraftArgs(long? ProjectId, long? InvoiceId, SaveInvoiceRequest Request, SaveInvoiceRequest? Before);

public sealed record CreateInvoiceInput : ProtonActionInput
{
    public required long ProjectId { get; init; }

    [Description("The lines, exactly as the user gave them. Never made up.")]
    public required IReadOnlyList<InvoiceLineInput> Lines { get; init; }

    [Description("Days the client has to pay; the domain's default when not given.")]
    public int? TermsDays { get; init; }

    [Description("Printed on the invoice for the client.")]
    public string? Notes { get; init; }
}

/// <summary>
/// Makes a draft invoice for a client project, through POST /api/projects/{id}/invoices once confirmed. A draft is
/// sent to nobody and counts for nothing until it is issued.
/// </summary>
public sealed class ProposeCreateInvoiceTool(IProjectService projects, IInvoiceService invoices) : ProtonActionTool<CreateInvoiceInput, InvoiceDraftArgs>
{
    public override string Name => "propose_create_invoice";

    public override string Description =>
        "Propose a draft invoice for a client project with the lines the user gave. A draft is sent to nobody until " +
        "it is issued. Nothing changes until the user confirms the card.";

    public override ProtonActionRisk Risk => ProtonActionRisk.Medium;

    protected override bool OpensByDefault => true;

    protected override string OpensLabel(InvoiceDraftArgs args, ProtonRef? target) => "the project's client payments";

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.OfWrite<InvoicesController>(nameof(InvoicesController.Create));

    protected override async Task<(InvoiceDraftArgs, ProtonPreview, ProtonRef?)> ProposeAsync(
        CreateInvoiceInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var project = await projects.GetAsync(input.ProjectId, cancellationToken);
        InvoiceRules.CheckBillable(project.BillingType, project.Client?.Id).ThrowIfDenied();
        var request = new SaveInvoiceRequest
        {
            Lines = MoneyText.LinesOf(input.Lines), TermsDays = input.TermsDays, Notes = MoneyText.Clean(input.Notes),
        };
        MoneyText.RequireGiven(context, [.. request.Lines.Select(l => (decimal?)l.Amount)]);
        // Every field the draft gets is on the card, and text the model wrote is only ever a value, never a row's label.
        var changes = new List<ProtonChange>
        {
            new("Project", null, project.Title),
            new("Bill to", null, project.Client?.DisplayName ?? "the client"),
            new("Lines", null, MoneyText.Lines(request.Lines, null)),
            new("Total", null, MoneyText.Amount(request.Lines.Sum(l => l.Amount), null)),
        };
        if (request.TermsDays is { } days)
        {
            changes.Add(new ProtonChange("Terms", null, $"{days} days"));
        }

        if (request.Notes is { } notes)
        {
            changes.Add(new ProtonChange("Notes printed for the client", null, notes));
        }

        return (new InvoiceDraftArgs(project.Id, null, request, null),
            new ProtonPreview($"Draft an invoice for {project.Title}", changes,
                "A draft in the project's currency: nobody sees it until it is issued."),
            ProjectText.Ref(project));
    }

    protected override object RequestOf(InvoiceDraftArgs args) => args.Request;

    protected override async Task<ProtonActionDone> ExecuteAsync(InvoiceDraftArgs args, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var invoice = await invoices.CreateAsync(args.ProjectId!.Value, args.Request, cancellationToken);
        return new ProtonActionDone($"Drafted an invoice of {MoneyText.Amount(invoice.Total, invoice.Currency)} for {invoice.Project.Title}.",
            "invoice", invoice.Id, [MoneyText.ProjectRef(invoice)]);
    }

    // the project's client payments, where the new draft joins its other invoices
    protected override ProtonResultPlace PlaceOf(InvoiceDraftArgs args, ProtonActionDone done) => MoneyText.PaymentsOf(done);
}

public sealed record UpdateInvoiceInput : ProtonActionInput
{
    [Description("A draft invoice (from list_invoices).")]
    public required long InvoiceId { get; init; }

    [Description("The complete new list of lines, if they change.")]
    public IReadOnlyList<InvoiceLineInput>? Lines { get; init; }

    public int? TermsDays { get; init; }

    [Description("An empty string removes them.")]
    public string? Notes { get; init; }
}

/// <summary>Changes a draft invoice's lines, terms or notes, through PUT /api/invoices/{id} once confirmed.</summary>
public sealed class ProposeUpdateInvoiceTool(IInvoiceService invoices) : ProtonActionTool<UpdateInvoiceInput, InvoiceDraftArgs>
{
    public override string Name => "propose_update_invoice";

    public override string Description =>
        "Propose changing a draft invoice's lines, payment terms or notes. An issued invoice can't be changed: void and " +
        "reissue it. Nothing changes until the user confirms the card.";

    public override ProtonActionRisk Risk => ProtonActionRisk.Medium;

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.OfWrite<InvoicesController>(nameof(InvoicesController.Update));

    protected override async Task<(InvoiceDraftArgs, ProtonPreview, ProtonRef?)> ProposeAsync(
        UpdateInvoiceInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var invoice = await invoices.GetAsync(input.InvoiceId, cancellationToken);
        InvoiceRules.CheckDraft(invoice.Status != InvoiceStatus.Draft, invoice.Status == InvoiceStatus.Void).ThrowIfDenied();
        var before = MoneyText.RequestOf(invoice);
        var after = before with
        {
            Lines = input.Lines is null ? before.Lines : MoneyText.LinesOf(input.Lines),
            TermsDays = input.TermsDays ?? before.TermsDays,
            Notes = input.Notes is null ? before.Notes : MoneyText.Clean(input.Notes),
        };

        // a line kept as it was needn't be given again; a new or changed amount must be the user's
        MoneyText.RequireGiven(context, [.. after.Lines.Where(l => !before.Lines.Contains(l)).Select(l => (decimal?)l.Amount)]);
        var changes = new List<ProtonChange>();
        if (!MoneyText.SameLines(before.Lines, after.Lines))
        {
            changes.Add(new ProtonChange("Lines", MoneyText.Lines(before.Lines, invoice.Currency), MoneyText.Lines(after.Lines, invoice.Currency)));
            changes.Add(new ProtonChange("Total", MoneyText.Amount(invoice.Total, invoice.Currency), MoneyText.Amount(after.Lines.Sum(l => l.Amount), invoice.Currency)));
        }

        if (after.TermsDays != before.TermsDays)
        {
            changes.Add(new ProtonChange("Terms", $"{before.TermsDays} days", $"{after.TermsDays} days"));
        }

        if (after.Notes != before.Notes)
        {
            changes.Add(new ProtonChange("Notes", before.Notes ?? "none", after.Notes ?? "none"));
        }

        if (changes.Count == 0)
        {
            throw new ProtonToolInputException("Nothing would change: say what should be different.");
        }

        return (new InvoiceDraftArgs(null, invoice.Id, after, before), new ProtonPreview($"Change the draft invoice for {invoice.Project.Title}", changes),
            MoneyText.ProjectRef(invoice));
    }

    protected override object RequestOf(InvoiceDraftArgs args) => args.Request;

    protected override async Task<ProtonActionDone> ExecuteAsync(InvoiceDraftArgs args, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var current = await invoices.GetAsync(args.InvoiceId!.Value, cancellationToken);
        if (!MoneyText.Same(MoneyText.RequestOf(current), args.Before!))
        {
            throw new BusinessRuleException(ErrorCodes.ProtonActionStale, "The draft changed since Proton proposed this. Ask again.");
        }

        var invoice = await invoices.UpdateAsync(current.Id, args.Request, cancellationToken);
        return new ProtonActionDone($"Updated the draft: {MoneyText.Amount(invoice.Total, invoice.Currency)}.", "invoice", invoice.Id, [MoneyText.ProjectRef(invoice)]);
    }

    // the draft itself, where its new lines, terms and notes show
    protected override ProtonResultPlace PlaceOf(InvoiceDraftArgs args, ProtonActionDone done) => MoneyText.InvoiceOf(done);
}

/// <param name="Draft">For issue and discard: the draft as the card showed it. If it changed since, the step is refused.</param>
public sealed record InvoiceStepArgs(
    long InvoiceId, string Step, DateOnly? IssuedOn, string? Reason, RecordDeliveryRequest? Delivery, SaveInvoiceRequest? Draft = null);

public enum ProtonInvoiceStep
{
    Issue,
    Void,
    Discard,
    Unschedule,
}

public sealed record InvoiceStepInput : ProtonActionInput
{
    [Description("From list_invoices.")]
    public required long InvoiceId { get; init; }

    [Description("issue a draft (it gets its number and counts as billed); void an issued one; discard a draft; unschedule a draft set to go out on its own.")]
    public required ProtonInvoiceStep Step { get; init; }

    [Description("For issue: the day it is dated, today or earlier. Default today.")]
    public DateOnly? IssuedOn { get; init; }

    [Description("For void: why, in the user's words. Required.")]
    public string? Reason { get; init; }
}

/// <summary>
/// Issues, voids, discards or unschedules an invoice, through its endpoint once confirmed. Issuing gives it a number
/// and counts it as billed; voiding takes it back; discarding deletes a draft: none of them can be undone, so the user
/// types the total (or, to void, the invoice number) to confirm.
/// </summary>
public sealed class ProposeInvoiceStepTool(IInvoiceService invoices) : ProtonActionTool<InvoiceStepInput, InvoiceStepArgs>
{
    public override string Name => "propose_invoice_step";

    public override string Description =>
        "Propose issuing a draft invoice, voiding an issued one, discarding a draft, or stopping a scheduled draft from " +
        "going out. Issuing, voiding and discarding can't be undone; the user checks the total or the invoice number on the card to confirm.";

    public override ProtonActionRisk Risk => ProtonActionRisk.Medium;

    // Issue, Void, Discard and Unschedule: issue is the widest-reaching; each step's own policy is checked as well
    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.OfWrite<InvoicesController>(nameof(InvoicesController.Issue));

    private static readonly IReadOnlyDictionary<ProtonInvoiceStep, ProtonEndpoint> Steps = new Dictionary<ProtonInvoiceStep, ProtonEndpoint>
    {
        [ProtonInvoiceStep.Issue] = ProtonEndpoint.OfWrite<InvoicesController>(nameof(InvoicesController.Issue)),
        [ProtonInvoiceStep.Void] = ProtonEndpoint.OfWrite<InvoicesController>(nameof(InvoicesController.Void)),
        [ProtonInvoiceStep.Discard] = ProtonEndpoint.OfWrite<InvoicesController>(nameof(InvoicesController.Discard)),
        [ProtonInvoiceStep.Unschedule] = ProtonEndpoint.OfWrite<InvoicesController>(nameof(InvoicesController.Unschedule)),
    };

    public override IReadOnlyList<ProtonEndpoint> StepEndpoints { get; } = Steps.Values.ToList();

    protected override ProtonEndpoint StepOf(InvoiceStepArgs args) => Steps[Enum.Parse<ProtonInvoiceStep>(args.Step, ignoreCase: true)];

    protected override async Task<(InvoiceStepArgs, ProtonPreview, ProtonRef?)> ProposeAsync(
        InvoiceStepInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        await context.RequireAsync(Steps[input.Step]);
        var invoice = await invoices.GetAsync(input.InvoiceId, cancellationToken);
        var isIssued = invoice.Status is not InvoiceStatus.Draft and not InvoiceStatus.Void;
        var total = MoneyText.Amount(invoice.Total, invoice.Currency);
        var name = invoice.Number ?? $"the draft for {invoice.Project.Title}";
        var draft = MoneyText.RequestOf(invoice);
        ProtonPreview preview;
        switch (input.Step)
        {
            case ProtonInvoiceStep.Issue:
                InvoiceRules.CheckDraft(isIssued, invoice.Status == InvoiceStatus.Void).ThrowIfDenied();
                var issuedOn = input.IssuedOn ?? context.Today;
                InvoiceRules.CheckIssueDate(issuedOn, context.Today).ThrowIfDenied();
                // what goes to the client, in full: the lines and the notes printed on it, not only the total
                List<ProtonChange> issue =
                [
                    new("Status", "Draft", "Issued"),
                    new("Lines", null, MoneyText.Lines(draft.Lines, invoice.Currency)),
                    new("Total", null, total),
                    new("Dated", null, ProjectText.Date(issuedOn)),
                ];
                if (draft.Notes is { } notes)
                {
                    issue.Add(new ProtonChange("Notes printed for the client", null, notes));
                }

                preview = new ProtonPreview($"Issue {name}", issue,
                    $"It gets its number and counts as billed to {invoice.Client.DisplayName}. Sending it is a separate step in the app.",
                    Confirm: ProtonConfirm.Typed, Phrase: MoneyText.Phrase(invoice.Total), Irreversible: true);
                return (new InvoiceStepArgs(invoice.Id, "issue", issuedOn, null, null, draft), preview, MoneyText.ProjectRef(invoice));
            case ProtonInvoiceStep.Void:
                if (string.IsNullOrWhiteSpace(input.Reason))
                {
                    throw new ProtonToolInputException("Voiding needs a reason: ask the user why.");
                }

                InvoiceRules.CheckLive(isIssued, invoice.Status == InvoiceStatus.Void).ThrowIfDenied();
                if (invoice.Paid is > 0)
                {
                    throw new ProtonToolInputException("Payments are recorded against it: they are voided first.");
                }

                preview = new ProtonPreview($"Void invoice {invoice.Number}",
                    [new ProtonChange("Status", invoice.Status.ToString(), "Void"), new ProtonChange("Total", total, "no longer billed"), new ProtonChange("Reason", null, input.Reason.Trim())],
                    "Its number stays used. Reissue it as a new invoice if needed.",
                    Confirm: ProtonConfirm.Typed, Phrase: invoice.Number, Irreversible: true);
                return (new InvoiceStepArgs(invoice.Id, "void", null, input.Reason.Trim(), null), preview, MoneyText.ProjectRef(invoice));
            case ProtonInvoiceStep.Discard:
                InvoiceRules.CheckDraft(isIssued, invoice.Status == InvoiceStatus.Void).ThrowIfDenied();
                preview = new ProtonPreview($"Discard {name}", [new ProtonChange("Draft", total, "deleted")], null,
                    Confirm: ProtonConfirm.Typed, Phrase: MoneyText.Phrase(invoice.Total), Irreversible: true);
                return (new InvoiceStepArgs(invoice.Id, "discard", null, null, null, draft), preview, MoneyText.ProjectRef(invoice));
            default:
                if (invoice.SendOn is null)
                {
                    throw new ProtonToolInputException("That invoice isn't scheduled to go out.");
                }

                preview = new ProtonPreview($"Stop {name} going out on {ProjectText.Date(invoice.SendOn)}",
                    [new ProtonChange("Goes out", ProjectText.Date(invoice.SendOn), "not scheduled")], "It stays a draft.");
                return (new InvoiceStepArgs(invoice.Id, "unschedule", null, null, null), preview, MoneyText.ProjectRef(invoice));
        }
    }

    protected override object? RequestOf(InvoiceStepArgs args) => args.Step switch
    {
        "issue" => new IssueInvoiceRequest { IssuedOn = args.IssuedOn },
        "void" => new VoidRequest { Reason = args.Reason! },
        _ => null,
    };

    protected override async Task<ProtonActionDone> ExecuteAsync(InvoiceStepArgs args, ProtonToolContext context, CancellationToken cancellationToken)
    {
        await context.RequireAsync(Steps[Enum.Parse<ProtonInvoiceStep>(args.Step, ignoreCase: true)]);
        ProtonRef[] project = [];
        if (args.Step is "issue" or "discard")
        {
            // the user confirmed the total the card showed: the draft must still be that draft
            var current = await invoices.GetAsync(args.InvoiceId, cancellationToken);
            project = [MoneyText.ProjectRef(current)];
            if (args.Draft is null || !MoneyText.Same(MoneyText.RequestOf(current), args.Draft))
            {
                throw new BusinessRuleException(ErrorCodes.ProtonActionStale, "The draft changed since Proton proposed this. Ask again.");
            }
        }

        switch (args.Step)
        {
            case "issue":
                var issued = await invoices.IssueAsync(args.InvoiceId, new IssueInvoiceRequest { IssuedOn = args.IssuedOn }, cancellationToken);
                return new ProtonActionDone($"Issued invoice {issued.Number}.", "invoice", issued.Id, [MoneyText.ProjectRef(issued)]);
            case "void":
                var voided = await invoices.VoidAsync(args.InvoiceId, new VoidRequest { Reason = args.Reason! }, cancellationToken);
                return new ProtonActionDone($"Voided invoice {voided.Number}.", "invoice", voided.Id, [MoneyText.ProjectRef(voided)]);
            case "discard":
                await invoices.DiscardAsync(args.InvoiceId, cancellationToken);
                return new ProtonActionDone("Discarded the draft.", "invoice", args.InvoiceId, project);
            default:
                var unscheduled = await invoices.UnscheduleAsync(args.InvoiceId, cancellationToken);
                return new ProtonActionDone("It won't go out on its own now.", "invoice", unscheduled.Id, [MoneyText.ProjectRef(unscheduled)]);
        }
    }

    // a discarded draft is gone from the project's client payments, where its invoices were; every other step shows on the invoice itself
    protected override ProtonResultPlace PlaceOf(InvoiceStepArgs args, ProtonActionDone done)
        => args.Step == "discard" ? MoneyText.PaymentsOf(done) : MoneyText.InvoiceOf(done);
}

public sealed record InvoiceDeliveryInput : ProtonActionInput
{
    [Description("An issued invoice (from list_invoices).")]
    public required long InvoiceId { get; init; }

    [Description("How it reached the client outside the app: whatsapp, or download (handed over). Emails are sent from the app.")]
    public required DeliveryChannel Channel { get; init; }

    [Description("Who it went to, as the user said.")]
    public string? Recipient { get; init; }

    public string? Note { get; init; }
}

/// <summary>
/// Records that an issued invoice reached the client outside the app (WhatsApp, by hand), through POST
/// /api/invoices/{id}/deliveries once confirmed. Nothing is sent: emailing it is done in the app.
/// </summary>
public sealed class ProposeInvoiceDeliveryTool(IInvoiceService invoices) : ProtonActionTool<InvoiceDeliveryInput, InvoiceStepArgs>
{
    public override string Name => "propose_record_invoice_delivery";

    public override string Description =>
        "Propose noting that an issued invoice was given to the client outside the app (WhatsApp, by hand). It sends " +
        "nothing. Nothing changes until the user confirms the card.";

    public override ProtonActionRisk Risk => ProtonActionRisk.Medium;

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.OfWrite<InvoicesController>(nameof(InvoicesController.RecordDelivery));

    protected override async Task<(InvoiceStepArgs, ProtonPreview, ProtonRef?)> ProposeAsync(
        InvoiceDeliveryInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        if (input.Channel == DeliveryChannel.Email)
        {
            throw new ProtonToolInputException("Emails are sent from the app itself, which records them: open the invoice for the user instead.");
        }

        var invoice = await invoices.GetAsync(input.InvoiceId, cancellationToken);
        InvoiceRules.CheckLive(invoice.Status is not InvoiceStatus.Draft and not InvoiceStatus.Void, invoice.Status == InvoiceStatus.Void).ThrowIfDenied();
        var delivery = new RecordDeliveryRequest { Channel = input.Channel, Recipient = MoneyText.Clean(input.Recipient), Note = MoneyText.Clean(input.Note) };
        return (new InvoiceStepArgs(invoice.Id, "delivery", null, null, delivery),
            new ProtonPreview($"Note that invoice {invoice.Number} was delivered",
                [
                    new ProtonChange("How", null, input.Channel == DeliveryChannel.Whatsapp ? "WhatsApp" : "Handed over"),
                    new ProtonChange("To", null, delivery.Recipient ?? invoice.Client.DisplayName),
                ]),
            MoneyText.ProjectRef(invoice));
    }

    protected override object? RequestOf(InvoiceStepArgs args) => args.Delivery;

    protected override async Task<ProtonActionDone> ExecuteAsync(InvoiceStepArgs args, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var invoice = await invoices.RecordDeliveryAsync(args.InvoiceId, args.Delivery!, cancellationToken);
        return new ProtonActionDone($"Noted that invoice {invoice.Number} was delivered.", "invoice", invoice.Id, [MoneyText.ProjectRef(invoice)]);
    }

    // the invoice itself, whose delivery now shows
    protected override ProtonResultPlace PlaceOf(InvoiceStepArgs args, ProtonActionDone done) => MoneyText.InvoiceOf(done);
}

public sealed record RecordPaymentArgs(long ProjectId, RecordPaymentRequest Request);

public sealed record RecordPaymentInput : ProtonActionInput
{
    public required long ProjectId { get; init; }

    [Description("The amount received, exactly as the user gave it. Leave out with full_balance.")]
    public decimal? Amount { get; init; }

    [Description("USD or LBP. Default USD.")]
    public string? Currency { get; init; }

    [Description("The user said the client paid the whole remaining balance of the invoice (invoice_id): the server sets the amount and currency.")]
    public bool FullBalance { get; init; }

    [Description("Today or earlier. Default today.")]
    public DateOnly? ReceivedOn { get; init; }

    public PaymentMethod? Method { get; init; }

    [Description("A cheque or transfer reference, as the user gave it.")]
    public string? Reference { get; init; }

    public string? Note { get; init; }

    [Description("The issued invoice it pays, from list_invoices. Leave out for a payment on account.")]
    public long? InvoiceId { get; init; }

    [Description("An Execution site's initial payment, when the user called it that. A site has at most one.")]
    public bool IsInitial { get; init; }

    [Description("The account label to file it under, by its name as the user gave it. Leave out for none.")]
    public string? AccountLabel { get; init; }
}

/// <summary>
/// Records money received, through POST /api/projects/{id}/payments once confirmed, at the dated exchange rate in force
/// (Proton never sets a rate). The user checks the amount on the card to confirm.
/// </summary>
public sealed class ProposeRecordPaymentTool(IProjectService projects, IInvoiceService invoices, IPaymentService payments, IAccountLabelService labels)
    : ProtonActionTool<RecordPaymentInput, RecordPaymentArgs>
{
    public override string Name => "propose_record_payment";

    public override string Description =>
        "Propose recording a payment the client made, against an invoice or on account, at the day's exchange rate, " +
        "with the amount the user gave (or full_balance when they said the whole balance of an invoice was paid), " +
        "optionally as an Execution site's initial payment or under an account label. The user checks the amount on the " +
        "card before confirming. The card warns when the same amount was already recorded that day.";

    public override ProtonActionRisk Risk => ProtonActionRisk.Medium;

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.OfWrite<PaymentsController>(nameof(PaymentsController.Record));

    protected override async Task<(RecordPaymentArgs, ProtonPreview, ProtonRef?)> ProposeAsync(
        RecordPaymentInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var project = await projects.GetAsync(input.ProjectId, cancellationToken);
        decimal amount;
        string currency;
        if (input.FullBalance)
        {
            // the whole balance is the server's figure, so nothing is given by the user or worked out by the model
            var owed = await invoices.GetAsync(input.InvoiceId ?? throw new ProtonToolInputException("full_balance needs the invoice it pays."), cancellationToken);
            amount = owed.Balance is { } balance and > 0 ? balance : throw new ProtonToolInputException("Nothing is left to pay on that invoice.");
            currency = owed.Currency;
        }
        else
        {
            amount = input.Amount ?? throw new ProtonToolInputException("Give the amount received, or full_balance if the user said the whole balance was paid.");
            MoneyText.RequireGiven(context, amount);
            currency = (input.Currency ?? "USD").Trim().ToUpperInvariant();
        }

        if (amount <= 0)
        {
            throw new ProtonToolInputException("The amount must be more than zero.");
        }

        // the payment service refuses a second initial payment itself; only the domain is checked here
        PaymentRules.CheckInitial(input.IsInitial, project.Domain, projectHasLiveInitial: false).ThrowIfDenied();
        var known = await labels.ListAsync(false, cancellationToken);
        var request = new RecordPaymentRequest
        {
            Amount = amount, Currency = currency, ReceivedOn = input.ReceivedOn, Method = input.Method ?? PaymentMethod.Bank,
            Reference = MoneyText.Clean(input.Reference), Note = MoneyText.Clean(input.Note), InvoiceId = input.InvoiceId,
            IsInitial = input.IsInitial, AccountLabelId = SiteExpenseText.LabelId(known, input.AccountLabel),
        };
        var changes = new List<ProtonChange>
        {
            new("Project", null, project.Title),
            new("Amount", null, MoneyText.Amount(request.Amount, currency)),
            new("Received", null, ProjectText.Date(request.ReceivedOn ?? context.Today)),
            new("Method", null, request.Method.ToString()),
        };
        if (request.Reference is not null)
        {
            changes.Add(new ProtonChange("Reference", null, request.Reference));
        }

        if (request.IsInitial)
        {
            changes.Add(new ProtonChange("Initial payment", null, "yes"));
        }

        if (request.AccountLabelId is not null)
        {
            changes.Add(new ProtonChange("Account label", null, SiteExpenseText.LabelName(known, request.AccountLabelId)));
        }

        string note;
        if (input.InvoiceId is { } invoiceId)
        {
            var invoice = await invoices.GetAsync(invoiceId, cancellationToken);
            if (invoice.Project.Id != project.Id)
            {
                throw new ProtonToolInputException("That invoice belongs to another project.");
            }

            InvoiceRules.CheckLive(invoice.Status is not InvoiceStatus.Draft and not InvoiceStatus.Void, invoice.Status == InvoiceStatus.Void).ThrowIfDenied();
            changes.Add(new ProtonChange("Against invoice", null, invoice.Number!));
            note = invoice.Balance is { } balance && invoice.Currency == currency
                ? $"Its balance goes from {MoneyText.Amount(balance, currency)} to {MoneyText.Amount(Math.Max(0, balance - request.Amount), currency)}."
                : "Applied to that invoice.";
        }
        else
        {
            note = "On account: it can be applied to an invoice later.";
        }

        return (new RecordPaymentArgs(project.Id, request),
            new ProtonPreview($"Record a payment from {project.Client?.DisplayName ?? project.Title}", changes,
                $"{await AlreadyRecordedAsync(project.Id, request, context, cancellationToken)}{note} Converted at the dated exchange rate in force on the day received.",
                Confirm: ProtonConfirm.Typed, Phrase: MoneyText.Phrase(request.Amount)),
            ProjectText.Ref(project));
    }

    private static readonly ProtonEndpoint PaymentList = ProtonEndpoint.Of<PaymentsController>(nameof(PaymentsController.List));

    /// <summary>
    /// The same amount already received on the project that day: often the same payment asked for twice. It isn't
    /// refused (two equal payments happen), but the card says so. Skipped for a user who can't list payments.
    /// </summary>
    private async Task<string> AlreadyRecordedAsync(long projectId, RecordPaymentRequest request, ProtonToolContext context, CancellationToken cancellationToken)
    {
        if (!await context.CanCallAsync(PaymentList))
        {
            return "";
        }

        var day = request.ReceivedOn ?? context.Today;
        var same = (await payments.ListAsync(new PaymentListQuery { ProjectId = projectId, ReceivedFrom = day, ReceivedTo = day }, cancellationToken)).Items
            .Count(p => p.Amount == request.Amount && p.Currency == request.Currency);
        return same == 0 ? "" : $"Careful: {same} payment(s) of {MoneyText.Amount(request.Amount, request.Currency)} received that day are already recorded. Confirm only if this is another one. ";
    }

    protected override object RequestOf(RecordPaymentArgs args) => args.Request;

    protected override async Task<ProtonActionDone> ExecuteAsync(RecordPaymentArgs args, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var payment = await payments.RecordAsync(args.ProjectId, args.Request, cancellationToken);
        return new ProtonActionDone($"Recorded {MoneyText.Amount(payment.Amount, payment.Currency)} received.", "payment", payment.Id,
            [new ProtonRef(ProtonRefType.Project, payment.Project.Id, payment.Project.Title, payment.Domain)]);
    }

    // the project's client payments, where the new payment joins the others
    protected override ProtonResultPlace PlaceOf(RecordPaymentArgs args, ProtonActionDone done) => MoneyText.PaymentsOf(done);
}

public sealed record PaymentStepArgs(long PaymentId, long? InvoiceId, string? Reason);

public sealed record PaymentStepInput : ProtonActionInput
{
    [Description("From list_payments.")]
    public required long PaymentId { get; init; }

    [Description("To apply a payment on account to an issued invoice of the same project.")]
    public long? ApplyToInvoiceId { get; init; }

    [Description("To void the payment instead: why, in the user's words.")]
    public string? VoidReason { get; init; }
}

/// <summary>
/// Applies a payment on account to an invoice, or voids a payment, through PUT /api/payments/{id}/invoice or POST
/// /api/payments/{id}/void once confirmed. Voiding takes the money back off the books: the user checks the amount on the card.
/// </summary>
public sealed class ProposePaymentStepTool(IPaymentService payments, IInvoiceService invoices) : ProtonActionTool<PaymentStepInput, PaymentStepArgs>
{
    public override string Name => "propose_payment_step";

    public override string Description =>
        "Propose applying a payment on account to an issued invoice, or voiding a payment recorded by mistake (the user " +
        "types the amount to confirm a void).";

    public override ProtonActionRisk Risk => ProtonActionRisk.Medium;

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.OfWrite<PaymentsController>(nameof(PaymentsController.Apply));

    private static readonly ProtonEndpoint VoidEndpoint = ProtonEndpoint.OfWrite<PaymentsController>(nameof(PaymentsController.Void));

    public override IReadOnlyList<ProtonEndpoint> StepEndpoints => [Endpoint, VoidEndpoint];

    protected override ProtonEndpoint StepOf(PaymentStepArgs args) => args.InvoiceId is null ? VoidEndpoint : Endpoint;

    protected override async Task<(PaymentStepArgs, ProtonPreview, ProtonRef?)> ProposeAsync(
        PaymentStepInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        if (input.ApplyToInvoiceId is null == string.IsNullOrWhiteSpace(input.VoidReason))
        {
            throw new ProtonToolInputException("Give apply_to_invoice_id to apply it, or void_reason to void it: one of the two.");
        }

        var payment = await payments.GetAsync(input.PaymentId, cancellationToken);
        var amount = MoneyText.Amount(payment.Amount, payment.Currency);
        var project = new ProtonRef(ProtonRefType.Project, payment.Project.Id, payment.Project.Title, payment.Domain);
        if (input.ApplyToInvoiceId is { } invoiceId)
        {
            var invoice = await invoices.GetAsync(invoiceId, cancellationToken);
            if (invoice.Project.Id != payment.Project.Id)
            {
                throw new ProtonToolInputException("That invoice belongs to another project.");
            }

            return (new PaymentStepArgs(payment.Id, invoice.Id, null),
                new ProtonPreview($"Apply {amount} to invoice {invoice.Number}",
                    [new ProtonChange("Payment", payment.InvoiceNumber is null ? "on account" : $"on {payment.InvoiceNumber}", $"on {invoice.Number}")]),
                project);
        }

        await context.RequireAsync(VoidEndpoint);
        return (new PaymentStepArgs(payment.Id, null, input.VoidReason!.Trim()),
            new ProtonPreview($"Void the payment of {amount}",
                [new ProtonChange("Payment", amount, "void"), new ProtonChange("Reason", null, input.VoidReason.Trim())],
                payment.InvoiceNumber is null ? null : $"Invoice {payment.InvoiceNumber} owes it again.",
                Confirm: ProtonConfirm.Typed, Phrase: MoneyText.Phrase(payment.Amount), Irreversible: true),
            project);
    }

    protected override object? RequestOf(PaymentStepArgs args)
        => args.InvoiceId is { } invoiceId ? new ApplyPaymentRequest { InvoiceId = invoiceId } : new VoidRequest { Reason = args.Reason! };

    protected override async Task<ProtonActionDone> ExecuteAsync(PaymentStepArgs args, ProtonToolContext context, CancellationToken cancellationToken)
    {
        if (args.InvoiceId is { } invoiceId)
        {
            var applied = await payments.ApplyAsync(args.PaymentId, new ApplyPaymentRequest { InvoiceId = invoiceId }, cancellationToken);
            return new ProtonActionDone($"Applied it to invoice {applied.InvoiceNumber}.", "payment", applied.Id, [PaymentProject(applied)]);
        }

        await context.RequireAsync(VoidEndpoint);
        var voided = await payments.VoidAsync(args.PaymentId, new VoidRequest { Reason = args.Reason! }, cancellationToken);
        return new ProtonActionDone("Voided the payment.", "payment", voided.Id, [PaymentProject(voided)]);
    }

    private static ProtonRef PaymentProject(PaymentResponse payment) => new(ProtonRefType.Project, payment.Project.Id, payment.Project.Title, payment.Domain);

    // the project's client payments, where the payment now shows as applied or voided
    protected override ProtonResultPlace PlaceOf(PaymentStepArgs args, ProtonActionDone done) => MoneyText.PaymentsOf(done);
}

/// <param name="Was">The label the card showed it under: if it moved since, the card no longer says what changes.</param>
public sealed record PaymentLabelArgs(long PaymentId, long? Was, SetPaymentLabelRequest Request);

public sealed record PaymentLabelInput : ProtonActionInput
{
    [Description("A live payment, from list_payments or get_payment.")]
    public required long PaymentId { get; init; }

    [Description("The account label to file it under, by its name as the user gave it.")]
    public string? AccountLabel { get; init; }

    [Description("True when the user said to file it under no label. Leave out with account_label.")]
    public bool NoLabel { get; init; }
}

/// <summary>
/// Files a payment under another account label, or none, through PUT /api/payments/{id}/label once confirmed. A
/// payment's money is never edited: only its label changes, so the card shows the payment as it stays and the label
/// before and after. An archived label can't be newly picked.
/// </summary>
public sealed class ProposePaymentLabelTool(IPaymentService payments, IAccountLabelService labels)
    : ProtonActionTool<PaymentLabelInput, PaymentLabelArgs>
{
    public override string Name => "propose_payment_label";

    public override string Description =>
        "Propose filing a recorded payment under another account label, by its name as the user gave it, or under none " +
        "(no_label). Only the label changes: the payment's amount, day and rate never do (a wrong amount is voided and recorded " +
        "again). A voided payment can't be relabelled. list_payments and get_payment show each payment's label.";

    public override ProtonActionRisk Risk => ProtonActionRisk.Medium;

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.OfWrite<PaymentsController>(nameof(PaymentsController.SetLabel));

    protected override async Task<(PaymentLabelArgs, ProtonPreview, ProtonRef?)> ProposeAsync(
        PaymentLabelInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        if (MoneyText.Clean(input.AccountLabel) is null != input.NoLabel)
        {
            throw new ProtonToolInputException("Give account_label to file it under a label, or no_label to file it under none: one of the two.");
        }

        var payment = await payments.GetAsync(input.PaymentId, cancellationToken);
        PaymentRules.CheckVoid(payment.VoidedAt is not null).ThrowIfDenied();
        var known = await labels.ListAsync(false, cancellationToken);
        var wanted = SiteExpenseText.LabelId(known, input.AccountLabel);
        if (wanted == payment.AccountLabel?.Id)
        {
            throw new ProtonToolInputException($"It is already filed under {payment.AccountLabel?.Name ?? "no label"}.");
        }

        var amount = MoneyText.Amount(payment.Amount, payment.Currency);
        return (new PaymentLabelArgs(payment.Id, payment.AccountLabel?.Id, new SetPaymentLabelRequest { AccountLabelId = wanted }),
            new ProtonPreview($"File the payment of {amount} under {SiteExpenseText.LabelName(known, wanted)}",
            [
                new ProtonChange("Payment", null,
                    $"{amount} from {payment.Client.DisplayName} for {payment.Project.Title}, received {ProjectText.Date(payment.ReceivedOn)}"),
                new ProtonChange("Account label", payment.AccountLabel?.Name ?? "none", SiteExpenseText.LabelName(known, wanted)),
            ],
            "Only the label changes: the payment's amount, day and exchange rate stay as they are."),
            new ProtonRef(ProtonRefType.Project, payment.Project.Id, payment.Project.Title, payment.Domain));
    }

    protected override object RequestOf(PaymentLabelArgs args) => args.Request;

    protected override async Task<ProtonActionDone> ExecuteAsync(PaymentLabelArgs args, ProtonToolContext context, CancellationToken cancellationToken)
    {
        if ((await payments.GetAsync(args.PaymentId, cancellationToken)).AccountLabel?.Id != args.Was)
        {
            throw new BusinessRuleException(ErrorCodes.ProtonActionStale, "The payment's label changed since Proton proposed this. Ask again.");
        }

        var filed = await payments.SetLabelAsync(args.PaymentId, args.Request, cancellationToken);
        return new ProtonActionDone($"Filed it under {filed.AccountLabel?.Name ?? "no label"}.", "payment", filed.Id,
            [new ProtonRef(ProtonRefType.Project, filed.Project.Id, filed.Project.Title, filed.Domain)]);
    }

    // the project's client payments, where the payment shows its label
    protected override ProtonResultPlace PlaceOf(PaymentLabelArgs args, ProtonActionDone done) => MoneyText.PaymentsOf(done);
}

/// <summary>Shared money wording: amounts as the app writes them, and what the user checks to confirm money on the card.</summary>
public static partial class MoneyText
{
    public static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    /// <summary>
    /// Money on a card comes from the user's own words, never from a figure in the data or one the model worked out:
    /// agreeing to the card's amount only proves it was read, not where it came from. Each amount must be one the
    /// user gave or said in this conversation, or the model is sent back to ask. An amount said aloud that the
    /// transcript wrote another way ("fifteen hundred") still goes on the card, to be read back before anything runs.
    /// </summary>
    public static void RequireGiven(ProtonToolContext context, params decimal?[] amounts)
    {
        var given = FiguresIn(context.UserWords);
        var missing = amounts.OfType<decimal>().Distinct().Where(a => !context.FromUser(given.Contains(a), Phrase(a))).ToList();
        if (missing.Count > 0)
        {
            throw new ProtonToolInputException(
                $"The user didn't give {string.Join(", ", missing.Select(Phrase))}: a money card only uses amounts the user gave themselves. " +
                "Ask them for the amount.");
        }
    }

    /// <summary>The numbers in what the user typed or said, as they meant them: "1,500", "1.5k", "4.5m", "2 million", "$900".</summary>
    public static IReadOnlyList<decimal> FiguresIn(string words)
        => FiguresPattern().Matches(words).Select(m =>
        {
            var number = decimal.Parse(m.Groups["number"].Value.Replace(",", ""), CultureInfo.InvariantCulture);
            return m.Groups["scale"].Value.ToLowerInvariant() switch
            {
                "k" or "thousand" => number * 1_000,
                "m" or "mil" or "million" => number * 1_000_000,
                _ => number,
            };
        }).ToList();

    [System.Text.RegularExpressions.GeneratedRegex(@"(?<![\w.,])(?<number>\d{1,3}(?:,\d{3})+(?:\.\d+)?|\d+(?:\.\d+)?)(?:\s*(?<scale>k|thousand|mil|million|m)\b)?",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
    private static partial System.Text.RegularExpressions.Regex FiguresPattern();

    public static string Amount(decimal amount, string? currency)
        => $"{(currency is null ? "" : currency + " ")}{amount.ToString("#,0.##", CultureInfo.InvariantCulture)}";

    /// <summary>The amount as the user checks it on the card to confirm: digits and a decimal point, no separators ("4500", "4500.5").</summary>
    public static string Phrase(decimal amount) => amount.ToString("0.##", CultureInfo.InvariantCulture);

    public static IReadOnlyList<InvoiceLineRequest> LinesOf(IReadOnlyList<InvoiceLineInput> lines)
    {
        if (lines.Count == 0)
        {
            throw new ProtonToolInputException("An invoice needs at least one line.");
        }

        return lines.Select(l => new InvoiceLineRequest { Description = l.Description.Trim(), Amount = l.Amount }).ToList();
    }

    public static SaveInvoiceRequest RequestOf(InvoiceResponse i) => new()
    {
        Lines = i.Lines.OrderBy(l => l.Position).Select(l => new InvoiceLineRequest { Description = l.Description, Amount = l.Amount }).ToList(),
        TermsDays = i.TermsDays, Notes = i.Notes, BillToName = i.BillToName, BillToContact = i.BillToContact,
    };

    public static bool SameLines(IReadOnlyList<InvoiceLineRequest> a, IReadOnlyList<InvoiceLineRequest> b) => a.SequenceEqual(b);

    public static bool Same(SaveInvoiceRequest a, SaveInvoiceRequest b)
        => SameLines(a.Lines, b.Lines) && a.TermsDays == b.TermsDays && a.Notes == b.Notes && a.BillToName == b.BillToName && a.BillToContact == b.BillToContact;

    public static string Lines(IReadOnlyList<InvoiceLineRequest> lines, string? currency)
        => string.Join("; ", lines.Select(l => $"{l.Description}: {Amount(l.Amount, currency)}"));

    public static ProtonRef ProjectRef(InvoiceSummaryResponse i) => new(ProtonRefType.Project, i.Project.Id, i.Project.Title, i.Domain);

    /// <summary>
    /// Where a project's client money shows: a Design client project's payments tab, a site's financials tab on its
    /// payments part. The project is the one the change is about.
    /// </summary>
    public static ProtonResultPlace PaymentsOf(ProtonActionDone done)
        => done.Refs.FirstOrDefault(r => r.Type == ProtonRefType.Project) is not { } project
            ? new ProtonResultPlace.Nowhere("The change doesn't say which project it was on.")
            : project.Domain == DomainCodes.Execution
                ? ProtonResultPlace.Of(project, ProtonProjectSection.Financials, ProtonProjectPart.Payments)
                : ProtonResultPlace.Of(project, ProtonProjectSection.Payments);

    /// <summary>An invoice on its own page, where its lines, status and deliveries show (its project's payments when it is gone).</summary>
    public static ProtonResultPlace InvoiceOf(ProtonActionDone done)
        => done.Refs.FirstOrDefault(r => r.Type == ProtonRefType.Project) is not { } project
            ? new ProtonResultPlace.Nowhere("The change doesn't say which project it was on.")
            : ProtonResultPlace.OnSurface(ProtonSurface.ViewInvoice, project.Id, done.ResultId, project.Domain);
}
