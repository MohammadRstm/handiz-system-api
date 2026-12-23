using System.Text.Json.Nodes;
using ID_Indetails.api.Constants;
using ID_Indetails.api.DTO.Response.Auth;
using ID_Indetails.api.DTO.Response.Billing;
using ID_Indetails.api.DTO.Response.Company;
using ID_Indetails.api.DTO.Response.Projects;
using ID_Indetails.api.DTO.Response.Proton;
using ID_Indetails.api.DTO.Response.TimeOff;
using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Proton.Ui;
using Shouldly;

namespace ID_Indetails.IntegrationTests.Api;

/// <summary>
/// Proton opens the company area's records, windows and pages for those who may see them (16 December 2026), with a
/// scripted model: each record is read through its own page's endpoint first, an invoice, a payment and a blocked
/// change open as the window their project already has, and a Design admin, who has none of the company's or the
/// money's permissions, is refused them all. Every test follows its own rows, since the classes share one database.
/// </summary>
public class ProtonOpensCompanyTests(ProtonApiFactory api) : IClassFixture<ProtonApiFactory>
{
    private readonly AuthTestSteps _steps = new(api);
    private HttpClient Client => _steps.Client;
    private ProjectTestSteps Projects => new(_steps);

    private static DateOnly Today => WorkEntryTestSteps.CompanyDay(DateTime.UtcNow);

    private static string Day(DateOnly day) => day.ToString("yyyy-MM-dd");

    private static string Unique(string text) => $"{text} {Guid.NewGuid().ToString("N")[..6]}";

