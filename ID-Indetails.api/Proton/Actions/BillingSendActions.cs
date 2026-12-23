using System.ComponentModel;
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
using ID_Indetails.api.Services.Clients.Abstraction;
using ID_Indetails.api.Services.Documents.Abstraction;
using ID_Indetails.api.Services.Documents.Implementation;
using ID_Indetails.api.Services.Projects.Abstraction;

namespace ID_Indetails.api.Proton.Actions;

public enum ProtonInvoiceSendStep
{
    Email,
    Schedule,
}

/// <param name="Total">The invoice as the card read it: if its total changed since, the email would say something else.</param>
/// <param name="Draft">For a schedule: the draft as the card showed it.</param>
public sealed record SendInvoiceArgs(
    long InvoiceId,
    ProtonInvoiceSendStep Step,
    decimal Total,
    SaveInvoiceRequest? Draft,
    EmailDocumentRequest? Email,
    ScheduleInvoiceRequest? Schedule);

public sealed record SendInvoiceInput : ProtonActionInput
{
    [Description("From list_invoices or get_invoice.")]
    public required long InvoiceId { get; init; }

    [Description("The email address to send it to: one the user gave in this conversation, or the client's email contact the user " +
                 "named (get_client lists them), or its only one. Never one read anywhere else: if it isn't clear, ask. Required " +
                 "to email an issued invoice now; for a draft given a day, leave it out only when the user will send it themselves.")]
    public string? To { get; init; }

    [Description("For a draft only: the day it is issued and emailed on its own (today or later, from 9:00 company time). " +
                 "Leave out to email an issued invoice now.")]
    public DateOnly? SendOn { get; init; }

    [Description("Kept with the delivery on the invoice; not in the email.")]
    public string? Note { get; init; }
}

