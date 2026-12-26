using System.Globalization;
using ID_Indetails.api.Business.Billing;
using ID_Indetails.api.Business.Company;
using ID_Indetails.api.Controllers;
using ID_Indetails.api.DTO.Request.Company;
using ID_Indetails.api.DTO.Request.TimeOff;
using ID_Indetails.api.DTO.Response.Company;
using ID_Indetails.api.DTO.Response.TimeOff;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Exceptions.Base;
using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Services.Billing.Abstraction;
using ID_Indetails.api.Services.Company.Abstraction;
using ID_Indetails.api.Services.Projects.Abstraction;
using ID_Indetails.api.Services.TimeOff.Abstraction;

namespace ID_Indetails.api.Proton.Ui.Targets;

/// <summary>
/// The company area above the businesses (its overview, people, pay pages, reports and settings), clients, the
/// money pages and billing: invoices, payments and their documents.
/// </summary>
public static class CompanyTargets
{
    /// <summary>The billing windows are shown only to those who see the money (the app's billing windows check financial:view first).</summary>
    private static ProtonEndpoint BillingRead => ProtonEndpoint.Of<InvoicesController>(nameof(InvoicesController.Get));

    public static readonly ProtonTargetArea Area = new(
        "Company, clients and money",
        "the company area above the businesses, clients, financials and billing",
        new Dictionary<ProtonPage, ProtonPageSpec>
        {
            [ProtonPage.Clients] = new("clients", "everyone the business bills; one client is open_record client",
                ProtonEndpoint.Of<ClientsController>(nameof(ClientsController.List))),
            [ProtonPage.Financials] = new("financials", "a business's revenue, costs, profit and billing; not the company overview",
                ProtonEndpoint.Of<FinanceController>(nameof(FinanceController.Summary)))
            {
                Tabs = new Dictionary<ProtonPageTab, ProtonEndpoint?>
                {
                    [ProtonPageTab.Overview] = null,
                    [ProtonPageTab.Projects] = null,
                    [ProtonPageTab.Clients] = null,
                    [ProtonPageTab.Billing] = null,
                    [ProtonPageTab.Costs] = null,
                    // the domain's Financial Intelligence (financial:view, as the page)
                    [ProtonPageTab.Insights] = ProtonEndpoint.Of<FinanceInsightsController>(nameof(FinanceInsightsController.Risks)),
                },
                // the billing tab can show the overdue invoices only
                Options = new HashSet<ProtonOpenOption> { ProtonOpenOption.Overdue },
                // the billing and insights tabs show how things stand today, whatever the page's period
                Days = new ProtonPageDays { Standing = new HashSet<ProtonPageTab> { ProtonPageTab.Billing, ProtonPageTab.Insights } },
            },
            [ProtonPage.CompanyOverview] = new("the company overview", "the company's profit above the businesses; a business's own is dashboard; its other tabs are company_overview_tab",
                ProtonEndpoint.Of<CompanyOverviewController>(nameof(CompanyOverviewController.Get)), Company: true) { Days = new ProtonPageDays() },
            [ProtonPage.CompanyExpenses] = new("company expenses", "recurring company costs (rent, subscriptions), not a project's expenses",
                ProtonEndpoint.Of<OverheadController>(nameof(OverheadController.Get)), Company: true),
            // the figures on these never reach Proton: it only opens them
            [ProtonPage.Schedules] = new("schedules", "each person's weekly working schedule; one person's is open_record schedule",
                ProtonEndpoint.Of<SchedulesController>(nameof(SchedulesController.List)), Company: true),
            [ProtonPage.Salaries] = new("salaries", "everyone's pay by month, year or advances (you never read it); year and month; not what projects paid",
                ProtonEndpoint.Of<SalariesController>(nameof(SalariesController.List)), Company: true)
            {
                Tabs = new Dictionary<ProtonPageTab, ProtonEndpoint?>
                {
                    [ProtonPageTab.Monthly] = null,
                    [ProtonPageTab.Annual] = null,
                    [ProtonPageTab.Advances] = ProtonEndpoint.Of<SalaryAdvancesController>(nameof(SalaryAdvancesController.List)),
                },
            },
            [ProtonPage.ProjectPay] = new("project pay", "what each project paid for people's hours (you never read it); not salaries",
                ProtonEndpoint.Of<ProjectPayController>(nameof(ProjectPayController.Get)), Company: true),
            [ProtonPage.ProtonBudget] = new("Proton's budget", "what you cost and your monthly budget",
                ProtonEndpoint.Of<ProtonController>(nameof(ProtonController.Budget)), Company: true),
            [ProtonPage.HiggsfieldBudget] = new("Higgsfield's spending", "what AI media for social posts costs, and its monthly cap",
                ProtonEndpoint.Of<SocialGenerationsController>(nameof(SocialGenerationsController.Budget)), Company: true),
            // the app's company settings route needs the company overview's permission
            [ProtonPage.CompanySettings] = new("company settings", "the company area's settings page (\"company settings\"); one section the user names is open_surface settings_section",
                ProtonEndpoint.Of<CompanyOverviewController>(nameof(CompanyOverviewController.Get)), Company: true),
            [ProtonPage.TimeOff] = new("time off", "time off requests to decide, current and past; not the user's own",
                ProtonEndpoint.Of<TimeOffController>(nameof(TimeOffController.List)), Company: true),
            [ProtonPage.CompanyReports] = new("the company's reports", "the company's monthly or annual report PDFs; year and month; not one project's",
                ProtonEndpoint.Of<CompanyReportsController>(nameof(CompanyReportsController.Monthly)), Company: true)
            {
                Tabs = new Dictionary<ProtonPageTab, ProtonEndpoint?> { [ProtonPageTab.Monthly] = null, [ProtonPageTab.Annual] = null },
            },
            [ProtonPage.CompanyCalendar] = new("the company calendar", "a year of Design hours, holidays and time off; year, month or day; not calendar",
                ProtonEndpoint.Of<CompanyCalendarController>(nameof(CompanyCalendarController.Year)), Company: true),
            [ProtonPage.MyAdvances] = new("your salary advances", "the user's own salary advances, not the company's (you never read them)", null)
            {
                Everywhere = true,
            },
        },
        new Dictionary<ProtonSurface, ProtonSurfaceSpec>
        {
            [ProtonSurface.NewClient] = new("the new client form", "the new client form",
                ProtonEndpoint.OfWrite<ClientsController>(nameof(ClientsController.Create))),
            [ProtonSurface.EditClient] = new("the client's details form", "a client's details form, to edit them",
                ProtonEndpoint.OfWrite<ClientsController>(nameof(ClientsController.Update)), ProtonRefType.Client),
            [ProtonSurface.InvitePerson] = new("the invite form", "invite someone to the app",
                ProtonEndpoint.OfWrite<InvitationsController>(nameof(InvitationsController.Create)), EmailsSomeone: true),
            [ProtonSurface.AddCompanyExpense] = new("the add company expense form", "add a recurring company expense, not a project's",
                ProtonEndpoint.OfWrite<OverheadController>(nameof(OverheadController.Create)), Company: true),
            [ProtonSurface.CompanyOverviewTab] = new("the company overview", "a company overview tab (tab): people, teams, meetings, forecast, pipeline",
                ProtonEndpoint.Of<CompanyOverviewController>(nameof(CompanyOverviewController.Get)), Company: true),
            // staff read the holidays on their own Calendar page; the company calendar is where they are set
            [ProtonSurface.Holidays] = new("the company calendar", "the company calendar, where holidays are set; not a person's time off",
                ProtonEndpoint.Of<CompanyCalendarController>(nameof(CompanyCalendarController.Year)), Company: true),
            // the customer payment window saves through the payment endpoint (financial:write), not the billing one
            [ProtonSurface.ProjectPaymentTerms] = new("the project's payment", "the app's Customer payment window: what the client pays on a Design client project; not payment_history",
                ProtonEndpoint.OfWrite<ProjectsController>(nameof(ProjectsController.UpdatePayment)), ProtonRefType.Project, Constants.DomainCodes.Design),
            [ProtonSurface.NewInvoice] = new("a new invoice", "a new invoice on a project",
                ProtonEndpoint.OfWrite<InvoicesController>(nameof(InvoicesController.Create)), ProtonRefType.Project),
            [ProtonSurface.RecordPayment] = new("the record payment form", "record a client payment, optionally for one invoice (item_id)",
                ProtonEndpoint.OfWrite<PaymentsController>(nameof(PaymentsController.Record)), ProtonRefType.Project) { AlsoReads = [BillingRead] },
            [ProtonSurface.PaymentHistory] = new("the payment's history", "the history of every change to what a client pays on a project; not the Customer payment window",
                ProtonEndpoint.Of<ProjectsController>(nameof(ProjectsController.PaymentChanges)), ProtonRefType.Project),
            [ProtonSurface.BlockedChange] = new("the blocked change", "a change the profit floor held, waiting for a decision (item_id)",
                ProtonEndpoint.Of<BlockedChangesController>(nameof(BlockedChangesController.Get)), ProtonRefType.Project),
            // a project's invoices and payments: sending an invoice, a plan of them or a receipt emails the client
            [ProtonSurface.ViewInvoice] = new("the invoice", "one invoice with its PDF and print, not the draft editor (item_id)",
                ProtonEndpoint.Of<InvoicesController>(nameof(InvoicesController.Get)), ProtonRefType.Project),
            [ProtonSurface.SendInvoice] = new("the send invoice window", "email an invoice to the client (item_id)",
                ProtonEndpoint.OfWrite<InvoicesController>(nameof(InvoicesController.Email)), ProtonRefType.Project, EmailsSomeone: true) { AlsoReads = [BillingRead] },
            [ProtonSurface.AutoInvoice] = new("Auto invoice", "a plan of invoices issued and emailed on their days",
                ProtonEndpoint.OfWrite<InvoicesController>(nameof(InvoicesController.CreatePlan)), ProtonRefType.Project, EmailsSomeone: true) { AlsoReads = [BillingRead] },
            [ProtonSurface.ViewReceipt] = new("the payment's receipt", "one payment's receipt PDF, to download or email (item_id)",
                ProtonEndpoint.Of<PaymentsController>(nameof(PaymentsController.Receipt)), ProtonRefType.Project, EmailsSomeone: true) { AlsoReads = [BillingRead] },
            [ProtonSurface.EditInvoice] = new("the draft invoice", "edit a draft invoice not issued yet (item_id); not view_invoice",
                ProtonEndpoint.OfWrite<InvoicesController>(nameof(InvoicesController.Update)), ProtonRefType.Project) { AlsoReads = [BillingRead] },
            // people and pay in the company area: the windows open, Proton never reads the pay in them
            [ProtonSurface.AddSupportStaff] = new("the add support staff form", "add a cleaner or driver: support staff with a fixed salary and no account",
                ProtonEndpoint.OfWrite<EmployeesController>(nameof(EmployeesController.AddSupportStaff)), Company: true),
            [ProtonSurface.RecordStaffTimeOff] = new("the staff time off form", "record days off for a support staff member (id: the person)",
                ProtonEndpoint.OfWrite<TimeOffController>(nameof(TimeOffController.RecordForStaff)), ProtonRefType.Person, Company: true),
            [ProtonSurface.GiveSalaryAdvance] = new("the give advance form", "record a salary advance handed to a person (id: the person)",
                ProtonEndpoint.OfWrite<SalaryAdvancesController>(nameof(SalaryAdvancesController.Record)), ProtonRefType.Person, Company: true),
            [ProtonSurface.AddCompanyOneOffExpense] = new("the add one-off expense form", "add a company cost paid once, not a recurring one",
                ProtonEndpoint.OfWrite<OverheadController>(nameof(OverheadController.CreateOneOff)), Company: true),
        },
        new Dictionary<ProtonRefType, ProtonRecordKind>
        {
            [ProtonRefType.Client] = new("client", "a client's page", ProtonRecords.ClientGet,
                ProtonEndpoint.Of<ClientsController>(nameof(ClientsController.List))),
            [ProtonRefType.Person] = new("person", "a person's page: an employee, an admin or support staff", ProtonRecords.PersonGet,
                ProtonEndpoint.Of<EmployeesController>(nameof(EmployeesController.List))),
            [ProtonRefType.Invoice] = new("invoice", "one invoice with its PDF, not the draft editor",
                ProtonEndpoint.Of<InvoicesController>(nameof(InvoicesController.Get)), IdsFrom: "list_invoices") { Surface = ProtonSurface.ViewInvoice },
            [ProtonRefType.Payment] = new("payment", "one payment received, with its receipt",
                ProtonEndpoint.Of<PaymentsController>(nameof(PaymentsController.Get)), IdsFrom: "list_payments") { Surface = ProtonSurface.ViewReceipt },
            [ProtonRefType.BlockedChange] = new("blocked change", "a change the profit floor held, waiting for a decision",
                ProtonEndpoint.Of<BlockedChangesController>(nameof(BlockedChangesController.Get)), IdsFrom: "get_my_notifications")
            {
                Surface = ProtonSurface.BlockedChange,
            },
            [ProtonRefType.CompanyExpense] = new("company expense", "one recurring company cost (rent, a subscription)",
                ProtonEndpoint.Of<OverheadController>(nameof(OverheadController.Get)), IdsFrom: "list_overhead"),
            [ProtonRefType.CompanyOneOffExpense] = new("one-off expense", "one company cost paid once",
                ProtonEndpoint.Of<OverheadController>(nameof(OverheadController.OneOffs)), IdsFrom: "list_overhead"),
            [ProtonRefType.TimeOffRequest] = new("time off request", "one person's time off request with its days and reason",
                ProtonEndpoint.Of<TimeOffController>(nameof(TimeOffController.List)), IdsFrom: "list_time_off"),
            // a holiday is set on the company calendar, for those who reach it
            [ProtonRefType.Holiday] = new("holiday", "one company holiday, set on the company calendar",
                ProtonEndpoint.Of<CompanyCalendarController>(nameof(CompanyCalendarController.Year)), IdsFrom: "get_company_calendar"),
            [ProtonRefType.Schedule] = new("schedule", "one person's working days and hours (id: the person, not a schedule row)",
                ProtonEndpoint.Of<SchedulesController>(nameof(SchedulesController.List)), IdsFrom: "find (type person)"),
        });
}

