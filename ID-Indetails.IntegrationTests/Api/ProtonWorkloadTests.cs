using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ID_Indetails.api.Constants;
using ID_Indetails.api.DTO.Response.Auth;
using ID_Indetails.api.DTO.Response.Proton;
using Shouldly;

namespace ID_Indetails.IntegrationTests.Api;

/// <summary>
/// Proton's workload tool, with a scripted model: who of a business is overloaded and who has room, from the endpoint's
/// rules with their facts. It needs report:view (the endpoint's own policy) and the business; employees aren't offered it,
/// and nothing in it is money.
/// </summary>
public class ProtonWorkloadTests(ProtonApiFactory api) : IClassFixture<ProtonApiFactory>
{
    private readonly AuthTestSteps _steps = new(api);
    private HttpClient Client => _steps.Client;
    private ProjectTestSteps Projects => new(_steps);

    /// <summary>One tool call on its own question: the tool's result (its data, basis and datasets, or a refusal's status), and the reply.</summary>
    private async Task<(JsonNode Result, ProtonReplyResponse Reply)> CallAsync(AuthResponse who, string tool, object input)
    {
        api.Anthropic.Reset();
        api.Anthropic.Reply(FakeAnthropic.ToolUse(tool, input), FakeAnthropic.Text("Here it is."));
        var response = await Client.PostJsonAsync("/api/proton/messages", new { text = "Who is overloaded?" }, who.AccessToken);
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync());
        var reply = await response.ReadAsync<ProtonReplyResponse>();
        return (JsonNode.Parse(api.Anthropic.ToolResults(1).Single()["content"]!.GetValue<string>())!, reply);
    }

    /// <summary>Every property name anywhere in a JSON value, nested objects and arrays included.</summary>
    private static IEnumerable<string> PropertyNames(JsonNode? node) => node switch
    {
        JsonObject o => o.SelectMany(p => PropertyNames(p.Value).Prepend(p.Key)),
        JsonArray a => a.SelectMany(PropertyNames),
        _ => [],
    };

    [Fact]
    public async Task An_admin_reads_who_is_overloaded_with_each_signs_fact_and_rule_and_nothing_about_pay()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var (_, _, siteAdmin) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Admin, DomainCodes.Execution);
        var (_, _, rami) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Employee, DomainCodes.Execution);
        var sites = new List<long>();
        for (var i = 0; i < 4; i++)
        {
            sites.Add((await Projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Execution, staffIds: [rami.User.Id])).Id);
        }

        // an admin of one business holds report:view by default, and the business is chosen for them
        var (workload, reply) = await CallAsync(siteAdmin, "analyze_team_workload", new { person_id = rami.User.Id });
        api.Anthropic.ToolsOffered(0).ShouldContain("analyze_team_workload");
        var data = workload["data"]!;
        data["domain"]!.GetValue<string>().ShouldBe(DomainCodes.Execution);
        var person = data["people"]!.AsArray().ShouldHaveSingleItem()!;
        person["user_id"]!.GetValue<long>().ShouldBe(rami.User.Id);
        person["level"]!.GetValue<string>().ShouldBe("overloaded");
        person["room_rank"]!.GetValue<int>().ShouldBe(1);
        var sign = person["signs"]!.AsArray().ShouldHaveSingleItem()!;
        sign["kind"]!.GetValue<string>().ShouldBe("many_sites");
        sign["hard"]!.GetValue<bool>().ShouldBeTrue();
        sign["fact"]!.GetValue<string>().ShouldBe("Oversees 4 active sites.");
        sign["rule"]!.GetValue<string>().ShouldStartWith("4 or more active sites");
        person["projects"]!.AsArray().Select(p => p!["project_id"]!.GetValue<long>()).ShouldBe(sites, ignoreOrder: true);
        person["hours"].ShouldBeNull();
        data["overloaded"]!.GetValue<int>().ShouldBe(1);
        data["note"]!.GetValue<string>().ShouldContain("never link it to pay");
        data["note"]!.GetValue<string>().ShouldContain("recommend one person");

        // the basis says the rules; the people as a table
        reply.Sources.ShouldHaveSingleItem().Label.ShouldStartWith("Execution workload");
        var rules = workload["basis"]!["rules"]!.AsArray().Select(r => r!.GetValue<string>()).ToList();
        rules.ShouldContain(r => r.StartsWith("Overloaded: a hard sign, or two signs or more."));
        workload["datasets"]!.AsArray().Select(d => d!["title"]!.GetValue<string>()).ShouldContain("Execution: workload by person");

        // no cost, rate, pay or salary anywhere
        var money = new Regex("cost|rate|usd|pay|salary|short|made_up", RegexOptions.IgnoreCase);
        PropertyNames(data).ShouldNotContain(n => money.IsMatch(n));
        workload["datasets"]!.ToJsonString().ShouldNotContain("(usd)");
    }

    [Fact]
    public async Task Employees_are_not_offered_it_and_another_business_is_not_found()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();

        // an employee never sees their colleagues' load
        var (_, _, employee) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Employee, DomainCodes.Design);
        (await CallAsync(employee, "analyze_team_workload", new { })).Result["status"]!.GetValue<string>().ShouldBe("forbidden");
        api.Anthropic.ToolsOffered(0).ShouldNotContain("analyze_team_workload");

        // a Design admin reads Design, never Execution
        var (_, _, admin) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Admin, DomainCodes.Design);
        (await CallAsync(admin, "analyze_team_workload", new { person_id = employee.User.Id })).Result["data"]!["people"]!.AsArray()
            .ShouldHaveSingleItem()!["user_id"]!.GetValue<long>().ShouldBe(employee.User.Id);
        (await CallAsync(admin, "analyze_team_workload", new { domain = "execution" })).Result["status"]!.GetValue<string>().ShouldBe("not_found");

        // someone who sees both is asked which
        (await CallAsync(superAdmin, "analyze_team_workload", new { })).Result["status"]!.GetValue<string>().ShouldBeOneOf("invalid", "refused");
    }
}
