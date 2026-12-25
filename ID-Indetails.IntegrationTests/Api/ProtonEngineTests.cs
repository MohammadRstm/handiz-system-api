using System.Net;
using System.Text.Json.Nodes;
using ID_Indetails.api.Configuration.Options;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Data;
using ID_Indetails.api.DTO.Response.Auth;
using ID_Indetails.api.DTO.Response.Proton;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Proton.Agent;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Shouldly;

namespace ID_Indetails.IntegrationTests.Api;

/// <summary>
/// Two cards may wait at once, one Confirm an hour, and tools are deferred past ten: small limits, to prove the
/// engine's caps and tool search.
/// </summary>
public sealed class ProtonEngineApiFactory : ProtonApiFactory
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Proton:Actions:MaxPendingActions", "2");
        builder.UseSetting("Proton:Actions:MaxConfirmedActionsPerHour", "1");
        builder.UseSetting("Proton:DeferToolsAbove", "10");
    }
}

/// <summary>
/// The rules every action goes through, with a scripted model: several cards wait at once (a changed request replaces
/// only its own card), the caps hold, a card made under other permissions can't be confirmed, and the user can see
/// what Proton proposed and what became of it.
/// </summary>
public class ProtonEngineTests(ProtonEngineApiFactory api) : IClassFixture<ProtonEngineApiFactory>
{
    private readonly AuthTestSteps _steps = new(api);
    private HttpClient Client => _steps.Client;

