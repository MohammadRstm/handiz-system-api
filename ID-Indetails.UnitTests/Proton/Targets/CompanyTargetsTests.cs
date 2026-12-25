using System.Security.Claims;
using ID_Indetails.api.Business.Auth;
using ID_Indetails.api.Business.Billing;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Controllers;
using ID_Indetails.api.DTO.Request.Company;
using ID_Indetails.api.DTO.Request.TimeOff;
using ID_Indetails.api.DTO.Response.Billing;
using ID_Indetails.api.DTO.Response.Common;
using ID_Indetails.api.DTO.Response.Company;
using ID_Indetails.api.DTO.Response.Projects;
using ID_Indetails.api.DTO.Response.TimeOff;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Exceptions.Base;
using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Proton.Ui;
using ID_Indetails.api.Proton.Ui.Targets;
using ID_Indetails.api.Services.Billing.Abstraction;
using ID_Indetails.api.Services.Company.Abstraction;
using ID_Indetails.api.Services.Projects.Abstraction;
using ID_Indetails.api.Services.TimeOff.Abstraction;
using Microsoft.AspNetCore.Authorization;
using Moq;
using Shouldly;

namespace ID_Indetails.UnitTests.Proton.Targets;

/// <summary>
/// The company area's targets (16 December 2026): its reader names and opens its eight record kinds through their own
/// services, an invoice, a payment and a blocked change as the window their project already has, and its window rules
/// check that a draft invoice is the project's own. No name holds an amount or anyone's pay.
/// </summary>
public class CompanyTargetsTests
{
    private static readonly DateOnly Today = new(2026, 12, 16);

    private readonly Mock<IInvoiceService> _invoices = new();
    private readonly Mock<IPaymentService> _payments = new();
    private readonly Mock<IBlockedChangeService> _blocked = new();
    private readonly Mock<IOverheadService> _overhead = new();
    private readonly Mock<ITimeOffService> _timeOff = new();
    private readonly Mock<IHolidayService> _holidays = new();
    private readonly Mock<IScheduleService> _schedules = new();

    private CompanyRecordReader Reader => new(_invoices.Object, _payments.Object, _blocked.Object, _overhead.Object, _timeOff.Object, _holidays.Object, _schedules.Object);

    private static ProtonToolContext Context(bool allowed = true)
    {
        var authorization = new Mock<IAuthorizationService>();
        authorization.Setup(a => a.AuthorizeAsync(It.IsAny<ClaimsPrincipal>(), It.IsAny<object?>(), It.IsAny<string>()))
            .ReturnsAsync(allowed ? AuthorizationResult.Success() : AuthorizationResult.Failed());
        return new ProtonToolContext(
            new ClaimsPrincipal(), new UserAccess(1, RoleCodes.SuperAdmin, null, [], false, DomainCodes.All),
            authorization.Object, Mock.Of<IServiceProvider>(), Today, DayOfWeek.Monday);
    }

    private static InvoiceResponse Invoice(long id, long projectId, string? number, InvoiceStatus status = InvoiceStatus.Sent) => new()
    {
        Id = id,
        Domain = DomainCodes.Design,
        Project = new InvoiceProjectResponse(projectId, "Villa Byblos", "VB"),
        Client = new InvoiceClientResponse(5, "Acme"),
        Number = number,
        Status = status,
        Total = 12345m,
    };

    private static readonly ProtonRefType[] Kinds =
    [
        ProtonRefType.Invoice, ProtonRefType.Payment, ProtonRefType.BlockedChange, ProtonRefType.CompanyExpense,
        ProtonRefType.CompanyOneOffExpense, ProtonRefType.TimeOffRequest, ProtonRefType.Holiday, ProtonRefType.Schedule,
    ];

    [Fact]
    public void The_reader_reads_exactly_the_eight_company_kinds_and_none_that_another_reads()
    {
        var reader = Reader;
        Enum.GetValues<ProtonRefType>().Where(reader.Reads).ShouldBe(Kinds, ignoreOrder: true);
        Kinds.ShouldAllBe(k => CompanyTargets.Area.Records.ContainsKey(k));
        // every record kind of the area is read by the reader or by the first kinds (a client, a person)
        CompanyTargets.Area.Records.Keys.ShouldAllBe(k => reader.Reads(k) || ProtonTargets.FirstKinds.Contains(k));
    }

    [Fact]
    public void The_window_rules_check_only_the_surface_with_an_item()
    {
        var rules = new CompanySurfaceRules(_invoices.Object);
        Enum.GetValues<ProtonSurface>().Where(rules.Checks).ShouldBe([ProtonSurface.EditInvoice]);
    }

