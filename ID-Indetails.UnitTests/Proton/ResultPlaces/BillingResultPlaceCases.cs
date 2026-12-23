using ID_Indetails.api.DTO.Request.Billing;
using ID_Indetails.api.DTO.Request.Projects;
using ID_Indetails.api.Proton.Actions;
using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Proton.Ui;
using static ID_Indetails.UnitTests.Proton.ResultPlaces.ResultPlaces;

namespace ID_Indetails.UnitTests.Proton.ResultPlaces;

/// <summary>
/// Billing and project money: a new or removed invoice and every payment show on the project's client payments (a Design
/// project's payments tab, a site's financials tab on its payments part); a changed or sent invoice on the invoice itself;
/// a receipt on its receipt; a refused change on its own window; a budget on its history; a VO on the VOs tab.
/// </summary>
public sealed class BillingResultPlaceCases : IResultPlaceCases
{
    private static readonly ProtonResultPlace DesignPayments = ProtonResultPlace.Of(ProtonRefType.Project, 4, ProtonProjectSection.Payments);

    private static readonly ProtonResultPlace SitePayments = ProtonResultPlace.Of(ProtonRefType.Project, 4, ProtonProjectSection.Financials, ProtonProjectPart.Payments);

    private static ProtonResultPlace Invoice(string domain) => ProtonResultPlace.OnSurface(ProtonSurface.ViewInvoice, 4, 21, domain);

    private static readonly InvoiceDraftArgs Draft = new(4, 21, new SaveInvoiceRequest(), new SaveInvoiceRequest());

    private static InvoiceStepArgs Step(string step) => new(21, step, null, null, null);

    public IEnumerable<ResultPlaceCase> Cases =>
    [
        new("propose_create_invoice", new InvoiceDraftArgs(4, null, new SaveInvoiceRequest(), null), Done("invoice", 21, Project(4)), DesignPayments,
            "design project"),
        new("propose_create_invoice", new InvoiceDraftArgs(4, null, new SaveInvoiceRequest(), null), Done("invoice", 21, Project(4, "execution")), SitePayments,
            "execution site"),
        new("propose_update_invoice", Draft, Done("invoice", 21, Project(4)), Invoice("design")),
        new("propose_invoice_step", Step("issue"), Done("invoice", 21, Project(4)), Invoice("design"), "issue"),
        new("propose_invoice_step", Step("void"), Done("invoice", 21, Project(4, "execution")), Invoice("execution"), "void"),
        new("propose_invoice_step", Step("unschedule"), Done("invoice", 21, Project(4)), Invoice("design"), "unschedule"),
        new("propose_invoice_step", Step("discard"), Done("invoice", 21, Project(4)), DesignPayments, "discard a design draft"),
        new("propose_invoice_step", Step("discard"), Done("invoice", 21, Project(4, "execution")), SitePayments, "discard a site draft"),
        new("propose_record_invoice_delivery", Step("delivery"), Done("invoice", 21, Project(4)), Invoice("design")),
        new("propose_record_payment", new RecordPaymentArgs(4, new RecordPaymentRequest()), Done("payment", 30, Project(4)), DesignPayments,
            "design project"),
        new("propose_record_payment", new RecordPaymentArgs(4, new RecordPaymentRequest()), Done("payment", 30, Project(4, "execution")), SitePayments,
            "execution site"),
        new("propose_payment_step", new PaymentStepArgs(30, 21, null), Done("payment", 30, Project(4)), DesignPayments, "apply to an invoice"),
        new("propose_payment_step", new PaymentStepArgs(30, null, "wrong"), Done("payment", 30, Project(4, "execution")), SitePayments, "void"),
        new("propose_payment_label", new PaymentLabelArgs(30, null, new SetPaymentLabelRequest()), Done("payment", 30, Project(4)), DesignPayments),
        new("propose_send_invoice", new SendInvoiceArgs(21, ProtonInvoiceSendStep.Email, 100, null, new EmailDocumentRequest(), null),
            Done("invoice", 21, Project(4)), Invoice("design"), "email"),
        new("propose_send_invoice", new SendInvoiceArgs(21, ProtonInvoiceSendStep.Schedule, 100, null, null, new ScheduleInvoiceRequest()),
            Done("invoice", 21, Project(4, "execution")), Invoice("execution"), "schedule"),
        new("propose_send_receipt", new SendReceiptArgs(30, 100, "USD", new EmailReceiptRequest()), Done("payment", 30, Project(4)),
            ProtonResultPlace.OnSurface(ProtonSurface.ViewReceipt, 4, 30, "design")),
        new("propose_invoice_plan", new InvoicePlanArgs(4, "Villa Mounir", new InvoicePlanRequest()), Done("project", 4, Project(4)), DesignPayments,
            "design project"),
        new("propose_invoice_plan", new InvoicePlanArgs(4, "Villa Mounir", new InvoicePlanRequest()), Done("project", 4, Project(4, "execution")), SitePayments,
            "execution site"),
        new("propose_blocked_change", new BlockedChangeArgs(ProtonBlockedChangeStep.Force, 8, "A cost of 500"),
            Done("blocked_change", 8, Project(4)), ProtonResultPlace.OnSurface(ProtonSurface.BlockedChange, 4, 8, "design"), "force"),
        new("propose_blocked_change", new BlockedChangeArgs(ProtonBlockedChangeStep.Dismiss, 8, "A cost of 500"),
            Done("blocked_change", 8, Project(4, "execution")), ProtonResultPlace.OnSurface(ProtonSurface.BlockedChange, 4, 8, "execution"), "dismiss"),
        new("propose_project_budget", new ProjectBudgetArgs(4, "Villa Mounir", 1, new SetProjectBudgetRequest()), Done("project", 4, Project(4)),
            ProtonResultPlace.OnSurface(ProtonSurface.BudgetHistory, 4, domain: "design"), "design project"),
        new("propose_project_budget", new ProjectBudgetArgs(4, "Villa Mounir", 1, new SetProjectBudgetRequest()), Done("project", 4, Project(4, "execution")),
            ProtonResultPlace.OnSurface(ProtonSurface.BudgetHistory, 4, domain: "execution"), "execution site"),
        new("propose_design_vo", new DesignVoStepArgs(ProtonDesignVoStep.Create, 4, "Villa Mounir", null, null, 1000, null), Done("design_vo", 12, Project(4)),
            ProtonResultPlace.Of(ProtonRefType.Project, 4, ProtonProjectSection.Vos), "create"),
        new("propose_design_vo", new DesignVoStepArgs(ProtonDesignVoStep.Cancel, 4, "Villa Mounir", 12, 500, 1000, null), Done("design_vo", 12, Project(4)),
            ProtonResultPlace.Of(ProtonRefType.Project, 4, ProtonProjectSection.Vos), "cancel"),
        new("propose_send_design_vo", new SendDesignVoArgs(4, "Villa Mounir", 12, ID_Indetails.api.Enums.DesignVoStatus.Pending, 500, new EmailDocumentRequest()),
            Done("design_vo", 12, Project(4)), ProtonResultPlace.Of(ProtonRefType.Project, 4, ProtonProjectSection.Vos)),
    ];
}
