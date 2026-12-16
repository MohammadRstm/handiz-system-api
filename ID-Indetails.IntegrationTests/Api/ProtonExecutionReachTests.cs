using System.Net;
using System.Text.Json.Nodes;
using ID_Indetails.api.Constants;
using ID_Indetails.api.DTO.Response.Auth;
using ID_Indetails.api.DTO.Response.Common;
using ID_Indetails.api.DTO.Response.Execution;
using ID_Indetails.api.DTO.Response.Expenses;
using ID_Indetails.api.DTO.Response.Proton;
using ID_Indetails.api.DTO.Response.SiteExpenses;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Proton.Actions;
using Shouldly;

namespace ID_Indetails.IntegrationTests.Api;

/// <summary>
/// What Proton reaches on an Execution site beyond its first actions, with a scripted model and every family switched
/// on: each card is proposed with nothing changed, its Confirm goes through the real endpoint's rules, and a caller
/// without the permission, or a record they can't see, is refused.
/// </summary>
public class ProtonExecutionReachTests(ProtonAllActionsApiFactory api) : IClassFixture<ProtonAllActionsApiFactory>
{
    private readonly AuthTestSteps _steps = new(api);
    private HttpClient Client => _steps.Client;
    private ProjectTestSteps Projects => new(_steps);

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

    private async Task<ProtonActionOutcomeResponse> ConfirmAsync(AuthResponse who, ProtonReplyResponse reply)
    {
        var card = reply.PendingAction.ShouldNotBeNull();
        var response = await Client.PostJsonAsync($"/api/proton/actions/{card.Id}/confirm", new { reply.ConversationId }, who.AccessToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return await response.ReadAsync<ProtonActionOutcomeResponse>();
    }

    /// <summary>One read tool call on its own question: its result, the data under "data" or a refusal's "status".</summary>
    private async Task<JsonNode> CallAsync(AuthResponse who, string tool, object input)
    {
        api.Anthropic.Reset();
        api.Anthropic.Reply(FakeAnthropic.ToolUse(tool, input), FakeAnthropic.Text("Here it is."));
        var response = await Client.PostJsonAsync("/api/proton/messages", new { text = "Tell me about it" }, who.AccessToken);
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync());
        return JsonNode.Parse(api.Anthropic.ToolResults(1).Single()["content"]!.GetValue<string>())!;
    }