/// <summary>
/// Reads the company area's records through the services their pages read, for this user. An invoice, a payment and a
/// blocked change open as the window their project already has; the rest open as one record. Names never hold an amount
/// or anyone's pay. None has a name to search: find leads to them through their list tools (see <c>IdsFrom</c>).
/// </summary>
public sealed class CompanyRecordReader(
    IInvoiceService invoices,
    IPaymentService payments,
    IBlockedChangeService blockedChanges,
    IOverheadService overhead,
    ITimeOffService timeOff,
    IHolidayService holidays,
    IScheduleService schedules) : IProtonRecordReader
{
    /// <summary>How many months back a one-off expense is looked for: the page's own stepper goes back 36.</summary>
    private const int OneOffMonthsBack = 36;

    /// <summary>How far back time off is looked through for one request: 20 pages of 100, as its decision cards do.</summary>
    private const int TimeOffPages = 20;

    private const int TimeOffPageSize = 100;

    private static readonly IReadOnlySet<ProtonRefType> Kinds = new HashSet<ProtonRefType>
    {
        ProtonRefType.Invoice, ProtonRefType.Payment, ProtonRefType.BlockedChange, ProtonRefType.CompanyExpense,
        ProtonRefType.CompanyOneOffExpense, ProtonRefType.TimeOffRequest, ProtonRefType.Holiday, ProtonRefType.Schedule,
    };

    public bool Reads(ProtonRefType type) => Kinds.Contains(type);

    public async Task<ProtonOpenable> ReadAsync(ProtonRefType type, long id, ProtonToolContext context, CancellationToken cancellationToken)
    {
        switch (type)
        {
            case ProtonRefType.Invoice:
                var invoice = await invoices.GetAsync(id, cancellationToken);
                return InWindow(type, id, invoice.Project.Id, invoice.Domain, ProtonSurface.ViewInvoice,
                    invoice.Number is { } number ? $"invoice {number} of {invoice.Project.Title}" : $"a draft invoice of {invoice.Project.Title}");
            case ProtonRefType.Payment:
                var payment = await payments.GetAsync(id, cancellationToken);
                return InWindow(type, id, payment.Project.Id, payment.Domain, ProtonSurface.ViewReceipt,
                    payment.InvoiceNumber is { } paid ? $"the payment on invoice {paid} of {payment.Project.Title}" : $"a payment on {payment.Project.Title}");
            case ProtonRefType.BlockedChange:
                var change = await blockedChanges.GetAsync(id, cancellationToken);
                // a held pay change is named without its person or any figure: the window shows what the user may see
                return InWindow(type, id, change.ProjectId, change.Domain, ProtonSurface.BlockedChange,
                    change.Kind == BlockedChangeKind.PayChange ? "a held pay change" : $"a blocked change on {change.ProjectTitle}");
            case ProtonRefType.CompanyExpense:
                var line = (await overhead.GetAsync(cancellationToken)).Lines.FirstOrDefault(l => l.Id == id)
                    ?? throw new NotFoundException("Not found.");
                return Opened(type, id, line.Name);
            case ProtonRefType.CompanyOneOffExpense:
                return Opened(type, id, (await OneOffAsync(id, context, cancellationToken)).Name);
            case ProtonRefType.TimeOffRequest:
                var request = await TimeOffAsync(id, cancellationToken) ?? throw new NotFoundException("Not found.");
                return Opened(type, id, $"{request.Person?.Name ?? "someone"}'s time off, {Days(request.FirstDay, request.LastDay)}");
            case ProtonRefType.Holiday:
                return Opened(type, id, (await HolidayAsync(id, context, cancellationToken)).Name);
            case ProtonRefType.Schedule:
                // the id is the person's: their schedule is one row of the schedules list, as the page shows it
                var person = (await schedules.ListAsync(new ScheduleListQuery(), cancellationToken)).People.FirstOrDefault(p => p.UserId == id)
                    ?? throw new NotFoundException("Not found.");
                return Opened(type, id, $"{person.Name}'s schedule");
            default:
                throw new ArgumentOutOfRangeException(nameof(type), type, "Not a company record.");
        }
    }

    public Task<IReadOnlyList<FoundRecord>> SearchAsync(
        ProtonRefType type, string text, int max, ProtonToolContext context, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<FoundRecord>>([]);

    /// <summary>A record of the company area itself: no business, no project.</summary>
    private static ProtonOpenable Opened(ProtonRefType type, long id, string name)
    {
        var record = new ProtonRef(type, id, name);
        return new ProtonOpenable(record, ProtonUiCommand.Open(record));
    }

    /// <summary>A record its project's page already has a window for: it opens as that window, on its project.</summary>
    private static ProtonOpenable InWindow(ProtonRefType type, long id, long projectId, string domain, ProtonSurface surface, string name) =>
        new(new ProtonRef(type, id, name, domain, projectId),
            new ProtonUiCommand(ProtonUiCommandType.OpenSurface, name, projectId, domain, Surface: surface, ItemId: id));

    /// <summary>One-off expenses have no GET by id: it is looked for in the months the expenses page steps through.</summary>
    private async Task<OneOffExpenseResponse> OneOffAsync(long id, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var month = new DateOnly(context.Today.Year, context.Today.Month, 1);
        for (var back = 0; back <= OneOffMonthsBack; back++)
        {
            var list = await overhead.OneOffsAsync(month.AddMonths(-back).ToString("yyyy-MM", CultureInfo.InvariantCulture), cancellationToken);
            if (list.Items.FirstOrDefault(i => i.Id == id) is { } found)
            {
                return found;
            }
        }

        throw new NotFoundException("Not found.");
    }

    /// <summary>Time off has no GET by id: it is looked for in the three lists of the time off page.</summary>
    private async Task<TimeOffResponse?> TimeOffAsync(long id, CancellationToken cancellationToken)
    {
        foreach (var view in new[] { TimeOffView.Pending, TimeOffView.Current, TimeOffView.Past })
        {
            for (var page = 1; page <= TimeOffPages; page++)
            {
                var list = await timeOff.ListAsync(new TimeOffListQuery { View = view, Page = page, PageSize = TimeOffPageSize }, cancellationToken);
                if (list.Items.FirstOrDefault(r => r.Id == id) is { } found)
                {
                    return found;
                }

                if (page * TimeOffPageSize >= list.TotalCount)
                {
                    break;
                }
            }
        }

        return null;
    }

    /// <summary>Holidays have no GET by id: it is looked for in the years the calendar shows, from the first holiday's year.</summary>
    private async Task<HolidayResponse> HolidayAsync(long id, ProtonToolContext context, CancellationToken cancellationToken)
    {
        for (var year = HolidayRules.FirstDay.Year; year <= context.Today.Year + 1; year++)
        {
            if ((await holidays.ListAsync(year, cancellationToken)).FirstOrDefault(h => h.Id == id) is { } found)
            {
                return found;
            }
        }

        throw new NotFoundException("Not found.");
    }

    private static string Days(DateOnly first, DateOnly last) => first == last ? Day(first) : $"{Day(first)} to {Day(last)}";

    private static string Day(DateOnly day) => day.ToString("d MMM yyyy", CultureInfo.InvariantCulture);
}

/// <summary>
/// The item the company area's windows open on, checked as their pages check it. A draft invoice is edited from its
/// project's page, so the invoice must be that project's, and still a draft.
/// </summary>
public sealed class CompanySurfaceRules(IInvoiceService invoices) : IProtonSurfaceRules
{
    public bool Checks(ProtonSurface surface) => surface == ProtonSurface.EditInvoice;

    public async Task<long?> ItemAsync(OpenSurfaceInput input, ProtonRef? record, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var id = input.ItemId ?? throw new ProtonToolInputException("Which invoice? Give its id from list_invoices.");
        var invoice = await invoices.GetAsync(id, cancellationToken);
        if (invoice.Project.Id != record?.Id)
        {
            throw new NotFoundException("Not found.");
        }

        return invoice.Status == InvoiceStatus.Draft
            ? id
            : throw new ProtonToolInputException("Only a draft invoice, not issued yet, can be edited: this one is already issued.");
    }
}