    [Fact]
    public void The_kinds_that_have_a_window_open_through_it_and_the_rest_do_not()
    {
        CompanyTargets.Area.Records.Where(r => r.Value.Surface is not null).Select(r => (r.Key, r.Value.Surface)).ShouldBe(
        [
            (ProtonRefType.Invoice, ProtonSurface.ViewInvoice),
            (ProtonRefType.Payment, ProtonSurface.ViewReceipt),
            (ProtonRefType.BlockedChange, ProtonSurface.BlockedChange),
        ], ignoreOrder: true);
    }

    [Fact]
    public void The_settings_page_needs_what_its_route_needs_and_the_new_pages_take_their_switches()
    {
        var pages = CompanyTargets.Area.Pages;
        pages[ProtonPage.CompanySettings].Endpoint!.Policies.ShouldBe(
            ProtonEndpoint.Of<CompanyOverviewController>(nameof(CompanyOverviewController.Get)).Policies);
        pages[ProtonPage.Financials].Options.ShouldContain(ProtonOpenOption.Overdue);
        pages[ProtonPage.Financials].Tabs.ShouldContainKey(ProtonPageTab.Billing);
        pages[ProtonPage.Salaries].Tabs.Keys.ShouldBe([ProtonPageTab.Monthly, ProtonPageTab.Annual, ProtonPageTab.Advances], ignoreOrder: true);
    }

    [Fact]
    public async Task An_invoice_opens_as_its_projects_invoice_window_and_its_name_holds_no_amount()
    {
        _invoices.Setup(i => i.GetAsync(7, It.IsAny<CancellationToken>())).ReturnsAsync(Invoice(7, 40, "DS-2026-0012"));
        _invoices.Setup(i => i.GetAsync(8, It.IsAny<CancellationToken>())).ReturnsAsync(Invoice(8, 40, null, InvoiceStatus.Draft));

        var issued = await Reader.ReadAsync(ProtonRefType.Invoice, 7, Context(), default);
        issued.Command.ShouldBe(new ProtonUiCommand(
            ProtonUiCommandType.OpenSurface, "invoice DS-2026-0012 of Villa Byblos", 40, DomainCodes.Design, Surface: ProtonSurface.ViewInvoice, ItemId: 7));
        issued.Record.ShouldBe(new ProtonRef(ProtonRefType.Invoice, 7, "invoice DS-2026-0012 of Villa Byblos", DomainCodes.Design, 40));
        issued.Record.Name.ShouldNotContain("12345");

        (await Reader.ReadAsync(ProtonRefType.Invoice, 8, Context(), default)).Record.Name.ShouldBe("a draft invoice of Villa Byblos");
    }

    [Fact]
    public async Task A_payment_opens_as_its_receipt_window_and_a_missing_one_is_not_found()
    {
        _payments.Setup(p => p.GetAsync(3, It.IsAny<CancellationToken>())).ReturnsAsync(new PaymentResponse
        {
            Id = 3,
            Domain = DomainCodes.Execution,
            Project = new InvoiceProjectResponse(55, "Site Mila 2", "M2"),
            Client = new InvoiceClientResponse(5, "Acme"),
            InvoiceNumber = "EX-2026-0004",
            Amount = 9999m,
        });
        _payments.Setup(p => p.GetAsync(4, It.IsAny<CancellationToken>())).ThrowsAsync(new NotFoundException("Not found."));

        var opened = await Reader.ReadAsync(ProtonRefType.Payment, 3, Context(), default);
        opened.Command.Surface.ShouldBe(ProtonSurface.ViewReceipt);
        (opened.Command.Id, opened.Command.ItemId, opened.Command.Domain).ShouldBe((55, 3, DomainCodes.Execution));
        opened.Record.Name.ShouldBe("the payment on invoice EX-2026-0004 of Site Mila 2");
        opened.Record.Name.ShouldNotContain("9999");
        await Should.ThrowAsync<NotFoundException>(() => Reader.ReadAsync(ProtonRefType.Payment, 4, Context(), default));
    }