    private async Task<ProtonReplyResponse> AskAsync(AuthResponse who, object body)
    {
        var response = await Client.PostJsonAsync("/api/proton/messages", body, who.AccessToken);
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync());
        return await response.ReadAsync<ProtonReplyResponse>();
    }

    private JsonNode Result(int request) => JsonNode.Parse(api.Anthropic.ToolResults(request).Single()["content"]!.GetValue<string>())!;

    private Task<HttpResponseMessage> ConfirmAsync(AuthResponse who, Guid conversationId, Guid actionId)
        => Client.PostJsonAsync($"/api/proton/actions/{actionId}/confirm", new { conversationId }, who.AccessToken);

    private static object Requirement(long projectId, string text) => new { project_id = projectId, text };

    [Fact]
    public async Task Cards_wait_side_by_side_up_to_the_cap_and_a_changed_request_replaces_only_its_own()
    {
        api.Anthropic.Reset();
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var projects = new ProjectTestSteps(_steps);
        var alpha = await projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Design);
        var beta = await projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Design);
        api.Anthropic.Reply(
            FakeAnthropic.ToolUse("propose_add_requirement", Requirement(alpha.Id, "Check the plans")),
            FakeAnthropic.ToolUse("propose_add_requirement", Requirement(beta.Id, "Order samples")),
            FakeAnthropic.Text("Two cards to confirm."),
            // the same kind of change for the same project replaces its card; a third project is over the cap
            FakeAnthropic.ToolUse("propose_add_requirement", Requirement(alpha.Id, "Check the revised plans")),
            FakeAnthropic.ToolUse("propose_change_project_status", new { project_id = beta.Id, change = "hold" }),
            FakeAnthropic.Text("Done."));

        var first = await AskAsync(superAdmin, new { text = "Add a requirement to each" });
        first.PendingActions.Count.ShouldBe(2);
        first.PendingActions.Select(p => p.Target!.Id).ShouldBe([alpha.Id, beta.Id], ignoreOrder: true);

        var second = await AskAsync(superAdmin, new { conversationId = first.ConversationId, text = "Make Alpha's the revised plans, and put Beta on hold" });
        Result(4)["status"]!.GetValue<string>().ShouldBe("proposed");
        Result(5)["status"]!.GetValue<string>().ShouldBe("refused");
        Result(5)["message"]!.GetValue<string>().ShouldContain("already waiting");
        second.PendingActions.ShouldHaveSingleItem().Target!.Id.ShouldBe(alpha.Id);

        var mine = await (await Client.GetAsync("/api/proton/actions", superAdmin.AccessToken)).ReadAsync<List<ProtonActionSummaryResponse>>();
        mine.Single(a => a.Id == first.PendingActions.Single(p => p.Target!.Id == alpha.Id).Id).Status.ShouldBe(ProtonActionStatus.Superseded);
        mine.Single(a => a.Id == first.PendingActions.Single(p => p.Target!.Id == beta.Id).Id).Status.ShouldBe(ProtonActionStatus.Pending);

        // one Confirm an hour here
        (await ConfirmAsync(superAdmin, first.ConversationId, second.PendingActions[0].Id)).StatusCode.ShouldBe(HttpStatusCode.OK);
        await (await ConfirmAsync(superAdmin, first.ConversationId, first.PendingActions.Single(p => p.Target!.Id == beta.Id).Id))
            .ShouldFailWithAsync(422, ErrorCodes.ProtonActionLimit);
    }

    [Fact]
    public async Task Past_the_threshold_only_the_core_tools_are_sent_in_full_and_the_rest_are_found_by_search()
    {
        api.Anthropic.Reset();
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        api.Anthropic.Reply(FakeAnthropic.Text("Hello."), FakeAnthropic.Text("Again."));
        var first = await AskAsync(superAdmin, new { text = "Hi" });
        await AskAsync(superAdmin, new { conversationId = first.ConversationId, text = "And again" });

        var tools = api.Anthropic.Requests[0]["tools"]!.AsArray();
        // the search is Proton's own: the provider's bills every search as a longer prompt and can't be told what to prefer
        tools.ShouldNotContain(t => t!["type"] != null && t["type"]!.GetValue<string>().StartsWith("tool_search_tool"));
        bool Deferred(string name) => tools.Single(t => t!["name"]!.GetValue<string>() == name)!["defer_loading"]?.GetValue<bool>() == true;
        Deferred("search_tools").ShouldBeFalse();
        Deferred("find").ShouldBeFalse();
        Deferred("open_page").ShouldBeFalse();
        Deferred("compare_money").ShouldBeFalse();
        Deferred("list_payments").ShouldBeFalse();
        Deferred("get_finance_projects").ShouldBeTrue();
        Deferred("propose_add_requirement").ShouldBeTrue();
        // a project's profitability is sent up front; what a change would do to it is found through search
        Deferred("get_project_financial_summary").ShouldBeFalse();
        Deferred("simulate_project_financial_scenario").ShouldBeTrue();
        // a business's risks and spending trends load the whole business: found through search too
        Deferred("detect_project_financial_risks").ShouldBeTrue();
        Deferred("analyze_expense_trends").ShouldBeTrue();
        // Design's labour and its employees' utilization read every hour logged: found through search too
        Deferred("analyze_labor_costs").ShouldBeTrue();
        Deferred("analyze_employee_utilization").ShouldBeTrue();
        // the same list on every call, so it stays in the cached prefix
        api.Anthropic.Requests[1]["tools"]!.ToJsonString().ShouldBe(tools.ToJsonString());

        // the prompt names the ones that aren't sent in full, and only those
        var system = api.Anthropic.Requests[0]["system"]!.AsArray().ShouldHaveSingleItem()!;
        system["cache_control"].ShouldNotBeNull();
        var prompt = system["text"]!.GetValue<string>();
        prompt.ShouldContain("# All the tools you have");
        prompt[prompt.IndexOf("# All the tools you have", StringComparison.Ordinal)..].ShouldSatisfyAllConditions(
            list => list.ShouldContain("get_finance_projects"),
            list => list.ShouldContain("list_exchange_rates"),
            list => list.ShouldNotContain("compare_money"));
        api.Anthropic.Requests[1]["system"]!.ToJsonString().ShouldBe(api.Anthropic.Requests[0]["system"]!.ToJsonString());
    }

    private static object Search(string query) => new { query };

    private IReadOnlyList<string> Loaded(int request)
        => api.Anthropic.ToolResults(request).Single()["content"]!.AsArray()
            .Select(b => (b!["type"]!.GetValue<string>(), b["tool_name"]?.GetValue<string>()) is ("tool_reference", { } name) ? name : "not a tool").ToList();

    [Fact]
    public async Task A_search_loads_tools_by_name_and_is_neither_a_lookup_nor_kept_with_its_words()
    {
        api.Anthropic.Reset();
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        api.Anthropic.Reply(
            FakeAnthropic.ToolUse("search_tools", Search("exchange rate of the Lebanese pound")),
            FakeAnthropic.ToolUse("list_exchange_rates", new { currency = "LBP" }, "toolu_2"),
            FakeAnthropic.Text("It is 89,500."),
            FakeAnthropic.ToolUse("search_tools", Search("zzz qqq")),
            FakeAnthropic.Text("There is no such thing."));

        await AskAsync(superAdmin, new { text = "What rate do we use for the pound?" });

        Loaded(1).ShouldContain("list_exchange_rates");
        Loaded(1).Count.ShouldBeLessThanOrEqualTo(5);
        JsonNode.Parse(api.Anthropic.ToolResults(2).Single()["content"]!.GetValue<string>())!["data"]!["currencies"].ShouldNotBeNull();

        await using var scope = api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<IdIndetailsDbContext>();
        var used = await db.ProtonUsage.Where(u => u.UserId == superAdmin.User.Id).OrderByDescending(u => u.Id).FirstAsync();
        JsonNode.Parse(used.Tools)!.AsArray().ShouldHaveSingleItem()!["tool"]!.GetValue<string>().ShouldBe("list_exchange_rates");
        used.Diagnostics!.ShouldContain("tool_searches");
        used.Diagnostics!.ShouldNotContain("Lebanese");

        // a search that finds nothing says so in words, with where to look
        await AskAsync(superAdmin, new { text = "Something no tool knows" });
        api.Anthropic.ToolResults(4).Single()["content"]!.ToJsonString().ShouldContain("No tool");
    }

    [Fact]
    public async Task A_search_finds_only_the_tools_the_person_has()
    {
        api.Anthropic.Reset();
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var (_, _, employee) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Employee, DomainCodes.Design);
        var granted = await Client.PutJsonAsync($"/api/users/{employee.User.Id}/permissions",
            new { changes = new[] { new { code = PermissionCodes.ProtonUse, action = "grant", reason = "Tries Proton" } } }, superAdmin.AccessToken);
        granted.IsSuccessStatusCode.ShouldBeTrue(await granted.Content.ReadAsStringAsync());
        api.Anthropic.Reply(
            FakeAnthropic.ToolUse("search_tools", Search("list_exchange_rates get_domain_finance")),
            FakeAnthropic.ToolUse("search_tools", Search("money the clients owe us, profit and exchange rates"), "toolu_2"),
            // naming one it wasn't given gets it no further
            FakeAnthropic.ToolUse("list_exchange_rates", new { }, "toolu_3"),
            FakeAnthropic.Text("I can't see that."));

        await AskAsync(employee, new { text = "What do the clients owe us?" });

        var offered = api.Anthropic.ToolsOffered(0);
        offered.ShouldNotContain("list_exchange_rates");
        offered.ShouldNotContain("get_domain_finance");
        api.Anthropic.Requests[0]["system"]!.ToJsonString().ShouldNotContain("list_exchange_rates");
        foreach (var found in new[] { 1, 2 }.Select(r => api.Anthropic.ToolResults(r).Single()["content"]!))
        {
            var names = found is JsonArray blocks ? blocks.Select(b => b!["tool_name"]?.GetValue<string>()).OfType<string>() : [];
            names.ShouldBeSubsetOf(offered);
        }

        Result(3)["status"]!.GetValue<string>().ShouldBe("forbidden");
    }

    [Fact]
    public async Task Looking_for_a_tool_does_not_use_up_the_question()
    {
        api.Anthropic.Reset();
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var calls = api.Services.GetRequiredService<IOptions<ProtonOptions>>().Value.MaxRoundTrips;
        var searches = Enumerable.Range(1, ProtonToolSearch.FreeRounds)
            .Select(n => FakeAnthropic.ToolUse("search_tools", Search($"tools about subject {n}"), $"toolu_s{n}"));
        var lookups = Enumerable.Range(1, calls - 2).Select(n => FakeAnthropic.ToolUse("calculate", new { expression = $"{n} + 1", label = "a sum" }, $"toolu_{n}"));
        api.Anthropic.Reply([.. searches, .. lookups, FakeAnthropic.Text("Here is all of it.")]);

        var reply = await AskAsync(superAdmin, new { text = "Work through it" });

        reply.Reply.ShouldBe("Here is all of it.");
        reply.Limited.ShouldBeFalse();
        api.Anthropic.Requests.Count.ShouldBe(ProtonToolSearch.FreeRounds + calls - 1);

        // past the free ones a search counts as any other step, so a question that only searches still ends
        api.Anthropic.Reset();
        api.Anthropic.Reply([.. Enumerable.Range(1, ProtonToolSearch.FreeRounds + calls + 5)
            .Select(n => FakeAnthropic.ToolUse("search_tools", Search($"tools about subject {n}"), $"toolu_s{n}"))]);
        await Client.PostJsonAsync("/api/proton/messages", new { text = "Search for ever" }, superAdmin.AccessToken);
        api.Anthropic.Requests.Count.ShouldBeLessThanOrEqualTo(ProtonToolSearch.FreeRounds + calls + 1);
    }

    [Fact]
    public async Task A_card_made_under_other_permissions_cannot_be_confirmed()
    {
        api.Anthropic.Reset();
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var (_, _, admin) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Admin, DomainCodes.Design);
        var project = await new ProjectTestSteps(_steps).CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Design);
        api.Anthropic.Reply(FakeAnthropic.ToolUse("propose_add_requirement", Requirement(project.Id, "Check the plans")), FakeAnthropic.Text("Confirm it."));
        var reply = await AskAsync(admin, new { text = "Add a requirement" });

        var granted = await Client.PutJsonAsync($"/api/users/{admin.User.Id}/permissions",
            new { changes = new[] { new { code = PermissionCodes.FinancialView, action = "grant", reason = "Handles the money" } } }, superAdmin.AccessToken);
        granted.IsSuccessStatusCode.ShouldBeTrue(await granted.Content.ReadAsStringAsync());

        await (await ConfirmAsync(admin, reply.ConversationId, reply.PendingActions.Single().Id)).ShouldFailWithAsync(409, ErrorCodes.ProtonActionNotPending);
        var mine = await (await Client.GetAsync("/api/proton/actions", admin.AccessToken)).ReadAsync<List<ProtonActionSummaryResponse>>();
        mine.ShouldHaveSingleItem().Status.ShouldBe(ProtonActionStatus.Superseded);

        // what Proton did, everyone's: for those who manage Proton only
        await (await Client.GetAsync("/api/proton/actions/all", admin.AccessToken)).ShouldFailWithAsync(403, ErrorCodes.Forbidden);
        var all = await (await Client.GetAsync("/api/proton/actions/all", superAdmin.AccessToken)).ReadAsync<List<ProtonActionSummaryResponse>>();
        all.ShouldContain(a => a.Id == reply.PendingActions.Single().Id && a.Who == $"{admin.User.FirstName} {admin.User.LastName}".Trim());
    }
}
