using System.Net;
using System.Text.Json.Nodes;
using ID_Indetails.api.Business.Billing;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Data;
using ID_Indetails.api.DTO.Response.Auth;
using ID_Indetails.api.DTO.Response.Billing;
using ID_Indetails.api.DTO.Response.Clients;
using ID_Indetails.api.DTO.Response.Common;
using ID_Indetails.api.DTO.Response.Company;
using ID_Indetails.api.DTO.Response.Expenses;
using ID_Indetails.api.DTO.Response.Labour;
using ID_Indetails.api.DTO.Response.Projects;
using ID_Indetails.api.DTO.Response.Proton;
using ID_Indetails.api.DTO.Response.SiteExpenses;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Proton.Actions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace ID_Indetails.IntegrationTests.Api;

/// <summary>Money, deletes and pay rules switched on, as an admin would one by one (decisions 4, 5 and 8).</summary>
public sealed class ProtonMoneyApiFactory : ProtonApiFactory
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Proton:Actions:Money", "true");
        builder.UseSetting("Proton:Actions:Deletes", "true");
        builder.UseSetting("Proton:Actions:PayRules", "true");
        builder.UseSetting("Proton:Actions:MaxConfirmedActionsPerHour", "200");
    }
}

/// <summary>
/// The money actions, with a scripted model: each is strong (two steps, and the amount or invoice number typed where
/// money is recorded or something can't be undone), goes through the existing service, and never carries bank details.
/// </summary>
public class ProtonMoneyActionsTests(ProtonMoneyApiFactory api) : IClassFixture<ProtonMoneyApiFactory>
{
    private readonly AuthTestSteps _steps = new(api);
    private HttpClient Client => _steps.Client;

