using System.Text.Json;
using System.Text.Json.Nodes;
using ID_Indetails.api.Constants;
using ID_Indetails.api.DTO.Response.Auth;
using ID_Indetails.api.DTO.Response.Projects;
using ID_Indetails.api.DTO.Response.Proton;
using ID_Indetails.api.Proton.Ui;
using Shouldly;

namespace ID_Indetails.IntegrationTests.Api;

/// <summary>
/// Where a lookup says its figures show (26 December 2026), followed all the way: the lookup is asked, the place it gives
/// is opened with the open tool as the model would, and the page's own endpoint, for the days it opened on, has the same
/// figures. Every other place a lookup gives opens as it was given.
/// </summary>
public class ProtonShownFiguresTests(ProtonApiFactory api) : IClassFixture<ProtonApiFactory>
{
    private const string March = "from=2026-03-01&to=2026-03-31";

    private static readonly object InMarch = new { period = "custom", from = "2026-03-01", to = "2026-03-31" };

    private readonly AuthTestSteps _steps = new(api);
    private HttpClient Client => _steps.Client;
    private ProjectTestSteps Projects => new(_steps);
    private WorkEntryTestSteps Work => new(_steps);

    /// <summary>One tool call on its own question: what the model is given back, and what the app is told to open.</summary>
    private async Task<(JsonNode Result, IReadOnlyList<ProtonUiCommand> Opened)> CallAsync(AuthResponse who, string tool, JsonNode input)
    {
        api.Anthropic.Reset();
        api.Anthropic.Reply(FakeAnthropic.ToolUse(tool, input), FakeAnthropic.Text("Here it is."));
        var response = await Client.PostJsonAsync("/api/proton/messages", new { text = "Show me" }, who.AccessToken);
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync());
        var reply = await response.ReadAsync<ProtonReplyResponse>();
        var result = JsonNode.Parse(api.Anthropic.ToolResults(1).Single()["content"]!.GetValue<string>())!;
        result["status"]!.GetValue<string>().ShouldBe("ok", $"{tool} {input.ToJsonString()}: {result.ToJsonString()}");
        return (result, reply.UiCommands);
    }

    /// <summary>A lookup, then the place it says its result shows on, opened with the tool and the input it gives.</summary>
    private async Task<(JsonNode Data, string Fit, ProtonUiCommand Opened)> LookThenOpenAsync(AuthResponse who, string tool, params object[] input)
    {
        var (looked, none) = await CallAsync(who, tool, Merged(input));
        none.ShouldBeEmpty("a lookup opens nothing by itself");
        var shown = looked["shown"]!.AsObject();
        var fit = shown["fit"]!.GetValue<string>();
        var (opener, place) = shown.Single(p => p.Key.StartsWith("open_", StringComparison.Ordinal));

        var (_, opened) = await CallAsync(who, opener, place!.DeepClone());

        var command = opened.ShouldHaveSingleItem();
        Asked(place, "tab").ShouldBe(Name(command.Tab) ?? Name(command.CompanyTab), tool);
        Asked(place, "section").ShouldBe(command.Type == ProtonUiCommandType.OpenProject ? Name(command.Section) : Name(command.SettingsSection), tool);
        Asked(place, "part").ShouldBe(Name(command.Part), tool);
        Asked(place, "spot").ShouldBe(Name(command.Spot), tool);
        Asked(place, "from").ShouldBe(command.From?.ToString("yyyy-MM-dd"), tool);
        Asked(place, "to").ShouldBe(command.To?.ToString("yyyy-MM-dd"), tool);
        return (looked["data"]!, fit, command);
    }

    private static JsonObject Merged(params object[] parts)
    {
        var all = new JsonObject();
        foreach (var (key, value) in parts.SelectMany(p => JsonSerializer.SerializeToNode(p)!.AsObject()))
        {
            all[key] = value?.DeepClone();
        }

        return all;
    }

    private static string? Asked(JsonNode place, string name) => place[name]?.GetValue<string>();

    private static string? Name<T>(T? value) where T : struct, Enum
        => value is { } given ? JsonNamingPolicy.SnakeCaseLower.ConvertName(given.ToString()) : null;

    /// <summary>The page's own figures, on the days it opened on.</summary>
    private async Task<JsonNode> PageAsync(AuthResponse who, string url)
    {
        var response = await Client.GetAsync(url, who.AccessToken);
        var body = await response.Content.ReadAsStringAsync();
        response.IsSuccessStatusCode.ShouldBeTrue($"{url}: {body}");
        return JsonNode.Parse(body)!;
    }

    private static string Days(ProtonUiCommand opened) => $"from={opened.From:yyyy-MM-dd}&to={opened.To:yyyy-MM-dd}";

    private static decimal Hours(JsonNode minutes) => Math.Round(minutes.GetValue<decimal>() / 60, 1, MidpointRounding.AwayFromZero);

    private async Task OkAsync(Task<HttpResponseMessage> request)
    {
        var response = await request;
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync());
    }

    private Task PaidAsync(AuthResponse who, long projectId, decimal amount)
        => OkAsync(Client.PostJsonAsync($"/api/projects/{projectId}/payments", new { amount, currency = "USD", receivedOn = "2026-03-12" }, who.AccessToken));

    [Fact]
    public async Task Designs_money_is_the_money_on_the_page_its_lookup_names()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var project = await Projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Design, revenue: 9_000);
        await PaidAsync(superAdmin, project.Id, 2_400);
        await OkAsync(Client.PostJsonAsync($"/api/projects/{project.Id}/expenses",
            new { label = "Render farm", amount = 650m, currency = "USD", category = "software", spentOn = "2026-03-10" }, superAdmin.AccessToken));

        var (finance, fit, opened) = await LookThenOpenAsync(superAdmin, "get_domain_finance", new { domain = "design" }, InMarch);
        fit.ShouldBe("exact");
        (opened.Page, opened.Domain, opened.Spot).ShouldBe((ProtonPage.Financials, DomainCodes.Design, ProtonSpot.FinancialsFigures));
        Days(opened).ShouldBe(March);
        var summary = await PageAsync(superAdmin, $"/api/finance/design/summary?{Days(opened)}");
        finance["period"]!["received"]!.GetValue<decimal>().ShouldBe(summary["revenue"]!.GetValue<decimal>());
        finance["period"]!["cost"]!["total"]!.GetValue<decimal>().ShouldBe(summary["cost"]!["total"]!.GetValue<decimal>());
        summary["revenue"]!.GetValue<decimal>().ShouldBeGreaterThanOrEqualTo(2_400, "the payment is in it, so the comparison isn't of nothing");

        (var costs, fit, opened) = await LookThenOpenAsync(superAdmin, "get_domain_costs", new { domain = "design" }, InMarch);
        fit.ShouldBe("exact");
        var costPage = await PageAsync(superAdmin, $"/api/finance/design/costs?{Days(opened)}");
        costs["by_source"]!["total"]!.GetValue<decimal>().ShouldBe(costPage["bySource"]!["total"]!.GetValue<decimal>());

        (var company, fit, opened) = await LookThenOpenAsync(superAdmin, "get_company_overview", InMarch);
        fit.ShouldBe("exact");
        opened.Page.ShouldBe(ProtonPage.CompanyOverview);
        var overview = await PageAsync(superAdmin, $"/api/company/overview?{Days(opened)}");
        company["received"]!.GetValue<decimal>().ShouldBe(overview["revenue"]!.GetValue<decimal>());
        company["project_cost"]!.GetValue<decimal>().ShouldBe(overview["cost"]!.GetValue<decimal>());

        (var table, fit, opened) = await LookThenOpenAsync(superAdmin, "get_finance_projects", new { domain = "design", project_ids = new[] { project.Id } });
        fit.ShouldBe("exact");
        opened.Tab.ShouldBe(ProtonPageTab.Projects);
        var row = (await PageAsync(superAdmin, "/api/finance/design/projects"))["projects"]!.AsArray().Single(p => p!["projectId"]!.GetValue<long>() == project.Id)!;
        table["projects"]![0]!["agreed_revenue"]!.GetValue<decimal>().ShouldBe(row["revenue"]!.GetValue<decimal>());
        table["projects"]![0]!["cost"]!["total"]!.GetValue<decimal>().ShouldBe(row["cost"]!["total"]!.GetValue<decimal>());

        (var billing, fit, opened) = await LookThenOpenAsync(superAdmin, "get_billing_overview", new { domain = "design" });
        fit.ShouldBe("exact");
        opened.Tab.ShouldBe(ProtonPageTab.Billing);
        var billed = await PageAsync(superAdmin, "/api/finance/design/billing");
        billing["position"]!["outstanding"]!.GetValue<decimal>().ShouldBe(billed["position"]!["outstanding"]!.GetValue<decimal>());

        (var money, fit, opened) = await LookThenOpenAsync(superAdmin, "get_project_financials", new { project_id = project.Id });
        fit.ShouldBe("exact");
        (opened.Id, opened.Section, opened.Spot).ShouldBe((project.Id, ProtonProjectSection.Financials, ProtonSpot.ProjectProfit));
        money["agreed_revenue"]!.GetValue<decimal>().ShouldBe(9_000);

        // the page has the compared period's own figures, without the change
        (var compared, fit, opened) = await LookThenOpenAsync(superAdmin, "compare_money", new { domain = "design" }, InMarch);
        fit.ShouldBe("near");
        Days(opened).ShouldBe(March);
        compared["received"]!["current"]!.GetValue<decimal>().ShouldBe(summary["revenue"]!.GetValue<decimal>());
        compared["cost"]!["current"]!.GetValue<decimal>().ShouldBe(summary["cost"]!["total"]!.GetValue<decimal>());

        // grouped here, so on no page: the place has what it came from
        (_, fit, opened) = await LookThenOpenAsync(superAdmin, "analyze_money", new { domain = "design" }, InMarch);
        fit.ShouldBe("sources");
        Days(opened).ShouldBe(March);
    }

    [Fact]
    public async Task Designs_hours_are_the_hours_on_the_page_their_lookup_names()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        await Work.SetDesignSettingsAsync(superAdmin.AccessToken);
        var (_, _, anna) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Employee, DomainCodes.Design);
        var project = await Projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Design);
        await Work.InsertAsync(anna.User.Id, project.Id, "2026-03-10 07:00:00", "2026-03-10 10:00:00");
        await Work.InsertAsync(anna.User.Id, project.Id, "2026-04-08 07:00:00", "2026-04-08 09:00:00");

        var (time, fit, opened) = await LookThenOpenAsync(superAdmin, "get_time_summary", new { project_id = project.Id }, InMarch);
        fit.ShouldBe("exact");
        (opened.Page, opened.Tab, opened.ParentId).ShouldBe((ProtonPage.Reports, ProtonPageTab.Overview, project.Id));
        var report = await PageAsync(superAdmin, $"/api/reports/work?{Days(opened)}&projectId={opened.ParentId}");
        time["hours"]!.GetValue<decimal>().ShouldBe(Hours(report["totalMinutes"]!));
        time["hours"]!.GetValue<decimal>().ShouldBe(3m, "only March's");

        (var person, fit, opened) = await LookThenOpenAsync(superAdmin, "get_person_work", new { user_id = anna.User.Id }, InMarch);
        fit.ShouldBe("exact");
        opened.PersonId.ShouldBe(anna.User.Id);
        report = await PageAsync(superAdmin, $"/api/reports/work?{Days(opened)}&userId={opened.PersonId}");
        person["projects_in_period"]!.AsArray().Sum(p => p!["hours"]!.GetValue<decimal>()).ShouldBe(Hours(report["totalMinutes"]!));

        (var entries, fit, opened) = await LookThenOpenAsync(superAdmin, "list_work_entries", new { project_id = project.Id }, InMarch);
        fit.ShouldBe("exact");
        (opened.Tab, opened.ParentId).ShouldBe((ProtonPageTab.Entries, project.Id));
        entries["total"]!.GetValue<int>().ShouldBe(1);

        (var work, fit, opened) = await LookThenOpenAsync(superAdmin, "get_work_overview", new { });
        fit.ShouldBe("exact");
        (opened.Page, opened.Domain).ShouldBe((ProtonPage.Dashboard, DomainCodes.Design));
        var dashboard = await PageAsync(superAdmin, $"/api/reports/overview?period=custom&{Days(opened)}");
        work["hours"]!.GetValue<decimal>().ShouldBe(Hours(dashboard["minutes"]!));

        (_, fit, opened) = await LookThenOpenAsync(superAdmin, "get_project_team", new { project_id = project.Id }, InMarch);
        fit.ShouldBe("exact");
        (opened.Section, opened.From, opened.To).ShouldBe((ProtonProjectSection.Contributors, new DateOnly(2026, 3, 1), new DateOnly(2026, 3, 31)));
    }

    [Fact]
    public async Task A_sites_money_is_the_money_on_the_page_its_lookup_names()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var site = await Projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Execution, projectFee: 8_000);
        await PaidAsync(superAdmin, site.Id, 1_500);

        var (finance, fit, opened) = await LookThenOpenAsync(superAdmin, "get_domain_finance", new { domain = "execution" }, InMarch);
        fit.ShouldBe("exact");
        opened.Domain.ShouldBe(DomainCodes.Execution);
        var summary = await PageAsync(superAdmin, $"/api/finance/execution/summary?{Days(opened)}");
        finance["period"]!["received"]!.GetValue<decimal>().ShouldBe(summary["revenue"]!.GetValue<decimal>());

        (_, fit, opened) = await LookThenOpenAsync(superAdmin, "get_project_financials", new { project_id = site.Id });
        fit.ShouldBe("exact");
        (opened.Id, opened.Section, opened.Part, opened.Spot)
            .ShouldBe((site.Id, ProtonProjectSection.Financials, ProtonProjectPart.Overview, ProtonSpot.SiteMoney));
    }

    /// <summary>The other lookups on what a small company has: each place is opened by the open tool, on the tab, the part and the days it names.</summary>
    [Fact]
    public async Task Every_place_a_lookup_gives_opens_as_it_is_given()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var (_, _, anna) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Employee, DomainCodes.Design);
        var project = await Projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Design);
        var site = await Projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Execution);
        var client = project.Client!.Id;
        await OkAsync(Client.PostJsonAsync($"/api/employees/{anna.User.Id}/pay", new { amount = 1_000m, currency = "USD", effectiveFrom = "2026-01-01" }, superAdmin.AccessToken));
        (string Tool, object Input)[] lookups =
        [
            ("list_projects", new { domain = "design" }), ("list_projects", new { client_id = client }), ("get_project", new { project_id = project.Id }),
            ("get_project_requirements", new { project_id = project.Id }), ("get_project_work", new { project_id = project.Id }),
            ("review_project", new { project_id = project.Id }), ("get_project_departments", new { project_id = project.Id }),
            ("list_design_vos", new { project_id = project.Id }), ("get_project_boa", new { project_id = project.Id }),
            ("get_project_files", new { project_id = project.Id }), ("get_portal_status", new { project_id = project.Id }),
            ("get_project_budget", new { project_id = project.Id }), ("get_project_budget", new { project_id = site.Id }),
            ("get_project_financial_summary", new { project_id = project.Id }), ("list_expenses", new { project_id = project.Id }),
            ("list_invoices", new { project_id = project.Id }), ("list_payments", new { client_id = client }), ("get_payment_history", new { project_id = project.Id }),
            ("list_clients", new { domain = "design" }), ("get_client", new { client_id = client }), ("get_clients_overview", new { domain = "execution" }),
            ("get_person", new { user_id = anna.User.Id }), ("get_permissions", new { user_id = anna.User.Id }), ("list_people", new { }),
            ("list_people", new { domain = "design" }), ("list_people_activity", new { }), ("list_teams", new { }), ("get_person_overtime", new { user_id = anna.User.Id }),
            ("list_hour_excuses", new { user_id = anna.User.Id }), ("list_schedules", new { }), ("get_my_permissions", new { }),
            ("get_money_by_month", new { domain = "design" }), ("get_money_attention", new { domain = "design" }), ("get_money_attention", new { domain = "execution" }),
            ("detect_project_financial_risks", new { domain = "design" }), ("analyze_expense_trends", new { domain = "design" }), ("analyze_labor_costs", new { }),
            ("list_domain_expenses", new { domain = "design" }), ("list_overhead", new { }), ("list_expense_categories", new { domain = "design" }), ("list_exchange_rates", new { }),
            ("get_company_cash", new { }), ("get_company_by_month", new { }), ("get_company_settings", new { }), ("get_working_time", new { }), ("list_project_types", new { }),
            ("get_company_calendar", new { year = 2026, month = 3 }), ("list_holidays", new { year = 2026 }), ("who_is_away", new { }), ("get_domain_settings", new { domain = "design" }),
            ("read_pipeline", new { }), ("forecast_company_cash", new { }), ("get_company_summary", new { }), ("get_attention", new { domain = "design" }),
            ("get_domain_dashboard", new { domain = "execution" }), ("get_recent_activity", new { project_id = project.Id }), ("summarize_changes", new { domain = "design" }),
            ("list_meetings", new { domain = "design" }), ("get_not_logging", new { }), ("analyze_hours", new { group_by = "project" }), ("find_unusual_hours", new { }),
            ("analyze_employee_utilization", new { month = "2026-03-01" }), ("analyze_team_workload", new { domain = "design" }), ("list_time_off", new { }),
            ("get_site_summary", new { project_id = site.Id }), ("list_boqs", new { project_id = site.Id }), ("get_labour", new { project_id = site.Id }),
            ("list_site_logs", new { project_id = site.Id }), ("list_site_expenses", new { project_id = site.Id }), ("get_pocket_money", new { }),
            ("get_site_money_timeline", new { project_id = site.Id }), ("get_proton_budget", new { }), ("list_proton_changes", new { }), ("list_follow_ups", new { }),
            ("get_my_inbox", new { }), ("get_my_notifications", new { }), ("get_website_projects", new { }), ("get_website_content", new { }), ("get_job_openings", new { }),
            ("get_social_posts", new { }), ("get_social_library", new { }), ("get_social_overview", new { }), ("get_social_analytics", new { }), ("get_social_findings", new { }),
        ];

        var wrong = new List<string>();
        foreach (var (tool, input) in lookups)
        {
            try
            {
                await LookThenOpenAsync(superAdmin, tool, input);
            }
            catch (ShouldAssertException problem)
            {
                wrong.Add($"{tool} {JsonSerializer.Serialize(input)}: {problem.Message}");
            }
        }

        wrong.ShouldBeEmpty(string.Join("\n\n", wrong));
    }

    [Fact]
    public async Task Someone_who_cannot_open_the_page_is_told_no_page_shows_it()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var (_, _, anna) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Employee, DomainCodes.Design);

        // who is away is everyone's to ask; the calendar that shows it is the company's
        var (away, _) = await CallAsync(anna, "who_is_away", new JsonObject());

        away["shown"]!.ToJsonString().ShouldBe("""{"fit":"nowhere","why":"none of the pages open to this user shows it"}""");
    }
}
