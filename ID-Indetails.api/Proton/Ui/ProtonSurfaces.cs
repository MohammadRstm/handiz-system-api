using ID_Indetails.api.Constants;
using ID_Indetails.api.Controllers;
using ID_Indetails.api.Proton.Tools;

namespace ID_Indetails.api.Proton.Ui;

/// <summary>
/// What opening a surface needs: the endpoint whose permission it needs (the one its form saves through, or the one
/// its page reads), the record it is for, the business it lives in, and whether what it does emails someone.
/// </summary>
/// <param name="Endpoint">Null for what every signed-in person may open (Contact the developer, a chat, a settings page they can see).</param>
/// <param name="Record">The kind of record the surface is for, when it is for one: its id must be one the user can see.</param>
/// <param name="OnlyIn">The one business it exists in; null for both, or for a company surface.</param>
/// <param name="Company">It lives in the company area, not a business.</param>
/// <param name="EmailsSomeone">Submitting it emails someone outside the app: it opens only on a turn the user typed or said.</param>
public sealed record ProtonSurfaceSpec(
    string Label,
    ProtonEndpoint? Endpoint,
    ProtonRefType? Record = null,
    string? OnlyIn = null,
    bool Company = false,
    bool EmailsSomeone = false);

/// <summary>
/// Every form, dialog and drawer Proton can open, and what each needs. The app mirrors this list (its surfaces.ts)
/// and maps each to its own route and opener; one-click confirm dialogs are not on it, so they can't be opened.
/// </summary>
public static class ProtonSurfaces
{
    public static readonly IReadOnlyDictionary<ProtonSurface, ProtonSurfaceSpec> All = new Dictionary<ProtonSurface, ProtonSurfaceSpec>
    {
        [ProtonSurface.NewProject] = new("the new project form", ProtonEndpoint.OfWrite<ProjectsController>(nameof(ProjectsController.Create))),
        [ProtonSurface.NewClient] = new("the new client form", ProtonEndpoint.OfWrite<ClientsController>(nameof(ClientsController.Create))),
        [ProtonSurface.InvitePerson] = new("the invite form", ProtonEndpoint.OfWrite<InvitationsController>(nameof(InvitationsController.Create)), EmailsSomeone: true),
        [ProtonSurface.EditProject] = new("the project's details form", ProtonEndpoint.OfWrite<ProjectsController>(nameof(ProjectsController.Update)), ProtonRefType.Project),
        [ProtonSurface.EditClient] = new("the client's details form", ProtonEndpoint.OfWrite<ClientsController>(nameof(ClientsController.Update)), ProtonRefType.Client),
        [ProtonSurface.ProjectReport] = new("the project report", ProtonEndpoint.Of<ProjectsController>(nameof(ProjectsController.Report)), ProtonRefType.Project, DomainCodes.Design),
        // the customer payment window saves through the payment endpoint (financial:write), not the billing one
        [ProtonSurface.ProjectPaymentTerms] = new("the project's payment", ProtonEndpoint.OfWrite<ProjectsController>(nameof(ProjectsController.UpdatePayment)), ProtonRefType.Project, DomainCodes.Design),
        // a site records its costs in its expenses list, so only a Design project has this form
        [ProtonSurface.AddProjectExpense] = new("the add expense form", ProtonEndpoint.OfWrite<ExpensesController>(nameof(ExpensesController.Create)), ProtonRefType.Project, DomainCodes.Design),
        [ProtonSurface.SitePricing] = new("the site's supervision and TVA", ProtonEndpoint.OfWrite<ProjectsController>(nameof(ProjectsController.UpdatePricing)), ProtonRefType.Project, DomainCodes.Execution),
        [ProtonSurface.NewInvoice] = new("a new invoice", ProtonEndpoint.OfWrite<InvoicesController>(nameof(InvoicesController.Create)), ProtonRefType.Project),
        [ProtonSurface.RecordPayment] = new("the record payment form", ProtonEndpoint.OfWrite<PaymentsController>(nameof(PaymentsController.Record)), ProtonRefType.Project),
        [ProtonSurface.NewMeeting] = new("the new meeting form", ProtonEndpoint.OfWrite<MeetingsController>(nameof(MeetingsController.Create))),
        [ProtonSurface.AddCompanyExpense] = new("the add company expense form", ProtonEndpoint.OfWrite<OverheadController>(nameof(OverheadController.Create)), Company: true),
        [ProtonSurface.MessagePerson] = new("a chat", null, ProtonRefType.Person),
        [ProtonSurface.MessageTeam] = new("the department chat", null, ProtonRefType.Team),
        [ProtonSurface.LogWork] = new("the log work form", ProtonEndpoint.OfWrite<WorkEntriesController>(nameof(WorkEntriesController.Create)), OnlyIn: DomainCodes.Design),
        // opening it sends nothing; filling it is for a turn the user typed (fill_form's TypedOnly)
        [ProtonSurface.ReportBug] = new("the Contact the developer form", null),
        [ProtonSurface.SettingsSection] = new("settings", null),
        [ProtonSurface.CompanyOverviewTab] = new("the company overview", ProtonEndpoint.Of<CompanyOverviewController>(nameof(CompanyOverviewController.Get)), Company: true),
        // staff read the holidays on their own Calendar page; the company calendar is where they are set
        [ProtonSurface.Holidays] = new("the company calendar", ProtonEndpoint.Of<CompanyCalendarController>(nameof(CompanyCalendarController.Year)), Company: true),
        // the Website area: saving there changes the public website, which opening never does
        [ProtonSurface.NewWebsiteProject] = new("the new website project form", ProtonEndpoint.OfWrite<WebsiteController>(nameof(WebsiteController.CreateProject)), OnlyIn: DomainCodes.Website),
        [ProtonSurface.EditWebsiteProject] = new("the website project's form", ProtonEndpoint.OfWrite<WebsiteController>(nameof(WebsiteController.UpdateProject)), ProtonRefType.WebsiteProject, DomainCodes.Website),
        [ProtonSurface.InviteWebsiteStaff] = new("the website's invite form", ProtonEndpoint.OfWrite<InvitationsController>(nameof(InvitationsController.Create)), OnlyIn: DomainCodes.Website, EmailsSomeone: true),
        // a project's files and client portal (Design client projects)
        [ProtonSurface.FileComments] = new("the file's comments", ProtonPortalTab.Files, ProtonRefType.Project, DomainCodes.Design),
        [ProtonSurface.ViewProjectFile] = new("the file", ProtonPortalTab.Files, ProtonRefType.Project, DomainCodes.Design),
        [ProtonSurface.PortalDiscussion] = new("the discussion with the client", null, ProtonRefType.Project, DomainCodes.Design),
        [ProtonSurface.PortalPreview] = new("the client's view of the portal draft", ProtonEndpoint.Of<ProjectPortalContentController>(nameof(ProjectPortalContentController.Preview)), ProtonRefType.Project, DomainCodes.Design),
        // an Execution client site's BOQs and pocket money: the windows open, the person decides
        [ProtonSurface.ViewBoq] = new("the BOQ", ProtonEndpoint.Of<BoqsController>(nameof(BoqsController.Get)), ProtonRefType.Project, DomainCodes.Execution),
        [ProtonSurface.ToPocket] = new("the move to pocket money form", ProtonEndpoint.OfWrite<PocketController>(nameof(PocketController.Contribute)), ProtonRefType.Project, DomainCodes.Execution),
        [ProtonSurface.AskPocket] = new("the ask the pocket money form", ProtonEndpoint.OfWrite<PocketController>(nameof(PocketController.Ask)), ProtonRefType.Project, DomainCodes.Execution),
        [ProtonSurface.ProjectDepartments] = new("the project's departments", ProtonEndpoint.OfWrite<ProjectDepartmentsController>(nameof(ProjectDepartmentsController.Set)), ProtonRefType.Project, DomainCodes.Design),
        // a project's own windows, each on its page
        [ProtonSurface.ProjectProgress] = new("the project's progress", ProtonEndpoint.OfWrite<ProjectsController>(nameof(ProjectsController.SetProgress)), ProtonRefType.Project),
        [ProtonSurface.PaymentHistory] = new("the payment's history", ProtonEndpoint.Of<ProjectsController>(nameof(ProjectsController.PaymentChanges)), ProtonRefType.Project),
        [ProtonSurface.ProjectClient] = new("the project's client and type", ProtonEndpoint.OfWrite<ProjectsController>(nameof(ProjectsController.UpdateBilling)), ProtonRefType.Project, DomainCodes.Design),
        [ProtonSurface.BlockedChange] = new("the blocked change", ProtonEndpoint.Of<BlockedChangesController>(nameof(BlockedChangesController.Get)), ProtonRefType.Project),
        [ProtonSurface.ProjectAbout] = new("the project's details", ProtonRecords.ProjectGet, ProtonRefType.Project),
        // a project's invoices and payments: sending an invoice, a plan of them or a receipt emails the client
        [ProtonSurface.ViewInvoice] = new("the invoice", ProtonEndpoint.Of<InvoicesController>(nameof(InvoicesController.Get)), ProtonRefType.Project),
        [ProtonSurface.SendInvoice] = new("the send invoice window", ProtonEndpoint.OfWrite<InvoicesController>(nameof(InvoicesController.Email)), ProtonRefType.Project, EmailsSomeone: true),
        [ProtonSurface.AutoInvoice] = new("Auto invoice", ProtonEndpoint.OfWrite<InvoicesController>(nameof(InvoicesController.CreatePlan)), ProtonRefType.Project, EmailsSomeone: true),
        [ProtonSurface.ViewReceipt] = new("the payment's receipt", ProtonEndpoint.Of<PaymentsController>(nameof(PaymentsController.Receipt)), ProtonRefType.Project, EmailsSomeone: true),
        // chats everyone has: a chat group the user is in, and the announcements
        [ProtonSurface.MessageGroup] = new("the chat group", ProtonRecords.Chats),
        [ProtonSurface.Announcements] = new("the announcements", ProtonRecords.Chats),
        // the Social media area: opening the form posts nothing; a post goes out only once someone approves it
        [ProtonSurface.NewSocialPost] = new("the new post form", ProtonEndpoint.OfWrite<SocialPostsController>(nameof(SocialPostsController.Create)), OnlyIn: DomainCodes.Social),
        // a project's cost budget, its variation orders and a site's supervision taken, on their own links
        [ProtonSurface.ProjectBudget] = new("the budget window", ProtonEndpoint.OfWrite<ProjectBudgetsController>(nameof(ProjectBudgetsController.Set)), ProtonRefType.Project),
        [ProtonSurface.BudgetHistory] = new("the budget's history", ProtonEndpoint.Of<ProjectBudgetsController>(nameof(ProjectBudgetsController.Get)), ProtonRefType.Project),
        [ProtonSurface.NewDesignVo] = new("the new variation order form", ProtonEndpoint.OfWrite<DesignVosController>(nameof(DesignVosController.Create)), ProtonRefType.Project, DomainCodes.Design),
        [ProtonSurface.SendDesignVo] = new("the send variation order window", ProtonEndpoint.OfWrite<DesignVosController>(nameof(DesignVosController.Email)), ProtonRefType.Project, DomainCodes.Design, EmailsSomeone: true),
        [ProtonSurface.SupervisionTaken] = new("the supervision taken form", ProtonEndpoint.OfWrite<SupervisionWithdrawalsController>(nameof(SupervisionWithdrawalsController.Create)), ProtonRefType.Project, DomainCodes.Execution),
        // everyone may read their own permissions
        [ProtonSurface.MyAccess] = new("your permissions", null),
    };
}