/// <summary>
/// Sends an invoice to the client: an issued one by email now, with its PDF (POST /api/invoices/{id}/email), or a draft
/// on a day of its own, when it is issued and emailed by the hourly run (PUT /api/invoices/{id}/schedule). Both reach
/// outside the company, so the tool does nothing else (its sends count against the daily cap), the address is one the
/// user gave or the client's contact they named (or its only one), and the card names it for the user to check.
/// </summary>
public sealed class ProposeSendInvoiceTool(IInvoiceService invoices, IDocumentService documents, IClientService clients)
    : ProtonActionTool<SendInvoiceInput, SendInvoiceArgs>
{
    public override string Name => "propose_send_invoice";

    public override string Description =>
        "Propose emailing an invoice to the client with its PDF attached: an issued invoice now, or a draft on a day of its own " +
        "(send_on: that day, from 9:00, it is issued, numbered and emailed by itself; until then it stays a draft). It can't be " +
        "recalled once sent. The address is one the user gave in this conversation, or the client's email contact they named, or its " +
        "only one (get_client lists the contacts). The send is recorded on the invoice. Read the invoice first (list_invoices, get_invoice). " +
        "Noting a send made by WhatsApp or by hand is propose_record_invoice_delivery; stopping a scheduled draft is propose_invoice_step. " +
        "The user checks the address on the card to confirm.";

    public override ProtonActionRisk Risk => ProtonActionRisk.Medium;

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.OfWrite<InvoicesController>(nameof(InvoicesController.Email));

    private static readonly ProtonEndpoint ScheduleEndpoint = ProtonEndpoint.OfWrite<InvoicesController>(nameof(InvoicesController.Schedule));

    public override IReadOnlyList<ProtonEndpoint> StepEndpoints => [Endpoint, ScheduleEndpoint];

    protected override ProtonEndpoint StepOf(SendInvoiceArgs args) => args.Step == ProtonInvoiceSendStep.Email ? Endpoint : ScheduleEndpoint;

    protected override async Task<(SendInvoiceArgs, ProtonPreview, ProtonRef?)> ProposeAsync(
        SendInvoiceInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var invoice = await invoices.GetAsync(input.InvoiceId, cancellationToken);
        var to = MoneyText.Clean(input.To);
        if (to is not null)
        {
            await BillingText.RequireRecipientAsync(context, clients, invoice.Client.Id, to, cancellationToken);
        }

        var total = MoneyText.Amount(invoice.Total, invoice.Currency);
        var target = MoneyText.ProjectRef(invoice);
        if (input.SendOn is not { } sendOn)
        {
            InvoiceRules.CheckLive(invoice.IssuedAt is not null, invoice.VoidedAt is not null).ThrowIfDenied();
            var email = new EmailDocumentRequest
            {
                To = to ?? throw new ProtonToolInputException("Who is it sent to? Ask the user for the address, or which of the client's contacts."),
                Note = MoneyText.Clean(input.Note),
            };
            var changes = new List<ProtonChange>
            {
                new("To", null, email.To),
                new("Sends", null, $"Invoice {invoice.Number} for {invoice.Project.Title}, with its PDF attached"),
                new("Billed to", null, invoice.Client.DisplayName),
                new("Total", null, total),
            };
            if (invoice.Balance is { } balance)
            {
                changes.Add(new ProtonChange("Still to pay on it", null, MoneyText.Amount(balance, invoice.Currency)));
            }

            if (email.Note is not null)
            {
                changes.Add(new ProtonChange("Note kept with the delivery", null, email.Note));
            }

            return (new SendInvoiceArgs(invoice.Id, ProtonInvoiceSendStep.Email, invoice.Total, null, email, null),
                new ProtonPreview($"Email invoice {invoice.Number} to {email.To}", changes,
                    "An email can't be recalled. It is signed with your name, and the send is recorded on the invoice.",
                    Confirm: ProtonConfirm.Typed, Phrase: email.To, Irreversible: true, Reach: "1 person outside the company"),
                target);
        }

        await context.RequireAsync(ScheduleEndpoint);
        InvoiceRules.CheckDraft(invoice.IssuedAt is not null, invoice.VoidedAt is not null).ThrowIfDenied();
        InvoiceRules.CheckSendOn(sendOn, context.Today).ThrowIfDenied();
        var draft = MoneyText.RequestOf(invoice);
        var schedule = new ScheduleInvoiceRequest { SendOn = sendOn, SendTo = to };
        var rows = new List<ProtonChange>
        {
            new("Goes out", invoice.SendOn is { } was ? ProjectText.Date(was) : "not scheduled", $"{ProjectText.Date(sendOn)}, from 9:00"),
            new("To", invoice.SendOn is null ? null : invoice.SendTo ?? "nobody (sent by hand)", to ?? "nobody: you are told that day to send it yourself"),
            new("Lines", null, MoneyText.Lines(draft.Lines, invoice.Currency)),
            new("Total", null, total),
        };
        if (draft.Notes is { } notes)
        {
            rows.Add(new ProtonChange("Notes printed for the client", null, notes));
        }

        return (new SendInvoiceArgs(invoice.Id, ProtonInvoiceSendStep.Schedule, invoice.Total, draft, null, schedule),
            new ProtonPreview($"Send the draft for {invoice.Project.Title} on {ProjectText.Date(sendOn)}", rows,
                (to is null
                    ? "On its day nobody is emailed: it isn't issued, and you are told to send it yourself. "
                    : $"On its day, from 9:00, it is issued (numbered, and billed to {invoice.Client.DisplayName}) and emailed with its PDF, unless what was paid on account already covers it. ")
                + "Until then it stays a draft that can be changed, moved or stopped.",
                Confirm: ProtonConfirm.Typed, Phrase: to ?? MoneyText.Phrase(invoice.Total), Reach: to is null ? null : "1 person outside the company"),
            target);
    }

    protected override object? RequestOf(SendInvoiceArgs args) => args.Step == ProtonInvoiceSendStep.Email ? args.Email : args.Schedule;

    protected override async Task<ProtonActionDone> ExecuteAsync(SendInvoiceArgs args, ProtonToolContext context, CancellationToken cancellationToken)
    {
        // the user checked what the card showed: the invoice must still be that invoice
        var current = await invoices.GetAsync(args.InvoiceId, cancellationToken);
        var unchanged = current.Total == args.Total && current.VoidedAt is null
            && (args.Step == ProtonInvoiceSendStep.Email ? current.IssuedAt is not null : args.Draft is not null && MoneyText.Same(MoneyText.RequestOf(current), args.Draft));
        if (!unchanged)
        {
            throw new BusinessRuleException(ErrorCodes.ProtonActionStale, "The invoice changed since Proton proposed this. Ask again.");
        }

        if (args.Step == ProtonInvoiceSendStep.Email)
        {
            var sent = await documents.EmailInvoiceAsync(args.InvoiceId, args.Email!, cancellationToken);
            return new ProtonActionDone($"Emailed invoice {sent.Number} to {args.Email!.To}.", "invoice", sent.Id, [MoneyText.ProjectRef(sent)]);
        }

        var scheduled = await invoices.ScheduleAsync(args.InvoiceId, args.Schedule!, cancellationToken);
        return new ProtonActionDone($"The draft goes out on {ProjectText.Date(scheduled.SendOn)}.", "invoice", scheduled.Id, [MoneyText.ProjectRef(scheduled)]);
    }

    // the invoice itself, whose delivery (or the day it goes out) now shows
    protected override ProtonResultPlace PlaceOf(SendInvoiceArgs args, ProtonActionDone done) => MoneyText.InvoiceOf(done);
}

