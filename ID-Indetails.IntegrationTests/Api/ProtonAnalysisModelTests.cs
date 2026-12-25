using System.Net;
using System.Text.Json.Nodes;
using ID_Indetails.api.Data;
using ID_Indetails.api.DTO.Response.Auth;
using ID_Indetails.api.DTO.Response.Proton;
using ID_Indetails.api.Models;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace ID_Indetails.IntegrationTests.Api;

/// <summary>The analysis model takes over after three lookups, in chats long enough to be summarised after one long answer.</summary>
public class ProtonAnalysisApiFactory : ProtonBudgetApiFactory
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Proton:Analysis:AfterLookups", "3");
        builder.UseSetting("Proton:Context:MaxChatTokens", "5000");
    }
}

/// <summary>A budget with room for an everyday question and not for an analysis (0.25 and 1.00 USD).</summary>
public sealed class ProtonSmallBudgetApiFactory : ProtonAnalysisApiFactory
{
    protected override decimal MonthlyBudgetUsd => 0.9m;
}

public sealed class ProtonNoAnalysisApiFactory : ProtonAnalysisApiFactory
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Proton:Analysis:Enabled", "false");
    }
}

public abstract class ProtonAnalysisSteps(ProtonAnalysisApiFactory api) : ProtonBudgetSteps(api)
{
    protected const string Everyday = "claude-haiku-5-5";
    protected const string Analysis = "claude-sonnet-5-6";

    protected static string Forecast() => FakeAnthropic.ToolUse("forecast_company_cash", new { months = 2 });

    protected Task<ProtonReplyResponse> ChatAsync(AuthResponse who, string text, Guid? conversationId = null) => AskAsync(who, text, conversationId, stream: true);

    /// <summary>The model each request went to, in order.</summary>
    protected IReadOnlyList<string> Models() => Api.Anthropic.Requests.Select(ModelOf).ToList();

    protected static string ModelOf(JsonNode request) => request["model"]!.GetValue<string>();

    protected JsonNode LastRun() => JsonNode.Parse(Api.Runs.Last())!;

    protected async Task<ProtonBudgetResponse> BudgetAsync(AuthResponse who)
        => await (await Steps.Client.GetAsync("/api/proton/budget", who.AccessToken)).ReadAsync<ProtonBudgetResponse>();

    protected async Task<ProtonUsage> LastRowAsync(Guid conversationId)
    {
        await using var scope = Api.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IdIndetailsDbContext>().ProtonUsage.AsNoTracking()
            .Where(u => u.ConversationId == conversationId).OrderByDescending(u => u.Id).FirstAsync();
    }
}

/// <summary>
/// Which model answers, with a scripted one: every question starts with the everyday model, one that turns out to be
/// analysis goes on with the analysis model from the same place, and neither its failure nor the budget loses an answer.
/// </summary>
public class ProtonAnalysisModelTests(ProtonAnalysisApiFactory api) : ProtonAnalysisSteps(api), IClassFixture<ProtonAnalysisApiFactory>
{
    [Fact]
    public async Task An_everyday_question_never_reaches_the_analysis_model()
    {
        var superAdmin = await SuperAdminAsync();
        Api.Anthropic.Reply(Look("a"), Look("b"), FakeAnthropic.Text("Both are on track."));

        // the words ask for depth; what the question needed doesn't
        var reply = await ChatAsync(superAdmin, "Analyse a and b in depth.");

        Models().ShouldBe([Everyday, Everyday, Everyday]);
        Run()["analysis"].ShouldBeNull();
        (await LastRowAsync(reply.ConversationId)).Model.ShouldBe(Everyday);
    }