    private async Task<T> OkAsync<T>(Task<HttpResponseMessage> request)
    {
        var response = await request;
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync());
        return await response.ReadAsync<T>();
    }

    private static string Today() => WorkEntryTestSteps.CompanyDay(DateTime.UtcNow).ToString("yyyy-MM-dd");

    /// <summary>
    /// Regression: a category that isn't one of the business's reached the card and was refused only once the user
    /// confirmed it. It is now checked when the card is made, for a new site expense and a correction alike, and a
    /// category named the way the user says it is saved under its code.
    /// </summary>
    [Fact]
    public async Task A_site_expense_category_is_checked_before_the_card()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var site = await Projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Execution);
        var expenses = $"/api/projects/{site.Id}/site-expenses";

        var (refused, unknown) = await ProposeAsync(superAdmin, "propose_add_site_expenses",
            new { project_id = site.Id, items = new[] { new { name = "Sand", amount = 50m, category = "groceries" } } }, "Sand, 50");
        refused.PendingAction.ShouldBeNull();
        unknown["message"]!.GetValue<string>().ShouldContain("There is no expense category called groceries");
        unknown["message"]!.GetValue<string>().ShouldContain("materials");

        // its name as said, in any case, is its code
        var (card, _) = await ProposeAsync(superAdmin, "propose_add_site_expenses",
            new { project_id = site.Id, items = new[] { new { name = "Crane hire", amount = 80m, category = "Contractor" } } }, "The crane, 80");
        await ConfirmAsync(superAdmin, card);
        var crane = (await OkAsync<SiteExpenseListResponse>(Client.GetAsync(expenses, superAdmin.AccessToken))).Items.ShouldHaveSingleItem();
        crane.Category.ShouldBe("contractor");

        var (noFix, wrong) = await ProposeAsync(superAdmin, "propose_site_expense_step",
            new { project_id = site.Id, expense_id = crane.Id, step = "update", expense = new { category = "groceries" } }, "It was groceries");
        noFix.PendingAction.ShouldBeNull();
        wrong["message"]!.GetValue<string>().ShouldContain("There is no expense category called groceries");
        (await OkAsync<SiteExpenseListResponse>(Client.GetAsync(expenses, superAdmin.AccessToken))).Items.Single().Category.ShouldBe("contractor");
    }

    private const string Pocket = "/api/execution/pocket";

    private Task<PocketRequestResponse> AskPocketAsync(AuthResponse who, long siteId)
        => OkAsync<PocketRequestResponse>(Client.PostJsonAsync($"{Pocket}/requests", new { projectId = siteId }, who.AccessToken));

    private async Task<IReadOnlyList<PocketEntryResponse>> PocketEntriesAsync(AuthResponse who, long siteId)
        => (await OkAsync<PagedResponse<PocketEntryResponse>>(Client.GetAsync($"{Pocket}/entries?projectId={siteId}", who.AccessToken))).Items;

    /// <summary>
    /// Approving pays the amount the user gave, never the suggestion on its own; the card shows the pocket and the
    /// site's cash before and after, and nothing moves until the user confirms.
    /// </summary>
    [Fact]
    public async Task A_sites_request_for_pocket_money_is_paid_the_amount_the_user_gave()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var giver = await Projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Execution);
        await OkAsync<PocketResponse>(Client.PostJsonAsync($"{Pocket}/contributions", new { projectId = giver.Id, amount = 500m }, superAdmin.AccessToken));
        var site = await Projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Execution);
        var request = await AskPocketAsync(superAdmin, site.Id);

        var (noAmount, refused) = await ProposeAsync(superAdmin, "propose_pocket_decision",
            new { request_id = request.Id, decision = "approve", amount = 70m }, "Approve that request");
        noAmount.PendingAction.ShouldBeNull();
        refused["message"]!.GetValue<string>().ShouldContain("The user didn't give 70");

        var (card, _) = await ProposeAsync(superAdmin, "propose_pocket_decision",
            new { request_id = request.Id, decision = "approve", amount = 70m, note = "For the tiles" }, "Approve it and pay them 70");
        var preview = card.PendingAction.ShouldNotBeNull().Preview;
        preview.Title.ShouldBe($"Pay USD 70 from the pocket money to {site.Title}");
        preview.Phrase.ShouldBe("70");
        preview.Irreversible.ShouldBeTrue();
        preview.Changes.Select(c => c.Label).ShouldContain("Pocket money");
        // nothing received and nothing spent: the site's cash is what the pocket pays it
        preview.Changes.Single(c => c.Label == "Site cash profit").ShouldSatisfyAllConditions(c => c.Before.ShouldBe("USD 0"), c => c.After.ShouldBe("USD 70"));
        (await PocketEntriesAsync(superAdmin, site.Id)).ShouldBeEmpty();

        await ConfirmAsync(superAdmin, card);
        var payout = (await PocketEntriesAsync(superAdmin, site.Id)).ShouldHaveSingleItem();
        payout.ShouldSatisfyAllConditions(e => e.Kind.ShouldBe(PocketEntryKind.Payout), e => e.Amount.ShouldBe(-70m), e => e.RequestId.ShouldBe(request.Id));
        (await OkAsync<PocketResponse>(Client.GetAsync(Pocket, superAdmin.AccessToken))).Pending.ShouldNotContain(r => r.Id == request.Id);

        // decided once: a second card for it is refused before it is made
        var (again, decided) = await ProposeAsync(superAdmin, "propose_pocket_decision", new { request_id = request.Id, decision = "deny" }, "Deny it");
        again.PendingAction.ShouldBeNull();
        decided["message"]!.GetValue<string>().ShouldContain("No request with that id is waiting");
    }

    /// <summary>
    /// Denying pays nothing; a request decided in the app after the card was made isn't decided twice; money is for
    /// those who see it, in the domain that holds the pocket.
    /// </summary>
    [Fact]
    public async Task A_request_for_pocket_money_is_denied_once_and_only_by_those_who_see_it()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var (_, _, siteAdmin) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Admin, DomainCodes.Execution);
        var (_, _, designMoney) = await _steps.MoneyAdminAsync(superAdmin, DomainCodes.Design);
        var site = await Projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Execution);
        var first = await AskPocketAsync(superAdmin, site.Id);

        // decided in the app after the card was made: the card is refused, not applied again
        var (stale, _) = await ProposeAsync(superAdmin, "propose_pocket_decision", new { request_id = first.Id, decision = "deny" }, "Deny it");
        stale.PendingAction.ShouldNotBeNull().Preview.ShouldSatisfyAllConditions(
            p => p.Title.ShouldBe($"Deny {site.Title}'s request for pocket money"),
            p => p.Irreversible.ShouldBeTrue(),
            p => p.Confirm.ShouldBe(ProtonConfirm.TwoStep));
        await OkAsync<PocketRequestResponse>(Client.PostJsonAsync($"{Pocket}/requests/{first.Id}/deny", new { }, superAdmin.AccessToken));
        await (await Client.PostJsonAsync($"/api/proton/actions/{stale.PendingAction!.Id}/confirm", new { stale.ConversationId }, superAdmin.AccessToken))
            .ShouldFailWithAsync(422, ErrorCodes.ProtonActionStale);

        var second = await AskPocketAsync(superAdmin, site.Id);
        // a denial pays nothing: an amount with it is refused
        var (_, withAmount) = await ProposeAsync(superAdmin, "propose_pocket_decision", new { request_id = second.Id, decision = "deny", amount = 10m }, "Deny it, 10");
        withAmount["message"]!.GetValue<string>().ShouldContain("leave the amount out");
        // an Execution admin without financial:view, and someone who sees money only in Design
        (await CallAsync(siteAdmin, "propose_pocket_decision", new { request_id = second.Id, decision = "deny" }))["status"]!.GetValue<string>().ShouldBe("forbidden");
        (await CallAsync(designMoney, "propose_pocket_decision", new { request_id = second.Id, decision = "deny" }))["status"]!.GetValue<string>().ShouldBe("not_found");

        var (card, _) = await ProposeAsync(superAdmin, "propose_pocket_decision",
            new { request_id = second.Id, decision = "deny", note = "Raise the price instead" }, "Deny it: raise the price instead");
        await ConfirmAsync(superAdmin, card);
        (await OkAsync<PocketResponse>(Client.GetAsync(Pocket, superAdmin.AccessToken))).Pending.ShouldNotContain(r => r.Id == second.Id);
        (await _steps.ScalarAsync<string>("SELECT decision_note FROM pocket_requests WHERE id = @id", ("@id", second.Id))).ShouldBe("Raise the price instead");
        (await PocketEntriesAsync(superAdmin, site.Id)).ShouldBeEmpty();
    }

    /// <summary>A site asks with no amount (the app suggests one); a site waiting already, a Design project or another domain's site is refused.</summary>
    [Fact]
    public async Task A_site_asks_the_pocket_money_for_money_once_at_a_time()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var (_, _, siteAdmin) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Admin, DomainCodes.Execution);
        var (_, _, designMoney) = await _steps.MoneyAdminAsync(superAdmin, DomainCodes.Design);
        var site = await Projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Execution);
        var design = await Projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Design);

        var (card, _) = await ProposeAsync(superAdmin, "propose_pocket_request",
            new { project_id = site.Id, note = "Tiles came in dearer" }, "Ask the pocket for money for it, tiles came in dearer");
        card.PendingAction.ShouldNotBeNull().Preview.Title.ShouldBe($"Ask the pocket money for money for {site.Title}");
        (await OkAsync<PocketResponse>(Client.GetAsync(Pocket, superAdmin.AccessToken))).Pending.ShouldNotContain(r => r.Project.Id == site.Id);

        await ConfirmAsync(superAdmin, card);
        var made = (await OkAsync<PocketResponse>(Client.GetAsync(Pocket, superAdmin.AccessToken))).Pending.Single(r => r.Project.Id == site.Id);
        made.ShouldSatisfyAllConditions(r => r.Note.ShouldBe("Tiles came in dearer"), r => r.RequestedBy!.Id.ShouldBe(superAdmin.User.Id));

        var (_, waiting) = await ProposeAsync(superAdmin, "propose_pocket_request", new { project_id = site.Id }, "Ask again");
        waiting["message"]!.GetValue<string>().ShouldContain($"already has a request waiting (request {made.Id})");
        var (_, notASite) = await ProposeAsync(superAdmin, "propose_pocket_request", new { project_id = design.Id }, "Ask for it");
        notASite["message"]!.GetValue<string>().ShouldContain("Only an Execution client site");
        (await CallAsync(siteAdmin, "propose_pocket_request", new { project_id = site.Id }))["status"]!.GetValue<string>().ShouldBe("forbidden");
        (await CallAsync(designMoney, "propose_pocket_request", new { project_id = site.Id }))["status"]!.GetValue<string>().ShouldBe("not_found");
    }

    private async Task<IReadOnlyList<SupervisionWithdrawalResponse>> SupervisionTakenAsync(AuthResponse who, long siteId)
        => await OkAsync<IReadOnlyList<SupervisionWithdrawalResponse>>(Client.GetAsync($"/api/projects/{siteId}/supervision-withdrawals", who.AccessToken));

    /// <summary>
    /// Supervision taken is recorded with the amount the user gave, at most what is left, never on a future day, and a
    /// mistake is removed by its id (which get_site_account now gives), with a card that says it can't be put back.
    /// </summary>
    [Fact]
    public async Task Supervision_taken_is_recorded_and_removed_on_a_card()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var (_, _, siteAdmin) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Admin, DomainCodes.Execution);
        var (_, _, designMoney) = await _steps.MoneyAdminAsync(superAdmin, DomainCodes.Design);
        var site = await Projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Execution);
        await _steps.ExecuteAsync("UPDATE projects SET supervision_rate = 0.1 WHERE id = @id", ("@id", site.Id));

        var (_, unsaid) = await ProposeAsync(superAdmin, "propose_supervision_taken", new { project_id = site.Id, step = "record", amount = 40m }, "Record the supervision we took");
        unsaid["message"]!.GetValue<string>().ShouldContain("The user didn't give 40");
        var tomorrow = WorkEntryTestSteps.CompanyDay(DateTime.UtcNow).AddDays(1).ToString("yyyy-MM-dd");
        var (_, future) = await ProposeAsync(superAdmin, "propose_supervision_taken", new { project_id = site.Id, step = "record", amount = 40m, taken_on = tomorrow }, "We took 40");
        future["message"]!.GetValue<string>().ShouldContain("future date");
        var (_, tooMuch) = await ProposeAsync(superAdmin, "propose_supervision_taken", new { project_id = site.Id, step = "record", amount = 150m }, "We took 150");
        tooMuch["message"]!.GetValue<string>().ShouldContain("Only 100.00 USD of the supervision is left");

        var (card, _) = await ProposeAsync(superAdmin, "propose_supervision_taken",
            new { project_id = site.Id, step = "record", amount = 40m, note = "First part" }, "We took 40 of the supervision, first part");
        var preview = card.PendingAction.ShouldNotBeNull().Preview;
        preview.Title.ShouldBe($"Record USD 40 of supervision taken from {site.Title}");
        preview.Phrase.ShouldBe("40");
        preview.Changes.Single(c => c.Label == "Supervision left").ShouldSatisfyAllConditions(c => c.Before.ShouldBe("USD 100"), c => c.After.ShouldBe("USD 60"));
        preview.Note!.ShouldContain("Not a cost");
        (await SupervisionTakenAsync(superAdmin, site.Id)).ShouldBeEmpty();

        await ConfirmAsync(superAdmin, card);
        var taken = (await SupervisionTakenAsync(superAdmin, site.Id)).ShouldHaveSingleItem();
        taken.ShouldSatisfyAllConditions(t => t.AmountUsd.ShouldBe(40m), t => t.Note.ShouldBe("First part"));
        (await CallAsync(superAdmin, "get_site_account", new { project_id = site.Id }))["data"]!["supervision_taken"]!.AsArray()
            .ShouldHaveSingleItem()!["id"]!.GetValue<long>().ShouldBe(taken.Id);

        // recording payments isn't held by an Execution admin; someone with Design's money doesn't see the site
        (await CallAsync(siteAdmin, "propose_supervision_taken", new { project_id = site.Id, step = "remove", withdrawal_id = taken.Id }))["status"]!.GetValue<string>().ShouldBe("forbidden");
        (await CallAsync(designMoney, "propose_supervision_taken", new { project_id = site.Id, step = "remove", withdrawal_id = taken.Id }))["status"]!.GetValue<string>().ShouldBe("not_found");
        var (_, unknown) = await ProposeAsync(superAdmin, "propose_supervision_taken", new { project_id = site.Id, step = "remove", withdrawal_id = taken.Id + 100_000 }, "Remove it");
        unknown["message"]!.GetValue<string>().ShouldContain("has no supervision taken with that id");

        var (remove, _) = await ProposeAsync(superAdmin, "propose_supervision_taken", new { project_id = site.Id, step = "remove", withdrawal_id = taken.Id }, "Remove that, it was a mistake");
        remove.PendingAction.ShouldNotBeNull().Preview.ShouldSatisfyAllConditions(
            p => p.Irreversible.ShouldBeTrue(),
            p => p.Phrase.ShouldBe("40"),
            p => p.Changes.Single(c => c.Label == "Supervision left").After.ShouldBe("USD 100"));
        await ConfirmAsync(superAdmin, remove);
        (await SupervisionTakenAsync(superAdmin, site.Id)).ShouldBeEmpty();
    }

    private async Task<IReadOnlyList<long>> StaffOfAsync(AuthResponse who, long siteId)
        => ((await OkAsync<ID_Indetails.api.DTO.Response.Projects.ProjectResponse>(Client.GetAsync($"/api/projects/{siteId}", who.AccessToken))).Staff ?? [])
            .Select(s => s.Id).ToList();

    /// <summary>People are put on and taken off a site by name on the card; a site may be left with none; only active Execution employees oversee one.</summary>
    [Fact]
    public async Task A_sites_staff_are_changed_on_a_card_that_names_them()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var (_, _, staffer) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Employee, DomainCodes.Execution);
        var (_, _, designer) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Employee, DomainCodes.Design);
        var (_, _, designAdmin) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Admin, DomainCodes.Design);
        var other = await Projects.SiteStaffAsync();
        var site = await Projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Execution, staffIds: [staffer.User.Id]);

        var (card, _) = await ProposeAsync(superAdmin, "propose_site_staff", new { project_id = site.Id, add = new[] { other }, remove = new[] { staffer.User.Id } });
        var preview = card.PendingAction.ShouldNotBeNull().Preview;
        preview.Title.ShouldBe($"Change who oversees {site.Title}");
        preview.Changes.Single(c => c.Label == "Put on").After.ShouldBe("Site Staff");
        preview.Changes.Single(c => c.Label == "Taken off").After.ShouldBe("Test employee");
        preview.Changes.Single(c => c.Label == "Site staff").ShouldSatisfyAllConditions(c => c.Before.ShouldBe("Test employee"), c => c.After.ShouldBe("Site Staff"));
        (await StaffOfAsync(superAdmin, site.Id)).ShouldBe([staffer.User.Id]);

        await ConfirmAsync(superAdmin, card);
        (await StaffOfAsync(superAdmin, site.Id)).ShouldBe([other]);

        // only an active Execution employee oversees a site
        var (_, wrong) = await ProposeAsync(superAdmin, "propose_site_staff", new { project_id = site.Id, add = new[] { designer.User.Id } });
        wrong["message"]!.GetValue<string>().ShouldContain("isn't an active Execution employee");
        var (_, already) = await ProposeAsync(superAdmin, "propose_site_staff", new { project_id = site.Id, add = new[] { other } });
        already["message"]!.GetValue<string>().ShouldContain("already oversees");
        // a site employee doesn't edit projects; Design's admin doesn't see the site
        (await CallAsync(staffer, "propose_site_staff", new { project_id = site.Id, remove = new[] { other } }))["status"]!.GetValue<string>().ShouldBe("forbidden");
        (await CallAsync(designAdmin, "propose_site_staff", new { project_id = site.Id, remove = new[] { other } }))["status"]!.GetValue<string>().ShouldBe("not_found");

        // a site may be left with no staff
        var (none, _) = await ProposeAsync(superAdmin, "propose_site_staff", new { project_id = site.Id, remove = new[] { other } });
        none.PendingAction.ShouldNotBeNull().Preview.Changes.Single(c => c.Label == "Site staff").After.ShouldBe("none");
        await ConfirmAsync(superAdmin, none);
        (await StaffOfAsync(superAdmin, site.Id)).ShouldBeEmpty();
    }

    private async Task<IReadOnlyList<SiteLogResponse>> MyLogsAsync(AuthResponse who, long siteId)
        => (await OkAsync<PagedResponse<SiteLogResponse>>(Client.GetAsync($"/api/me/site-logs?projectId={siteId}", who.AccessToken))).Items;

    /// <summary>
    /// A daily log is always the user's own: written for today on a site they oversee, corrected only by them until
    /// midnight of its day, and never on a site they aren't on.
    /// </summary>
    [Fact]
    public async Task A_daily_log_is_written_and_corrected_as_the_users_own_on_its_day()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var (_, _, staffer) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Employee, DomainCodes.Execution);
        var (_, _, colleague) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Employee, DomainCodes.Execution);
        var (_, _, designer) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Employee, DomainCodes.Design);
        var site = await Projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Execution, staffIds: [staffer.User.Id, colleague.User.Id]);
        var elsewhere = await Projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Execution);

        const string first = "Poured the slab on level 2.";
        var (card, _) = await ProposeAsync(staffer, "propose_site_log", new { project_id = site.Id, text = first }, "Log that we poured the slab on level 2.");
        card.PendingAction.ShouldNotBeNull().Preview.ShouldSatisfyAllConditions(
            p => p.Title.ShouldBe($"Write today's daily log for {site.Title}"),
            p => p.Changes.Single(c => c.Label == "Log").After.ShouldBe(first));
        (await MyLogsAsync(staffer, site.Id)).ShouldBeEmpty();

        await ConfirmAsync(staffer, card);
        var log = (await MyLogsAsync(staffer, site.Id)).ShouldHaveSingleItem();
        log.Body.ShouldBe(first);

        const string fixedText = "Poured the slab on level 2 and the stairs.";
        var (fix, _) = await ProposeAsync(staffer, "propose_site_log", new { log_id = log.Id, text = fixedText }, "Add that we did the stairs too.");
        fix.PendingAction.ShouldNotBeNull().Preview.Changes.Single(c => c.Label == "Log").ShouldSatisfyAllConditions(c => c.Before.ShouldBe(first), c => c.After.ShouldBe(fixedText));
        await ConfirmAsync(staffer, fix);
        (await MyLogsAsync(staffer, site.Id)).Single().Body.ShouldBe(fixedText);

        // someone else's log isn't theirs to change, and after its day a log stands
        var (_, notTheirs) = await ProposeAsync(colleague, "propose_site_log", new { log_id = log.Id, text = "Nothing happened." }, "Say nothing happened.");
        notTheirs["message"]!.GetValue<string>().ShouldContain("No log the user wrote today has that id");
        await _steps.ExecuteAsync("UPDATE site_logs SET created_at = DATE_SUB(created_at, INTERVAL 2 DAY) WHERE id = @id", ("@id", log.Id));
        var (_, stands) = await ProposeAsync(staffer, "propose_site_log", new { log_id = log.Id, text = first }, "Put it back.");
        stands["message"]!.GetValue<string>().ShouldContain("After that it stands");

        // only a site's own staff write its logs, and Design's staff write none
        (await CallAsync(staffer, "propose_site_log", new { project_id = elsewhere.Id, text = first }))["status"]!.GetValue<string>().ShouldBe("forbidden");
        (await CallAsync(designer, "propose_site_log", new { project_id = site.Id, text = first }))["status"]!.GetValue<string>().ShouldBe("forbidden");
    }

    private Task<IReadOnlyList<ExpenseCategoryResponse>> CategoriesAsync(AuthResponse who)
        => OkAsync<IReadOnlyList<ExpenseCategoryResponse>>(Client.GetAsync("/api/expense-categories?domain=execution", who.AccessToken));

    /// <summary>
    /// Execution's expense categories are added, renamed, reordered and removed on cards; "Other" and a category in
    /// use stay; only those who set money change them, in a business they see.
    /// </summary>
    [Fact]
    public async Task Expense_categories_are_changed_on_cards_and_one_in_use_stays()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var (_, _, siteAdmin) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Admin, DomainCodes.Execution);
        var (_, _, designMoney) = await _steps.MoneyAdminAsync(superAdmin, DomainCodes.Design);
        var word = Guid.NewGuid().ToString("N")[..6];
        var name = $"Tiles {word}";
        var renamed = $"Tiling {word}";

        var (add, _) = await ProposeAsync(superAdmin, "propose_expense_category", new { domain = "execution", step = "add", name }, $"Add a category called {name}");
        add.PendingAction.ShouldNotBeNull().Preview.Title.ShouldBe($"Add the expense category {name} to Execution");
        (await CategoriesAsync(superAdmin)).ShouldNotContain(c => c.Name == name);
        await ConfirmAsync(superAdmin, add);
        var added = (await CategoriesAsync(superAdmin)).Single(c => c.Name == name);

        var (rename, _) = await ProposeAsync(superAdmin, "propose_expense_category", new { domain = "execution", step = "rename", category = name, name = renamed }, $"Call it {renamed}");
        rename.PendingAction.ShouldNotBeNull().Preview.Changes.Single().ShouldSatisfyAllConditions(c => c.Before.ShouldBe(name), c => c.After.ShouldBe(renamed));
        await ConfirmAsync(superAdmin, rename);
        (await CategoriesAsync(superAdmin)).Single(c => c.Id == added.Id).ShouldSatisfyAllConditions(c => c.Name.ShouldBe(renamed), c => c.Code.ShouldBe(added.Code));

        // a new order names every one; the order is put back after, since other tests share the categories
        var before = await CategoriesAsync(superAdmin);
        var (order, _) = await ProposeAsync(superAdmin, "propose_expense_category",
            new { domain = "execution", step = "order", order = before.Select(c => c.Name).Reverse().ToArray() }, "Reverse their order");
        await ConfirmAsync(superAdmin, order);
        (await CategoriesAsync(superAdmin)).Select(c => c.Id).ShouldBe(before.Select(c => c.Id).Reverse());
        await OkAsync<IReadOnlyList<ExpenseCategoryResponse>>(Client.PutJsonAsync("/api/expense-categories/order",
            new { domain = "execution", ids = before.Select(c => c.Id).ToArray() }, superAdmin.AccessToken));
        var (_, partial) = await ProposeAsync(superAdmin, "propose_expense_category", new { domain = "execution", step = "order", order = new[] { renamed } }, "Put it first");
        partial["message"]!.GetValue<string>().ShouldContain("Give every one of Execution's categories once");

        var spare = await OkAsync<ExpenseCategoryResponse>(Client.PostJsonAsync("/api/expense-categories", new { domain = "execution", name = $"Spare {word}" }, superAdmin.AccessToken));
        var (remove, _) = await ProposeAsync(superAdmin, "propose_expense_category", new { domain = "execution", step = "remove", category = spare.Name }, "Remove the spare one");
        remove.PendingAction.ShouldNotBeNull().Preview.ShouldSatisfyAllConditions(p => p.Phrase.ShouldBe(spare.Name), p => p.Irreversible.ShouldBeTrue());
        await ConfirmAsync(superAdmin, remove);
        (await CategoriesAsync(superAdmin)).ShouldNotContain(c => c.Id == spare.Id);

        // "Other" and a category an expense uses stay
        var (_, other) = await ProposeAsync(superAdmin, "propose_expense_category", new { domain = "execution", step = "remove", category = "other" }, "Remove other");
        other["message"]!.GetValue<string>().ShouldContain("fallback");
        var site = await Projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Execution);
        await OkAsync<object>(Client.PostJsonAsync($"/api/projects/{site.Id}/site-expenses",
            new { items = new[] { new { name = "Floor tiles", amount = 30m, category = added.Code, spentOn = Today() } } }, superAdmin.AccessToken));
        var (_, inUse) = await ProposeAsync(superAdmin, "propose_expense_category", new { domain = "execution", step = "remove", category = renamed }, "Remove it");
        inUse["message"]!.GetValue<string>().ShouldContain("can't be removed");

        (await CallAsync(siteAdmin, "propose_expense_category", new { domain = "execution", step = "add", name = "Nope" }))["status"]!.GetValue<string>().ShouldBe("forbidden");
        (await CallAsync(designMoney, "propose_expense_category", new { domain = "execution", step = "add", name = "Nope" }))["status"]!.GetValue<string>().ShouldBe("not_found");
    }

    /// <summary>
    /// The site reads that were missing: its cash week by week (money, so financial:view), a long BOQ read past its
    /// first 100 lines, every change to the crew defaults, and the pocket money's movements by kind and words.
    /// </summary>
    [Fact]
    public async Task The_site_reads_reach_its_weeks_a_long_boq_the_crew_history_and_the_pockets_movements()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var (_, _, siteAdmin) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Admin, DomainCodes.Execution);
        var (_, _, designAdmin) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Admin, DomainCodes.Design);
        var site = await Projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Execution);

        var timeline = (await CallAsync(superAdmin, "get_site_money_timeline", new { project_id = site.Id, weeks = 2 }))["data"]!;
        timeline["currency"]!.GetValue<string>().ShouldBe("USD");
        timeline["shown"]!.AsArray().Count.ShouldBe(Math.Min(2, timeline["weeks"]!.GetValue<int>()));
        timeline["projection"]!["state"].ShouldNotBeNull();
        (await CallAsync(siteAdmin, "get_site_money_timeline", new { project_id = site.Id }))["status"]!.GetValue<string>().ShouldBe("forbidden");
        (await CallAsync(designAdmin, "get_site_money_timeline", new { project_id = site.Id }))["status"]!.GetValue<string>().ShouldBe("forbidden");

        var boqSteps = new BoqTestSteps(_steps);
        var boq = await boqSteps.CreateAsync(superAdmin.AccessToken, site.Id);
        await boqSteps.SaveAsync(superAdmin.AccessToken, boq.Id,
            [BoqTestSteps.Line("Excavation", 10, 5), BoqTestSteps.Line("Concrete", 4, 80), BoqTestSteps.Line("Tiling", 20, 12)]);
        var rest = (await CallAsync(superAdmin, "get_boq", new { boq_id = boq.Id, offset = 2 }))["data"]!;
        rest["lines"]!.GetValue<int>().ShouldBe(3);
        rest["lines_skipped"]!.GetValue<int>().ShouldBe(2);
        rest["lines_shown"]!.AsArray().ShouldHaveSingleItem()!["description"]!.GetValue<string>().ShouldBe("Tiling");

        await OkAsync<object>(Client.PostJsonAsync($"/api/projects/{site.Id}/labour-defaults", new { workers = 5, dailyPay = 30m }, superAdmin.AccessToken));
        await OkAsync<object>(Client.PostJsonAsync($"/api/projects/{site.Id}/labour-defaults", new { workers = 6, dailyPay = 35m }, superAdmin.AccessToken));
        var history = await OkAsync<ID_Indetails.api.DTO.Response.Labour.LabourDefaultsResponse>(Client.GetAsync($"/api/projects/{site.Id}/labour-defaults", superAdmin.AccessToken));
        var labour = (await CallAsync(superAdmin, "get_labour", new { project_id = site.Id }))["data"]!;
        labour["defaults_history"]!.AsArray().Count.ShouldBe(history.History.Count);
        labour["defaults_history"]![0]!["workers"]!.GetValue<int>().ShouldBe(history.History[0].Workers);

        var word = Guid.NewGuid().ToString("N")[..8];
        await OkAsync<PocketResponse>(Client.PostJsonAsync($"{Pocket}/contributions", new { projectId = site.Id, amount = 100m, note = $"Spare {word}" }, superAdmin.AccessToken));
        await OkAsync<PocketResponse>(Client.PostJsonAsync($"{Pocket}/contributions", new { projectId = site.Id, amount = 50m }, superAdmin.AccessToken));
        var found = (await CallAsync(superAdmin, "get_pocket_money", new { search = word, kind = "contribution" }))["data"]!;
        found["movements"]!.GetValue<int>().ShouldBe(1);
        found["recent"]!.AsArray().ShouldHaveSingleItem()!["amount"]!.GetValue<decimal>().ShouldBe(100m);
        (await CallAsync(superAdmin, "get_pocket_money", new { project_id = site.Id, kind = "payout" }))["data"]!["movements"]!.GetValue<int>().ShouldBe(0);

        // someone's records are counts and labels: a site's amounts are never put beside a person
        await OkAsync<object>(Client.PostJsonAsync($"/api/projects/{site.Id}/site-expenses",
            new { items = new[] { new { name = $"Sand {word}", amount = 140.37m, category = "materials", spentOn = Today() } } }, siteAdmin.AccessToken));
        var theirs = (await CallAsync(superAdmin, "get_site_records", new { person_id = siteAdmin.User.Id }))["data"]!;
        theirs["site_expenses"]!.GetValue<int>().ShouldBe(1);
        theirs["sites"]!.AsArray().ShouldHaveSingleItem()!["site"]!["id"]!.GetValue<long>().ShouldBe(site.Id);
        theirs["recent"]!.AsArray().ShouldHaveSingleItem()!["label"]!.GetValue<string>().ShouldBe($"Sand {word}");
        // an amount no id or time of day can spell: "40" also matched a record made at 02:40
        theirs.ToJsonString().ShouldNotContain("140.37");
        (await CallAsync(siteAdmin, "get_my_site_records", new { }))["data"]!["site_expenses"]!.GetValue<int>().ShouldBe(1);
        (await CallAsync(designAdmin, "get_site_records", new { person_id = siteAdmin.User.Id }))["status"]!.GetValue<string>().ShouldBe("forbidden");
    }

    /// <summary>
    /// An internal draft is its author's: Proton submits it to the site, keeps what a pricing manager changed in it, and
    /// takes it back, each on a card; another person's draft doesn't exist for them, and an empty one or a client BOQ is refused.
    /// </summary>
    [Fact]
    public async Task An_internal_draft_is_submitted_kept_and_taken_back_by_its_author_on_cards()
    {
        var (_, _, author) = await _steps.ActiveSuperAdminAsync();
        var (_, _, manager) = await _steps.ActiveSuperAdminAsync();
        var site = await Projects.CreateProjectAsync(author.AccessToken, DomainCodes.Execution);
        var boqSteps = new BoqTestSteps(_steps);
        var draft = await boqSteps.CreateAsync(author.AccessToken, site.Id, kind: "internal");
        await boqSteps.SaveAsync(author.AccessToken, draft.Id, [BoqTestSteps.Line("Excavation", 10, 5), BoqTestSteps.Line("Concrete", 4, 80)], title: draft.Title);

        (await CallAsync(manager, "propose_boq", new { step = "submit", boq_id = draft.Id }))["status"]!.GetValue<string>().ShouldBe("not_found");
        var (submit, _) = await ProposeAsync(author, "propose_boq", new { step = "submit", boq_id = draft.Id });
        submit.PendingAction.ShouldNotBeNull().Preview.Title.ShouldBe($"Submit the internal draft ({draft.Title}) to {site.Title}");
        await ConfirmAsync(author, submit);
        (await boqSteps.GetAsync(author.AccessToken, draft.Id)).SubmittedAt.ShouldNotBeNull();

        var (_, nothing) = await ProposeAsync(author, "propose_boq", new { step = "keep", boq_id = draft.Id });
        nothing["message"]!.GetValue<string>().ShouldContain("nothing to keep");
        var current = await boqSteps.GetAsync(manager.AccessToken, draft.Id);
        await boqSteps.SaveAsync(manager.AccessToken, draft.Id,
            [BoqTestSteps.Line("Excavation", 12, 5, id: current.Lines[0].Id), BoqTestSteps.Line("Concrete", 4, 80, id: current.Lines[1].Id)],
            title: current.Title, updatedAt: current.UpdatedAt);
        var (keep, _) = await ProposeAsync(author, "propose_boq", new { step = "keep", boq_id = draft.Id });
        keep.PendingAction.ShouldNotBeNull().Preview.Changes.ShouldHaveSingleItem().After.ShouldContain("Excavation");
        await ConfirmAsync(author, keep);
        (await boqSteps.GetAsync(author.AccessToken, draft.Id)).Changes.ShouldBeEmpty();

        var (withdraw, _) = await ProposeAsync(author, "propose_boq", new { step = "withdraw_submission", boq_id = draft.Id });
        await ConfirmAsync(author, withdraw);
        (await boqSteps.GetAsync(author.AccessToken, draft.Id)).SubmittedAt.ShouldBeNull();
        var (_, again) = await ProposeAsync(author, "propose_boq", new { step = "keep", boq_id = draft.Id });
        again["message"]!.GetValue<string>().ShouldContain("isn't submitted");

        var empty = await boqSteps.CreateAsync(author.AccessToken, site.Id, kind: "internal");
        var (_, none) = await ProposeAsync(author, "propose_boq", new { step = "submit", boq_id = empty.Id });
        none["message"]!.GetValue<string>().ShouldContain("at least one line");
        var client = await boqSteps.CreateAsync(author.AccessToken, site.Id);
        var (_, notInternal) = await ProposeAsync(author, "propose_boq", new { step = "submit", boq_id = client.Id });
        notInternal["message"]!.GetValue<string>().ShouldContain("Only an internal draft");
    }
}
