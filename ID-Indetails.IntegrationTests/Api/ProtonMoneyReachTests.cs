using System.Net;
using System.Text.Json.Nodes;
using ID_Indetails.api.Business.Billing;
using ID_Indetails.api.Constants;
using ID_Indetails.api.DTO.Response.Auth;
using ID_Indetails.api.DTO.Response.Billing;
using ID_Indetails.api.DTO.Response.Clients;
using ID_Indetails.api.DTO.Response.Common;
using ID_Indetails.api.DTO.Response.Company;
using ID_Indetails.api.DTO.Response.Meetings;
using ID_Indetails.api.DTO.Response.Projects;
using ID_Indetails.api.DTO.Response.Proton;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Proton.Actions;
using ID_Indetails.api.Proton.Ui;
using Shouldly;

namespace ID_Indetails.IntegrationTests.Api;

/// <summary>
/// What Proton reaches of Design projects and the money around every project, with a scripted model: each card is
/// proposed with what it will do and nothing changes until Confirm, which goes through the real endpoint's rules; a
/// caller without the permission is refused; another domain's record reads as not found; a value the user didn't give is
/// refused. Every test follows its own rows, since the classes share one database.
/// </summary>
public class ProtonMoneyReachTests(ProtonAllActionsApiFactory api) : IClassFixture<ProtonAllActionsApiFactory>
{
    private readonly AuthTestSteps _steps = new(api);
    private HttpClient Client => _steps.Client;
    private ProjectTestSteps Projects => new(_steps);
    private WorkEntryTestSteps Work => new(_steps);

