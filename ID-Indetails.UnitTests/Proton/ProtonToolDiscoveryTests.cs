using System.Security.Claims;
using System.Text.Json;
using ID_Indetails.api.Business.Auth;
using ID_Indetails.api.Business.Proton;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Proton.Agent;
using ID_Indetails.api.Proton.Prompts;
using ID_Indetails.api.Proton.Tools;
using Microsoft.AspNetCore.Authorization;
using Moq;
using Shouldly;

namespace ID_Indetails.UnitTests.Proton;

/// <summary>Whether Proton can come upon the tools it isn't told in full: the search, and the list of their names.</summary>
public class ProtonToolDiscoveryTests
{
    private static readonly IReadOnlyList<IProtonTool> Tools = ProtonTestTools.All;

    private static readonly ProtonToolIndex Index = new(Tools);

    /// <summary>Most of these are searches the model really made (Stage 2B's baseline), some the words a person would use.</summary>
    [Theory]
    [InlineData("time off requests who is away list", "who_is_away")]
    [InlineData("employee utilization logged against expected hours month", "analyze_employee_utilization")]
    [InlineData("employees who logged no hours this week not logging", "get_not_logging")]
    [InlineData("employee overtime off-hours work hours", "get_person_overtime")]
    [InlineData("list holidays company calendar", "list_holidays")]
    [InlineData("analyze team workload who has room", "analyze_team_workload")]
    [InlineData("excused hours utilization expected hours person month", "list_hour_excuses")]
    [InlineData("company working hours break schedule week settings", "get_working_time")]
    [InlineData("list recurring company expenses overhead rent software", "list_overhead")]
    [InlineData("list domain expenses by category printing", "list_domain_expenses")]
    [InlineData("client portal status published draft", "get_portal_status")]
    [InlineData("design variation orders list client approval pending", "list_design_vos")]
    [InlineData("read discussion client project chat messages", "read_discussion")]
    [InlineData("meeting notes read list meetings", "list_meetings")]
    [InlineData("get social posts scheduled list by day", "get_social_posts")]
    [InlineData("social media analytics Instagram last month performance", "get_social_analytics")]
    [InlineData("social ads spend leads boosts", "get_social_ads")]
    [InlineData("social enquiries website contact form", "get_social_enquiries")]
    [InlineData("website content services offices contact", "get_website_content")]
    [InlineData("proton budget monthly spend this month", "get_proton_budget")]
    [InlineData("budget overview projects over budget", "get_budget_overview")]
    [InlineData("get project files drawings", "get_project_files")]
    [InlineData("job openings open jobs applicants", "get_job_openings")]
    // the flexible reads (Stage 2C)
    [InlineData("hours by department by month", "analyze_hours")]
    [InlineData("hours per project by quarter over time", "analyze_hours")]
    [InlineData("money received by client by quarter", "analyze_money")]
    [InlineData("compare similar projects hours margin", "compare_projects")]
    [InlineData("price per m2 of projects", "compare_projects")]
    [InlineData("price per hour by project", "compare_projects")]
    [InlineData("what if labour cost goes up across all projects", "simulate_business_scenario")]
    [InlineData("unusual hours logged long days weekend work", "find_unusual_hours")]
    [InlineData("team capacity next month hours available", "forecast_team_capacity")]
    // what the baseline never found, or had no tool for
    [InlineData("exchange rate LBP", "list_exchange_rates")]
    [InlineData("quiet hours notifications at night", "get_my_notification_settings")]
    [InlineData("project agreed price history", "get_payment_history")]
    [InlineData("has the price changed since it was agreed", "get_payment_history")]
    [InlineData("propose meeting", "propose_schedule_meeting")]
    [InlineData("record a payment from a client", "propose_record_payment")]
    [InlineData("change a holiday", "propose_holiday")]
    public void Words_for_a_tool_find_it_among_the_first_results(string words, string tool)
        => Index.Find(words).ShouldContain(tool, words);