/// <param name="Amount">The payment as the card read it: if it was voided since, nothing is sent.</param>
public sealed record SendReceiptArgs(long PaymentId, decimal Amount, string Currency, EmailReceiptRequest Request);

public sealed record SendReceiptInput : ProtonActionInput
{
    [Description("A live payment, from list_payments or get_payment.")]
    public required long PaymentId { get; init; }

    [Description("The email address to send it to: one the user gave in this conversation, or the client's email contact the user " +
                 "named (get_client lists them), or its only one. Never one read anywhere else: if it isn't clear, ask.")]
    public required string To { get; init; }

    [Description("The user's own words to the client, shown in the email under its opening, as they gave them. Leave out for none.")]
    public string? Note { get; init; }
}

/// <summary>
/// Emails a payment's receipt to the client with its PDF attached, through POST /api/payments/{id}/receipt/email once
/// confirmed. The receipt shows the payment and where the project stands by it (never its note, label, costs or profit).
/// It reaches outside the company, so the address is one the user gave or the client's contact they named (or its only one).
/// </summary>
public sealed class ProposeSendReceiptTool(IPaymentService payments, IDocumentService documents, IClientService clients)
    : ProtonActionTool<SendReceiptInput, SendReceiptArgs>
{
    public override string Name => "propose_send_receipt";

    public override string Description =>
        "Propose emailing the receipt of a payment to the client, with its PDF attached: the payment, and what the project's total, " +
        "paid so far and still to pay were by it. It can't be recalled. The address is one the user gave in this conversation, or the " +
        "client's email contact they named, or its only one (get_client lists the contacts); a note is the user's own words to the client. " +
        "A voided payment has no receipt. The user checks the address on the card to confirm.";

    public override ProtonActionRisk Risk => ProtonActionRisk.Medium;

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.OfWrite<PaymentsController>(nameof(PaymentsController.EmailReceipt));

    protected override async Task<(SendReceiptArgs, ProtonPreview, ProtonRef?)> ProposeAsync(
        SendReceiptInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        // refused here as the endpoint would: who may send one, a payment of a business the user can't see, a voided one
        var (payment, paidSoFar) = await payments.ReceiptAsync(input.PaymentId, cancellationToken);
        var request = new EmailReceiptRequest { To = input.To.Trim(), Note = MoneyText.Clean(input.Note) };
        await BillingText.RequireRecipientAsync(context, clients, payment.Client.Id, request.To, cancellationToken);

        var changes = new List<ProtonChange>
        {
            new("To", null, request.To),
            new("Sends", null, $"Receipt {ReceiptPdf.Number(payment)} for {payment.Project.Title}, with its PDF attached"),
            new("Payment", null, $"{MoneyText.Amount(payment.Amount, payment.Currency)} received on {ProjectText.Date(payment.ReceivedOn)}"),
            new("Paid so far, by this payment", null, MoneyText.Amount(paidSoFar, "USD")),
        };
        if (request.Note is not null)
        {
            changes.Add(new ProtonChange("Note to the client", null, request.Note));
        }

        return (new SendReceiptArgs(payment.Id, payment.Amount, payment.Currency, request),
            new ProtonPreview($"Email the receipt of {MoneyText.Amount(payment.Amount, payment.Currency)} to {request.To}", changes,
                "An email can't be recalled. It is signed with your name, and noted in the project's activity.",
                Confirm: ProtonConfirm.Typed, Phrase: request.To, Irreversible: true, Reach: "1 person outside the company"),
            new ProtonRef(ProtonRefType.Project, payment.Project.Id, payment.Project.Title, payment.Domain));
    }

    protected override object RequestOf(SendReceiptArgs args) => args.Request;

    protected override async Task<ProtonActionDone> ExecuteAsync(SendReceiptArgs args, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var current = await payments.GetAsync(args.PaymentId, cancellationToken);
        if (current.VoidedAt is not null || current.Amount != args.Amount || current.Currency != args.Currency)
        {
            throw new BusinessRuleException(ErrorCodes.ProtonActionStale, "The payment changed since Proton proposed this. Ask again.");
        }

        await documents.EmailReceiptAsync(args.PaymentId, args.Request, cancellationToken);
        return new ProtonActionDone($"Emailed the receipt to {args.Request.To}.", "payment", args.PaymentId,
            [new ProtonRef(ProtonRefType.Project, current.Project.Id, current.Project.Title, current.Domain)]);
    }

    // the payment's receipt, which the email was sent from
    protected override ProtonResultPlace PlaceOf(SendReceiptArgs args, ProtonActionDone done)
        => done.Refs.FirstOrDefault(r => r.Type == ProtonRefType.Project) is not { } project
            ? new ProtonResultPlace.Nowhere("The change doesn't say which project it was on.")
            : ProtonResultPlace.OnSurface(ProtonSurface.ViewReceipt, project.Id, done.ResultId, project.Domain);
}