    [Fact]
    public async Task A_blocked_change_opens_as_its_window_and_a_held_pay_change_names_no_person_or_figure()
    {
        BlockedChangeResponse Change(long id, BlockedChangeKind kind) => new(
            id, 70, "Villa Byblos", DomainCodes.Design, kind, "Raise Sara's pay to 5,000", BlockedChangeStatus.Pending,
            new PersonRefResponse(2, "Rana"), DateTime.UtcNow, null, null, 1500m);
        _blocked.Setup(b => b.GetAsync(1, It.IsAny<CancellationToken>())).ReturnsAsync(Change(1, BlockedChangeKind.PayChange));
        _blocked.Setup(b => b.GetAsync(2, It.IsAny<CancellationToken>())).ReturnsAsync(Change(2, BlockedChangeKind.Expense));

        var pay = await Reader.ReadAsync(ProtonRefType.BlockedChange, 1, Context(), default);
        pay.Record.Name.ShouldBe("a held pay change");
        pay.Command.ShouldBe(new ProtonUiCommand(
            ProtonUiCommandType.OpenSurface, "a held pay change", 70, DomainCodes.Design, Surface: ProtonSurface.BlockedChange, ItemId: 1));
        (await Reader.ReadAsync(ProtonRefType.BlockedChange, 2, Context(), default)).Record.Name.ShouldBe("a blocked change on Villa Byblos");
    }

    private static OverheadLineResponse Line(long id, string name) =>
        new(id, name, new OverheadGroupSummaryResponse(1, "Premises"), "USD", 500m, 6000m, new DateOnly(2026, 1, 1), null, false, []);

    [Fact]
    public async Task A_recurring_expense_opens_as_one_record_and_a_missing_one_is_not_found()
    {
        _overhead.Setup(o => o.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new OverheadResponse([Line(9, "Office rent")], [], []));

        var opened = await Reader.ReadAsync(ProtonRefType.CompanyExpense, 9, Context(), default);
        opened.Command.ShouldBe(new ProtonUiCommand(ProtonUiCommandType.OpenRecord, "Office rent", 9, Kind: ProtonRefType.CompanyExpense));
        await Should.ThrowAsync<NotFoundException>(() => Reader.ReadAsync(ProtonRefType.CompanyExpense, 10, Context(), default));
    }

