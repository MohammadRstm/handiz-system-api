using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ID_Indetails.api.Constants;
using ID_Indetails.api.DTO.Response.Auth;
using ID_Indetails.api.DTO.Response.Company;
using ID_Indetails.api.DTO.Response.Finance;
using ID_Indetails.api.DTO.Response.Projects;
using ID_Indetails.api.DTO.Response.Reports;
using ID_Indetails.api.DTO.Response.TimeOff;
using ID_Indetails.api.Enums;
using Shouldly;

namespace ID_Indetails.IntegrationTests.Api;

/// <summary>
/// Proton's flexible analysis tools, with a scripted model: hours and money cut any way and followed over time, projects
/// set side by side like for like, what-ifs over a business, unusual hours and the hours ahead. Their totals are the
/// app's own reports', and each is refused, or leaves out what it may not show, for someone without the permission.
/// </summary>
public class ProtonFlexibleAnalysisTests(ProtonApiFactory api) : IClassFixture<ProtonApiFactory>
{
    private readonly AuthTestSteps _steps = new(api);
    private HttpClient Client => _steps.Client;
    private ProjectTestSteps Projects => new(_steps);
    private WorkEntryTestSteps Work => new(_steps);

    private static DateOnly Today => WorkEntryTestSteps.CompanyDay(DateTime.UtcNow);

    private static DateOnly ThisMonth => new(Today.Year, Today.Month, 1);

    private static string Day(DateOnly day) => day.ToString("yyyy-MM-dd");