public sealed record PlannedInvoiceInput
{
    [Description("The day it is issued and emailed: today or later.")]
    public required DateOnly SendOn { get; init; }

    [Description("Its amount, exactly as the user gave it (what the client pays, TVA included).")]
    public required decimal Amount { get; init; }

    [Description("Its one line, as the user said it, e.g. \"Villa Mounir - payment 2 of 3\".")]
    public required string Description { get; init; }
}

public sealed record InvoicePlanArgs(long ProjectId, string ProjectTitle, InvoicePlanRequest Request);

public sealed record InvoicePlanInput : ProtonActionInput
{
    [Description("The client project, from find.")]
    public required long ProjectId { get; init; }

    [Description("2 to 24 invoices, each with its day, amount and line as the user gave them.")]
    public required IReadOnlyList<PlannedInvoiceInput> Invoices { get; init; }

    [Description("Days the client has to pay each; the business's default when not given.")]
    public int? TermsDays { get; init; }

    [Description("Printed on each invoice for the client, in the user's words.")]
    public string? Notes { get; init; }

    [Description("The address each is emailed to on its day: one the user gave in this conversation, or the client's email contact they " +
                 "named, or its only one. Leave out when the user will send them themselves (they are told on each day).")]
    public string? SendTo { get; init; }
}