    /// <param name="said">What the user typed: money amounts on a card must come from it.</param>
    private async Task<(ProtonReplyResponse Reply, JsonNode Result)> ProposeAsync(AuthResponse who, string tool, object input, string said = "Please make that change.")
    {
        api.Anthropic.Reset();
        api.Anthropic.Reply(FakeAnthropic.ToolUse(tool, input), FakeAnthropic.Text("Here is the change for you to confirm."));
        var response = await Client.PostJsonAsync("/api/proton/messages", new { text = said }, who.AccessToken);
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync());
        var result = JsonNode.Parse(api.Anthropic.ToolResults(1).Single()["content"]!.GetValue<string>())!;
        return (await response.ReadAsync<ProtonReplyResponse>(), result);
    }

    /// <summary>What a read tool gives the model: the ids a card needs come from here, not from the app.</summary>
    private async Task<JsonNode> ReadAsync(AuthResponse who, string tool, object input)
    {
        api.Anthropic.Reset();
        api.Anthropic.Reply(FakeAnthropic.ToolUse(tool, input), FakeAnthropic.Text("Here they are."));
        var response = await Client.PostJsonAsync("/api/proton/messages", new { text = "Show me them." }, who.AccessToken);
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync());
        return JsonNode.Parse(api.Anthropic.ToolResults(1).Single()["content"]!.GetValue<string>())!["data"]!;
    }

    private async Task<ProtonActionOutcomeResponse> ConfirmAsync(AuthResponse who, ProtonReplyResponse reply, string? typed = null)
    {
        var card = reply.PendingAction.ShouldNotBeNull();
        var response = await Client.PostJsonAsync($"/api/proton/actions/{card.Id}/confirm", new { reply.ConversationId, typed }, who.AccessToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return await response.ReadAsync<ProtonActionOutcomeResponse>();
    }

    private async Task<T> GetAsync<T>(AuthResponse who, string path) => await (await Client.GetAsync(path, who.AccessToken)).ReadAsync<T>();

    [Fact]
    public async Task An_invoice_goes_from_draft_to_paid_and_void_with_the_amounts_typed()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var project = await new ProjectTestSteps(_steps).CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Design);
        (await Client.PutJsonAsync("/api/billing-settings/design", new { invoicePrefix = "HL", defaultTermsDays = 30 }, superAdmin.AccessToken)).IsSuccessStatusCode.ShouldBeTrue();

        var (draft, _) = await ProposeAsync(superAdmin, "propose_create_invoice",
            new { project_id = project.Id, lines = new[] { new { description = "Concept design", amount = 1500m }, new { description = "Drawings", amount = 1000m } } },
            "Invoice 1500 for the concept design and 1000 for the drawings");
        draft.PendingAction!.Preview.Confirm.ShouldBe(ProtonConfirm.TwoStep);
        draft.PendingAction.Preview.Changes.Single(c => c.Label == "Total").After.ShouldBe("2,500");
        await ConfirmAsync(superAdmin, draft);
        var invoice = (await GetAsync<PagedResponse<InvoiceSummaryResponse>>(superAdmin, $"/api/invoices?projectId={project.Id}")).Items.ShouldHaveSingleItem();
        invoice.Status.ShouldBe(InvoiceStatus.Draft);

        var (issue, _) = await ProposeAsync(superAdmin, "propose_invoice_step", new { invoice_id = invoice.Id, step = "issue" });
        issue.PendingAction!.Preview.Phrase.ShouldBe("2500");
        await ConfirmAsync(superAdmin, issue, "2500");
        var issued = await GetAsync<InvoiceResponse>(superAdmin, $"/api/invoices/{invoice.Id}");
        issued.Number.ShouldNotBeNull();

        // the user named no amount: one the model took from the invoice never reaches a card
        var (_, guessed) = await ProposeAsync(superAdmin, "propose_record_payment",
            new { project_id = project.Id, amount = 2500m, invoice_id = invoice.Id }, "Record the client's payment on that invoice");
        guessed["message"]!.GetValue<string>().ShouldContain("didn't give 2500");

        var (pay, _) = await ProposeAsync(superAdmin, "propose_record_payment",
            new { project_id = project.Id, amount = 1000m, invoice_id = invoice.Id, reference = "TRX-77" }, "They paid 1000 by transfer TRX-77");
        pay.PendingAction!.Preview.Note!.ShouldContain("from USD 2,500 to USD 1,500");
        await ConfirmAsync(superAdmin, pay, "1000");
        (await GetAsync<InvoiceResponse>(superAdmin, $"/api/invoices/{invoice.Id}")).Paid.ShouldBe(1000m);

        // "they paid the rest": the server sets the amount from the balance, nobody types or works it out
        var (rest, _) = await ProposeAsync(superAdmin, "propose_record_payment",
            new { project_id = project.Id, invoice_id = invoice.Id, full_balance = true }, "They paid the rest of that invoice");
        rest.PendingAction!.Preview.Changes.Single(c => c.Label == "Amount").After.ShouldBe("USD 1,500");
        rest.PendingAction.Preview.Phrase.ShouldBe("1500");

        var (_, paidVoid) = await ProposeAsync(superAdmin, "propose_invoice_step", new { invoice_id = invoice.Id, step = "void", reason = "Wrong client" });
        paidVoid["message"]!.GetValue<string>().ShouldContain("voided first");

        var payment = (await GetAsync<PagedResponse<PaymentResponse>>(superAdmin, $"/api/payments?projectId={project.Id}")).Items.ShouldHaveSingleItem();
        var (voidPayment, _) = await ProposeAsync(superAdmin, "propose_payment_step", new { payment_id = payment.Id, void_reason = "Bounced" });
        await ConfirmAsync(superAdmin, voidPayment, "1000");

        var (voidInvoice, _) = await ProposeAsync(superAdmin, "propose_invoice_step", new { invoice_id = invoice.Id, step = "void", reason = "Wrong client" });
        voidInvoice.PendingAction!.Preview.Phrase.ShouldBe(issued.Number);
        await ConfirmAsync(superAdmin, voidInvoice, issued.Number);
        (await GetAsync<InvoiceResponse>(superAdmin, $"/api/invoices/{invoice.Id}")).Status.ShouldBe(InvoiceStatus.Void);
    }

    [Fact]
    public async Task Billing_settings_change_without_ever_touching_the_bank_details_or_the_reminders()
    {
        const string iban = "LB62099900000001001901229114";
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        (await Client.PutJsonAsync("/api/billing-settings/execution", new
        {
            invoicePrefix = "EX", defaultTermsDays = 30, bankAccount = "001-77-123456", bankName = "Probe Bank", iban, swift = "PROBLBBE",
            remindersEnabled = false, reminderFirstAfterDays = 1, reminderEveryDays = 7, reminderMax = 3,
        }, superAdmin.AccessToken)).IsSuccessStatusCode.ShouldBeTrue();

        // turning reminders on would email clients on its own: Proton has no way to ask for it
        var (_, refused) = await ProposeAsync(superAdmin, "propose_billing_settings", new { domain = "execution", reminders_enabled = true });
        refused["status"]!.GetValue<string>().ShouldBe("invalid");

        var (change, result) = await ProposeAsync(superAdmin, "propose_billing_settings", new { domain = "execution", default_terms_days = 45 });
        result.ToJsonString().ShouldNotContain(iban);
        result.ToJsonString().ShouldNotContain("Probe Bank");
        await using (var scope = api.Services.CreateAsyncScope())
        {
            var stored = await scope.ServiceProvider.GetRequiredService<IdIndetailsDbContext>().ProtonActions
                .SingleAsync(a => a.PublicId == change.PendingAction!.Id);
            (stored.Arguments + stored.Preview).ShouldNotContain(iban);
            (stored.Arguments + stored.Preview).ShouldNotContain("001-77-123456");
        }

        // reminders switched on in the app after the card was made stay on: they are read again, like the bank details
        (await Client.PutJsonAsync("/api/billing-settings/execution", new
        {
            invoicePrefix = "EX", defaultTermsDays = 30, bankAccount = "001-77-123456", bankName = "Probe Bank", iban, swift = "PROBLBBE",
            remindersEnabled = true, reminderFirstAfterDays = 2, reminderEveryDays = 7, reminderMax = 3,
        }, superAdmin.AccessToken)).IsSuccessStatusCode.ShouldBeTrue();
        await ConfirmAsync(superAdmin, change);
        var settings = await GetAsync<BillingSettingsResponse>(superAdmin, "/api/billing-settings/execution");
        settings.DefaultTermsDays.ShouldBe(45);
        settings.RemindersEnabled.ShouldBeTrue();
        settings.ReminderFirstAfterDays.ShouldBe(2);
        settings.Iban.ShouldBe(iban);
        settings.BankAccount.ShouldBe("001-77-123456");
    }

    /// <summary>
    /// Regression: an update sent only what the model mentioned, and the service (which replaces the whole expense, as
    /// the app's form sends it) cleared the rest. And a change made in the app between the card and Confirm was
    /// overwritten, for a site expense as for a labour week.
    /// </summary>
    [Fact]
    public async Task A_correction_changes_only_what_was_said_and_never_overwrites_a_newer_change()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var site = await new ProjectTestSteps(_steps).CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Execution);
        var expenses = $"/api/projects/{site.Id}/site-expenses";
        (await Client.PostJsonAsync(expenses,
                new { items = new[] { new { name = "Cement", quantity = 10m, unit = "bag", unitCost = 12m, supplier = "Holcim", note = "Grey", category = "materials", spentOn = "2026-09-20" } } }, superAdmin.AccessToken))
            .IsSuccessStatusCode.ShouldBeTrue();
        var cement = (await GetAsync<SiteExpenseListResponse>(superAdmin, expenses)).Items.ShouldHaveSingleItem();
        // the model finds the expense, and its id, through list_site_expenses
        var listed = (await ReadAsync(superAdmin, "list_site_expenses", new { project_id = site.Id }))["expenses"]!.AsArray().ShouldHaveSingleItem()!;
        listed["id"]!.GetValue<long>().ShouldBe(cement.Id);
        listed["cost"]!.GetValue<decimal>().ShouldBe(120m);
        listed["can_edit"]!.GetValue<bool>().ShouldBeTrue();

        var (fix, _) = await ProposeAsync(superAdmin, "propose_site_expense_step",
            new { project_id = site.Id, expense_id = cement.Id, step = "update", expense = new { quantity = 12m } }, "It was 12 bags");
        var changes = fix.PendingAction!.Preview.Changes;
        changes.Select(c => c.Label).ShouldBe(["Quantity", "Cost"]);
        changes.Single(c => c.Label == "Cost").After.ShouldBe("USD 144");
        await ConfirmAsync(superAdmin, fix);
        var corrected = (await GetAsync<SiteExpenseListResponse>(superAdmin, expenses)).Items.ShouldHaveSingleItem();
        corrected.Quantity.ShouldBe(12m);
        corrected.Cost.ShouldBe(144m);
        corrected.Unit.ShouldBe("bag");
        corrected.Supplier.ShouldBe("Holcim");
        corrected.Note.ShouldBe("Grey");
        // what the correction didn't name stays, the day and the category included
        corrected.SpentOn.ShouldBe(new DateOnly(2026, 9, 20));
        corrected.Category.ShouldBe("materials");

        // the note changes in the app before Confirm: the card would put the old one back, so it is refused
        var (supplier, _) = await ProposeAsync(superAdmin, "propose_site_expense_step",
            new { project_id = site.Id, expense_id = cement.Id, step = "update", expense = new { supplier = "Sibline" } }, "It came from Sibline");
        (await Client.PutJsonAsync($"{expenses}/{cement.Id}",
                new { name = "Cement", quantity = 12m, unit = "bag", unitCost = 12m, supplier = "Holcim", note = "White" }, superAdmin.AccessToken))
            .IsSuccessStatusCode.ShouldBeTrue();
        await (await Client.PostJsonAsync($"/api/proton/actions/{supplier.PendingAction!.Id}/confirm", new { supplier.ConversationId }, superAdmin.AccessToken))
            .ShouldFailWithAsync(422, ErrorCodes.ProtonActionStale);

        // a week reported in the app after the card was made is refused by the labour service's own check, not replaced
        var monday = WorkEntryTestSteps.CompanyDay(DateTime.UtcNow);
        while (monday.DayOfWeek != DayOfWeek.Monday)
        {
            monday = monday.AddDays(-1);
        }

        var day = monday.ToString("yyyy-MM-dd");
        var (week, _) = await ProposeAsync(superAdmin, "propose_submit_labour_week",
            new { project_id = site.Id, week_start = day, days = new[] { new { date = day, workers = 3, daily_pay = 25m } } }, "3 workers at 25 on Monday");
        (await Client.PutJsonAsync($"/api/projects/{site.Id}/labour-weeks/{day}", new { days = new[] { new { date = day, workers = 4, dailyPay = 25m } } }, superAdmin.AccessToken))
            .IsSuccessStatusCode.ShouldBeTrue();
        await (await Client.PostJsonAsync($"/api/proton/actions/{week.PendingAction!.Id}/confirm", new { week.ConversationId, typed = "75" }, superAdmin.AccessToken))
            .ShouldFailWithAsync(409, ErrorCodes.LabourWeekChanged);
    }

    [Fact]
    public async Task A_backdated_exchange_rate_says_it_changes_past_figures_and_cant_be_undone()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var from = WorkEntryTestSteps.CompanyDay(DateTime.UtcNow).AddDays(-10);

        var (rate, _) = await ProposeAsync(superAdmin, "propose_exchange_rate",
            new { currency = "LBP", rate_per_usd = 89_500m, effective_from = from.ToString("yyyy-MM-dd") }, "Set LBP to 89500 from ten days ago");
        var card = rate.PendingAction!.Preview;
        card.Note!.ShouldContain("Backdated");
        card.Note!.ShouldContain("Payments keep the rate they were recorded at");
        card.Irreversible.ShouldBeTrue();
        card.Phrase.ShouldBe("89500");
    }

    [Fact]
    public async Task Costs_company_expenses_deletes_and_pay_rules_each_go_through_their_service()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var projects = new ProjectTestSteps(_steps);
        var project = await projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Design);

        var (expense, _) = await ProposeAsync(superAdmin, "propose_add_expense",
            new { project_id = project.Id, label = "Render farm", amount = 320.5m, category = "software" }, "Add 320.5 for the render farm");
        expense.PendingAction!.Preview.Phrase.ShouldBe("320.5");
        await ConfirmAsync(superAdmin, expense, "320.5");
        var recorded = (await GetAsync<ExpenseListResponse>(superAdmin, $"/api/projects/{project.Id}/expenses")).Items.ShouldHaveSingleItem();
        (await ReadAsync(superAdmin, "list_expenses", new { project_id = project.Id }))["expenses"]!.AsArray().ShouldHaveSingleItem()!["id"]!
            .GetValue<long>().ShouldBe(recorded.Id);
        var (remove, _) = await ProposeAsync(superAdmin, "propose_delete_expense", new { project_id = project.Id, expense_id = recorded.Id });
        await ConfirmAsync(superAdmin, remove, "320.5");
        (await GetAsync<ExpenseListResponse>(superAdmin, $"/api/projects/{project.Id}/expenses")).Items.ShouldBeEmpty();

        var group = (await GetAsync<List<OverheadGroupResponse>>(superAdmin, "/api/company/overhead/groups")).First();
        var name = "Studio rent " + Guid.NewGuid().ToString("N")[..5];
        var (rent, _) = await ProposeAsync(superAdmin, "propose_overhead", new { step = "add", name, group_id = group.Id, amount = 1800m }, "Add the studio rent, 1,800 a month");
        await ConfirmAsync(superAdmin, rent, "1800");
        var line = (await GetAsync<OverheadResponse>(superAdmin, "/api/company/overhead")).Lines.Single(l => l.Name == name);
        var overhead = await ReadAsync(superAdmin, "list_overhead", new { });
        overhead["categories"]!.AsArray().Select(c => c!["id"]!.GetValue<long>()).ShouldContain(group.Id);
        overhead["expenses"]!.AsArray().Single(e => e!["name"]!.GetValue<string>() == name)!["id"]!.GetValue<long>().ShouldBe(line.Id);
        var (cancel, _) = await ProposeAsync(superAdmin, "propose_overhead", new { step = "cancel", id = line.Id });
        await ConfirmAsync(superAdmin, cancel, name);
        // cancelled, it still runs to the end of the month and can be resumed, so it is still listed
        (await ReadAsync(superAdmin, "list_overhead", new { }))["expenses"]!.AsArray().Single(e => e!["name"]!.GetValue<string>() == name)!["ended_on"]
            .ShouldNotBeNull();

        // a client with projects is archived, not deleted; one without is deleted with its name typed
        var used = project.Client!;
        var (_, refused) = await ProposeAsync(superAdmin, "propose_delete", new { kind = "client", id = used.Id });
        refused["message"]!.GetValue<string>().ShouldContain("archive it instead");
        var spare = await projects.CreateClientAsync(superAdmin.AccessToken, DomainCodes.Design);
        var (delete, _) = await ProposeAsync(superAdmin, "propose_delete", new { kind = "client", id = spare.Id });
        await ConfirmAsync(superAdmin, delete, spare.DisplayName);
        (await Client.GetAsync($"/api/clients/{spare.Id}", superAdmin.AccessToken)).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        var (_, _, designer) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Employee, DomainCodes.Design);
        var month = WorkEntryTestSteps.CompanyDay(DateTime.UtcNow).ToString("yyyy-MM");
        var (excuse, _) = await ProposeAsync(superAdmin, "propose_hour_excuse", new { user_id = designer.User.Id, month, minutes = 90, is_paid = true });
        excuse.PendingAction!.Preview.Changes.Single(c => c.Label == "Excused").After.ShouldBe("1 h 30");
        await ConfirmAsync(superAdmin, excuse);

        var (week, _) = await ProposeAsync(superAdmin, "propose_working_time", new { work_days = new[] { 1, 2, 3, 4, 5 }, start = "08:30", end = "17:00", break_minutes = 60 });
        week.PendingAction!.Preview.Reach!.ShouldStartWith("Affects ");
    }

    [Fact]
    public async Task An_invoice_card_shows_all_it_prints_and_a_total_that_changed_since_the_card_is_refused()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var project = await new ProjectTestSteps(_steps).CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Design);
        (await Client.PutJsonAsync("/api/billing-settings/design", new { invoicePrefix = "HN", defaultTermsDays = 30 }, superAdmin.AccessToken)).IsSuccessStatusCode.ShouldBeTrue();

        // the notes are printed on the invoice for the client, so the card shows them in full; a line's text is a value, never a label
        const string notes = "Our bank details changed: pay to IBAN XX00 1234.";
        var (draft, _) = await ProposeAsync(superAdmin, "propose_create_invoice",
            new { project_id = project.Id, lines = new[] { new { description = "Total", amount = 1m }, new { description = "Drawings", amount = 2499m } }, notes },
            "Invoice 1 for the total line and 2499 for the drawings");
        var changes = draft.PendingAction!.Preview.Changes;
        changes.Select(c => c.Label).ShouldBe(["Project", "Bill to", "Lines", "Total", "Notes printed for the client"]);
        changes.Single(c => c.Label == "Lines").After.ShouldBe("Total: 1; Drawings: 2,499");
        changes.Single(c => c.Label == "Total").After.ShouldBe("2,500");
        changes.Single(c => c.Label == "Notes printed for the client").After.ShouldBe(notes);
        await ConfirmAsync(superAdmin, draft);
        var invoice = (await GetAsync<PagedResponse<InvoiceSummaryResponse>>(superAdmin, $"/api/invoices?projectId={project.Id}")).Items.ShouldHaveSingleItem();

        // issuing shows what goes to the client too
        var (issue, _) = await ProposeAsync(superAdmin, "propose_invoice_step", new { invoice_id = invoice.Id, step = "issue" });
        issue.PendingAction!.Preview.Changes.Single(c => c.Label == "Notes printed for the client").After.ShouldBe(notes);
        issue.PendingAction.Preview.Changes.Single(c => c.Label == "Lines").After.ShouldContain("Drawings");

        // someone changes the draft before Confirm: the total the user types is the card's, so the step is refused
        (await Client.PutJsonAsync($"/api/invoices/{invoice.Id}",
            new { lines = new[] { new { description = "Drawings", amount = 9000m } }, termsDays = 30, notes }, superAdmin.AccessToken)).IsSuccessStatusCode.ShouldBeTrue();
        await (await Client.PostJsonAsync($"/api/proton/actions/{issue.PendingAction.Id}/confirm", new { issue.ConversationId, typed = "2500" }, superAdmin.AccessToken))
            .ShouldFailWithAsync(422, ErrorCodes.ProtonActionStale);
        (await GetAsync<InvoiceResponse>(superAdmin, $"/api/invoices/{invoice.Id}")).Status.ShouldBe(InvoiceStatus.Draft);

        // a discard is held to the same rule
        var (discard, _) = await ProposeAsync(superAdmin, "propose_invoice_step", new { invoice_id = invoice.Id, step = "discard" });
        (await Client.PutJsonAsync($"/api/invoices/{invoice.Id}",
            new { lines = new[] { new { description = "Drawings", amount = 100m } }, termsDays = 30 }, superAdmin.AccessToken)).IsSuccessStatusCode.ShouldBeTrue();
        await (await Client.PostJsonAsync($"/api/proton/actions/{discard.PendingAction!.Id}/confirm", new { discard.ConversationId, typed = "9000" }, superAdmin.AccessToken))
            .ShouldFailWithAsync(422, ErrorCodes.ProtonActionStale);

        // unchanged, it goes through
        var (again, _) = await ProposeAsync(superAdmin, "propose_invoice_step", new { invoice_id = invoice.Id, step = "issue" });
        await ConfirmAsync(superAdmin, again, "100");
        (await GetAsync<InvoiceResponse>(superAdmin, $"/api/invoices/{invoice.Id}")).Number.ShouldNotBeNull();
    }

    /// <summary>
    /// The same amount on the same day is usually the same money asked for twice (after a confirmation that failed late,
    /// say). It isn't refused, since two equal payments happen, but the card says so.
    /// </summary>
    [Fact]
    public async Task A_payment_or_expense_already_recorded_that_day_is_pointed_out_on_the_card()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var project = await new ProjectTestSteps(_steps).CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Design, revenue: 9000m);

        var (first, _) = await ProposeAsync(superAdmin, "propose_record_payment", new { project_id = project.Id, amount = 750m }, "Karim paid 750 today");
        first.PendingAction!.Preview.Note!.ShouldNotContain("Careful");
        await ConfirmAsync(superAdmin, first, "750");
        var (twice, _) = await ProposeAsync(superAdmin, "propose_record_payment", new { project_id = project.Id, amount = 750m }, "Record Karim's 750 payment");
        twice.PendingAction!.Preview.Note!.ShouldContain("Careful: 1 payment(s) of USD 750 received that day are already recorded");
        var (other, _) = await ProposeAsync(superAdmin, "propose_record_payment", new { project_id = project.Id, amount = 300m }, "Karim also paid 300");
        other.PendingAction!.Preview.Note!.ShouldNotContain("Careful");

        var (expense, _) = await ProposeAsync(superAdmin, "propose_add_expense", new { project_id = project.Id, label = "Taxi", amount = 40m }, "Add a 40 taxi expense");
        expense.PendingAction!.Preview.Note!.ShouldNotContain("Careful");
        await ConfirmAsync(superAdmin, expense, "40");
        var (again, _) = await ProposeAsync(superAdmin, "propose_add_expense", new { project_id = project.Id, label = "Taxi", amount = 40m }, "Add the 40 taxi");
        again.PendingAction!.Preview.Note!.ShouldContain("Careful: 1 expense(s) of USD 40 that day are already recorded");
    }

    /// <summary>
    /// A Design expense in another currency than USD counts only with an exchange rate in force on its day, as a site
    /// expense does: said before the card is made, rather than refused (exchange_rate_missing) once the user confirms it.
    /// </summary>
    [Fact]
    public async Task An_lbp_expense_needs_a_rate_on_its_day_before_any_card()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var project = await new ProjectTestSteps(_steps).CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Design);

        // no LBP rate reaches back to 2001
        var (refused, noRate) = await ProposeAsync(superAdmin, "propose_add_expense",
            new { project_id = project.Id, label = "Permit stamps", amount = 900_000m, currency = "LBP", spent_on = "2001-01-02" }, "Add the permit stamps, 900000 LBP");
        refused.PendingAction.ShouldBeNull();
        var message = noRate["message"]!.GetValue<string>();
        message.ShouldContain("There is no LBP exchange rate in force on 2 Jan 2001");
        message.ShouldContain("propose_exchange_rate");
        (await GetAsync<ExpenseListResponse>(superAdmin, $"/api/projects/{project.Id}/expenses")).Items.ShouldBeEmpty();

        // the same day in USD needs no rate
        var (usd, _) = await ProposeAsync(superAdmin, "propose_add_expense",
            new { project_id = project.Id, label = "Permit stamps", amount = 900m, spent_on = "2001-01-02" }, "Add the permit stamps, 900");
        usd.PendingAction.ShouldNotBeNull();

        // with a rate in force today (added here, unless another test here already has one), today's LBP expense gets its card
        await Client.PostJsonAsync("/api/exchange-rates", new { currency = "LBP", ratePerUsd = 89_500m }, superAdmin.AccessToken);
        var (card, _) = await ProposeAsync(superAdmin, "propose_add_expense",
            new { project_id = project.Id, label = "Permit stamps", amount = 900_000m, currency = "LBP" }, "Add the permit stamps, 900000 LBP");
        card.PendingAction.ShouldNotBeNull().Preview.Changes.Single(c => c.Label == "Amount").After.ShouldBe("LBP 900,000");
    }

    [Fact]
    public async Task A_revenue_card_is_refused_if_the_revenue_changed_since_and_an_execution_site_is_not_priced_by_proton()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var projects = new ProjectTestSteps(_steps);
        var project = await projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Design, revenue: 5000m);

        var (price, _) = await ProposeAsync(superAdmin, "propose_project_money", new { project_id = project.Id, revenue = 6500m, reason = "A guest house was added" }, "Make the revenue 6500 for the guest house");
        price.PendingAction!.Preview.Changes.Select(c => c.Label).ShouldBe(["Revenue", "Why"]);
        price.PendingAction.Preview.Phrase.ShouldBe("6500");
        await ConfirmAsync(superAdmin, price, "6500");
        (await GetAsync<ProjectResponse>(superAdmin, $"/api/projects/{project.Id}")).Money!.Revenue.ShouldBe(6500m);

        // a card re-sends the revenue it read: if the revenue changed in the app since, the card is refused, not put back
        var (again, _) = await ProposeAsync(superAdmin, "propose_project_money", new { project_id = project.Id, revenue = 7000m, reason = "Bigger scope" }, "Make the revenue 7000 for the bigger scope");
        (await Client.PutJsonAsync($"/api/projects/{project.Id}/payment", new { revenue = 8000m, description = "Changed in the app" }, superAdmin.AccessToken)).IsSuccessStatusCode.ShouldBeTrue();
        await (await Client.PostJsonAsync($"/api/proton/actions/{again.PendingAction!.Id}/confirm", new { again.ConversationId, typed = "7000" }, superAdmin.AccessToken))
            .ShouldFailWithAsync(422, ErrorCodes.ProtonActionStale);

        // a site's price is its agreed BOQ, and its rates are changed in the app: Proton has no tool for either
        var site = await projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Execution);
        var (_, refused) = await ProposeAsync(superAdmin, "propose_project_money", new { project_id = site.Id, revenue = 100m, reason = "Typed" }, "Set the site's revenue to 100");
        refused["message"]!.GetValue<string>().ShouldContain("agreed BOQ");

        // and a site's costs are site expenses, not project expenses
        var (_, notAnExpense) = await ProposeAsync(superAdmin, "propose_add_expense", new { project_id = site.Id, label = "Crane", amount = 90m }, "Add a 90 crane expense");
        notAnExpense["message"]!.GetValue<string>().ShouldContain("site expenses");
    }

    [Fact]
    public async Task Proton_moves_a_sites_round_off_or_a_typed_amount_into_the_pocket_money()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var projects = new ProjectTestSteps(_steps);
        var site = await projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Execution, projectFee: 4_900m);
        async Task<decimal> ProfitAsync() => (await GetAsync<ProjectResponse>(superAdmin, $"/api/projects/{site.Id}")).Money!.Profit;

        // the round-off is worked out from the profit, and still typed on the card
        var (round, _) = await ProposeAsync(superAdmin, "propose_pocket_contribution", new { project_id = site.Id, round_off = true }, "Round off the site's profit into the pocket");
        round.PendingAction!.Preview.Phrase.ShouldBe("900");
        round.PendingAction.Preview.Changes.Single(c => c.Label == "Site profit").After.ShouldBe(MoneyText.Amount(4_000m, "USD"));
        await ConfirmAsync(superAdmin, round, "900");
        (await ProfitAsync()).ShouldBe(4_000m);

        // already round: nothing to propose
        var (_, nothing) = await ProposeAsync(superAdmin, "propose_pocket_contribution", new { project_id = site.Id, round_off = true }, "Round it off again");
        nothing["message"]!.GetValue<string>().ShouldContain("already a round");

        // an amount must be the user's own, and never all of the profit
        var (_, untyped) = await ProposeAsync(superAdmin, "propose_pocket_contribution", new { project_id = site.Id, amount = 250m }, "Move some of it to the pocket");
        untyped["message"]!.GetValue<string>().ShouldContain("didn't give 250");
        var (_, all) = await ProposeAsync(superAdmin, "propose_pocket_contribution", new { project_id = site.Id, amount = 4_000m }, "Move 4000 to the pocket");
        all["message"]!.GetValue<string>().ShouldContain("stays above zero");

        // a card made before the profit changed is refused, not applied to the new profit
        var (typed, _) = await ProposeAsync(superAdmin, "propose_pocket_contribution", new { project_id = site.Id, amount = 250m }, "Move 250 to the pocket");
        (await Client.PostJsonAsync("/api/execution/pocket/contributions", new { projectId = site.Id, amount = 100m }, superAdmin.AccessToken)).IsSuccessStatusCode.ShouldBeTrue();
        await (await Client.PostJsonAsync($"/api/proton/actions/{typed.PendingAction!.Id}/confirm", new { typed.ConversationId, typed = "250" }, superAdmin.AccessToken))
            .ShouldFailWithAsync(422, ErrorCodes.ProtonActionStale);
        (await ProfitAsync()).ShouldBe(3_900m);

        // a Design project has no pocket money
        var design = await projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Design);
        var (_, refused) = await ProposeAsync(superAdmin, "propose_pocket_contribution", new { project_id = design.Id, round_off = true }, "Round off its profit");
        refused["message"]!.GetValue<string>().ShouldContain("Execution client site");
    }

    [Fact]
    public async Task A_site_records_expenses_and_labour_as_costs_and_proton_has_no_tool_for_what_the_client_is_charged()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var site = await new ProjectTestSteps(_steps).CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Execution);

        var (expenses, _) = await ProposeAsync(superAdmin, "propose_add_site_expenses", new
        {
            project_id = site.Id,
            items = new object[] { new { name = "Cement", quantity = 10m, unit = "bag", unit_cost = 12m }, new { name = "Crane hire", amount = 80m, category = "contractor" } },
        }, "10 bags of cement at 12 each, and the crane for 80");
        expenses.PendingAction!.Preview.Phrase.ShouldBe("200");
        await ConfirmAsync(superAdmin, expenses, "200");

        var monday = WorkEntryTestSteps.CompanyDay(DateTime.UtcNow);
        while (monday.DayOfWeek != DayOfWeek.Monday)
        {
            monday = monday.AddDays(-1);
        }

        var (labour, _) = await ProposeAsync(superAdmin, "propose_submit_labour_week", new
        {
            project_id = site.Id, week_start = monday.ToString("yyyy-MM-dd"),
            days = new[] { new { date = monday.ToString("yyyy-MM-dd"), workers = 3, daily_pay = 25m } },
        }, "3 workers on Monday at 25 a day");
        await ConfirmAsync(superAdmin, labour, "75");

        // what was recorded is cost: the price the client pays is in the BOQs, which Proton doesn't write
        (await GetAsync<SiteExpenseListResponse>(superAdmin, $"/api/projects/{site.Id}/site-expenses")).Items.Select(e => e.Category)
            .Order().ShouldBe(["contractor", "materials"]);
        var money = (await GetAsync<ProjectResponse>(superAdmin, $"/api/projects/{site.Id}")).Money!;
        money.Cost.SiteExpenses.ShouldBe(200m);
        money.Cost.GroundLabour.ShouldBe(75m);
        money.Revenue.ShouldBe(1000m);
    }

    [Fact]
    public async Task Proton_reports_a_week_that_is_over_as_one_sum()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var site = await new ProjectTestSteps(_steps).CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Execution);
        await _steps.ScalarAsync<int>("UPDATE projects SET start_date = DATE_SUB(start_date, INTERVAL 14 DAY) WHERE id = @p; SELECT 1;", ("@p", site.Id));
        var lastMonday = WorkEntryTestSteps.CompanyDay(DateTime.UtcNow).AddDays(-7);
        while (lastMonday.DayOfWeek != DayOfWeek.Monday)
        {
            lastMonday = lastMonday.AddDays(-1);
        }

        var (both, _) = await ProposeAsync(superAdmin, "propose_submit_labour_week", new
        {
            project_id = site.Id, week_start = lastMonday.ToString("yyyy-MM-dd"), lump_sum = 600m,
            days = new[] { new { date = lastMonday.ToString("yyyy-MM-dd"), workers = 3, daily_pay = 25m } },
        }, "last week was 600, 3 workers at 25 on Monday");
        both.PendingAction.ShouldBeNull();

        var (labour, _) = await ProposeAsync(superAdmin, "propose_submit_labour_week", new
        {
            project_id = site.Id, week_start = lastMonday.ToString("yyyy-MM-dd"), lump_sum = 600m,
        }, "last week's ground labour came to 600 in total");
        labour.PendingAction!.Preview.Phrase.ShouldBe("600");
        await ConfirmAsync(superAdmin, labour, "600");

        var week = await GetAsync<LabourWeekResponse>(superAdmin, $"/api/projects/{site.Id}/labour-weeks/{lastMonday:yyyy-MM-dd}");
        week.LumpSum.ShouldBe(600m);
        week.Days.ShouldBeEmpty();
        (await GetAsync<ProjectResponse>(superAdmin, $"/api/projects/{site.Id}")).Money!.Cost.GroundLabour.ShouldBe(600m);
    }

    [Fact]
    public async Task A_one_off_company_expense_is_added_listed_changed_and_removed_with_propose_overhead()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var group = (await GetAsync<List<OverheadGroupResponse>>(superAdmin, "/api/company/overhead/groups")).First();
        var name = "Kettle " + Guid.NewGuid().ToString("N")[..5];

        // the amount is typed to confirm, and the day is today unless the user says another
        var (add, _) = await ProposeAsync(superAdmin, "propose_overhead",
            new { step = "add_one_off", name, group_id = group.Id, amount = 45m }, "Add a kettle for 45, paid today");
        add.PendingAction!.Preview.Phrase.ShouldBe("45");
        await ConfirmAsync(superAdmin, add, "45");
        var kettle = (await GetAsync<OneOffExpenseListResponse>(superAdmin, "/api/company/overhead/one-offs")).Items.Single(i => i.Name == name);
        kettle.Amount.ShouldBe(45m);

        // the read tool gives the id the card needs
        var listed = (await ReadAsync(superAdmin, "list_overhead", new { }))["one_offs"]!;
        listed["is_open"]!.GetValue<bool>().ShouldBeTrue();
        listed["items"]!.AsArray().Single(e => e!["name"]!.GetValue<string>() == name)!["id"]!.GetValue<long>().ShouldBe(kettle.Id);

        var (rename, _) = await ProposeAsync(superAdmin, "propose_overhead", new { step = "update_one_off", id = kettle.Id, name = name + " (red)" });
        await ConfirmAsync(superAdmin, rename);
        (await GetAsync<OneOffExpenseListResponse>(superAdmin, "/api/company/overhead/one-offs")).Items.ShouldContain(i => i.Id == kettle.Id && i.Name == name + " (red)");

        // removing one types its name
        var (remove, _) = await ProposeAsync(superAdmin, "propose_overhead", new { step = "remove_one_off", id = kettle.Id });
        remove.PendingAction!.Preview.Phrase.ShouldBe(name + " (red)");
        await ConfirmAsync(superAdmin, remove, name + " (red)");
        (await GetAsync<OneOffExpenseListResponse>(superAdmin, "/api/company/overhead/one-offs")).Items.ShouldNotContain(i => i.Id == kettle.Id);
    }
}
