using System.Net;
using System.Text.Json.Nodes;
using ID_Indetails.api.Constants;
using ID_Indetails.api.DTO.Response.Auth;
using ID_Indetails.api.DTO.Response.Insights;
using ID_Indetails.api.DTO.Response.Projects;
using ID_Indetails.api.DTO.Response.Proton;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Proton.Ui;
using Shouldly;

namespace ID_Indetails.IntegrationTests.Api;

/// <summary>
/// The company's pipeline: a site's price sent and not agreed is quoted, agreeing it moves it to what is left to bill,
/// a site with nothing sent is unpriced; only those who see the money and the company read it, leads only with Lead
/// Search and opportunities only with the board, and Proton reads it and opens its tab. The classes share one database, so each test follows its own site
/// and asserts no total.
/// </summary>
public class PipelineTests(ProtonApiFactory api) : IClassFixture<ProtonApiFactory>
{
    private const string Url = "/api/finance/insights/company/pipeline";

    private readonly AuthTestSteps _steps = new(api);
    private HttpClient Client => _steps.Client;
    private ProjectTestSteps Projects => new(_steps);
    private BoqTestSteps Boqs => new(_steps);

    private async Task<PipelineResponse> PipelineAsync(AuthResponse who)
    {
        var response = await Client.GetAsync(Url, who.AccessToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return await response.ReadAsync<PipelineResponse>();
    }

    private static PipelineBusinessResponse Execution(PipelineResponse pipeline) => pipeline.Businesses.Single(b => b.Domain == DomainCodes.Execution);

    private async Task<ProjectResponse> NewSiteAsync(AuthResponse superAdmin)
    {
        var site = await Projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Execution, projectFee: 0m);
        var rates = await Client.PutJsonAsync($"/api/projects/{site.Id}/pricing",
            new { supervisionRate = 0.10m, tvaRate = 0.11m, description = "The usual rates" }, superAdmin.AccessToken);
        rates.IsSuccessStatusCode.ShouldBeTrue(await rates.Content.ReadAsStringAsync());
        return site;
    }

    [Fact]
    public async Task A_price_sent_is_quoted_until_it_is_agreed_then_it_is_left_to_bill()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var site = await NewSiteAsync(superAdmin);

        // nothing sent yet: work the company has but hasn't priced
        Execution(await PipelineAsync(superAdmin)).Unpriced.ShouldContain(u => u.ProjectId == site.Id);

        var boq = await Boqs.CreateAsync(superAdmin.AccessToken, site.Id);
        await Boqs.SaveAsync(superAdmin.AccessToken, boq.Id, [BoqTestSteps.Line("Works as quoted", 1, 37_000_000m, unit: "lot")]);
        var sent = await Client.PostJsonAsync($"/api/boqs/{boq.Id}/deliveries", new { channel = "download" }, superAdmin.AccessToken);
        sent.IsSuccessStatusCode.ShouldBeTrue(await sent.Content.ReadAsStringAsync());

        var quoted = await PipelineAsync(superAdmin);
        var quote = Execution(quoted).Quoted.Items.Single(q => q.BoqId == boq.Id);
        // 10% supervision; TVA 11% on the work alone
        quote.Revenue.ShouldBe(40_700_000m);
        quote.ClientTotal.ShouldBe(44_770_000m);
        quote.DaysWaiting.ShouldBe(0);
        quote.Chase.ShouldBeFalse();
        Execution(quoted).Unpriced.ShouldNotContain(u => u.ProjectId == site.Id);
        quoted.Leads.ShouldNotBeNull();
        quoted.Opportunities.ShouldNotBeNull();
        quoted.Businesses.Select(b => b.Domain).ShouldBe([DomainCodes.Design, DomainCodes.Execution]);