    [Fact]
    public async Task A_one_off_expense_is_looked_for_in_the_months_before_this_one()
    {
        OneOffExpenseListResponse Month(string month, params OneOffExpenseResponse[] items) => new(DateOnly.Parse(month + "-01"), false, items, []);
        _overhead.Setup(o => o.OneOffsAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync((string? m, CancellationToken _) => Month(m!));
        _overhead.Setup(o => o.OneOffsAsync("2026-10", It.IsAny<CancellationToken>())).ReturnsAsync(Month("2026-10",
            new OneOffExpenseResponse(21, "Refrigerator", new OverheadGroupSummaryResponse(1, "Premises"), "USD", 800m, new DateOnly(2026, 10, 3), DateTime.UtcNow, false)));

        var opened = await Reader.ReadAsync(ProtonRefType.CompanyOneOffExpense, 21, Context(), default);
        opened.Command.ShouldBe(new ProtonUiCommand(ProtonUiCommandType.OpenRecord, "Refrigerator", 21, Kind: ProtonRefType.CompanyOneOffExpense));
        await Should.ThrowAsync<NotFoundException>(() => Reader.ReadAsync(ProtonRefType.CompanyOneOffExpense, 22, Context(), default));
    }

    [Fact]
    public async Task Time_off_is_found_in_the_list_that_holds_it_and_named_by_person_and_days_only()
    {
        TimeOffResponse Request(long id) => new(
            id, new TimeOffPersonResponse(4, "Sara Haddad", null, "Architecture"), new DateOnly(2026, 12, 21), new DateOnly(2026, 12, 23), "Family", TimeOffStatus.Pending,
            null, 3, 0, DateTime.UtcNow, null, null, null, null, null, null, null);
        _timeOff.Setup(t => t.ListAsync(It.IsAny<TimeOffListQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PagedResponse<TimeOffResponse>([], 1, 100, 0));
        _timeOff.Setup(t => t.ListAsync(It.Is<TimeOffListQuery>(q => q.View == TimeOffView.Current), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PagedResponse<TimeOffResponse>([Request(30)], 1, 100, 1));

        var opened = await Reader.ReadAsync(ProtonRefType.TimeOffRequest, 30, Context(), default);
        opened.Command.ShouldBe(new ProtonUiCommand(
            ProtonUiCommandType.OpenRecord, "Sara Haddad's time off, 21 Dec 2026 to 23 Dec 2026", 30, Kind: ProtonRefType.TimeOffRequest));
        await Should.ThrowAsync<NotFoundException>(() => Reader.ReadAsync(ProtonRefType.TimeOffRequest, 31, Context(), default));
    }

    [Fact]
    public async Task A_holiday_is_found_in_the_year_that_holds_it()
    {
        _holidays.Setup(h => h.ListAsync(It.IsAny<int?>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        _holidays.Setup(h => h.ListAsync(2027, It.IsAny<CancellationToken>())).ReturnsAsync(
            [new HolidayResponse(6, "Independence Day", [new DateOnly(2027, 11, 22)], [])]);

        var opened = await Reader.ReadAsync(ProtonRefType.Holiday, 6, Context(), default);
        opened.Command.ShouldBe(new ProtonUiCommand(ProtonUiCommandType.OpenRecord, "Independence Day", 6, Kind: ProtonRefType.Holiday));
        await Should.ThrowAsync<NotFoundException>(() => Reader.ReadAsync(ProtonRefType.Holiday, 7, Context(), default));
    }

    [Fact]
    public async Task A_schedule_is_the_persons_row_of_the_schedules_list()
    {
        var person = new PersonScheduleResponse(12, "Rami Nasr", null, RoleCodes.Employee, DomainCodes.Design, null, false, null, [], 2400, null, null, null);
        _schedules.Setup(s => s.ListAsync(It.IsAny<ScheduleListQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SchedulesResponse(null!, [person]));

        var opened = await Reader.ReadAsync(ProtonRefType.Schedule, 12, Context(), default);
        opened.Command.ShouldBe(new ProtonUiCommand(ProtonUiCommandType.OpenRecord, "Rami Nasr's schedule", 12, Kind: ProtonRefType.Schedule));
        await Should.ThrowAsync<NotFoundException>(() => Reader.ReadAsync(ProtonRefType.Schedule, 13, Context(), default));
    }

    [Fact]
    public async Task No_company_kind_is_found_by_name()
    {
        foreach (var kind in Kinds)
        {
            (await Reader.SearchAsync(kind, "villa", 5, Context(), default)).ShouldBeEmpty();
        }
    }

    private static OpenSurfaceInput Edit(long? item) => new() { Surface = ProtonSurface.EditInvoice, ItemId = item };

    private static ProtonRef Project(long id) => new(ProtonRefType.Project, id, "Villa Byblos", DomainCodes.Design);

    [Fact]
    public async Task A_draft_invoice_of_the_project_opens_in_the_editor()
    {
        _invoices.Setup(i => i.GetAsync(8, It.IsAny<CancellationToken>())).ReturnsAsync(Invoice(8, 40, null, InvoiceStatus.Draft));
        var rules = new CompanySurfaceRules(_invoices.Object);

        (await rules.ItemAsync(Edit(8), Project(40), Context(), default)).ShouldBe(8);
    }

    [Fact]
    public async Task Another_projects_invoice_is_not_found_and_an_issued_or_missing_one_is_refused_in_plain_words()
    {
        _invoices.Setup(i => i.GetAsync(8, It.IsAny<CancellationToken>())).ReturnsAsync(Invoice(8, 40, null, InvoiceStatus.Draft));
        _invoices.Setup(i => i.GetAsync(9, It.IsAny<CancellationToken>())).ReturnsAsync(Invoice(9, 40, "DS-2026-0001"));
        var rules = new CompanySurfaceRules(_invoices.Object);

        await Should.ThrowAsync<NotFoundException>(() => rules.ItemAsync(Edit(8), Project(41), Context(), default));
        (await Should.ThrowAsync<ProtonToolInputException>(() => rules.ItemAsync(Edit(9), Project(40), Context(), default))).Message.ShouldContain("draft");
        await Should.ThrowAsync<ProtonToolInputException>(() => rules.ItemAsync(Edit(null), Project(40), Context(), default));
    }

    [Fact]
    public async Task A_user_who_does_not_see_the_money_is_refused_the_editor()
    {
        // asked before the window's own rules, so the invoice isn't even read
        var writesOnly = ProtonTestPeople.Of(RoleCodes.Admin, DomainCodes.Design, give: [PermissionCodes.InvoiceCreate]);
        (await ProtonPlaces.SurfaceAsync(ProtonSurface.EditInvoice, DomainCodes.Design, ProtonTestPeople.Context(writesOnly)))
            .ShouldNotBeNull().Refusal().ShouldBeOfType<ForbiddenException>();
        var both = ProtonTestPeople.Of(RoleCodes.Admin, DomainCodes.Design, give: [PermissionCodes.InvoiceCreate, PermissionCodes.FinancialView]);
        (await ProtonPlaces.SurfaceAsync(ProtonSurface.EditInvoice, DomainCodes.Design, ProtonTestPeople.Context(both))).ShouldBeNull();
    }
}