    private async Task<T> OkAsync<T>(Task<HttpResponseMessage> call)
    {
        var response = await call;
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync());
        return await response.ReadAsync<T>();
    }

    private async Task<(AuthResponse SuperAdmin, AuthResponse DesignAdmin)> PeopleAsync()
    {
        api.Anthropic.Reset();
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var (_, _, designAdmin) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Admin, DomainCodes.Design);
        return (superAdmin, designAdmin);
    }

    /// <summary>One tool call on its own typed question: what the app is told to open, if anything, and the tool's result.</summary>
    private async Task<(ProtonUiCommand? Opened, JsonNode Result)> CallAsync(AuthResponse who, string tool, object input)
    {
        api.Anthropic.Reset();
        api.Anthropic.Reply(FakeAnthropic.ToolUse(tool, input), FakeAnthropic.Text("Done."));
        var response = await Client.PostJsonAsync("/api/proton/messages", new { text = "Open it" }, who.AccessToken);
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync());
        var reply = await response.ReadAsync<ProtonReplyResponse>();
        return (reply.UiCommands.SingleOrDefault(), JsonNode.Parse(api.Anthropic.ToolResults(1).Single()["content"]!.GetValue<string>())!);
    }

    private static string Status(JsonNode result) => result["status"]!.GetValue<string>();

    private async Task<ProjectResponse> ClientProjectAsync(AuthResponse superAdmin)
    {
        var client = await Projects.CreateClientAsync(superAdmin.AccessToken, DomainCodes.Design);
        var created = await Client.PostJsonAsync("/api/projects", new
        {
            title = Unique("Villa"),
            domainCode = DomainCodes.Design,
            clientId = client.Id,
            revenue = 10000m,
            departmentIds = new[] { await _steps.DesignDepartmentAsync() },
        }, superAdmin.AccessToken);
        ((int)created.StatusCode).ShouldBe(201, await created.Content.ReadAsStringAsync());
        return await created.ReadAsync<ProjectResponse>();
    }

    private async Task<InvoiceResponse> InvoiceAsync(AuthResponse superAdmin, long projectId, bool issue)
    {
        var draft = await OkAsync<InvoiceResponse>(Client.PostJsonAsync($"/api/projects/{projectId}/invoices",
            new { lines = new[] { new { description = "Design stage 1", amount = 2500m } } }, superAdmin.AccessToken));
        return issue
            ? await OkAsync<InvoiceResponse>(Client.PostJsonAsync($"/api/invoices/{draft.Id}/issue", new { }, superAdmin.AccessToken))
            : draft;
    }

    [Fact]
    public async Task An_invoice_and_a_payment_open_as_their_projects_windows_for_those_who_see_the_money()
    {
        var (superAdmin, designAdmin) = await PeopleAsync();
        await Projects.SetUpBillingAsync(superAdmin.AccessToken, DomainCodes.Design);
        var project = await ClientProjectAsync(superAdmin);
        var invoice = await InvoiceAsync(superAdmin, project.Id, issue: true);
        var payment = await OkAsync<PaymentResponse>(Client.PostJsonAsync($"/api/projects/{project.Id}/payments",
            new { amount = 500m, currency = "USD" }, superAdmin.AccessToken));

        var (opened, result) = await CallAsync(superAdmin, "open_record", new { type = "invoice", id = invoice.Id });
        Status(result).ShouldBe("ok", result.ToJsonString());
        opened.ShouldBe(new ProtonUiCommand(
            ProtonUiCommandType.OpenSurface, $"invoice {invoice.Number} of {project.Title}", project.Id, DomainCodes.Design,
            Surface: ProtonSurface.ViewInvoice, ItemId: invoice.Id));

        var (receipt, _) = await CallAsync(superAdmin, "open_record", new { type = "payment", id = payment.Id });
        (receipt!.Type, receipt.Surface, receipt.Id, receipt.ItemId).ShouldBe((ProtonUiCommandType.OpenSurface, ProtonSurface.ViewReceipt, project.Id, payment.Id));

        var (none, refused) = await CallAsync(designAdmin, "open_record", new { type = "invoice", id = invoice.Id });
        none.ShouldBeNull();
        Status(refused).ShouldNotBe("ok");
        (await CallAsync(designAdmin, "open_record", new { type = "payment", id = payment.Id })).Opened.ShouldBeNull();

        // a record that doesn't exist, or a blocked change nobody made, opens nothing
        (await CallAsync(superAdmin, "open_record", new { type = "invoice", id = long.MaxValue })).Opened.ShouldBeNull();
        (await CallAsync(superAdmin, "open_record", new { type = "payment", id = long.MaxValue })).Opened.ShouldBeNull();
        (await CallAsync(superAdmin, "open_record", new { type = "blocked_change", id = long.MaxValue })).Opened.ShouldBeNull();
    }

    [Fact]
    public async Task A_draft_invoice_opens_in_its_editor_only_on_its_own_project()
    {
        var (superAdmin, designAdmin) = await PeopleAsync();
        await Projects.SetUpBillingAsync(superAdmin.AccessToken, DomainCodes.Design);
        var project = await ClientProjectAsync(superAdmin);
        var other = await ClientProjectAsync(superAdmin);
        var draft = await InvoiceAsync(superAdmin, project.Id, issue: false);
        var issued = await InvoiceAsync(superAdmin, project.Id, issue: true);

        var (opened, _) = await CallAsync(superAdmin, "open_surface", new { surface = "edit_invoice", id = project.Id, item_id = draft.Id });
        opened.ShouldBe(new ProtonUiCommand(
            ProtonUiCommandType.OpenSurface, $"the draft invoice for {project.Title}", project.Id, DomainCodes.Design,
            Surface: ProtonSurface.EditInvoice, ItemId: draft.Id));

        // another project's invoice reads as not found; an issued invoice has no editor; the editor needs an invoice
        (await CallAsync(superAdmin, "open_surface", new { surface = "edit_invoice", id = other.Id, item_id = draft.Id })).Opened.ShouldBeNull();
        var (_, notDraft) = await CallAsync(superAdmin, "open_surface", new { surface = "edit_invoice", id = project.Id, item_id = issued.Id });
        Status(notDraft).ShouldNotBe("ok");
        (await CallAsync(superAdmin, "open_surface", new { surface = "edit_invoice", id = project.Id })).Opened.ShouldBeNull();
        (await CallAsync(designAdmin, "open_surface", new { surface = "edit_invoice", id = project.Id, item_id = draft.Id })).Opened.ShouldBeNull();
    }

    [Fact]
    public async Task Company_expenses_open_as_records_for_those_who_manage_or_see_them()
    {
        var (superAdmin, designAdmin) = await PeopleAsync();
        var rent = await OkAsync<OverheadLineResponse>(Client.PostJsonAsync("/api/company/overhead",
            new { name = Unique("Office rent"), groupId = 1, currency = "USD", amount = 700m }, superAdmin.AccessToken));
        var fridge = await OkAsync<OneOffExpenseResponse>(Client.PostJsonAsync("/api/company/overhead/one-offs",
            new { name = Unique("Refrigerator"), groupId = 1, currency = "USD", amount = 450m, spentOn = Day(Today) }, superAdmin.AccessToken));

        (await CallAsync(superAdmin, "open_record", new { type = "company_expense", id = rent.Id })).Opened.ShouldBe(
            new ProtonUiCommand(ProtonUiCommandType.OpenRecord, rent.Name, rent.Id, Kind: ProtonRefType.CompanyExpense));
        (await CallAsync(superAdmin, "open_record", new { type = "company_one_off_expense", id = fridge.Id })).Opened.ShouldBe(
            new ProtonUiCommand(ProtonUiCommandType.OpenRecord, fridge.Name, fridge.Id, Kind: ProtonRefType.CompanyOneOffExpense));

        (await CallAsync(designAdmin, "open_record", new { type = "company_expense", id = rent.Id })).Opened.ShouldBeNull();
        (await CallAsync(designAdmin, "open_record", new { type = "company_one_off_expense", id = fridge.Id })).Opened.ShouldBeNull();
        (await CallAsync(superAdmin, "open_record", new { type = "company_expense", id = long.MaxValue })).Opened.ShouldBeNull();
        (await CallAsync(superAdmin, "open_record", new { type = "company_one_off_expense", id = long.MaxValue })).Opened.ShouldBeNull();
    }

    [Fact]
    public async Task A_time_off_request_a_holiday_and_a_schedule_open_for_those_who_decide_set_or_manage_them()
    {
        var (superAdmin, designAdmin) = await PeopleAsync();
        var (_, _, employee) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Employee, DomainCodes.Design);
        var asked = await OkAsync<TimeOffResponse>(Client.PostJsonAsync("/api/me/time-off",
            new { firstDay = Day(Today.AddDays(30)), lastDay = Day(Today.AddDays(32)), reason = "Family wedding" }, employee.AccessToken));
        var holidayDay = new DateOnly(Today.Year + 1, Random.Shared.Next(1, 13), Random.Shared.Next(1, 29));
        var holiday = await OkAsync<HolidayResponse>(Client.PostJsonAsync("/api/holidays",
            new { name = Unique("Founders' day"), days = new[] { Day(holidayDay) } }, superAdmin.AccessToken));

        var (request, requestResult) = await CallAsync(superAdmin, "open_record", new { type = "time_off_request", id = asked.Id });
        Status(requestResult).ShouldBe("ok", requestResult.ToJsonString());
        (request!.Type, request.Kind, request.Id, request.Domain).ShouldBe((ProtonUiCommandType.OpenRecord, ProtonRefType.TimeOffRequest, asked.Id, null));
        request.Label.ShouldContain("time off");

        (await CallAsync(superAdmin, "open_record", new { type = "holiday", id = holiday.Id })).Opened.ShouldBe(
            new ProtonUiCommand(ProtonUiCommandType.OpenRecord, holiday.Name, holiday.Id, Kind: ProtonRefType.Holiday));
        (await CallAsync(superAdmin, "open_record", new { type = "schedule", id = employee.User.Id })).Opened!.Kind.ShouldBe(ProtonRefType.Schedule);

        foreach (var (type, id) in new[] { ("time_off_request", asked.Id), ("holiday", holiday.Id), ("schedule", employee.User.Id) })
        {
            (await CallAsync(designAdmin, "open_record", new { type, id })).Opened.ShouldBeNull();
            (await CallAsync(superAdmin, "open_record", new { type, id = long.MaxValue })).Opened.ShouldBeNull();
        }
    }

    [Fact]
    public async Task The_people_and_pay_windows_open_for_super_admins_and_not_for_a_design_admin()
    {
        var (superAdmin, designAdmin) = await PeopleAsync();
        var (_, _, employee) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Employee, DomainCodes.Design);

        (await CallAsync(superAdmin, "open_surface", new { surface = "add_support_staff" })).Opened.ShouldBe(
            new ProtonUiCommand(ProtonUiCommandType.OpenSurface, "the add support staff form", Surface: ProtonSurface.AddSupportStaff));
        (await CallAsync(superAdmin, "open_surface", new { surface = "add_company_one_off_expense" })).Opened!.Surface.ShouldBe(ProtonSurface.AddCompanyOneOffExpense);
        var (staffOff, _) = await CallAsync(superAdmin, "open_surface", new { surface = "record_staff_time_off", id = employee.User.Id });
        (staffOff!.Surface, staffOff.Id).ShouldBe((ProtonSurface.RecordStaffTimeOff, employee.User.Id));
        var (advance, _) = await CallAsync(superAdmin, "open_surface", new { surface = "give_salary_advance", id = employee.User.Id });
        (advance!.Surface, advance.Id).ShouldBe((ProtonSurface.GiveSalaryAdvance, employee.User.Id));

        foreach (var surface in new[] { "add_support_staff", "add_company_one_off_expense" })
        {
            (await CallAsync(designAdmin, "open_surface", new { surface })).Opened.ShouldBeNull();
        }

        (await CallAsync(designAdmin, "open_surface", new { surface = "give_salary_advance", id = employee.User.Id })).Opened.ShouldBeNull();
    }

    [Fact]
    public async Task The_billing_tab_opens_on_the_overdue_invoices_and_salaries_on_its_advances_and_settings_need_the_company()
    {
        var (superAdmin, designAdmin) = await PeopleAsync();

        (await CallAsync(superAdmin, "open_page", new { page = "financials", domain = "design", tab = "billing", option = "overdue" })).Opened.ShouldBe(
            new ProtonUiCommand(ProtonUiCommandType.OpenPage, "financials", Domain: DomainCodes.Design, Page: ProtonPage.Financials,
                Tab: ProtonPageTab.Billing, Option: ProtonOpenOption.Overdue));
        (await CallAsync(superAdmin, "open_page", new { page = "salaries", tab = "advances" })).Opened.ShouldBe(
            new ProtonUiCommand(ProtonUiCommandType.OpenPage, "salaries", Page: ProtonPage.Salaries, Tab: ProtonPageTab.Advances));
        (await CallAsync(superAdmin, "open_page", new { page = "company_settings" })).Opened!.Page.ShouldBe(ProtonPage.CompanySettings);

        // only the billing's overdue switch exists, and the company's settings are for those who see the company
        Status((await CallAsync(superAdmin, "open_page", new { page = "salaries", option = "overdue" })).Result).ShouldBe("invalid");
        (await CallAsync(designAdmin, "open_page", new { page = "company_settings" })).Opened.ShouldBeNull();
        (await CallAsync(designAdmin, "open_page", new { page = "salaries", tab = "advances" })).Opened.ShouldBeNull();
    }
}