        await Boqs.AgreeAsync(superAdmin.AccessToken, boq.Id);
        var agreed = Execution(await PipelineAsync(superAdmin));
        agreed.Quoted.Items.ShouldNotContain(q => q.BoqId == boq.Id);
        agreed.Agreed.TopToBill.ShouldContain(p => p.ProjectId == site.Id && p.ToBill == 44_770_000m && p.Outstanding == 0m);
    }

    private async Task GrantAsync(AuthResponse superAdmin, AuthResponse who, string code)
    {
        var granted = await Client.PutJsonAsync($"/api/users/{who.User.Id}/permissions",
            new { changes = new[] { new { code, action = "grant", reason = "Test" } } }, superAdmin.AccessToken);
        granted.IsSuccessStatusCode.ShouldBeTrue(await granted.Content.ReadAsStringAsync());
    }

    /// <summary>Proton asked to open the company overview's pipeline tab: what it opened, and its tool's result.</summary>
    private async Task<(ProtonUiCommand? Opened, JsonNode Result)> OpenPipelineTabAsync(AuthResponse who)
    {
        api.Anthropic.Reset();
        api.Anthropic.Reply(FakeAnthropic.ToolUse("open_surface", new { surface = "company_overview_tab", tab = "pipeline" }), FakeAnthropic.Text("Done."));
        var response = await Client.PostJsonAsync("/api/proton/messages", new { text = "Open the pipeline" }, who.AccessToken);
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync());
        var reply = await response.ReadAsync<ProtonReplyResponse>();
        return (reply.UiCommands.SingleOrDefault(), JsonNode.Parse(api.Anthropic.ToolResults(1).Single()["content"]!.GetValue<string>())!);
    }

    [Fact]
    public async Task Only_who_sees_the_money_and_the_company_reads_it_with_only_their_businesses_and_no_leads_without_Lead_Search()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var (_, _, admin) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Admin, DomainCodes.Design);

        (await Client.GetAsync(Url, admin.AccessToken)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        // the company without the money: still nothing, and Proton won't open its tab
        await GrantAsync(superAdmin, admin, PermissionCodes.CompanyView);
        (await Client.GetAsync(Url, admin.AccessToken)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        var refused = await OpenPipelineTabAsync(admin);
        refused.Opened.ShouldBeNull();
        refused.Result["status"]!.GetValue<string>().ShouldBe("forbidden");

        await GrantAsync(superAdmin, admin, PermissionCodes.FinancialView);
        var pipeline = await PipelineAsync(admin);
        (await OpenPipelineTabAsync(admin)).Opened.ShouldNotBeNull().CompanyTab.ShouldBe(ProtonCompanyTab.Pipeline);

        // a Design admin sees Design alone: no Execution quotes, and no leads without Lead Search
        pipeline.Businesses.ShouldHaveSingleItem().Domain.ShouldBe(DomainCodes.Design);
        pipeline.Businesses[0].Quoted.Count.ShouldBe(0);
        pipeline.Leads.ShouldBeNull();
        pipeline.Basis.LeftOut.ShouldContain(l => l.StartsWith("Execution"));
        pipeline.Basis.LeftOut.ShouldContain(l => l.StartsWith("Leads"));
        pipeline.Opportunities.ShouldBeNull();
        pipeline.Basis.LeftOut.ShouldContain(l => l.StartsWith("Opportunities"));
        pipeline.DueSoonDays.ShouldBe(30);
        pipeline.ChaseQuoteDays.ShouldBe(21);
    }

    [Fact]
    public async Task Open_opportunities_are_counted_by_stage_for_whoever_sees_the_board()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var before = (await PipelineAsync(superAdmin)).Opportunities.ShouldNotBeNull();
        foreach (var stage in new[] { "research", "meeting", "proposal" })
        {
            var added = await Client.PostJsonAsync("/api/opportunities",
                new { details = new { name = $"Pipeline {Guid.NewGuid():N}", organisation = "Marsa Hotels", source = "referral" }, stage }, superAdmin.AccessToken);
            added.StatusCode.ShouldBe(HttpStatusCode.Created, await added.Content.ReadAsStringAsync());
        }

        // other classes may add their own meanwhile, so the counts grew by at least this test's
        var after = (await PipelineAsync(superAdmin)).Opportunities.ShouldNotBeNull();
        (after.Research - before.Research).ShouldBeGreaterThanOrEqualTo(1);
        (after.Meeting - before.Meeting).ShouldBeGreaterThanOrEqualTo(1);
        (after.Proposal - before.Proposal).ShouldBeGreaterThanOrEqualTo(1);
        (after.WithoutNextStep - before.WithoutNextStep).ShouldBeGreaterThanOrEqualTo(3);
        after.Open.ShouldBe(after.Research + after.Contacted + after.Meeting + after.Proposal);
    }

    [Fact]
    public async Task Proton_reads_the_pipeline_with_how_to_keep_its_stages_apart()
    {
        api.Anthropic.Reset();
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        api.Anthropic.Reply(FakeAnthropic.ToolUse("read_pipeline", new { }), FakeAnthropic.Text("Here is the pipeline."));

        var response = await Client.PostJsonAsync("/api/proton/messages", new { text = "What's in the pipeline?" }, superAdmin.AccessToken);
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync());
        var reply = await response.ReadAsync<ProtonReplyResponse>();

        var result = JsonNode.Parse(api.Anthropic.ToolResults(1).Single()["content"]!.GetValue<string>())!["data"]!;
        result["figures"]!["businesses"]!.AsArray().Count.ShouldBe(2);
        result["figures"]!["opportunities"]!["open"].ShouldNotBeNull();
        result["note"]!.GetValue<string>().ShouldContain("A quote is a price sent, not work won");
        reply.Sources.ShouldContain(s => s.Label == "The company's pipeline");
    }
}