    /// <param name="said">What the user typed: amounts and addresses on a card must come from it.</param>
    private async Task<(ProtonReplyResponse Reply, JsonNode Result)> CallAsync(AuthResponse who, string tool, object input, string said = "Please make that change.")
    {
        api.Anthropic.Reset();
        api.Anthropic.Reply(FakeAnthropic.ToolUse(tool, input), FakeAnthropic.Text("Here it is."));
        var response = await Client.PostJsonAsync("/api/proton/messages", new { text = said }, who.AccessToken);
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync());
        var result = JsonNode.Parse(api.Anthropic.ToolResults(1).Single()["content"]!.GetValue<string>())!;
        return (await response.ReadAsync<ProtonReplyResponse>(), result);
    }

    /// <param name="typed">What the user types to confirm a card that names something.</param>
    private Task<HttpResponseMessage> TryConfirmAsync(AuthResponse who, ProtonReplyResponse reply, string? typed = null)
        => Client.PostJsonAsync($"/api/proton/actions/{reply.PendingAction!.Id}/confirm", new { reply.ConversationId, typed }, who.AccessToken);

    private async Task<ProtonActionOutcomeResponse> ConfirmAsync(AuthResponse who, ProtonReplyResponse reply, string? typed = null)
    {
        var response = await TryConfirmAsync(who, reply, typed);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return await response.ReadAsync<ProtonActionOutcomeResponse>();
    }

    private static string Status(JsonNode result) => result["status"]!.GetValue<string>();

    private static string Message(JsonNode result) => result["message"]!.GetValue<string>();

    private async Task<T> OkAsync<T>(Task<HttpResponseMessage> request)
    {
        var response = await request;
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync());
        return await response.ReadAsync<T>();
    }

    private async Task OkAsync(Task<HttpResponseMessage> request)
    {
        var response = await request;
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync());
    }

    /// <summary>A Design client project of 10,000 before TVA, untaxed, with <paramref name="departmentIds"/>.</summary>
    private Task<ProjectResponse> DesignProjectAsync(AuthResponse superAdmin, params long[] departmentIds)
        => TaxedDesignProjectAsync(superAdmin, 0m, departmentIds);

    /// <summary>A Design client project of 10,000 before TVA at <paramref name="tvaRate"/>, with <paramref name="departmentIds"/>.</summary>
    private async Task<ProjectResponse> TaxedDesignProjectAsync(AuthResponse superAdmin, decimal tvaRate, params long[] departmentIds)
    {
        var client = await Projects.CreateClientAsync(superAdmin.AccessToken, DomainCodes.Design);
        var created = await Client.PostJsonAsync("/api/projects", new
        {
            title = "Villa " + Guid.NewGuid().ToString("N")[..8],
            domainCode = DomainCodes.Design,
            clientId = client.Id,
            revenue = 10000m,
            tvaRate,
            departmentIds = departmentIds.Length > 0 ? departmentIds : [await _steps.DesignDepartmentAsync()],
        }, superAdmin.AccessToken);
        ((int)created.StatusCode).ShouldBe(201, await created.Content.ReadAsStringAsync());
        return await created.ReadAsync<ProjectResponse>();
    }

    /// <summary>A Design admin granted exactly <paramref name="codes"/> on top of an admin's defaults.</summary>
    private async Task<AuthResponse> DesignAdminAsync(AuthResponse superAdmin, params string[] codes)
    {
        var (_, _, admin) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Admin, DomainCodes.Design);
        if (codes.Length > 0)
        {
            await OkAsync(Client.PutJsonAsync($"/api/users/{admin.User.Id}/permissions",
                new { changes = codes.Select(code => new { code, action = "grant", reason = "Handles the money" }) }, superAdmin.AccessToken));
        }

        return admin;
    }

    private static DateOnly Today => WorkEntryTestSteps.CompanyDay(DateTime.UtcNow);

    /// <summary>The only email address of the project's client, as the test client is made with one.</summary>
    private async Task<string> ClientAddressAsync(AuthResponse superAdmin, ProjectResponse project)
        => (await OkAsync<ClientResponse>(Client.GetAsync($"/api/clients/{project.Client!.Id}", superAdmin.AccessToken)))
            .Contacts.Single(c => c.Kind == ContactKind.Email).Value;

    /// <summary>A draft invoice of one line on the project, issued unless <paramref name="issue"/> is false.</summary>
    private async Task<InvoiceResponse> InvoiceAsync(AuthResponse superAdmin, long projectId, decimal amount, bool issue = true)
    {
        var draft = await OkAsync<InvoiceResponse>(Client.PostJsonAsync($"/api/projects/{projectId}/invoices",
            new { lines = new[] { new { description = "Design stage 1", amount } } }, superAdmin.AccessToken));
        return issue
            ? await OkAsync<InvoiceResponse>(Client.PostJsonAsync($"/api/invoices/{draft.Id}/issue", new { }, superAdmin.AccessToken))
            : draft;
    }

    private Task<InvoiceResponse> GetInvoiceAsync(AuthResponse who, long invoiceId)
        => OkAsync<InvoiceResponse>(Client.GetAsync($"/api/invoices/{invoiceId}", who.AccessToken));

    /// <summary>
    /// Regression: the tool said hours waiting for their logger's department were "only dropped, never forced", while
    /// it (and the rule in docs/projects.md, "Departments") approves them by forcing: these hours alone go through,
    /// counted outside the project's departments, and the department isn't added.
    /// </summary>
    [Fact]
    public async Task Hours_waiting_for_a_department_are_approved_alone_by_forcing_or_turned_down_by_dropping()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        await Work.SetDesignSettingsAsync(superAdmin.AccessToken);
        var architecture = await _steps.DesignDepartmentAsync();
        var structure = await _steps.CreateTeamAsync(superAdmin, DomainCodes.Design, "Structure");
        var (_, _, engineer) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Employee, DomainCodes.Design);
        await _steps.PutInTeamAsync(engineer.User.Id, structure.Id);
        var project = await DesignProjectAsync(superAdmin, architecture);
        await (await Work.TryLogAsync(engineer.AccessToken, project.Id, WorkEntryTestSteps.HoursAgoOnOneDay(4, 45), 45))
            .ShouldFailWithAsync(422, ErrorCodes.DepartmentNotOnProject);
        var waitingId = await _steps.ScalarAsync<long>(
            "SELECT id FROM blocked_changes WHERE project_id = @p AND kind = 'work_entry_department'", ("@p", project.Id));

        // forcing approves them: the card says what that does, and nothing is logged before Confirm
        var (approve, _) = await CallAsync(superAdmin, "propose_blocked_change", new { blocked_change_id = waitingId, step = "force" }, "Approve those hours");
        var card = approve.PendingAction.ShouldNotBeNull().Preview;
        card.Title.ShouldStartWith("Approve ");
        card.Note!.ShouldContain("without adding the department");
        (await _steps.ScalarAsync<long>("SELECT COUNT(*) FROM work_entries WHERE user_id = @u", ("@u", engineer.User.Id))).ShouldBe(0);

        await ConfirmAsync(superAdmin, approve);
        (await _steps.ScalarAsync<long>(
                "SELECT team_id FROM work_entries WHERE user_id = @u AND project_id = @p", ("@u", engineer.User.Id), ("@p", project.Id)))
            .ShouldBe(structure.Id);
        (await _steps.ScalarAsync<string>("SELECT status FROM blocked_changes WHERE id = @id", ("@id", waitingId))).ShouldBe("forced");
        (await OkAsync<ProjectDepartmentsResponse>(Client.GetAsync($"/api/projects/{project.Id}/departments", superAdmin.AccessToken)))
            .Departments.Select(d => d.Id).ShouldBe([architecture]);

        // a second wait is turned down by dropping it: nothing is logged
        await (await Work.TryLogAsync(engineer.AccessToken, project.Id, WorkEntryTestSteps.HoursAgoOnOneDay(2, 30), 30))
            .ShouldFailWithAsync(422, ErrorCodes.DepartmentNotOnProject);
        var secondId = await _steps.ScalarAsync<long>(
            "SELECT id FROM blocked_changes WHERE project_id = @p AND kind = 'work_entry_department' AND status = 'pending'", ("@p", project.Id));
        var (drop, _) = await CallAsync(superAdmin, "propose_blocked_change", new { blocked_change_id = secondId, step = "dismiss" }, "Turn those down");
        drop.PendingAction!.Preview.Note!.ShouldContain("turned down");
        await ConfirmAsync(superAdmin, drop);
        (await _steps.ScalarAsync<long>("SELECT COUNT(*) FROM work_entries WHERE user_id = @u", ("@u", engineer.User.Id))).ShouldBe(1);

        // without financial:view the tool is refused
        var plain = await DesignAdminAsync(superAdmin);
        var (_, refused) = await CallAsync(plain, "propose_blocked_change", new { blocked_change_id = waitingId, step = "dismiss" }, "Drop it");
        Status(refused).ShouldBe("forbidden");
    }

    [Fact]
    public async Task An_issued_invoice_is_emailed_only_to_an_address_the_user_gave_or_the_clients_only_one_with_the_address_typed_to_confirm()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        await Projects.SetUpBillingAsync(superAdmin.AccessToken, DomainCodes.Design);
        var project = await DesignProjectAsync(superAdmin);
        var invoice = await InvoiceAsync(superAdmin, project.Id, 2500m);
        var typed = AuthTestSteps.NewEmail("accounts");

        // an address the user never gave, and not the client's, is refused
        var (_, guessed) = await CallAsync(superAdmin, "propose_send_invoice", new { invoice_id = invoice.Id, to = typed }, "Send the invoice to the client");
        Message(guessed).ShouldContain("only when the user gave it");

        var (send, _) = await CallAsync(superAdmin, "propose_send_invoice", new { invoice_id = invoice.Id, to = typed }, $"Email invoice {invoice.Number} to {typed}");
        send.PendingAction!.Preview.ShouldSatisfyAllConditions(
            p => p.Confirm.ShouldBe(ProtonConfirm.Typed),
            p => p.Phrase.ShouldBe(typed),
            p => p.Irreversible.ShouldBeTrue(),
            p => p.Reach!.ShouldContain("outside the company"));
        send.PendingAction.Preview.Changes.Single(c => c.Label == "Total").After.ShouldBe("USD 2,500");
        api.Emails.CountTo(typed).ShouldBe(0);

        await ConfirmAsync(superAdmin, send, typed);
        api.Emails.CountTo(typed).ShouldBe(1);
        (await GetInvoiceAsync(superAdmin, invoice.Id)).Deliveries.ShouldContain(d => d.Channel == DeliveryChannel.Email && d.Recipient == typed);

        // the client's only email contact needs no typing out, but is still named on the card to confirm
        var address = await ClientAddressAsync(superAdmin, project);
        var (again, _) = await CallAsync(superAdmin, "propose_send_invoice", new { invoice_id = invoice.Id, to = address }, "Send it to the client again");
        again.PendingAction!.Preview.Phrase.ShouldBe(address);

        // a draft isn't emailed: it is given a day instead
        var draft = await InvoiceAsync(superAdmin, project.Id, 900m, issue: false);
        var (_, notIssued) = await CallAsync(superAdmin, "propose_send_invoice", new { invoice_id = draft.Id, to = typed }, $"Email the draft to {typed}");
        Message(notIssued).ShouldContain("Issue the invoice first");

        // money is the super admins': a Design admin is refused
        var admin = await DesignAdminAsync(superAdmin);
        var (_, refused) = await CallAsync(admin, "propose_send_invoice", new { invoice_id = invoice.Id, to = typed }, $"Email it to {typed}");
        Status(refused).ShouldBe("forbidden");
        api.Emails.CountTo(typed).ShouldBe(1);
    }

    [Fact]
    public async Task A_draft_is_given_a_day_to_go_out_and_a_card_made_before_it_changed_is_refused()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        await Projects.SetUpBillingAsync(superAdmin.AccessToken, DomainCodes.Design);
        var project = await DesignProjectAsync(superAdmin);
        var draft = await InvoiceAsync(superAdmin, project.Id, 1200m, issue: false);
        var typed = AuthTestSteps.NewEmail("accounts");
        var day = Today.AddDays(5);

        var (schedule, _) = await CallAsync(superAdmin, "propose_send_invoice",
            new { invoice_id = draft.Id, to = typed, send_on = day.ToString("yyyy-MM-dd") }, $"Send the draft to {typed} in five days");
        var card = schedule.PendingAction!.Preview;
        card.Phrase.ShouldBe(typed);
        card.Changes.Single(c => c.Label == "To").After.ShouldBe(typed);
        (await GetInvoiceAsync(superAdmin, draft.Id)).SendOn.ShouldBeNull();

        await ConfirmAsync(superAdmin, schedule, typed);
        var scheduled = await GetInvoiceAsync(superAdmin, draft.Id);
        scheduled.SendOn.ShouldBe(day);
        scheduled.SendTo.ShouldBe(typed);
        scheduled.Status.ShouldBe(InvoiceStatus.Draft);
        api.Emails.CountTo(typed).ShouldBe(0);

        // with no address the user sends it themselves: the card names the total instead
        var (byHand, _) = await CallAsync(superAdmin, "propose_send_invoice",
            new { invoice_id = draft.Id, send_on = day.AddDays(1).ToString("yyyy-MM-dd") }, "Move it a day later, I'll send it myself");
        byHand.PendingAction!.Preview.Phrase.ShouldBe("1200");
        await OkAsync(Client.PutJsonAsync($"/api/invoices/{draft.Id}",
            new { lines = new[] { new { description = "Design stage 1", amount = 1300m } } }, superAdmin.AccessToken));
        await (await TryConfirmAsync(superAdmin, byHand, "1200")).ShouldFailWithAsync(422, ErrorCodes.ProtonActionStale);
        (await GetInvoiceAsync(superAdmin, draft.Id)).SendOn.ShouldBe(day);
    }

    [Fact]
    public async Task A_receipt_is_emailed_for_a_live_payment_only()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        await Projects.SetUpBillingAsync(superAdmin.AccessToken, DomainCodes.Design);
        var project = await DesignProjectAsync(superAdmin);
        var payment = await OkAsync<PaymentResponse>(Client.PostJsonAsync($"/api/projects/{project.Id}/payments",
            new { amount = 1500m, currency = "USD" }, superAdmin.AccessToken));
        var address = await ClientAddressAsync(superAdmin, project);

        var (send, _) = await CallAsync(superAdmin, "propose_send_receipt", new { payment_id = payment.Id, to = address }, "Send the client the receipt");
        var card = send.PendingAction!.Preview;
        card.Phrase.ShouldBe(address);
        card.Irreversible.ShouldBeTrue();
        card.Changes.Single(c => c.Label == "Paid so far, by this payment").After.ShouldBe("USD 1,500");
        api.Emails.CountTo(address).ShouldBe(0);

        await ConfirmAsync(superAdmin, send, address);
        api.Emails.CountTo(address).ShouldBe(1);

        // voided after the card: nothing is sent, and a voided payment has no receipt at all
        var (stale, _) = await CallAsync(superAdmin, "propose_send_receipt", new { payment_id = payment.Id, to = address }, "Send the receipt again");
        await OkAsync(Client.PostJsonAsync($"/api/payments/{payment.Id}/void", new { reason = "Bounced" }, superAdmin.AccessToken));
        await (await TryConfirmAsync(superAdmin, stale, address)).ShouldFailWithAsync(422, ErrorCodes.ProtonActionStale);
        var (_, voided) = await CallAsync(superAdmin, "propose_send_receipt", new { payment_id = payment.Id, to = address }, "Send the receipt again");
        Message(voided).ShouldContain("no receipt");
        api.Emails.CountTo(address).ShouldBe(1);

        var admin = await DesignAdminAsync(superAdmin);
        var (_, refused) = await CallAsync(admin, "propose_send_receipt", new { payment_id = payment.Id, to = address }, "Send the receipt");
        Status(refused).ShouldBe("forbidden");
    }

    [Fact]
    public async Task An_invoice_plan_uses_the_users_amounts_and_sends_what_is_dated_today_once_confirmed()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        await Projects.SetUpBillingAsync(superAdmin.AccessToken, DomainCodes.Design);
        var project = await DesignProjectAsync(superAdmin);
        var address = await ClientAddressAsync(superAdmin, project);
        object Plan(decimal first, decimal second) => new
        {
            project_id = project.Id,
            invoices = new[]
            {
                new { send_on = Today.ToString("yyyy-MM-dd"), amount = first, description = "Payment 1 of 2" },
                new { send_on = Today.AddDays(30).ToString("yyyy-MM-dd"), amount = second, description = "Payment 2 of 2" },
            },
            send_to = address,
        };

        // a split the model worked out is refused: the amounts are the user's
        var (_, worked) = await CallAsync(superAdmin, "propose_invoice_plan", Plan(5000m, 5000m), "Split it in two invoices for the client");
        Message(worked).ShouldContain("didn't give 5000");

        var (plan, _) = await CallAsync(superAdmin, "propose_invoice_plan", Plan(4000m, 6000m), "Bill the client 4000 today and 6000 in a month");
        var card = plan.PendingAction!.Preview;
        card.Phrase.ShouldBe(address);
        card.Irreversible.ShouldBeTrue();
        card.Changes.Single(c => c.Label == "Left to invoice").ShouldSatisfyAllConditions(
            c => c.Before.ShouldBe("USD 10,000"), c => c.After!.ShouldStartWith("USD 0"));
        (await OkAsync<PagedResponse<InvoiceSummaryResponse>>(Client.GetAsync($"/api/invoices?projectId={project.Id}", superAdmin.AccessToken)))
            .Items.ShouldBeEmpty();

        await ConfirmAsync(superAdmin, plan, address);
        var invoices = (await OkAsync<PagedResponse<InvoiceSummaryResponse>>(Client.GetAsync($"/api/invoices?projectId={project.Id}", superAdmin.AccessToken))).Items;
        invoices.Count.ShouldBe(2);
        invoices.Single(i => i.Total == 4000m).Status.ShouldNotBe(InvoiceStatus.Draft);
        invoices.Single(i => i.Total == 6000m).ShouldSatisfyAllConditions(i => i.Status.ShouldBe(InvoiceStatus.Draft), i => i.SendOn.ShouldBe(Today.AddDays(30)));
        api.Emails.CountTo(address).ShouldBe(1);

        // another business's project reads as not found
        var site = await Projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Execution);
        var designAdmin = await DesignAdminAsync(superAdmin, PermissionCodes.InvoiceCreate, PermissionCodes.InvoiceSend);
        var (_, hidden) = await CallAsync(designAdmin, "propose_invoice_plan",
            new { project_id = site.Id, invoices = new[] { new { send_on = Today.ToString("yyyy-MM-dd"), amount = 100m, description = "x" } } }, "Bill 100 today");
        Status(hidden).ShouldBe("not_found");
    }

    [Fact]
    public async Task A_payment_is_filed_under_another_label_and_its_money_never_changes()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var project = await DesignProjectAsync(superAdmin);
        var tag = Guid.NewGuid().ToString("N")[..6];
        var bank = await OkAsync<AccountLabelResponse>(Client.PostJsonAsync("/api/account-labels", new { name = "Bank " + tag }, superAdmin.AccessToken));
        var cash = await OkAsync<AccountLabelResponse>(Client.PostJsonAsync("/api/account-labels", new { name = "Cash " + tag }, superAdmin.AccessToken));
        var payment = await OkAsync<PaymentResponse>(Client.PostJsonAsync($"/api/projects/{project.Id}/payments",
            new { amount = 700m, currency = "USD", accountLabelId = bank.Id }, superAdmin.AccessToken));

        // get_payment and list_payments say where it is filed
        var (_, read) = await CallAsync(superAdmin, "get_payment", new { payment_id = payment.Id }, "Which account is that payment under?");
        read["data"]!["account_label"]!.GetValue<string>().ShouldBe(bank.Name);
        read["data"]!["fx_rate"]!.GetValue<decimal>().ShouldBe(1m);

        var (move, _) = await CallAsync(superAdmin, "propose_payment_label", new { payment_id = payment.Id, account_label = cash.Name }, $"File it under {cash.Name}");
        var card = move.PendingAction!.Preview;
        card.Changes.Single(c => c.Label == "Account label").ShouldSatisfyAllConditions(c => c.Before.ShouldBe(bank.Name), c => c.After.ShouldBe(cash.Name));
        card.Changes.Single(c => c.Label == "Payment").After.ShouldContain("USD 700");
        (await OkAsync<PaymentResponse>(Client.GetAsync($"/api/payments/{payment.Id}", superAdmin.AccessToken))).AccountLabel!.Id.ShouldBe(bank.Id);

        await ConfirmAsync(superAdmin, move);
        var moved = await OkAsync<PaymentResponse>(Client.GetAsync($"/api/payments/{payment.Id}", superAdmin.AccessToken));
        moved.AccountLabel!.Id.ShouldBe(cash.Id);
        moved.ShouldSatisfyAllConditions(p => p.Amount.ShouldBe(700m), p => p.AmountUsd.ShouldBe(700m), p => p.ReceivedOn.ShouldBe(payment.ReceivedOn));

        // a card made before the label moved is refused; taking the label off is said in so many words
        var (off, _) = await CallAsync(superAdmin, "propose_payment_label", new { payment_id = payment.Id, no_label = true }, "Take the label off");
        off.PendingAction!.Preview.Changes.Single(c => c.Label == "Account label").After.ShouldBe("none");
        await OkAsync(Client.PutJsonAsync($"/api/payments/{payment.Id}/label", new { accountLabelId = bank.Id }, superAdmin.AccessToken));
        await (await TryConfirmAsync(superAdmin, off)).ShouldFailWithAsync(422, ErrorCodes.ProtonActionStale);

        // an unknown label is refused before a card, and so is a Design admin
        var (_, unknown) = await CallAsync(superAdmin, "propose_payment_label", new { payment_id = payment.Id, account_label = "Nowhere " + tag }, "File it under Nowhere");
        Message(unknown).ShouldContain("no account label called");
        var admin = await DesignAdminAsync(superAdmin);
        var (_, refused) = await CallAsync(admin, "propose_payment_label", new { payment_id = payment.Id, account_label = cash.Name }, $"File it under {cash.Name}");
        Status(refused).ShouldBe("forbidden");
    }

    [Fact]
    public async Task A_cost_budget_version_keeps_the_lines_not_named_and_uses_the_users_amounts_and_reason()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var department = await _steps.DesignDepartmentAsync();
        var project = await DesignProjectAsync(superAdmin, department);
        Task<ProjectBudgetResponse> BudgetAsync() => OkAsync<ProjectBudgetResponse>(Client.GetAsync($"/api/projects/{project.Id}/budget", superAdmin.AccessToken));

        // an amount the user didn't give is refused
        var (_, worked) = await CallAsync(superAdmin, "propose_project_budget",
            new { project_id = project.Id, lines = new[] { new { department_id = department, amount = 6000m } }, reason = "Agreed" }, "Give it a budget");
        Message(worked).ShouldContain("didn't give 6000");

        var (first, _) = await CallAsync(superAdmin, "propose_project_budget", new
        {
            project_id = project.Id,
            lines = new object[] { new { department_id = department, amount = 6000m }, new { category = "expenses", amount = 1500m } },
            reason = "Agreed with the CEO",
        }, "Budget 6000 for the department and 1500 for expenses, as agreed with the CEO");
        var card = first.PendingAction!.Preview;
        card.ShouldSatisfyAllConditions(p => p.Confirm.ShouldBe(ProtonConfirm.Typed), p => p.Phrase.ShouldBe(project.Title));
        card.Changes.Single(c => c.Label == "Expenses").ShouldSatisfyAllConditions(c => c.Before.ShouldBeNull(), c => c.After.ShouldBe("USD 1,500"));
        card.Changes.Single(c => c.Label == "Total").After.ShouldBe("USD 7,500");
        (await BudgetAsync()).Current.ShouldBeNull();

        await ConfirmAsync(superAdmin, first, project.Title);
        (await BudgetAsync()).Current!.ShouldSatisfyAllConditions(v => v.Version.ShouldBe(1), v => v.Total.ShouldBe(7500m), v => v.Reason.ShouldBe("Agreed with the CEO"));

        // only expenses change: the department's line stays as it was
        var (second, _) = await CallAsync(superAdmin, "propose_project_budget",
            new { project_id = project.Id, lines = new[] { new { category = "expenses", amount = 2000m } }, reason = "More printing" },
            "Raise expenses to 2000, more printing");
        var changes = second.PendingAction!.Preview.Changes;
        changes.Single(c => c.Label == "Expenses").ShouldSatisfyAllConditions(c => c.Before.ShouldBe("USD 1,500"), c => c.After.ShouldBe("USD 2,000"));
        changes.Single(c => c.Label == "Total").ShouldSatisfyAllConditions(c => c.Before.ShouldBe("USD 7,500"), c => c.After.ShouldBe("USD 8,000"));
        await ConfirmAsync(superAdmin, second, project.Title);
        var budget = await BudgetAsync();
        budget.Current!.Version.ShouldBe(2);
        budget.Lines.Single(l => l.TeamId == department).Amount.ShouldBe(6000m);
        budget.History.Count.ShouldBe(2);

        // a card made before another version was set is refused
        var (stale, _) = await CallAsync(superAdmin, "propose_project_budget",
            new { project_id = project.Id, lines = new[] { new { category = "expenses", amount = 2500m } }, reason = "Prints" }, "Expenses 2500 for prints");
        await OkAsync(Client.PutJsonAsync($"/api/projects/{project.Id}/budget",
            new { reason = "Set by hand", lines = new[] { new { teamId = department, amount = 5000m } } }, superAdmin.AccessToken));
        await (await TryConfirmAsync(superAdmin, stale, project.Title)).ShouldFailWithAsync(422, ErrorCodes.ProtonActionStale);
        (await BudgetAsync()).Current!.Version.ShouldBe(3);

        // without financial:write the tool is refused
        var admin = await DesignAdminAsync(superAdmin, PermissionCodes.FinancialView);
        var (_, refused) = await CallAsync(admin, "propose_project_budget",
            new { project_id = project.Id, lines = new[] { new { category = "expenses", amount = 100m } }, reason = "x" }, "Expenses 100");
        Status(refused).ShouldBe("forbidden");
    }

    [Fact]
    public async Task TVA_is_taken_off_a_VO_or_charged_on_it_and_the_price_before_TVA_never_moves()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var project = await TaxedDesignProjectAsync(superAdmin, 0.11m);
        var vo = await OkAsync<DesignVoResponse>(Client.PostJsonAsync($"/api/projects/{project.Id}/design-vos",
            new { title = "Terrace", lines = new[] { new { description = "Terrace", amount = 1000m } }, apply = true }, superAdmin.AccessToken));
        vo.TvaRate.ShouldBe(0.11m);
        Task<DesignVoResponse> VoAsync() => OkAsync<List<DesignVoResponse>>(Client.GetAsync($"/api/projects/{project.Id}/design-vos", superAdmin.AccessToken))
            .ContinueWith(t => t.Result.Single(v => v.Id == vo.Id));

        var (off, _) = await CallAsync(superAdmin, "propose_design_vo", new { step = "tva", vo_id = vo.Id, charge_tva = false }, "Take the TVA off the terrace VO");
        var card = off.PendingAction!.Preview;
        card.Phrase.ShouldBe(project.Title);
        card.Changes.Single(c => c.Label == "TVA").ShouldSatisfyAllConditions(c => c.Before.ShouldBe("11%"), c => c.After.ShouldBe("0%"));
        card.Changes.Single(c => c.Label == "Total with TVA").ShouldSatisfyAllConditions(c => c.Before.ShouldBe("USD 1,110"), c => c.After.ShouldBe("USD 1,000"));
        card.Note!.ShouldContain("applied");
        (await VoAsync()).TvaRate.ShouldBe(0.11m);

        await ConfirmAsync(superAdmin, off, project.Title);
        (await VoAsync()).TvaRate.ShouldBe(0m);
        (await OkAsync<ProjectResponse>(Client.GetAsync($"/api/projects/{project.Id}", superAdmin.AccessToken))).Money!.Revenue.ShouldBe(11000m);

        // already off: nothing to propose; charging it again is a card of its own
        var (_, already) = await CallAsync(superAdmin, "propose_design_vo", new { step = "tva", vo_id = vo.Id, charge_tva = false }, "Take the TVA off");
        Message(already).ShouldContain("already carries no TVA");
        var (on, _) = await CallAsync(superAdmin, "propose_design_vo", new { step = "tva", vo_id = vo.Id, charge_tva = true }, "Charge TVA on it again");
        on.PendingAction!.Preview.Changes.Single(c => c.Label == "TVA").After.ShouldBe("11%");

        var admin = await DesignAdminAsync(superAdmin, PermissionCodes.FinancialView);
        var (_, refused) = await CallAsync(admin, "propose_design_vo", new { step = "tva", vo_id = vo.Id, charge_tva = true }, "Charge TVA on it");
        Status(refused).ShouldBe("forbidden");
    }

    [Fact]
    public async Task Progress_is_set_by_hand_to_the_users_percentage_and_put_back_to_its_requirements()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var project = await DesignProjectAsync(superAdmin);
        Task<ProjectResponse> ProjectAsync() => OkAsync<ProjectResponse>(Client.GetAsync($"/api/projects/{project.Id}", superAdmin.AccessToken));

        var (_, guessed) = await CallAsync(superAdmin, "propose_project_progress", new { project_id = project.Id, progress_pct = 55 }, "Move its progress on");
        Message(guessed).ShouldContain("didn't give 55");

        var (set, _) = await CallAsync(superAdmin, "propose_project_progress", new { project_id = project.Id, progress_pct = 40 }, "Set its progress to 40%");
        set.PendingAction!.Preview.Changes.Single().ShouldSatisfyAllConditions(c => c.Before.ShouldBe("0%"), c => c.After.ShouldBe("40% (set by hand)"));
        (await ProjectAsync()).ProgressSetAt.ShouldBeNull();

        await ConfirmAsync(superAdmin, set);
        (await ProjectAsync()).ShouldSatisfyAllConditions(p => p.ProgressPct.ShouldBe(40), p => p.ProgressSetAt.ShouldNotBeNull());

        var (back, _) = await CallAsync(superAdmin, "propose_project_progress", new { project_id = project.Id, automatic = true }, "Let its requirements set its progress again");
        back.PendingAction!.Preview.Changes.Single().After.ShouldBe("follows its requirements");
        await ConfirmAsync(superAdmin, back);
        (await ProjectAsync()).ProgressSetAt.ShouldBeNull();

        // an employee doesn't edit projects
        var (_, _, employee) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Employee, DomainCodes.Design);
        await OkAsync(Client.PutJsonAsync($"/api/users/{employee.User.Id}/permissions",
            new { changes = new[] { new { code = PermissionCodes.ProtonUse, action = "grant", reason = "Tries Proton" } } }, superAdmin.AccessToken));
        var (_, refused) = await CallAsync(employee, "propose_project_progress", new { project_id = project.Id, progress_pct = 40 }, "Set it to 40%");
        Status(refused).ShouldBe("forbidden");
    }

    [Fact]
    public async Task The_money_reads_carry_billing_costs_and_the_company_by_month_and_leave_pay_out()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var project = await DesignProjectAsync(superAdmin);
        await InvoiceAsync(superAdmin, project.Id, 1000m);

        var (_, billing) = await CallAsync(superAdmin, "get_billing_overview", new { domain = "design", months = 6 }, "How is billing going?");
        billing["data"]!["position"]!["invoiced"]!.GetValue<decimal>().ShouldBeGreaterThanOrEqualTo(1000m);
        billing["data"]!["monthly"]!.AsArray().Count.ShouldBe(6);
        billing["data"]!["aging"]!.AsArray().ShouldNotBeEmpty();

        var (_, costs) = await CallAsync(superAdmin, "get_domain_costs", new { domain = "design", period = "this_month" }, "What did we spend?");
        costs["data"]!["by_source"].ShouldNotBeNull();
        costs["data"]!.AsObject().ContainsKey("labour_by_person").ShouldBeFalse();

        var (_, months) = await CallAsync(superAdmin, "get_company_by_month", new { months = 3 }, "The company month by month");
        var rows = months["data"]!["months"]!.AsArray();
        rows.Count.ShouldBe(3);
        var row = rows[^1]!.AsObject();
        row.ContainsKey("advertising").ShouldBeTrue();
        row.ShouldSatisfyAllConditions(
            r => r.ContainsKey("net_profit").ShouldBeFalse(), r => r.ContainsKey("fixed_salaries").ShouldBeFalse(),
            r => r.ContainsKey("paid_leave").ShouldBeFalse(), r => r.ContainsKey("overtime_premium").ShouldBeFalse(),
            r => r.ContainsKey("advance_write_offs").ShouldBeFalse());

        var (_, overview) = await CallAsync(superAdmin, "get_company_overview", new { period = "this_month" }, "The company overview");
        overview["data"]!.AsObject().ContainsKey("advertising").ShouldBeTrue();

        var (_, clients) = await CallAsync(superAdmin, "get_clients_overview", new { domain = "design" }, "How many clients do we have?");
        clients["data"]!["clients"]!.GetValue<int>().ShouldBeGreaterThan(0);

        // the company's money by month is the company's: a Design admin can't read it
        var admin = await DesignAdminAsync(superAdmin, PermissionCodes.FinancialView);
        var (_, refused) = await CallAsync(admin, "get_company_by_month", new { months = 3 }, "The company month by month");
        Status(refused).ShouldBe("forbidden");
    }

    /// <summary>Asked for the biggest client, the model once read a list that started with the smallest: the list says which it is.</summary>
    [Fact]
    public async Task The_client_list_starts_with_the_highest_and_says_how_it_is_ordered()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        await DesignProjectAsync(superAdmin);
        await Projects.CreateClientAsync(superAdmin.AccessToken, DomainCodes.Design);
        async Task<(string Order, List<decimal> Revenue)> ListAsync(object input)
        {
            var (_, list) = await CallAsync(superAdmin, "list_clients", input, "Which client brings the most?");
            return (list["data"]!["order"]!.GetValue<string>(),
                list["data"]!["clients"]!.AsArray().Select(c => c!["money"]!["agreed_revenue"]!.GetValue<decimal>()).ToList());
        }

        var most = await ListAsync(new { sort = "revenue", limit = 25 });
        most.Order.ShouldBe("by revenue, highest first");
        most.Revenue[0].ShouldBeGreaterThanOrEqualTo(10000m);
        most.Revenue.ShouldBeInOrder(SortDirection.Descending);

        var least = await ListAsync(new { sort = "revenue", lowest_first = true, limit = 25 });
        least.Order.ShouldBe("by revenue, lowest first");
        least.Revenue[0].ShouldBe(0m);
        least.Revenue.ShouldBeInOrder(SortDirection.Ascending);

        // the old name for it is refused with the fields there are, not ignored
        var (_, refused) = await CallAsync(superAdmin, "list_clients", new { sort = "revenue", reverse = true }, "Which client brings the most?");
        refused["message"]!.GetValue<string>().ShouldContain("lowest_first");
    }

    [Fact]
    public async Task The_exchange_rates_are_read_by_whoever_sees_the_money_or_sets_them()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        const string currency = "LBP";
        async Task AddAsync(decimal rate, DateOnly from) => await OkAsync(Client.PostJsonAsync("/api/exchange-rates",
            new { currency, ratePerUsd = rate, effectiveFrom = from.ToString("yyyy-MM-dd") }, superAdmin.AccessToken));
        await AddAsync(89_500m, Today.AddDays(-10));
        await AddAsync(89_700m, Today.AddDays(-2));

        var (_, read) = await CallAsync(superAdmin, "list_exchange_rates", new { currency }, "What rate do we use?");
        var rates = read["data"]!["currencies"]!.AsArray().ShouldHaveSingleItem()!;
        rates["rate_per_usd"]!.GetValue<decimal>().ShouldBe(89_700m);
        rates["since"]!.GetValue<string>().ShouldBe(Today.AddDays(-2).ToString("yyyy-MM-dd"));
        rates["rates"]!.AsArray().Select(r => r!["rate_per_usd"]!.GetValue<decimal>()).ShouldBe([89_700m, 89_500m]);
        rates["rates"]!.AsArray().ShouldAllBe(r => !r!["automatic"]!.GetValue<bool>());

        var admin = await DesignAdminAsync(superAdmin, PermissionCodes.FinancialView);
        (await CallAsync(admin, "list_exchange_rates", new { currency }, "What rate do we use?")).Result["data"]!["currencies"]!.AsArray().Count.ShouldBe(1);
        var plain = await DesignAdminAsync(superAdmin);
        Status((await CallAsync(plain, "list_exchange_rates", new { currency }, "What rate do we use?")).Result).ShouldBe("forbidden");
    }

    [Fact]
    public async Task A_projects_payment_history_BOA_team_hours_and_a_refused_change_are_read()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        await Work.SetDesignSettingsAsync(superAdmin.AccessToken);
        var architecture = await _steps.DesignDepartmentAsync();
        var structure = await _steps.CreateTeamAsync(superAdmin, DomainCodes.Design, "Structure");
        var (_, _, engineer) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Employee, DomainCodes.Design);
        await _steps.PutInTeamAsync(engineer.User.Id, structure.Id);
        var project = await DesignProjectAsync(superAdmin, architecture);

        var (_, history) = await CallAsync(superAdmin, "get_payment_history", new { project_id = project.Id }, "How did its payment change?");
        var first = history["data"]!["changes"]!.AsArray().ShouldHaveSingleItem()!;
        first["amount"]!.GetValue<decimal>().ShouldBe(10000m);
        first["previous_amount"].ShouldBeNull();

        await OkAsync(Client.PostJsonAsync($"/api/projects/{project.Id}/boa",
            new { date = Today.ToString("yyyy-MM-dd"), receipts = "Site survey", minutes = "Kick-off meeting", outsideScope = true }, superAdmin.AccessToken));
        var (_, boa) = await CallAsync(superAdmin, "get_project_boa", new { project_id = project.Id }, "What's on its BOA?");
        boa["data"]!["rows"]!.GetValue<int>().ShouldBe(1);
        boa["data"]!["outside_scope"]!.GetValue<int>().ShouldBe(1);
        boa["data"]!["latest"]![0]!["receipts"]!.GetValue<string>().ShouldBe("Site survey");

        var (_, team) = await CallAsync(superAdmin, "get_project_team", new { project_id = project.Id }, "Who worked on it?");
        team["data"]!["outside_scope_hours_all_time"]!.GetValue<decimal>().ShouldBe(0m);
        team["data"]!["activity_level"].ShouldNotBeNull();

        await (await Work.TryLogAsync(engineer.AccessToken, project.Id, WorkEntryTestSteps.HoursAgoOnOneDay(4, 45), 45))
            .ShouldFailWithAsync(422, ErrorCodes.DepartmentNotOnProject);
        var waitingId = await _steps.ScalarAsync<long>(
            "SELECT id FROM blocked_changes WHERE project_id = @p AND kind = 'work_entry_department'", ("@p", project.Id));
        var (_, change) = await CallAsync(superAdmin, "get_blocked_change", new { change_id = waitingId }, "What is that refused change?");
        change["data"]!["kind"]!.GetValue<string>().ShouldBe("work_entry_department");
        change["data"]!["status"]!.GetValue<string>().ShouldBe("pending");
        change["data"]!["project_id"]!.GetValue<long>().ShouldBe(project.Id);

        // the BOA is the super admins' own: an admin with financial access still can't read it
        var admin = await DesignAdminAsync(superAdmin, PermissionCodes.FinancialView);
        var (_, refused) = await CallAsync(admin, "get_project_boa", new { project_id = project.Id }, "What's on its BOA?");
        Status(refused).ShouldBe("forbidden");
    }

    [Fact]
    public async Task The_cash_books_opening_is_set_with_the_users_amount_and_reason_and_nothing_is_put_in_before_2027()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var (_, read) = await CallAsync(superAdmin, "get_company_cash", new { year = 2027 }, "What does the cash book open with?");
        read["data"]!["year"]!.GetValue<int>().ShouldBe(2027);

        var (_, guessed) = await CallAsync(superAdmin, "propose_company_cash",
            new { step = "opening", year = 2027, amount = 40000m, reason = "The accountant's closing figure" }, "Set 2027's opening");
        Message(guessed).ShouldContain("didn't give 40000");

        var (set, _) = await CallAsync(superAdmin, "propose_company_cash",
            new { step = "opening", year = 2027, amount = 31250m, reason = "The accountant's closing figure" },
            "Set 2027's opening to 31,250: the accountant's closing figure");
        var card = set.PendingAction.ShouldNotBeNull().Preview;
        card.Phrase.ShouldBe("31250");
        card.Changes.Single(c => c.Label == "Opening balance").After.ShouldBe("USD 31,250");
        card.Changes.Single(c => c.Label == "Reason").After.ShouldBe("The accountant's closing figure");

        await ConfirmAsync(superAdmin, set, "31250");
        var year = await OkAsync<CompanyCashYearResponse>(Client.GetAsync("/api/company/cash/2027", superAdmin.AccessToken));
        (year.Opening, year.OpeningSet, year.Reason).ShouldBe((31250m, true, "The accountant's closing figure"));

        // no money is put in before 2027: the cash book starts then
        var (_, early) = await CallAsync(superAdmin, "propose_company_cash",
            new { step = "add", amount = 5000m, day = "2026-12-01", reason = "Owner's money" }, "Record 5,000 the owner put in on 1 December 2026");
        Message(early).ShouldContain("1 January 2027");

        var admin = await DesignAdminAsync(superAdmin, PermissionCodes.FinancialView);
        var (_, refused) = await CallAsync(admin, "get_company_cash", new { year = 2027 }, "What does the cash book open with?");
        Status(refused).ShouldBe("forbidden");
    }

    [Fact]
    public async Task Who_is_invited_to_a_meeting_is_replaced_with_the_people_named_who_see_the_project()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var (_, _, designer) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Employee, DomainCodes.Design);
        var (_, _, builder) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Employee, DomainCodes.Execution);
        var project = await DesignProjectAsync(superAdmin);
        // 11:00 in Beirut, the day after tomorrow
        var start = DateTime.SpecifyKind(DateTime.UtcNow.Date.AddDays(2).AddHours(8), DateTimeKind.Utc);
        var meeting = await OkAsync<MeetingResponse>(Client.PostJsonAsync($"/api/projects/{project.Id}/meetings",
            new { startsAt = start, endsAt = start.AddHours(1), topic = "Kick-off" }, superAdmin.AccessToken));
        meeting.Attendees.ShouldBeEmpty();

        var (invite, _) = await CallAsync(superAdmin, "propose_update_meeting",
            new { project_id = project.Id, meeting_id = meeting.Id, invitee_ids = new[] { designer.User.Id } }, "Invite the designer to the kick-off");
        var card = invite.PendingAction.ShouldNotBeNull().Preview;
        var row = card.Changes.ShouldHaveSingleItem();
        (row.Label, row.Before).ShouldBe(("Invited", "nobody"));
        row.After.ShouldNotBe("nobody");
        (await OkAsync<List<MeetingResponse>>(Client.GetAsync($"/api/projects/{project.Id}/meetings", superAdmin.AccessToken)))
            .Single(m => m.Id == meeting.Id).Attendees.ShouldBeEmpty();

        await ConfirmAsync(superAdmin, invite);
        (await OkAsync<List<MeetingResponse>>(Client.GetAsync($"/api/projects/{project.Id}/meetings", superAdmin.AccessToken)))
            .Single(m => m.Id == meeting.Id).Attendees.Select(a => a.Id).ShouldBe([designer.User.Id]);

        // someone who doesn't see the project can't be invited
        var (_, refused) = await CallAsync(superAdmin, "propose_update_meeting",
            new { project_id = project.Id, meeting_id = meeting.Id, invitee_ids = new[] { builder.User.Id } }, "Invite the builder too");
        Message(refused).ShouldContain("can see this project");
    }

    [Fact]
    public async Task A_businesss_expense_categories_are_read_by_those_who_see_it_and_not_found_by_others()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var admin = await DesignAdminAsync(superAdmin);
        // every business keeps its fallback category, whatever another test renamed it to
        static JsonNode Fallback(JsonNode result) => result["data"]!.AsArray().Single(c => c!["code"]!.GetValue<string>() == "other")!;

        var (_, design) = await CallAsync(admin, "list_expense_categories", new { domain = "design" }, "What can a Design expense be filed under?");
        Fallback(design)["name"]!.GetValue<string>().ShouldNotBeNullOrWhiteSpace();
        // whether one can be removed is only for those who may change the list
        design["data"]!.AsArray().ShouldAllBe(c => c!["removable"] == null);

        var (_, forOwner) = await CallAsync(superAdmin, "list_expense_categories", new { domain = "execution" }, "And a site expense?");
        Fallback(forOwner)["removable"]!.GetValue<bool>().ShouldBeFalse();

        // Execution is a business a Design admin doesn't see
        var (_, hidden) = await CallAsync(admin, "list_expense_categories", new { domain = "execution" }, "And a site expense?");
        Status(hidden).ShouldBe("not_found");
    }

    [Fact]
    public async Task My_meetings_are_only_the_ones_the_user_set()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var admin = await DesignAdminAsync(superAdmin);
        var project = await DesignProjectAsync(superAdmin);
        // 11:00 in Beirut, the day after tomorrow
        var start = DateTime.SpecifyKind(DateTime.UtcNow.Date.AddDays(2).AddHours(8), DateTimeKind.Utc);
        var mine = await OkAsync<MeetingResponse>(Client.PostJsonAsync($"/api/projects/{project.Id}/meetings",
            new { startsAt = start, endsAt = start.AddHours(1), topic = "Site walk" }, superAdmin.AccessToken));
        var theirs = await OkAsync<MeetingResponse>(Client.PostJsonAsync($"/api/projects/{project.Id}/meetings",
            new { startsAt = start.AddHours(2), endsAt = start.AddHours(3), topic = "Drawings review" }, admin.AccessToken));
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        object Ask(bool? own) => new { project_id = project.Id, period = "custom", from = today.ToString("yyyy-MM-dd"), to = today.AddDays(7).ToString("yyyy-MM-dd"), mine = own };
        static long[] Ids(JsonNode result) => result["data"]!["meetings"]!.AsArray().Select(m => m!["id"]!.GetValue<long>()).Order().ToArray();

        var (_, all) = await CallAsync(superAdmin, "list_meetings", Ask(null), "Which meetings does this project have this week?");
        Ids(all).ShouldBe(new[] { mine.Id, theirs.Id }.Order().ToArray());

        var (_, own) = await CallAsync(superAdmin, "list_meetings", Ask(true), "Which meetings did I set on it?");
        Ids(own).ShouldBe([mine.Id]);

        var (_, admins) = await CallAsync(admin, "list_meetings", Ask(true), "Which meetings did I set on it?");
        Ids(admins).ShouldBe([theirs.Id]);
    }

    [Fact]
    public async Task The_client_form_is_filled_with_its_tag_country_source_and_a_WhatsApp_contact()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        api.Anthropic.Reset();
        api.Anthropic.Reply(
            FakeAnthropic.ToolUse("open_surface", new { surface = "new_client", domain = "design" }),
            FakeAnthropic.ToolUse("fill_form", new
            {
                form = "client",
                client = new
                {
                    name = "Rami Haddad", label = "Key account", country_code = "LB", source = "referral", phone = "+961 3 123 456",
                    phone_on_whatsapp = true, contact_label = "Office",
                },
            }),
            FakeAnthropic.Text("I've filled in the client. Check it and save."));
        var response = await Client.PostJsonAsync("/api/proton/messages",
            new { text = "Add Rami Haddad, a key account from Lebanon who came by referral, office WhatsApp +961 3 123 456" }, superAdmin.AccessToken);
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync());
        var reply = await response.ReadAsync<ProtonReplyResponse>();
        var fill = reply.UiCommands.Single(c => c.Type == ProtonUiCommandType.FillForm).Fill!.Client!;
        (fill.Label, fill.CountryCode, fill.Source, fill.PhoneOnWhatsapp, fill.ContactLabel).ShouldBe(("Key account", "LB", ClientSource.Referral, true, "Office"));

        var (_, wrong) = await CallAsync(superAdmin, "fill_form",
            new { form = "client", client = new { name = "Rami Haddad", country_code = "Lebanon", phone_on_whatsapp = true } }, "Add Rami from Lebanon");
        Status(wrong).ShouldBe("invalid");
        Message(wrong).ShouldContain("country_code");
        Message(wrong).ShouldContain("phone_on_whatsapp");
    }
}