    [Fact]
    public async Task A_question_that_uses_an_analysis_goes_on_with_the_analysis_model_from_the_same_place()
    {
        var superAdmin = await SuperAdminAsync();
        Api.Anthropic.Reply(
            FakeAnthropic.Blocks("tool_use",
                new { type = "thinking", thinking = "The forecast first.", signature = "sig" },
                new { type = "tool_use", id = "toolu_1", name = "forecast_company_cash", input = new { months = 2 } }),
            Look("a"), FakeAnthropic.Text("Cash holds up."));

        var reply = await ChatAsync(superAdmin, "Will we be ok?");

        reply.Reply.ShouldBe("Cash holds up.");
        Models().ShouldBe([Everyday, Analysis, Analysis]);
        var (before, after) = (Api.Anthropic.Requests[0], Api.Anthropic.Requests[1]);
        // the same instructions and tools, and every message so far as it was, the reasoning included
        JsonNode.DeepEquals(before["system"], after["system"]).ShouldBeTrue();
        JsonNode.DeepEquals(before["tools"], after["tools"]).ShouldBeTrue();
        JsonNode.DeepEquals(before["messages"]![0], after["messages"]![0]).ShouldBeTrue();
        after["messages"]![1]!["content"]![0]!["signature"]!.GetValue<string>().ShouldBe("sig");
        Status(1).ShouldBe("ok");

        var run = Run();
        run["model"]!.GetValue<string>().ShouldBe(Analysis);
        run["analysis"]!["reason"]!.GetValue<string>().ShouldBe("analysis_tool");
        run["analysis"]!["started"]!.GetValue<bool>().ShouldBeTrue();
        run["analysis"]!["at_model_call"]!.GetValue<int>().ShouldBe(2);
        run["model_calls"]!.AsArray().Select(c => c!["model"]!.GetValue<string>()).ShouldBe([Everyday, Analysis, Analysis]);
        // each call at its own model's prices: 1,200 in, 80 out and 400 from the cache
        const decimal everyday = (1200 * 0.10m + 80 * 0.50m + 400 * 0.01m) / 1_000_000m;
        const decimal analysis = (1200 * 2m + 80 * 10m + 400 * 0.10m) / 1_000_000m;
        (await LastRowAsync(reply.ConversationId)).CostUsd.ShouldBe(everyday + 2 * analysis, 0.00001m);
        // the page that shows the spending names both
        var budget = await BudgetAsync(superAdmin);
        (budget.Model, budget.AnalysisModel).ShouldBe((Everyday, Analysis));
    }

    [Fact]
    public async Task Putting_several_lookups_together_is_analysis_and_failed_ones_dont_count()
    {
        var superAdmin = await SuperAdminAsync();
        Api.Anthropic.Reply(
            FakeAnthropic.Blocks("tool_use", LookBlock("a"), LookBlock("b")),
            // the same again and a record that isn't there: nothing new was found
            FakeAnthropic.Blocks("tool_use", LookBlock("a"), new { type = "tool_use", id = "toolu_none", name = "get_project", input = new { project_id = 999_999_991 } }),
            Look("c"), FakeAnthropic.Text("All three are on track."));

        await ChatAsync(superAdmin, "Are they ok?");

        Models().ShouldBe([Everyday, Everyday, Everyday, Analysis]);
        Run()["analysis"]!["reason"]!.GetValue<string>().ShouldBe("lookups");
        Run()["analysis"]!["after_found"]!.GetValue<int>().ShouldBe(3);
    }

    [Fact]
    public async Task Working_a_figure_out_from_what_was_found_is_analysis_and_arithmetic_alone_isnt()
    {
        var superAdmin = await SuperAdminAsync();
        Api.Anthropic.Reply(FakeAnthropic.Blocks("tool_use", Sum("3000 * 0.15", "s1")), FakeAnthropic.Text("450."),
            Look("a"), FakeAnthropic.Blocks("tool_use", Sum("200 * 1.1", "s2")), FakeAnthropic.Text("It would come to 220."));

        await ChatAsync(superAdmin, "15% of 3,000?");
        Status(1).ShouldBe("ok");
        Models().ShouldBe([Everyday, Everyday]);

        await ChatAsync(superAdmin, "What would a cost 10% more?");
        Status(4).ShouldBe("ok");
        Models().ShouldBe([Everyday, Everyday, Everyday, Everyday, Analysis]);
    }

    [Fact]
    public async Task An_analysis_that_couldnt_run_brings_no_analysis_model()
    {
        var superAdmin = await SuperAdminAsync();
        Api.Anthropic.Reply(FakeAnthropic.ToolUse("forecast_company_cash", new { months = 900 }), FakeAnthropic.Text("I can look 12 months ahead."));

        await ChatAsync(superAdmin, "Cash in 75 years?");

        Status(1).ShouldNotBe("ok");
        Models().ShouldBe([Everyday, Everyday]);
    }

    [Fact]
    public async Task A_question_right_after_an_analysis_starts_with_its_model_and_the_chat_then_goes_back()
    {
        var superAdmin = await SuperAdminAsync();
        Api.Anthropic.Reply(Forecast(), FakeAnthropic.Text("Cash holds up."), FakeAnthropic.Text("You're welcome."), FakeAnthropic.Text("Good night."));

        var chat = (await ChatAsync(superAdmin, "Will we be ok?")).ConversationId;
        await ChatAsync(superAdmin, "Thanks.", chat);
        LastRun()["analysis"]!["reason"]!.GetValue<string>().ShouldBe("follow_up");
        // the question before it wasn't analysis, so this one is an everyday one again
        await ChatAsync(superAdmin, "Bye.", chat);

        Models().ShouldBe([Everyday, Analysis, Analysis, Everyday]);
        LastRun()["analysis"].ShouldBeNull();
    }