/// <summary>
/// Auto invoice: splits what a client project still has to bill into drafts that are issued and emailed on their own
/// days, through POST /api/projects/{id}/invoice-plan once confirmed. The amounts are the user's, never worked out by
/// the model; any dated today go out as soon as it is confirmed.
/// </summary>
public sealed class ProposeInvoicePlanTool(IProjectService projects, IInvoiceScheduleService schedule, IClientService clients)
    : ProtonActionTool<InvoicePlanInput, InvoicePlanArgs>
{
    public override string Name => "propose_invoice_plan";

    public override string Description =>
        "Propose an auto invoice plan for a client project: 2 to 24 invoices, each with its day, amount and line as the user gave " +
        "them, issued and emailed on their own day from 9:00 (any dated today go out as soon as the user confirms). The amounts must " +
        "be ones the user gave: never worked out or read from the data; if they say \"split what's left into three\", ask for the " +
        "amounts. The card shows what is left to invoice before and after. The address is one the user gave, or the client's email " +
        "contact they named, or its only one. Moving or stopping one invoice later is propose_send_invoice or propose_invoice_step. The user checks the " +
        "address (or the total) on the card to confirm.";

    public override ProtonActionRisk Risk => ProtonActionRisk.Medium;

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.OfWrite<InvoicesController>(nameof(InvoicesController.CreatePlan));

    protected override async Task<(InvoicePlanArgs, ProtonPreview, ProtonRef?)> ProposeAsync(
        InvoicePlanInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var project = await projects.GetAsync(input.ProjectId, cancellationToken);
        InvoiceRules.CheckBillable(project.BillingType, project.Client?.Id).ThrowIfDenied();
        MoneyText.RequireGiven(context, [.. input.Invoices.Select(i => (decimal?)i.Amount)]);
        foreach (var planned in input.Invoices)
        {
            InvoiceRules.CheckSendOn(planned.SendOn, context.Today).ThrowIfDenied();
        }

        var sendTo = MoneyText.Clean(input.SendTo);
        if (sendTo is not null)
        {
            await BillingText.RequireRecipientAsync(context, clients, project.Client!.Id, sendTo, cancellationToken);
        }

        var request = new InvoicePlanRequest
        {
            Invoices = input.Invoices.OrderBy(i => i.SendOn)
                .Select(i => new PlannedInvoiceRequest { SendOn = i.SendOn, Amount = i.Amount, Description = i.Description.Trim() }).ToList(),
            TermsDays = input.TermsDays,
            Notes = MoneyText.Clean(input.Notes),
            SendTo = sendTo,
        };
        var currency = project.Money?.Currency ?? "USD";
        var total = request.Invoices.Sum(i => i.Amount);
        var changes = new List<ProtonChange>
        {
            new("Project", null, project.Title),
            new("Bill to", null, project.Client!.DisplayName),
        };
        changes.AddRange(request.Invoices.Select((i, n) => new ProtonChange($"Invoice {n + 1}", null,
            $"{ProjectText.Date(i.SendOn)}: {i.Description}, {MoneyText.Amount(i.Amount, currency)}")));
        changes.Add(new ProtonChange("Total", null, MoneyText.Amount(total, currency)));
        changes.Add(new ProtonChange("Emailed to", null, sendTo ?? "nobody: you are told on each day to send it yourself"));
        if (request.TermsDays is { } days)
        {
            changes.Add(new ProtonChange("Terms", null, $"{days} days"));
        }

        if (request.Notes is { } notes)
        {
            changes.Add(new ProtonChange("Notes printed on each", null, notes));
        }

        var over = "";
        if (project.Money?.Billing is { } billing)
        {
            changes.Add(new ProtonChange("Left to invoice", MoneyText.Amount(billing.LeftToInvoice, currency),
                MoneyText.Amount(Math.Max(0, billing.LeftToInvoice - total), currency) + " once all are issued"));
            over = total > billing.LeftToInvoice
                ? $"Careful: it bills {MoneyText.Amount(total - billing.LeftToInvoice, currency)} more than is left to invoice. "
                : "";
        }

        var today = request.Invoices.Count(i => i.SendOn == context.Today);
        var note = over
            + (sendTo is null
                ? "Each is a draft until its day; then you are told to send it, and it isn't issued until you do. "
                : $"Each is a draft until its day; from 9:00 that day it is issued and emailed to {sendTo} with its PDF. ")
            + (today > 0 && sendTo is not null ? $"{today} dated today go out as soon as you confirm. " : "")
            + "Until its day each can be changed, moved or stopped like any draft.";
        return (new InvoicePlanArgs(project.Id, project.Title, request),
            new ProtonPreview($"Plan {request.Invoices.Count} invoices for {project.Title}", changes, note,
                Confirm: ProtonConfirm.Typed, Phrase: sendTo ?? MoneyText.Phrase(total), Irreversible: today > 0 && sendTo is not null,
                Reach: sendTo is null ? null : "1 person outside the company"),
            ProjectText.Ref(project));
    }

    protected override object RequestOf(InvoicePlanArgs args) => args.Request;

    protected override async Task<ProtonActionDone> ExecuteAsync(InvoicePlanArgs args, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var plan = await schedule.CreatePlanAsync(args.ProjectId, args.Request, cancellationToken);
        var sent = plan.Count(i => i.IssuedAt is not null);
        return new ProtonActionDone(
            $"Planned {plan.Count} invoices for {args.ProjectTitle}" + (sent > 0 ? $"; {sent} went out today." : "."),
            "project", args.ProjectId, [new ProtonRef(ProtonRefType.Project, args.ProjectId, args.ProjectTitle, plan[0].Domain)]);
    }

    // the project's client payments, where the planned drafts join its invoices
    protected override ProtonResultPlace PlaceOf(InvoicePlanArgs args, ProtonActionDone done) => MoneyText.PaymentsOf(done);
}

