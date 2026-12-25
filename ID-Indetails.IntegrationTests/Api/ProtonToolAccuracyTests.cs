using System.Text.Json.Nodes;
using ID_Indetails.api.Constants;
using ID_Indetails.api.DTO.Response.Auth;
using ID_Indetails.api.DTO.Response.Billing;
using ID_Indetails.api.DTO.Response.Finance;
using ID_Indetails.api.DTO.Response.Projects;
using Shouldly;

namespace ID_Indetails.IntegrationTests.Api;

/// <summary>
/// What Proton's analytical tools say of themselves, with a scripted model: a list that was cut says so, counts and adds
/// up everything it left out and gives the rest on request; a cost budget, a department's share of the price and profit
/// are kept apart; and unusual spending comes with the entries it is made of. Each with who may not read it.
/// </summary>
public class ProtonToolAccuracyTests(ProtonApiFactory api) : IClassFixture<ProtonApiFactory>
{
    private readonly AuthTestSteps _steps = new(api);
    private HttpClient Client => _steps.Client;
    private ProjectTestSteps Projects => new(_steps);

    private static DateOnly Today => WorkEntryTestSteps.CompanyDay(DateTime.UtcNow);

    private static string Day(DateOnly day) => day.ToString("yyyy-MM-dd");

    /// <summary>One tool call on its own question: what the model is given back (data, basis and datasets, or a refusal's status).</summary>
    private async Task<JsonNode> CallAsync(AuthResponse who, string tool, object input)
    {
        api.Anthropic.Reset();
        api.Anthropic.Reply(FakeAnthropic.ToolUse(tool, input), FakeAnthropic.Text("Here it is."));
        var response = await Client.PostJsonAsync("/api/proton/messages", new { text = "Tell me about it" }, who.AccessToken);
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync());
        return JsonNode.Parse(api.Anthropic.ToolResults(1).Single()["content"]!.GetValue<string>())!;
    }

    private async Task<JsonNode> DataAsync(AuthResponse who, string tool, object input) => (await CallAsync(who, tool, input))["data"]!;

    private async Task<string> StatusAsync(AuthResponse who, string tool, object input) => (await CallAsync(who, tool, input))["status"]!.GetValue<string>();

    private async Task OkAsync(Task<HttpResponseMessage> request)
    {
        var response = await request;
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync());
    }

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

    /// <summary>An invoice issued for <paramref name="amount"/> that fell due <paramref name="daysLate"/> days ago, with nothing paid.</summary>
    private async Task OverdueAsync(AuthResponse who, long projectId, decimal amount, int daysLate)
    {
        var draft = await Client.PostJsonAsync($"/api/projects/{projectId}/invoices",
            new { lines = new[] { new { description = "Design stage", amount } } }, who.AccessToken);
        ((int)draft.StatusCode).ShouldBe(201, await draft.Content.ReadAsStringAsync());
        var invoice = await draft.ReadAsync<InvoiceResponse>();
        await OkAsync(Client.PostEmptyAsync($"/api/invoices/{invoice.Id}/issue", who.AccessToken));
        await _steps.ExecuteAsync(
            "UPDATE invoices SET issued_at = DATE_SUB(UTC_TIMESTAMP(), INTERVAL @i DAY), due_at = DATE_SUB(UTC_TIMESTAMP(), INTERVAL @d DAY) WHERE id = @id",
            ("@i", daysLate + 30), ("@d", daysLate), ("@id", invoice.Id));
    }

    private Task ExpenseAsync(AuthResponse who, long projectId, string label, decimal amount, string category, DateOnly spentOn, string? note = null)
        => OkAsync(Client.PostJsonAsync($"/api/projects/{projectId}/expenses",
            new { label, amount, currency = "USD", category, spentOn = Day(spentOn), note }, who.AccessToken));

    private Task BudgetAsync(AuthResponse who, long projectId, params object[] lines)
        => OkAsync(Client.PutJsonAsync($"/api/projects/{projectId}/budget", new { reason = "Agreed scope", lines }, who.AccessToken));

    private static List<long> Ids(JsonNode data, string list, Func<JsonNode, JsonNode?> project)
        => data[list]!.AsArray().Select(i => project(i!)?.GetValue<long>()).OfType<long>().ToList();

    /// <summary>
    /// Regression (audit L16): the money follow-ups stopped at the dashboard's 6, so invoices past the sixth were never
    /// mentioned and nothing said there were more.
    /// </summary>
    [Fact]
    public async Task What_needs_attention_is_counted_whole_ranked_by_amount_and_lateness_and_read_to_the_end()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        await Projects.SetUpBillingAsync(superAdmin.AccessToken, DomainCodes.Design);
        var admin = await DesignAdminAsync(superAdmin);
        var older = await Projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Design, revenue: 50_000m);
        var bigger = await Projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Design, revenue: 50_000m);
        await OverdueAsync(superAdmin, older.Id, 1_000m, daysLate: 40);
        await OverdueAsync(superAdmin, bigger.Id, 10_000m, daysLate: 10);
        // created by someone who can't set money, so none has a payment agreed: seven more follow-ups, past the dashboard's six
        var unpriced = new List<long>();
        for (var i = 0; i < 7; i++)
        {
            unpriced.Add((await Projects.CreateProjectAsync(admin.AccessToken, DomainCodes.Design)).Id);
        }

        // the money follow-ups: a part says it is one, and the totals count what it left out
        var first = await DataAsync(superAdmin, "get_money_attention", new { domain = "design", limit = 5 });
        first["items"]!.AsArray().Count.ShouldBe(5);
        first["total"]!.GetValue<int>().ShouldBeGreaterThanOrEqualTo(9);
        first["truncated"]!.GetValue<bool>().ShouldBeTrue();
        first["next_offset"]!.GetValue<int>().ShouldBe(5);
        first["note"]!.GetValue<string>().ShouldContain("A part of the list");
        // 10,000 for 10 days presses more than 1,000 for 40
        Ids(first, "items", i => i["project_id"]).Take(2).ShouldBe([bigger.Id, older.Id]);
        var owed = first["totals"]!.AsArray().Single(t => t!["kind"]!.GetValue<string>() == "overdue_invoice")!;
        (owed["count"]!.GetValue<int>(), owed["projects"]!.GetValue<int>(), owed["usd"]!.GetValue<decimal>(), owed["largest_usd"]!.GetValue<decimal>(),
                owed["longest_days"]!.GetValue<int>())
            .ShouldBe((2, 2, 11_000m, 10_000m, 40));

        // the rest, from where it stopped, until nothing is left
        var seen = Ids(first, "items", i => i["project_id"]);
        for (var next = first["next_offset"]; next is not null;)
        {
            var page = await DataAsync(superAdmin, "get_money_attention", new { domain = "design", limit = 5, offset = next.GetValue<int>() });
            seen.AddRange(Ids(page, "items", i => i["project_id"]));
            next = page["next_offset"];
        }

        seen.Count.ShouldBe(first["total"]!.GetValue<int>());
        unpriced.ShouldBeSubsetOf(seen);

        // the dashboard keeps its six, in its own order
        var dashboard = await (await Client.GetAsync("/api/finance/design/attention", superAdmin.AccessToken)).ReadAsync<List<MoneyAttentionResponse>>();
        dashboard.Count.ShouldBe(6);
        dashboard.Take(2).Select(i => i.ProjectId).ShouldBe([older.Id, bigger.Id]);

        // everything that needs a look: the same totals, and its own part said
        var attention = await DataAsync(superAdmin, "get_attention", new { domain = "design", limit = 3 });
        attention["items"]!.AsArray().Count.ShouldBe(3);
        Ids(attention, "items", i => i["project"]?["id"]).Take(2).ShouldBe([bigger.Id, older.Id]);
        attention["truncated"]!.GetValue<bool>().ShouldBeTrue();
        attention["more"]!.GetValue<int>().ShouldBe(attention["total"]!.GetValue<int>() - 3);
        attention["totals"]!.AsArray().Single(t => t!["kind"]!.GetValue<string>() == "overdue_invoice")!["usd"]!.GetValue<decimal>().ShouldBe(11_000m);
        attention["totals"]!.AsArray().Single(t => t!["kind"]!.GetValue<string>() == "no_payment")!["count"]!.GetValue<int>().ShouldBeGreaterThanOrEqualTo(7);
        var rest = await DataAsync(superAdmin, "get_attention", new { domain = "design", limit = 15, offset = 3 });
        Ids(rest, "items", i => i["project"]?["id"]).Intersect(Ids(attention, "items", i => i["project"]?["id"])).ShouldBeEmpty();
        var past = await DataAsync(superAdmin, "get_attention", new { domain = "design", offset = 500 });
        past["items"]!.AsArray().ShouldBeEmpty();
        past["total"]!.GetValue<int>().ShouldBe(attention["total"]!.GetValue<int>());

        // the overdue invoices themselves, added up whatever part is listed
        var invoices = await DataAsync(superAdmin, "list_invoices", new { overdue = true, limit = 1 });
        invoices["total"]!.GetValue<int>().ShouldBe(2);
        invoices["truncated"]!.GetValue<bool>().ShouldBeTrue();
        var balance = invoices["balances"]!.AsArray().ShouldHaveSingleItem()!;
        (balance["overdue"]!.GetValue<decimal>(), balance["overdue_invoices"]!.GetValue<int>()).ShouldBe((11_000m, 2));
        var row = invoices["invoices"]!.AsArray().ShouldHaveSingleItem()!;
        (row["balance"]!.GetValue<decimal>(), row["days_overdue"]!.GetValue<int>()).ShouldBe((10_000m, 10));
        // told in words: Proton once called a list ranked another way "largest first"
        invoices["order"]!.GetValue<string>().ShouldBe("largest balance first");

        // money stays with whoever may see it: no amount and no money signal for a plain admin, and nothing for another business
        (await StatusAsync(admin, "get_money_attention", new { domain = "design" })).ShouldBe("forbidden");
        var plain = await CallAsync(admin, "get_attention", new { domain = "design" });
        plain["data"]!["totals"]!.AsArray().ShouldAllBe(t => t!["usd"] == null && t["kind"]!.GetValue<string>() != "overdue_invoice");
        plain["basis"]!["omitted"]!.ToJsonString().ShouldContain("financial:view");
        var viewer = await DesignAdminAsync(superAdmin, PermissionCodes.FinancialView);
        (await StatusAsync(viewer, "get_money_attention", new { domain = "execution" })).ShouldBe("not_found");
    }

    /// <summary>
    /// Regression (audit L15): "which projects are over budget?" had no tool but one call per project, and the risks'
    /// department rule answered it with another figure.
    /// </summary>
    [Fact]
    public async Task Every_projects_cost_budget_is_read_at_once_with_the_line_and_the_whole_kept_apart()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var department = await _steps.DesignDepartmentAsync();
        var lineOver = await Projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Design);
        await OkAsync(Client.PutJsonAsync($"/api/projects/{lineOver.Id}/departments", new { departmentIds = new[] { department } }, superAdmin.AccessToken));
        await BudgetAsync(superAdmin, lineOver.Id, new { teamId = department, amount = 3_000m }, new { category = "expenses", amount = 100m });
        await ExpenseAsync(superAdmin, lineOver.Id, "Printing", 150m, "other", Today);
        var near = await Projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Design);
        await BudgetAsync(superAdmin, near.Id, new { category = "expenses", amount = 1_000m });
        await ExpenseAsync(superAdmin, near.Id, "Model", 900m, "other", Today);
        var usedUp = await Projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Design);
        await BudgetAsync(superAdmin, usedUp.Id, new { category = "expenses", amount = 500m });
        await ExpenseAsync(superAdmin, usedUp.Id, "Survey", 500m, "other", Today);
        var without = await Projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Design);
        var site = await Projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Execution);
        await BudgetAsync(superAdmin, site.Id, new { category = "materials", amount = 100m });
        await OkAsync(Client.PostJsonAsync($"/api/projects/{site.Id}/site-expenses",
            new { items = new[] { new { name = "Cement", amount = 250m, category = "materials", spentOn = Day(Today) } } }, superAdmin.AccessToken));

        var all = await CallAsync(superAdmin, "get_budget_overview", new { limit = 25 });
        var data = all["data"]!;
        JsonNode Row(long id) => data["projects"]!.AsArray().Single(p => p!["project"]!["id"]!.GetValue<long>() == id)!;

        // a line over inside a budget that isn't
        var over = Row(lineOver.Id);
        over["overall"]!["standing"]!.GetValue<string>().ShouldBe("within");
        var line = over["lines"]!.AsArray().ShouldHaveSingleItem()!;
        (line["standing"]!.GetValue<string>(), line["amount"]!.GetValue<decimal>(), line["cost"]!.GetValue<decimal>(), line["left"]!.GetValue<decimal>(),
                line["used_pct"]!.GetValue<decimal>())
            .ShouldBe(("over", 100m, 150m, -50m, 150m));
        over["other_lines"]!.GetValue<int>().ShouldBe(1);
        Row(near.Id)["lines"]![0]!["standing"]!.GetValue<string>().ShouldBe("near");
        Row(usedUp.Id)["lines"]![0]!["standing"]!.GetValue<string>().ShouldBe("used_up");
        Row(site.Id)["overall"]!["standing"]!.GetValue<string>().ShouldBe("over");
        data["no_budget"]!.AsArray().ShouldContain(p => p!["id"]!.GetValue<long>() == without.Id);
        data["projects"]!.AsArray().ShouldNotContain(p => p!["project"]!["id"]!.GetValue<long>() == without.Id);

        // counted per business, never mixed; and it says what it isn't
        var design = data["totals"]!.AsArray().Single(t => t!["domain"]!.GetValue<string>() == DomainCodes.Design)!;
        (design["with_budget"]!.GetValue<int>(), design["over_in_total"]!.GetValue<int>(), design["with_a_line_over"]!.GetValue<int>(),
                design["over_on_lines"]!.GetValue<decimal>(), design["lines_used_up_or_near"]!.GetValue<int>())
            .ShouldBe((3, 0, 1, 50m, 2));
        data["totals"]!.AsArray().Single(t => t!["domain"]!.GetValue<string>() == DomainCodes.Execution)!["over_in_total"]!.GetValue<int>().ShouldBe(1);
        data["note"]!.GetValue<string>().ShouldContain("It isn't a department's share of the price");
        data.ToJsonString().ShouldNotContain("set_by");

        // the same figures as one project's own budget
        var own = await DataAsync(superAdmin, "get_project_budget", new { project_id = lineOver.Id });
        own["overall"]!.ToJsonString().ShouldBe(over["overall"]!.ToJsonString());
        own["lines"]!.AsArray().Single(l => l!["category"]?.GetValue<string>() == "expenses")!.ToJsonString().ShouldBe(line.ToJsonString());

        // a part says so, and goes on from where it stopped
        var part = await DataAsync(superAdmin, "get_budget_overview", new { domain = "design", limit = 1 });
        (part["total"]!.GetValue<int>(), part["truncated"]!.GetValue<bool>(), part["next_offset"]!.GetValue<int>()).ShouldBe((3, true, 1));
        part["projects"]![0]!["project"]!["id"]!.GetValue<long>().ShouldBe(lineOver.Id);
        var rest = await DataAsync(superAdmin, "get_budget_overview", new { domain = "design", offset = 1 });
        Ids(rest, "projects", p => p["project"]!["id"]).ShouldBe([usedUp.Id, near.Id]);
        rest["next_offset"].ShouldBeNull();

        // without financial:view it isn't offered and is refused; with it, another business reads as not found and never shows
        var plain = await DesignAdminAsync(superAdmin);
        (await StatusAsync(plain, "get_budget_overview", new { })).ShouldBe("forbidden");
        api.Anthropic.ToolsOffered(0).ShouldNotContain("get_budget_overview");
        var viewer = await DesignAdminAsync(superAdmin, PermissionCodes.FinancialView);
        (await StatusAsync(viewer, "get_budget_overview", new { domain = "execution" })).ShouldBe("not_found");
        var theirs = await DataAsync(viewer, "get_budget_overview", new { limit = 25 });
        theirs["totals"]!.AsArray().ShouldHaveSingleItem()!["domain"]!.GetValue<string>().ShouldBe(DomainCodes.Design);
        theirs.ToJsonString().ShouldNotContain(site.Title);
    }

    /// <summary>
    /// Regression (audit L8): a category's unusual month came with no entries behind it, and no tool could list a
    /// business's expenses, so the cause was guessed at.
    /// </summary>
    [Fact]
    public async Task An_unusual_month_of_spending_is_traced_to_its_entries_and_a_reason_only_where_one_is_written()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var one = await Projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Design, revenue: 90_000m);
        var two = await Projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Design, revenue: 90_000m);
        var month = new DateOnly(Today.Year, Today.Month, 1);
        for (var back = 1; back <= 8; back++)
        {
            await ExpenseAsync(superAdmin, one.Id, $"Taxi {back}", 500m, "travel", month.AddMonths(-back));
        }

        await ExpenseAsync(superAdmin, one.Id, "Flights", 3_000m, "travel", Today, "Client asked for the team on site");
        await ExpenseAsync(superAdmin, two.Id, "Hotel", 1_500m, "travel", Today);
        var site = await Projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Execution);
        await OkAsync(Client.PostJsonAsync($"/api/projects/{site.Id}/site-expenses",
            new { items = new[] { new { name = "Scaffolding", amount = 70m, supplier = "Georges Haddad", spentOn = Day(Today) } } }, superAdmin.AccessToken));

        // the anomaly has the entries it is made of, the biggest first, with the note where one was written
        var trends = await CallAsync(superAdmin, "analyze_expense_trends", new { domain = "design" });
        var spike = trends["data"]!["anomalies"]!.AsArray()
            .Single(a => a!["kind"]!.GetValue<string>() == "category_high" && a["category"]?.GetValue<string>() == "travel" && a["on"]!.GetValue<string>() == Day(month))!;
        (spike["expense_count"]!.GetValue<int>(), spike["expenses_usd"]!.GetValue<decimal>(), spike["usd"]!.GetValue<decimal>()).ShouldBe((2, 4_500m, 4_500m));
        var behind = spike["expenses"]!.AsArray();
        behind.Select(e => (e!["item"]!.GetValue<string>(), e["project_id"]!.GetValue<long>(), e["usd"]!.GetValue<decimal>(), e["note"]?.GetValue<string>()))
            .ShouldBe([("Flights", one.Id, 3_000m, "Client asked for the team on site"), ("Hotel", two.Id, 1_500m, null)]);
        trends["data"]!["note"]!.GetValue<string>().ShouldContain("no reason is recorded");

        // the same entries on their own, by period, category, project and words
        var entries = await CallAsync(superAdmin, "list_domain_expenses",
            new { domain = "design", category = "travel", spent_in = "custom", from = Day(month), to = Day(Today) });
        var data = entries["data"]!;
        (data["total"]!.GetValue<int>(), data["total_usd"]!.GetValue<decimal>(), data["truncated"]!.GetValue<bool>()).ShouldBe((2, 4_500m, false));
        data["by_project"]!.AsArray().Select(p => (p!["project_id"]!.GetValue<long>(), p["usd"]!.GetValue<decimal>())).ShouldBe([(one.Id, 3_000m), (two.Id, 1_500m)]);
        entries["basis"]!["period"].ShouldNotBeNull();
        (await DataAsync(superAdmin, "list_domain_expenses", new { domain = "design", category = "travel" }))["total"]!.GetValue<int>().ShouldBe(10);
        (await DataAsync(superAdmin, "list_domain_expenses", new { domain = "design", project_id = two.Id }))["expenses"]!.AsArray()
            .ShouldHaveSingleItem()!["item"]!.GetValue<string>().ShouldBe("Hotel");
        (await DataAsync(superAdmin, "list_domain_expenses", new { domain = "design", search = "team on site" }))["total"]!.GetValue<int>().ShouldBe(1);

        // a part says so, counts them all and goes on
        var part = await DataAsync(superAdmin, "list_domain_expenses", new { domain = "design", category = "travel", limit = 4 });
        (part["expenses"]!.AsArray().Count, part["total"]!.GetValue<int>(), part["total_usd"]!.GetValue<decimal>(), part["next_offset"]!.GetValue<int>())
            .ShouldBe((4, 10, 8_500m, 4));
        part["note"]!.GetValue<string>().ShouldContain("Never give these as all there is");
        var rest = await DataAsync(superAdmin, "list_domain_expenses", new { domain = "design", category = "travel", offset = 4 });
        rest["expenses"]!.AsArray().Count.ShouldBe(6);
        rest["next_offset"].ShouldBeNull();

        // a category no one used names the ones that were
        var none = await DataAsync(superAdmin, "list_domain_expenses", new { domain = "design", category = "trips" });
        none["total"]!.GetValue<int>().ShouldBe(0);
        none["note"]!.GetValue<string>().ShouldContain("travel");

        // one project's own list takes the same filters, and its totals follow them
        var own = await DataAsync(superAdmin, "list_expenses", new { project_id = one.Id, category = "travel", spent_in = "custom", from = Day(month), to = Day(Today) });
        own["total"]!.GetValue<int>().ShouldBe(1);
        own["totals"]!.AsArray().ShouldHaveSingleItem()!["total"]!.GetValue<decimal>().ShouldBe(3_000m);
        (await DataAsync(superAdmin, "list_expenses", new { project_id = one.Id, limit = 2 }))["next_offset"]!.GetValue<int>().ShouldBe(2);

        // a site's entries name no supplier, and a site is never found in Design's
        var onSite = await CallAsync(superAdmin, "list_domain_expenses", new { domain = "execution" });
        onSite["data"]!["expenses"]!.AsArray().ShouldContain(e => e!["item"]!.GetValue<string>() == "Scaffolding");
        onSite.ToJsonString().ShouldNotContain("Georges Haddad");
        (await DataAsync(superAdmin, "list_domain_expenses", new { domain = "design", project_id = site.Id }))["total"]!.GetValue<int>().ShouldBe(0);

        // the same gate as Financials' costs: financial:view, and only the businesses the user sees
        var plain = await DesignAdminAsync(superAdmin);
        (await StatusAsync(plain, "list_domain_expenses", new { domain = "design" })).ShouldBe("forbidden");
        api.Anthropic.ToolsOffered(0).ShouldNotContain("list_domain_expenses");
        var viewer = await DesignAdminAsync(superAdmin, PermissionCodes.FinancialView);
        (await StatusAsync(viewer, "list_domain_expenses", new { domain = "execution" })).ShouldBe("not_found");
        (await DataAsync(viewer, "list_domain_expenses", new { }))["domain"]!.GetValue<string>().ShouldBe(DomainCodes.Design);
    }
}