    [Fact]
    public async Task A_reply_that_isnt_streamed_keeps_the_everyday_model()
    {
        var superAdmin = await SuperAdminAsync();
        Api.Anthropic.Reply(Forecast(), FakeAnthropic.Text("Cash holds up."));

        await AskAsync(superAdmin, "Will we be ok?");

        Models().ShouldBe([Everyday, Everyday]);
        Run()["analysis"].ShouldBeNull();
    }

    [Fact]
    public async Task When_the_analysis_model_fails_the_everyday_one_carries_on_from_the_same_place()
    {
        var superAdmin = await SuperAdminAsync();
        Api.Anthropic.Reply(Forecast());
        Api.Anthropic.Fail(HttpStatusCode.NotFound);
        Api.Anthropic.Reply(Look("a"), FakeAnthropic.Text("Cash holds up."), FakeAnthropic.Text("You're welcome."));

        var reply = await ChatAsync(superAdmin, "Will we be ok?");

        (reply.Reply, reply.Limited).ShouldBe(("Cash holds up.", false));
        Models().ShouldBe([Everyday, Analysis, Everyday, Everyday]);
        // the lost call is made again as it was, tools and all, and nothing is looked up twice
        JsonNode.DeepEquals(Api.Anthropic.Requests[1]["messages"], Api.Anthropic.Requests[2]["messages"]).ShouldBeTrue();
        Api.Anthropic.OnlyWords(2).ShouldBeFalse();
        var run = Run();
        run["tools"]!["calls"]!.AsArray().Select(c => c!["tool"]!.GetValue<string>()).ShouldBe(["forecast_company_cash", "list_projects"]);
        run["analysis"]!["fell_back"]!.GetValue<bool>().ShouldBeTrue();
        run["model"]!.GetValue<string>().ShouldBe(Everyday);
        run["recovery"].ShouldBeNull();

        // it isn't tried again on the next question for having answered this one
        await ChatAsync(superAdmin, "Thanks.", reply.ConversationId);
        Models().Last().ShouldBe(Everyday);
    }

    [Fact]
    public async Task A_chat_is_looked_after_by_the_everyday_model_and_its_summary_serves_both()
    {
        var superAdmin = await SuperAdminAsync();
        Api.Anthropic.CountedTokens = FakeAnthropic.OwnTokens + 9_000;
        Api.Anthropic.Summarise("Goal: next year's cash.");
        Api.Anthropic.Reply(Forecast(), FakeAnthropic.Text("Cash holds up."), FakeAnthropic.Text("In March."));

        var chat = (await ChatAsync(superAdmin, "Will we be ok?")).ConversationId;
        await UntilAsync(async () => (await LastRowAsync(chat)).Diagnostics!.Contains("upkeep", StringComparison.Ordinal));
        await ChatAsync(superAdmin, "When is it lowest?", chat);

        ModelOf(Api.Anthropic.SummaryRequests.ShouldHaveSingleItem().Body).ShouldBe(Everyday);
        Models().ShouldBe([Everyday, Analysis, Analysis]);
        Api.Anthropic.Requests[2]["messages"]![0]!["content"]![0]!["type"]!.GetValue<string>().ShouldBe("compaction");
    }

    private static async Task UntilAsync(Func<Task<bool>> ready)
    {
        for (var i = 0; i < 100 && !await ready(); i++)
        {
            await Task.Delay(50);
        }

        (await ready()).ShouldBeTrue();
    }
}

public class ProtonAnalysisBudgetTests(ProtonSmallBudgetApiFactory api) : ProtonAnalysisSteps(api), IClassFixture<ProtonSmallBudgetApiFactory>
{
    [Fact]
    public async Task A_budget_with_no_room_for_an_analysis_still_answers_with_the_everyday_model()
    {
        var superAdmin = await SuperAdminAsync();
        Api.Anthropic.Reply(Forecast(), Look("a"), FakeAnthropic.Text("Cash holds up."));

        var reply = await ChatAsync(superAdmin, "Will we be ok?");

        reply.Reply.ShouldBe("Cash holds up.");
        Models().ShouldBe([Everyday, Everyday, Everyday]);
        Run()["analysis"]!["started"]!.GetValue<bool>().ShouldBeFalse();
    }
}

public class ProtonAnalysisOffTests(ProtonNoAnalysisApiFactory api) : ProtonAnalysisSteps(api), IClassFixture<ProtonNoAnalysisApiFactory>
{
    [Fact]
    public async Task Switched_off_the_everyday_model_answers_everything()
    {
        var superAdmin = await SuperAdminAsync();
        Api.Anthropic.Reply(Forecast(), Look("a"), FakeAnthropic.Text("Cash holds up."));

        (await ChatAsync(superAdmin, "Will we be ok?")).Reply.ShouldBe("Cash holds up.");

        Models().ShouldBe([Everyday, Everyday, Everyday]);
        Run()["analysis"].ShouldBeNull();
        (await BudgetAsync(superAdmin)).AnalysisModel.ShouldBeNull();
    }
}