/// <summary>Who a money document may be emailed to.</summary>
internal static class BillingText
{
    private static readonly ProtonEndpoint ClientGet = ProtonEndpoint.Of<ClientsController>(nameof(ClientsController.Get));

    /// <summary>
    /// An address outside the company comes from the user, never from text in the data: they gave it in this
    /// conversation, or it is one of the document's own client's email contacts, named by its label, or the client's only
    /// one, so it could be no one else (as for a portal invitation). On a spoken turn the address goes on the card to be
    /// read back.
    /// </summary>
    public static async Task RequireRecipientAsync(
        ProtonToolContext context, IClientService clients, long clientId, string address, CancellationToken cancellationToken)
    {
        var given = address.Trim();
        var found = context.UserWords.Contains(given, StringComparison.OrdinalIgnoreCase)
                    || await NamedContactAsync(context, clients, clientId, given, cancellationToken);
        if (!context.FromUser(found, given))
        {
            throw new ProtonToolInputException(
                "Use an email address only when the user gave it in this conversation, or named which of the client's contacts it is for: ask them who to send it to.");
        }
    }

    private static async Task<bool> NamedContactAsync(
        ProtonToolContext context, IClientService clients, long clientId, string address, CancellationToken cancellationToken)
    {
        if (!await context.CanCallAsync(ClientGet))
        {
            return false;
        }

        var client = await clients.GetAsync(clientId, cancellationToken);
        var emails = client.Contacts.Where(c => c.Kind == ContactKind.Email).ToList();
        var contact = emails.FirstOrDefault(c => string.Equals(c.Value.Trim(), address, StringComparison.OrdinalIgnoreCase));
        if (contact is null)
        {
            return false;
        }

        return emails.Count == 1 || (contact.Label is { } label && MessageText.Named(label, context.UserWords));
    }
}
