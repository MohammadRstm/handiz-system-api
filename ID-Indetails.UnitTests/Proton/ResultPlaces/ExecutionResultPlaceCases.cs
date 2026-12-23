using ID_Indetails.api.DTO.Request.Boqs;
using ID_Indetails.api.DTO.Request.Execution;
using ID_Indetails.api.DTO.Request.Expenses;
using ID_Indetails.api.DTO.Request.Labour;
using ID_Indetails.api.DTO.Request.Projects;
using ID_Indetails.api.DTO.Request.SiteExpenses;
using ID_Indetails.api.Proton.Actions;
using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Proton.Ui;
using static ID_Indetails.UnitTests.Proton.ResultPlaces.ResultPlaces;

namespace ID_Indetails.UnitTests.Proton.ResultPlaces;

/// <summary>
/// Execution sites: a site's money shows on the part of its financials tab that holds it (BOQs, expenses, ground labour,
/// supervision, staff), the pocket money on its own page, and a daily log on the staff member's own page or the admins' list.
/// </summary>
public sealed class ExecutionResultPlaceCases : IResultPlaceCases
{
    private const string Execution = "execution";

    private static ProtonRef Site => Project(7, Execution, "Tower B");

    private static ProtonResultPlace OnSite(ProtonProjectPart part)
        => ProtonResultPlace.Of(ProtonRefType.Project, 7, ProtonProjectSection.Financials, part);

    private static ProtonActionDone BoqDone => Done("boq", 31, Site);

    private static ProtonActionDone SiteDone => Done("project", 7, Site);

    private static ProtonActionDone NoRefs(string type) => Done(type, 5);

    public IEnumerable<ResultPlaceCase> Cases =>
    [
        new("propose_boq", new BoqStepArgs(ProtonBoqStep.Create, 7, "Tower B", null, null, new CreateBoqRequest(), null, null),
            BoqDone, OnSite(ProtonProjectPart.Boqs), "create"),
        new("propose_boq", new BoqStepArgs(ProtonBoqStep.Delete, 7, "Tower B", 31, null, null, null, null),
            BoqDone, OnSite(ProtonProjectPart.Boqs), "delete"),
        new("propose_edit_boq", new EditBoqArgs(7, "Tower B", 31, new SaveBoqRequest()), BoqDone, OnSite(ProtonProjectPart.Boqs)),
        new("propose_boq_agreement", new BoqAgreementArgs(ProtonBoqAgreementStep.Agree, 7, "Tower B", 31, DateTime.UnixEpoch, 0, 0, null, null),
            BoqDone, OnSite(ProtonProjectPart.Boqs)),
        new("propose_send_boq", new SendBoqArgs(7, "Tower B", 31, DateTime.UnixEpoch, new EmailBoqRequest()), BoqDone, OnSite(ProtonProjectPart.Boqs)),

        new("propose_site_log", new SiteLogArgs(7, "Tower B", null, new SaveSiteLogRequest(), null), SiteDone,
            ProtonResultPlace.Either(
                ProtonResultPlace.OnPage(ProtonPage.DailyLog, Execution),
                ProtonResultPlace.OnPage(ProtonPage.SiteLogs, Execution))),

        new("propose_add_expense", new ExpenseArgs(4, null, new CreateExpenseRequest()), NoRefs("expense"),
            ProtonResultPlace.Of(ProtonRefType.Project, 4, ProtonProjectSection.Financials)),
        new("propose_delete_expense", new ExpenseArgs(4, 5, null), NoRefs("expense"),
            ProtonResultPlace.Of(ProtonRefType.Project, 4, ProtonProjectSection.Financials)),
        new("propose_add_site_expenses", new SiteExpenseArgs(7, null, new AddSiteExpensesRequest(), null), NoRefs("material"),
            OnSite(ProtonProjectPart.Expenses)),
        new("propose_site_expense_step", new SiteExpenseArgs(7, 5, null, null), NoRefs("material"), OnSite(ProtonProjectPart.Expenses), "delete"),
        new("propose_site_expense_step", new SiteExpenseArgs(7, 5, null, new SiteExpenseEntryRequest(), new SiteExpenseEntryRequest()),
            NoRefs("material"), OnSite(ProtonProjectPart.Expenses), "update"),
        new("propose_submit_labour_week", new LabourArgs(7, new DateOnly(2026, 12, 14), new SubmitLabourWeekRequest(), null),
            NoRefs("labour_week"), OnSite(ProtonProjectPart.Labour)),
        new("propose_labour_defaults", new LabourArgs(7, null, null, new SetLabourDefaultsRequest()),
            NoRefs("labour_defaults"), OnSite(ProtonProjectPart.Labour)),

        new("propose_site_staff", new SiteStaffArgs(7, "Tower B", new UpdateProjectStaffRequest(), []), SiteDone, OnSite(ProtonProjectPart.Staff)),

        new("propose_pocket_contribution", new PocketContributionArgs(new PocketContributionRequest(), "Tower B", 0), SiteDone,
            ProtonResultPlace.OnPage(ProtonPage.Pocket, Execution, ProtonPageTab.Transactions)),
        new("propose_pocket_decision", new PocketDecisionArgs("approve", 3, 7, "Tower B", new ApprovePocketRequestRequest(), null, 0), SiteDone,
            ProtonResultPlace.OnPage(ProtonPage.Pocket, Execution, ProtonPageTab.Transactions), "approve"),
        new("propose_pocket_decision", new PocketDecisionArgs("deny", 3, 7, "Tower B", null, new DenyPocketRequestRequest(), 0), SiteDone,
            ProtonResultPlace.OnPage(ProtonPage.Pocket, Execution, ProtonPageTab.Overview), "deny"),
        new("propose_pocket_request", new PocketRequestArgs(new CreatePocketRequestRequest(), "Tower B"), SiteDone,
            ProtonResultPlace.Either(
                ProtonResultPlace.OnPage(ProtonPage.Pocket, Execution, ProtonPageTab.Overview),
                OnSite(ProtonProjectPart.Overview))),

        new("propose_supervision_taken", new SupervisionTakenArgs("record", 7, "Tower B", new TakeSupervisionRequest(), null, null), SiteDone,
            OnSite(ProtonProjectPart.Supervision)),

        new("propose_site_pricing", new SitePricingArgs(7, "Tower B", new UpdateProjectPricingRequest(), 0, 0), SiteDone, OnSite(ProtonProjectPart.Boqs)),
        new("propose_project_billing", new ProjectBillingArgs(4, "Villa Mounir", new UpdateProjectBillingRequest(), ID_Indetails.api.Enums.BillingType.Client, null, 0),
            Done("project", 4, Project(4)), ProtonResultPlace.Of(ProtonRefType.Project, 4)),
    ];
}