    [Fact]
    public void Exact_names_load_those_tools_and_nothing_else()
    {
        Index.Find("get_payment_history list_exchange_rates").ShouldBe(["get_payment_history", "list_exchange_rates"]);
        Index.Find("load get_payment_history please", limit: 5).ShouldBe(["get_payment_history"]);
        // a change by the name its list gives it
        Index.Find("schedule_meeting").ShouldBe(["propose_schedule_meeting"]);
        // one plain word is a word, not a name
        Index.Find("holiday").Count.ShouldBeGreaterThan(1);
    }

    [Fact]
    public void Tools_that_prepare_changes_come_back_only_when_the_words_ask_for_a_change()
    {
        Index.Find("invoice payments received").ShouldAllBe(t => !t.StartsWith("propose_"));
        Index.Find("holiday calendar").ShouldNotContain("propose_holiday");
        Index.Find("add a holiday").ShouldContain("propose_holiday");
    }

    [Fact]
    public void Results_are_few_the_same_each_time_and_none_for_words_no_tool_knows()
    {
        Index.Find("project").Count.ShouldBeLessThanOrEqualTo(ProtonToolIndex.DefaultResults);
        Index.Find("project money", limit: 500).Count.ShouldBeLessThanOrEqualTo(ProtonToolIndex.MaxResults);
        Index.Find("project money", limit: 0).Count.ShouldBe(1);
        new ProtonToolIndex(Tools.Reverse()).Find("client money overdue").ShouldBe(Index.Find("client money overdue"));
        Index.Find("zzz qqq").ShouldBeEmpty();
        Index.Find("").ShouldBeEmpty();
        new ProtonToolIndex([]).Find("invoices").ShouldBeEmpty();
    }

    /// <summary>Only the tools of the person asking are loaded or listed: a closed one is only ever said to be closed (ProtonReachTests).</summary>
    [Fact]
    public void A_tool_the_person_does_not_have_is_never_found_or_listed()
    {
        var allowed = Tools.Where(t => t.Name is "list_holidays" or "who_is_away").ToList();
        var index = new ProtonToolIndex(allowed);

        index.Find("get_domain_finance").ShouldBeEmpty();
        index.Find("money of the company this month").ShouldNotContain("get_domain_finance");
        ProtonToolList.Write(allowed, []).ShouldBe("- **People, hours and time off.** list_holidays, who_is_away.");
    }

    [Fact]
    public void Every_tool_has_its_place_in_the_list()
    {
        Tools.Where(t => ProtonToolList.TitleOf(t) is null).Select(t => $"{t.Name} ({t.Endpoint.Name})").ShouldBeEmpty();
        ProtonToolList.Hints.Keys.ShouldBeSubsetOf(Tools.Select(t => t.Name));
        // the core tools are told in full, so a hint for one would never be read
        ProtonToolList.Hints.Keys.ShouldAllBe(t => !ProtonToolSearch.Core.Contains(t));
    }