    private async Task<JsonNode> CallAsync(AuthResponse who, string tool, object input)
    {
        api.Anthropic.Reset();
        api.Anthropic.Reply(FakeAnthropic.ToolUse(tool, input), FakeAnthropic.Text("Here it is."));
        var response = await Client.PostJsonAsync("/api/proton/messages", new { text = "Tell me about it" }, who.AccessToken);
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync());
        return JsonNode.Parse(api.Anthropic.ToolResults(1).Single()["content"]!.GetValue<string>())!;
    }

    private async Task<JsonNode> DataAsync(AuthResponse who, string tool, object input)
    {
        var result = await CallAsync(who, tool, input);
        return result["data"].ShouldNotBeNull(result.ToJsonString());
    }

    private async Task<string> StatusAsync(AuthResponse who, string tool, object input) => (await CallAsync(who, tool, input))["status"]!.GetValue<string>();

    private async Task OkAsync(Task<HttpResponseMessage> request)
    {
        var response = await request;
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync());
    }

    private async Task<AuthResponse> InviteAsync(AuthResponse superAdmin, string role, string domain = DomainCodes.Design, params string[] codes)
    {
        var (_, _, person) = await _steps.InviteAndAcceptAsync(superAdmin, role, domain);
        if (codes.Length > 0)
        {
            await OkAsync(Client.PutJsonAsync($"/api/users/{person.User.Id}/permissions",
                new { changes = codes.Select(code => new { code, action = "grant", reason = "Handles the money" }) }, superAdmin.AccessToken));
        }

        return person;
    }

    /// <summary>Work from 09:00 in Beirut, or an hour later, on <paramref name="day"/>.</summary>
    private Task LogAsync(AuthResponse who, long projectId, DateOnly day, int hours)
        => Work.InsertAsync(who.User.Id, projectId, $"{day:yyyy-MM-dd} 07:00:00", $"{day:yyyy-MM-dd} {7 + hours:00}:00:00");

    private Task ExpenseAsync(AuthResponse who, long projectId, decimal amount, DateOnly spentOn)
        => OkAsync(Client.PostJsonAsync($"/api/projects/{projectId}/expenses",
            new { label = "Printing", amount, currency = "USD", category = "other", spentOn = Day(spentOn) }, who.AccessToken));

    private Task ProgressAsync(AuthResponse who, long projectId, int progressPct)
        => OkAsync(Client.PutJsonAsync($"/api/projects/{projectId}/progress", new { progressPct }, who.AccessToken));

    private async Task DescribeAsync(AuthResponse who, ProjectResponse project, string type, decimal area)
    {
        var types = await (await Client.GetAsync("/api/project-types", who.AccessToken)).ReadAsync<List<ProjectTypeResponse>>();
        await OkAsync(Client.PutJsonAsync($"/api/projects/{project.Id}",
            new { title = project.Title, ownerId = project.Owner.Id, projectTypeId = types.Single(t => t.Name == type).Id, areaM2 = area }, who.AccessToken));
    }

    private static JsonNode Row(JsonNode data, string list, long id, string key = "id")
        => data[list]!.AsArray().Single(r => r![key]!.GetValue<long>() == id)!;

    private static decimal Number(JsonNode? node) => node!.GetValue<decimal>();

    /// <summary>Every property name anywhere in a JSON value, nested objects and arrays included.</summary>
    private static IEnumerable<string> PropertyNames(JsonNode? node) => node switch
    {
        JsonObject o => o.SelectMany(p => PropertyNames(p.Value).Prepend(p.Key)),
        JsonArray a => a.SelectMany(PropertyNames),
        _ => [],
    };

    [Fact]
    public async Task Hours_are_cut_by_client_split_by_project_and_followed_by_month_as_the_work_report_has_them()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var admin = await InviteAsync(superAdmin, RoleCodes.Admin);
        var anna = await InviteAsync(superAdmin, RoleCodes.Employee);
        var ben = await InviteAsync(superAdmin, RoleCodes.Employee);
        var villa = await Projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Design);
        var tower = await Projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Design);
        await LogAsync(anna, villa.Id, new DateOnly(2025, 3, 11), 4);
        await LogAsync(anna, villa.Id, new DateOnly(2025, 4, 8), 6);
        await LogAsync(ben, villa.Id, new DateOnly(2025, 4, 9), 2);
        await LogAsync(ben, tower.Id, new DateOnly(2025, 4, 10), 5);

        var spring = new { period = "custom", from = "2025-03-01", to = "2025-04-30" };
        var data = await DataAsync(admin, "analyze_hours", new { spring.period, spring.from, spring.to, group_by = "client", split_by = "person", interval = "month" });

        // the same hours as the work report itself
        var report = await (await Client.GetAsync("/api/reports/work?from=2025-03-01&to=2025-04-30", admin.AccessToken)).ReadAsync<WorkReportResponse>();
        Number(data["hours"]).ShouldBe(report.ByProject.Sum(p => p.Minutes) / 60m);
        Number(data["hours"]).ShouldBe(17m);
        (data["people"]!.GetValue<int>(), data["projects"]!.GetValue<int>(), data["entries"]!.GetValue<int>()).ShouldBe((2, 2, 4));
        data["intervals"]!.AsArray().Select(i => (i!["interval"]!.GetValue<string>(), Number(i["hours"]), i["whole"]!.GetValue<bool>()))
            .ShouldBe([("2025-03", 4m, true), ("2025-04", 13m, true)]);
        var client = Row(data, "rows", villa.Client!.Id);
        Number(client["hours"]).ShouldBe(12m);
        client["by_interval"]!.AsArray().Select(Number).ShouldBe([4m, 8m]);
        client["split"]!.AsArray().Select(p => (p!["id"]!.GetValue<long>(), Number(p["hours"]), p["share_pct"]!.GetValue<int>()))
            .ShouldBe([(anna.User.Id, 10m, 83), (ben.User.Id, 2m, 17)]);

        // each part over every row, so nobody adds the rows' parts up
        data["split_totals"]!.AsArray().Select(p => (p!["id"]!.GetValue<long>(), Number(p["hours"]), p["share_pct"]!.GetValue<int>()))
            .ShouldBe([(anna.User.Id, 10m, 59), (ben.User.Id, 7m, 41)]);

        // a part of the rows says so, and its totals stay whole; a filter narrows everything
        var part = await DataAsync(admin, "analyze_hours", new { spring.period, spring.from, spring.to, limit = 1 });
        (part["total"]!.GetValue<int>(), part["truncated"]!.GetValue<bool>(), Number(part["hours"])).ShouldBe((2, true, 17m));
        Number((await DataAsync(admin, "analyze_hours", new { spring.period, spring.from, spring.to, group_by = "none", person_id = ben.User.Id }))["hours"]).ShouldBe(7m);
        // everything ever logged starts where the work does
        var ever = await CallAsync(admin, "analyze_hours", new { all_time = true, group_by = "none", project_id = villa.Id, interval = "quarter" });
        ever["basis"]!["period"]!["from"]!.GetValue<string>().ShouldBe("2025-03-11");
        Number(ever["data"]!["hours"]).ShouldBe(12m);

        // what can't be read says why instead of guessing
        (await StatusAsync(admin, "analyze_hours", new { group_by = "none", split_by = "person" })).ShouldBeOneOf("invalid", "refused");
        (await StatusAsync(admin, "analyze_hours", new { period = "custom", from = "2020-01-01", to = "2025-01-01" })).ShouldBeOneOf("invalid", "refused");

        // hours, never money; and never a colleague's for an employee
        PropertyNames(data).ShouldNotContain(n => Regex.IsMatch(n, "cost|rate|usd|pay|salary", RegexOptions.IgnoreCase));
        (await StatusAsync(anna, "analyze_hours", new { })).ShouldBe("forbidden");
        api.Anthropic.ToolsOffered(0).ShouldNotContain("analyze_hours");
        var siteAdmin = await InviteAsync(superAdmin, RoleCodes.Admin, DomainCodes.Execution);
        (await StatusAsync(siteAdmin, "analyze_hours", new { })).ShouldNotBe("ok");
    }

    [Fact]
    public async Task Money_is_cut_by_client_and_followed_by_quarter_as_the_financials_have_it()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        await Projects.SetUpBillingAsync(superAdmin.AccessToken, DomainCodes.Design);
        var villa = await Projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Design, revenue: 50_000m);
        await OkAsync(Client.PostJsonAsync($"/api/projects/{villa.Id}/payments", new { amount = 4_000m, currency = "USD", receivedOn = "2025-02-12" }, superAdmin.AccessToken));
        await OkAsync(Client.PostJsonAsync($"/api/projects/{villa.Id}/payments", new { amount = 6_000m, currency = "USD", receivedOn = "2025-05-03" }, superAdmin.AccessToken));
        await ExpenseAsync(superAdmin, villa.Id, 1_500m, new DateOnly(2025, 5, 10));
        var viewer = await InviteAsync(superAdmin, RoleCodes.Admin, codes: PermissionCodes.FinancialView);

        var half = new { domain = "design", period = "custom", from = "2025-01-01", to = "2025-06-30" };
        var data = await DataAsync(viewer, "analyze_money", new { half.domain, half.period, half.from, half.to, interval = "quarter" });

        var summary = await (await Client.GetAsync("/api/finance/design/summary?from=2025-01-01&to=2025-06-30", viewer.AccessToken)).ReadAsync<FinanceSummaryResponse>();
        Number(data["received"]).ShouldBe(summary.Revenue);
        Number(data["cost"]).ShouldBe(summary.Cost.Total);
        data["intervals"]!.AsArray().Select(i => i!["interval"]!.GetValue<string>()).ShouldBe(["2025 Q1", "2025 Q2"]);
        data["intervals"]!.AsArray().Sum(i => Number(i!["received"])).ShouldBe(summary.Revenue);
        var moved = data["intervals"]!.AsArray()[1]!["since_the_one_before"]!;
        (Number(moved["received"]), Number(moved["cost"]), Number(moved["labour"]) + Number(moved["expenses"])).ShouldBe(
            (Number(data["intervals"]![1]!["received"]) - Number(data["intervals"]![0]!["received"]),
             Number(data["intervals"]![1]!["cost"]) - Number(data["intervals"]![0]!["cost"]),
             Number(moved["cost"])));
        var client = Row(data, "rows", villa.Client!.Id);
        (Number(client["received"]), Number(client["cost"]), Number(client["cash_profit"])).ShouldBe((10_000m, 1_500m, 8_500m));
        client["received_by_interval"]!.AsArray().Select(Number).ShouldBe([4_000m, 6_000m]);
        client["cash_profit_by_interval"]!.AsArray().Select(Number).ShouldBe([4_000m, 4_500m]);

        // by type: what nobody recorded is said, never guessed
        var byType = await DataAsync(viewer, "analyze_money", new { half.domain, half.period, half.from, half.to, group_by = "type" });
        byType["rows"]!.AsArray().Select(r => r!["name"]!.GetValue<string>()).ShouldContain("No type recorded");
        byType["note"]!.GetValue<string>().ShouldContain("never guess it");

        // money stays with whoever may see it, and in their business
        var admin = await InviteAsync(superAdmin, RoleCodes.Admin);
        (await StatusAsync(admin, "analyze_money", new { domain = "design" })).ShouldBe("forbidden");
        api.Anthropic.ToolsOffered(0).ShouldNotContain("analyze_money");
        (await StatusAsync(viewer, "analyze_money", new { domain = "execution" })).ShouldBe("not_found");
    }

    [Fact]
    public async Task A_running_project_is_set_beside_finished_ones_where_it_is_heading_and_only_with_ones_really_like_it()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var token = superAdmin.AccessToken;
        var anna = await InviteAsync(superAdmin, RoleCodes.Employee);
        var running = await Projects.CreateProjectAsync(token, DomainCodes.Design, revenue: 10_000m);
        var finished = await Projects.CreateProjectAsync(token, DomainCodes.Design, revenue: 9_000m);
        var office = await Projects.CreateProjectAsync(token, DomainCodes.Design, revenue: 10_000m);
        await DescribeAsync(superAdmin, running, "Villa", 400m);
        await DescribeAsync(superAdmin, finished, "Villa", 300m);
        await DescribeAsync(superAdmin, office, "Commercial", 400m);
        await LogAsync(anna, running.Id, new DateOnly(2025, 7, 8), 8);
        await LogAsync(anna, finished.Id, new DateOnly(2025, 7, 9), 10);
        await ExpenseAsync(superAdmin, running.Id, 1_000m, new DateOnly(2025, 7, 8));
        await ExpenseAsync(superAdmin, finished.Id, 1_800m, new DateOnly(2025, 7, 9));
        await ProgressAsync(superAdmin, running.Id, 40);
        await OkAsync(Client.PostEmptyAsync($"/api/projects/{finished.Id}/complete", token));

        // against the one of its own type; the office of the same size and price isn't alike
        var alike = await DataAsync(superAdmin, "compare_projects", new { domain = "design", project_id = running.Id });
        var peers = alike["projects"]!.AsArray();
        peers.Select(p => p!["id"]!.GetValue<long>()).ShouldContain(finished.Id);
        peers.ShouldAllBe(p => p!["type"]!.GetValue<string>() == "Villa");
        Row(alike, "projects", finished.Id)["alike_by"]!.AsArray().Select(a => a!.GetValue<string>()).ShouldBe(["type", "area", "price"]);
        var subject = alike["subject"]!;
        subject["id"]!.GetValue<long>().ShouldBe(running.Id);
        // 8 h at 40% is 20 h when done, and 1,000 of expenses 2,500
        Number(subject["hours"]).ShouldBe(8m);
        var heading = subject["when_done"]!;
        (heading["projected"]!.GetValue<bool>(), heading["rough"]!.GetValue<bool>()).ShouldBe((true, true));
        (Number(heading["hours"]), Number(heading["price_per_hour"]), Number(heading["hours_per_m2"])).ShouldBe((20m, 500m, 0.05m));
        var money = await (await Client.GetAsync("/api/finance/design/projects", token)).ReadAsync<FinanceProjectsResponse>();
        Number(heading["cost"]).ShouldBe(money.Projects.Single(p => p.ProjectId == running.Id).Projected!.Cost);
        alike["against_peers"]!.AsArray().Select(d => d!["measure"]!.GetValue<string>()).ShouldContain("hours_when_done");

        // chosen ones: the finished one as it was
        var pair = await DataAsync(superAdmin, "compare_projects", new { domain = "design", project_ids = new[] { running.Id, finished.Id }, sort = "price_per_hour" });
        pair["projects"]!.AsArray().Select(p => p!["id"]!.GetValue<long>()).ShouldBe([finished.Id, running.Id]);
        var done = Row(pair, "projects", finished.Id)["when_done"]!;
        done["projected"]!.GetValue<bool>().ShouldBeFalse();
        (Number(done["hours"]), Number(done["cost"]), Number(done["profit"]), Number(done["margin_pct"]), Number(done["price_per_hour"]))
            .ShouldBe((10m, 1_800m, 7_200m, 80m, 900m));
        pair["groups"]!.AsArray().Select(g => g!["name"]!.GetValue<string>()).ShouldBe(["running", "finished"], ignoreOrder: true);
        // neither has a target date
        pair["not_recorded"]!.AsArray().Select(a => a!.GetValue<string>()).ShouldBe(["duration"]);

        // Anna has no pay recorded, so part of the labour cost isn't known: said on the project and in what is left out
        done["cost"]!.ShouldNotBeNull();
        Row(pair, "projects", finished.Id)["cost_incomplete"]!.GetValue<bool>().ShouldBeTrue();
        pair["note"]!.GetValue<string>().ShouldContain("cost_incomplete");
        pair["groups"]!.AsArray().ShouldAllBe(g => g!["when_done"]!["priced"]!.GetValue<int>() == 1);

        // a title is no type: two projects without one say nothing can be compared by it
        var plain = await Projects.CreateProjectAsync(token, DomainCodes.Design);
        var other = await Projects.CreateProjectAsync(token, DomainCodes.Design);
        var bare = await DataAsync(superAdmin, "compare_projects", new { domain = "design", project_ids = new[] { plain.Id, other.Id } });
        bare["not_recorded"]!.AsArray().Select(a => a!.GetValue<string>()).ShouldBe(["type", "area", "duration"]);
        bare["note"]!.GetValue<string>().ShouldContain("never guess it from a name");

        // without financial:view the hours are there and no money is; another business isn't
        var admin = await InviteAsync(superAdmin, RoleCodes.Admin);
        var hoursOnly = await CallAsync(admin, "compare_projects", new { project_ids = new[] { running.Id, finished.Id } });
        var row = Row(hoursOnly["data"]!, "projects", finished.Id);
        Number(row["hours"]).ShouldBe(10m);
        PropertyNames(hoursOnly["data"]!["projects"]).ShouldNotContain(n => n == "price" || n == "cost" || n == "profit" || n.StartsWith("price_") || n.StartsWith("margin"));
        PropertyNames(hoursOnly["data"]!["groups"]).ShouldNotContain(n => n == "price" || n == "cost" || n == "profit");
        hoursOnly["basis"]!["omitted"]!.ToJsonString().ShouldContain("financial:view");
        (await StatusAsync(admin, "compare_projects", new { domain = "execution" })).ShouldBe("not_found");
        // an employee: neither money nor hours, and only what their own project list has
        var theirs = await CallAsync(anna, "compare_projects", new { });
        if (theirs["data"] is { } list)
        {
            PropertyNames(list["projects"]).ShouldNotContain(n => n == "price" || n == "cost" || n == "hours" || n == "people");
        }
        else
        {
            theirs["status"]!.GetValue<string>().ShouldBe("forbidden");
        }
    }

    [Fact]
    public async Task A_what_if_over_the_business_moves_only_what_changes_and_saves_nothing()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var token = superAdmin.AccessToken;
        var big = await Projects.CreateProjectAsync(token, DomainCodes.Design, revenue: 900_000m);
        await ExpenseAsync(superAdmin, big.Id, 100_000m, new DateOnly(2025, 8, 5));
        await ProgressAsync(superAdmin, big.Id, 50);
        var viewer = await InviteAsync(superAdmin, RoleCodes.Admin, codes: PermissionCodes.FinancialView);

        // other costs up 10%: 100,000 so far heading for 200,000, so 10,000 on what is still to come and 20,000 from the start
        var dearer = await DataAsync(viewer, "simulate_business_scenario", new { domain = "design", expenses_change_pct = 10 });
        var affected = dearer["most_affected"]!.AsArray()[0]!;
        affected["project"]!["id"]!.GetValue<long>().ShouldBe(big.Id);
        (Number(affected["profit"]), Number(affected["profit_changed"]), Number(affected["profit_change"]), affected["at_a_loss"]!.GetValue<bool>())
            .ShouldBe((700_000m, 690_000m, -10_000m, false));
        affected["basis"]!.GetValue<string>().ShouldBe("when_done_from_now");
        var soFar = dearer["so_far"]!;
        (Number(soFar["changed"]!["cost"]) - Number(soFar["now"]!["cost"])).ShouldBe(-Number(soFar["profit_change"]));
        Number(soFar["changed"]!["price"]).ShouldBe(Number(soFar["now"]!["price"]));

        // without a client: exactly its projects' price and cost are gone
        var without = await DataAsync(viewer, "simulate_business_scenario", new { domain = "design", without_client_ids = new[] { big.Client!.Id } });
        without["left_out"]!.AsArray().ShouldHaveSingleItem()!["id"]!.GetValue<long>().ShouldBe(big.Id);
        Number(without["so_far"]!["profit_change"]).ShouldBe(-800_000m);
        Number(without["when_done"]!["from_now_profit_change"]).ShouldBe(-700_000m);

        // nothing was saved
        var money = await (await Client.GetAsync("/api/finance/design/projects", token)).ReadAsync<FinanceProjectsResponse>();
        (money.Projects.Single(p => p.ProjectId == big.Id).Revenue, money.Projects.Single(p => p.ProjectId == big.Id).Cost.Total).ShouldBe((900_000m, 100_000m));

        (await StatusAsync(viewer, "simulate_business_scenario", new { domain = "design" })).ShouldBeOneOf("invalid", "refused");
        (await StatusAsync(viewer, "simulate_business_scenario", new { domain = "design", without_client_ids = new[] { 999_999L } })).ShouldBeOneOf("invalid", "refused");
        (await StatusAsync(viewer, "simulate_business_scenario", new { domain = "execution", labour_change_pct = 10 })).ShouldBe("not_found");
        var admin = await InviteAsync(superAdmin, RoleCodes.Admin);
        (await StatusAsync(admin, "simulate_business_scenario", new { domain = "design", labour_change_pct = 10 })).ShouldBe("forbidden");
    }

    [Fact]
    public async Task A_sites_pocket_money_is_in_its_profit_and_one_with_no_price_yet_is_said()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var token = superAdmin.AccessToken;
        // 1,000 agreed, 600 spent at 80%, 50 moved to the pocket: heading for 750, so 200 of profit
        var site = await Projects.CreateProjectAsync(token, DomainCodes.Execution);
        var unpriced = await Projects.CreateProjectAsync(token, DomainCodes.Execution, projectFee: 0);
        foreach (var (id, amount) in new[] { (site.Id, 600m), (unpriced.Id, 100m) })
        {
            await OkAsync(Client.PostJsonAsync($"/api/projects/{id}/site-expenses", new { items = new[] { new { name = "Scaffolding", amount, spentOn = Day(Today) } } }, token));
            await ProgressAsync(superAdmin, id, 80);
        }

        await OkAsync(Client.PostJsonAsync("/api/execution/pocket/contributions", new { projectId = site.Id, amount = 50m, note = "Set aside" }, token));

        var pair = await DataAsync(superAdmin, "compare_projects", new { domain = "execution", project_ids = new[] { site.Id, unpriced.Id } });
        var heading = Row(pair, "projects", site.Id)["when_done"]!;
        (Number(heading["cost"]), Number(heading["profit"]), Number(heading["margin_pct"])).ShouldBe((750m, 200m, 20m));
        // the group's price, cost and profit are of the one that has a price
        var group = pair["groups"]!.AsArray().ShouldHaveSingleItem()!["when_done"]!;
        (group["projects"]!.GetValue<int>(), group["priced"]!.GetValue<int>(), Number(group["price"]), Number(group["cost"]), Number(group["profit"])).ShouldBe((2, 1, 1_000m, 750m, 200m));

        var dearer = await DataAsync(superAdmin, "simulate_business_scenario", new { domain = "execution", expenses_change_pct = 10 });
        dearer["no_price_yet"]!.AsArray().Select(p => p!["id"]!.GetValue<long>()).ShouldContain(unpriced.Id);
        dearer["note"]!.GetValue<string>().ShouldContain("no agreed price yet");
        dearer["affected"]!.GetValue<int>().ShouldBeGreaterThanOrEqualTo(2);
        var rows = dearer["most_affected"]!.AsArray();
        var money = await (await Client.GetAsync("/api/finance/execution/projects", token)).ReadAsync<FinanceProjectsResponse>();
        Number(dearer["so_far"]!["now"]!["profit"]).ShouldBe(
            money.Projects.Where(p => p.BillingType == BillingType.Client && p.Status is ProjectStatus.Active or ProjectStatus.Hold).Sum(p => p.Profit));
        rows.Where(r => r!["project"]!["id"]!.GetValue<long>() == unpriced.Id).ShouldAllBe(r => !r!["at_a_loss"]!.GetValue<bool>());
    }

    [Fact]
    public async Task Unusual_hours_come_with_the_fact_and_the_rule_and_against_the_persons_own_days()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var admin = await InviteAsync(superAdmin, RoleCodes.Admin);
        var anna = await InviteAsync(superAdmin, RoleCodes.Employee);
        await _steps.SetJoinedOnAsync(anna.User.Id, "2025-01-01");
        var ben = await InviteAsync(superAdmin, RoleCodes.Employee);
        var project = await Projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Design);
        // September 2025: a long Tuesday, a Saturday, and every other working day logged but the 15th to the 17th, and the 23rd and 25th
        foreach (var day in Enumerable.Range(1, 30).Select(d => new DateOnly(2025, 9, d)))
        {
            if (day.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday) && day.Day is not (9 or 15 or 16 or 17 or 23 or 25))
            {
                await LogAsync(anna, project.Id, day, 7);
            }
        }

        await LogAsync(anna, project.Id, new DateOnly(2025, 9, 9), 11);
        await LogAsync(anna, project.Id, new DateOnly(2025, 9, 13), 3);
        await LogAsync(ben, project.Id, new DateOnly(2025, 9, 23), 7);
        await LogAsync(ben, project.Id, new DateOnly(2025, 9, 25), 7);

        var found = await CallAsync(admin, "find_unusual_hours", new { period = "custom", from = "2025-09-01", to = "2025-09-30" });
        var hers = found["data"]!["items"]!.AsArray().Where(i => i!["people"]!.AsArray().Any(p => p!["id"]!.GetValue<long>() == anna.User.Id)).ToList();
        JsonNode Of(string kind) => hers.Single(i => i!["kind"]!.GetValue<string>() == kind)!;
        (Number(Of("long_days")["hours"]), Of("long_days")["days"]!.GetValue<int>()).ShouldBe((11m, 1));
        Of("long_days")["rule"]!.GetValue<string>().ShouldContain("own schedule");
        (Number(Of("work_on_days_off")["hours"]), Of("work_on_days_off")["from"]!.GetValue<string>()).ShouldBe((3m, "2025-09-13"));
        (Of("nothing_logged")["from"]!.GetValue<string>(), Of("nothing_logged")["to"]!.GetValue<string>(), Of("nothing_logged")["days"]!.GetValue<int>())
            .ShouldBe(("2025-09-15", "2025-09-17", 3));
        // single blank days are told apart: too few in a row to be unusual, and only on days someone else did log
        var blanks = found["data"]!["short_blanks"]!.AsArray().Single(b => b!["person"]!["id"]!.GetValue<long>() == anna.User.Id)!;
        (blanks["count"]!.GetValue<int>(), string.Join(" ", blanks["days"]!.AsArray().Select(d => d!.GetValue<string>()))).ShouldBe((2, "2025-09-23 2025-09-25"));
        found["data"]!["counts"]!["long_days"]!.GetValue<int>().ShouldBeGreaterThanOrEqualTo(1);
        found["data"]!["note"]!.GetValue<string>().ShouldContain("never a reason or a judgement");
        PropertyNames(found["data"]).ShouldNotContain(n => Regex.IsMatch(n, "cost|rate|usd|pay|salary", RegexOptions.IgnoreCase));

        // three months at most, and never for an employee
        (await StatusAsync(admin, "find_unusual_hours", new { period = "custom", from = "2025-01-01", to = "2025-12-01" })).ShouldBeOneOf("invalid", "refused");
        (await StatusAsync(anna, "find_unusual_hours", new { })).ShouldBe("forbidden");
    }

    [Fact]
    public async Task The_hours_ahead_are_the_working_days_less_time_off_with_what_is_still_asked_for_apart()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var anna = await InviteAsync(superAdmin, RoleCodes.Employee);
        await _steps.SetJoinedOnAsync(anna.User.Id, "2025-01-01");
        var next = ThisMonth.AddMonths(1);
        var weekdays = Enumerable.Range(0, next.AddMonths(1).DayNumber - next.DayNumber).Select(next.AddDays)
            .Where(d => d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday)).ToList();
        async Task<TimeOffResponse> AskAsync(DateOnly day)
        {
            var response = await Client.PostJsonAsync("/api/me/time-off", new { firstDay = Day(day), lastDay = Day(day), reason = "Family" }, anna.AccessToken);
            response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync());
            return await response.ReadAsync<TimeOffResponse>();
        }

        var granted = await AskAsync(weekdays[^1]);
        await OkAsync(Client.PostJsonAsync($"/api/time-off/{granted.Id}/approve", new { isPaid = true }, superAdmin.AccessToken));
        await AskAsync(weekdays[^2]);
        // someone who joined today has no usual month: in the hours to log, not in what is usual
        var ben = await InviteAsync(superAdmin, RoleCodes.Employee);

        var data = await DataAsync(superAdmin, "forecast_team_capacity", new { months = 1 });
        var hers = Row(data, "people", anna.User.Id, "user_id");
        (hers["working_days"]!.GetValue<int>(), hers["time_off_days"]!.GetValue<int>(), hers["pending_time_off_days"]!.GetValue<int>())
            .ShouldBe((weekdays.Count - 1, 1, 1));
        var perDay = Number(hers["hours_to_log"]) / (weekdays.Count - 1);
        perDay.ShouldBeInRange(6m, 8m);
        var month = data["months"]!.AsArray().ShouldHaveSingleItem()!;
        Number(month["with_paid_break"]).ShouldBeGreaterThan(Number(month["hours_to_log"]));
        Row(data, "people", ben.User.Id, "user_id")["usual_hours_a_month"].ShouldBeNull();
        var newcomers = data["people"]!.AsArray().Count(p => p!["usual_hours_a_month"] is null && Number(p["hours_to_log"]) > 0);
        month["people_without_usual"]!.GetValue<int>().ShouldBe(newcomers);
        Number(month["usual_hours"]).ShouldBe(data["people"]!.AsArray().Sum(p => p!["usual_hours_a_month"] is { } usual ? Number(usual) : 0), 0.1m);
        // what there is to log against what the same people usually do, in the words it is said in
        var usually = data["people"]!.AsArray().Where(p => p!["usual_hours_a_month"] is not null).ToList();
        var usualHours = usually.Sum(p => Number(p!["usual_hours_a_month"]));
        if (usualHours > 0)
        {
            ((decimal)month["more_to_log_than_usual_pct"]!.GetValue<int>()).ShouldBe((usually.Sum(p => Number(p!["hours_to_log"])) - usualHours) * 100 / usualHours, 1m);
        }
        else
        {
            month["more_to_log_than_usual_pct"].ShouldBeNull();
        }

        month["month"]!.GetValue<string>().ShouldBe($"{next:yyyy-MM}");
        Number(month["hours_to_log"]).ShouldBe(data["people"]!.AsArray().Sum(p => Number(p!["hours_to_log"])));
        Number(month["hours_to_log"]).ShouldBe(data["departments"]!.AsArray().Sum(d => Number(d!["hours_to_log"])));
        data["note"]!.GetValue<string>().ShouldContain("not what is free");
        PropertyNames(data).ShouldNotContain(n => Regex.IsMatch(n, "cost|rate|usd|pay|salary", RegexOptions.IgnoreCase));

        (await StatusAsync(anna, "forecast_team_capacity", new { })).ShouldBe("forbidden");
        api.Anthropic.ToolsOffered(0).ShouldNotContain("forecast_team_capacity");
    }

    [Fact]
    public async Task A_budget_not_over_yet_says_where_it_is_heading()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var project = await Projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Design, revenue: 50_000m);
        await OkAsync(Client.PutJsonAsync($"/api/projects/{project.Id}/budget",
            new { reason = "Agreed scope", lines = new[] { new { category = "expenses", amount = 1_000m } } }, superAdmin.AccessToken));
        await ExpenseAsync(superAdmin, project.Id, 600m, Today);
        await ProgressAsync(superAdmin, project.Id, 50);

        var data = await DataAsync(superAdmin, "get_budget_overview", new { domain = "design", limit = 25 });
        var row = data["projects"]!.AsArray().Single(p => p!["project"]!["id"]!.GetValue<long>() == project.Id)!;
        row["overall"]!["standing"]!.GetValue<string>().ShouldBe("within");
        (Number(row["when_done"]!["cost"]), Number(row["when_done"]!["left"]), row["when_done"]!["standing"]!.GetValue<string>()).ShouldBe((1_200m, -200m, "over"));
        // a line within its amount is listed when it is heading over
        var line = row["lines"]!.AsArray().ShouldHaveSingleItem()!;
        (line["standing"]!.GetValue<string>(), line["when_done"]!["standing"]!.GetValue<string>()).ShouldBe(("within", "over"));
        var totals = data["totals"]!.AsArray().ShouldHaveSingleItem()!;
        totals["heading_over"]!.GetValue<int>().ShouldBeGreaterThanOrEqualTo(1);
        Number(totals["over_on_lines_when_done"]).ShouldBeGreaterThanOrEqualTo(200m);
        // which projects a line is over on, by name, so nobody counts rows
        totals["by_line"]!.AsArray().Single(l => l!["line"]!.GetValue<string>() == line["name"]!.GetValue<string>())!["heading_over"]!.AsArray()
            .Select(p => p!.GetValue<string>()).ShouldContain(project.Title);
        data["note"]!.GetValue<string>().ShouldContain("projection");
    }
}