    [Fact]
    public void The_list_names_every_other_tool_once_and_stays_short()
    {
        var others = Tools.Where(t => !ProtonToolSearch.Core.Contains(t.Name)).ToList();
        var list = ProtonToolList.Write(others, []);
        var names = System.Text.RegularExpressions.Regex.Replace(list, @"\([^)]*\)|\*\*[^*]*\*\*", "")
            .Replace("Changes: ", "").Split([',', '.', '\n', '-'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

        names.ShouldBe(others.Select(t => t.Name.StartsWith("propose_") ? t.Name["propose_".Length..] : t.Name), ignoreOrder: true);
        // sent with every question (cached): names and a few hints, not descriptions
        list.Length.ShouldBeLessThan(11_000);
        // the same for everyone with the same tools, whatever order they come in
        ProtonToolList.Write(others.AsEnumerable().Reverse(), []).ShouldBe(list);
        ProtonPrompts.ToolsFor(list).ShouldContain(list);
        ProtonPrompts.ToolsFor(list).ShouldNotContain("{");
    }

    [Fact]
    public void A_business_the_app_does_not_show_is_left_out_of_the_list()
    {
        ProtonToolList.Write(Tools, []).ShouldContain("**Execution sites.**");
        ProtonToolList.Write(Tools, [DomainCodes.Execution]).ShouldNotContain("**Execution sites.**");
    }

    private static ProtonToolContext Context(params string[] hidden) => new(
        new ClaimsPrincipal(), new UserAccess(1, RoleCodes.SuperAdmin, null, [], false, DomainCodes.All),
        Mock.Of<IAuthorizationService>(), Mock.Of<IServiceProvider>(), new DateOnly(2026, 12, 25), DayOfWeek.Monday, hidden);

    [Fact]
    public void With_one_business_shown_no_one_is_asked_which()
    {
        Should.Throw<ProtonToolInputException>(() => Context().DomainOf(null)).Message.ShouldContain("Which business");
        Context(DomainCodes.Execution).DomainOf(null).ShouldBe(DomainCodes.Design);
        Context(DomainCodes.Execution).DomainOf(ProtonDomain.Execution).ShouldBe(DomainCodes.Execution);
    }

    private static async Task<string> RefusalOf(string tool, object input)
        => (await Should.ThrowAsync<ProtonToolInputException>(() => Tools.Single(t => t.Name == tool)
            .RunAsync(JsonSerializer.SerializeToElement(input), Context(), CancellationToken.None))).Message;

    /// <summary>A refused input says what the tool takes, so the next call can be right.</summary>
    [Fact]
    public async Task A_refused_input_names_the_field_and_what_it_takes()
    {
        (await RefusalOf("get_recent_activity", new { period = "all_time" }))
            .ShouldBe("\"period\" has a value this tool doesn't take. It takes one of: " +
                      string.Join(", ", Enum.GetValues<ProtonPeriod>().Select(p => JsonNamingPolicy.SnakeCaseLower.ConvertName(p.ToString()))) + ".");
        (await RefusalOf("get_payment_history", new { project = 4 }))
            .ShouldBe("\"project\" isn't a field of this tool. Its fields: project_id (required).");
        (await RefusalOf("get_payment_history", new { })).ShouldBe("\"project_id\" is missing. Its fields: project_id (required).");
        (await RefusalOf("get_payment_history", new { project_id = "Alpha" })).ShouldBe("\"project_id\" has a value this tool doesn't take. It takes a whole number.");
        (await RefusalOf("get_time_summary", new { from = "last week" })).ShouldContain("a day as yyyy-mm-dd");
        (await RefusalOf("get_time_summary", "everything")).ShouldStartWith("The input must be an object");
        // no .NET type or serializer message
        (await RefusalOf("get_time_summary", new { user = 1, project = 2 })).ShouldStartWith("\"user\", \"project\" aren't fields of this tool.");
    }

    [Fact]
    public void Find_offers_only_the_kinds_it_looks_through()
    {
        var kinds = Tools.Single(t => t.Name == "find").InputSchema["properties"]!["types"]!["items"]!["enum"]!.AsArray().Select(k => k!.GetValue<string>()).ToList();

        kinds.ShouldContain("project");
        kinds.ShouldContain("client");
        kinds.ShouldContain("person");
        kinds.ShouldContain("website_project");
        kinds.ShouldContain("social_post");
        kinds.ShouldNotContain("meeting");
        kinds.ShouldNotContain("design_vo");
        kinds.ShouldNotContain("team");
    }

    [Fact]
    public void A_social_span_can_be_named_or_given_by_its_days()
    {
        new SocialAnalyticsInput { Period = ProtonPeriod.LastMonth }.Query(Context())
            .ShouldSatisfyAllConditions(q => q.From.ShouldBe(new DateOnly(2026, 11, 1)), q => q.To.ShouldBe(new DateOnly(2026, 11, 30)));
        new SocialAnalyticsInput { From = new DateOnly(2026, 12, 1), To = new DateOnly(2026, 12, 5) }.Query(Context()).From.ShouldBe(new DateOnly(2026, 12, 1));
        new SocialAnalyticsInput { Platform = SocialPlatform.Instagram }.Query(Context())
            .ShouldSatisfyAllConditions(q => q.From.ShouldBeNull(), q => q.Platform.ShouldBe(SocialPlatform.Instagram));
    }
}
