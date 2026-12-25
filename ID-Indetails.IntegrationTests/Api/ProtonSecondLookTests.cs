using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using ID_Indetails.api.DTO.Response.Proton;
using Microsoft.AspNetCore.Hosting;
using Shouldly;

namespace ID_Indetails.IntegrationTests.Api;

public sealed class ProtonNoSecondLookApiFactory : ProtonAnalysisApiFactory
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Proton:Analysis:SecondLook", "false");
    }
}

public abstract class ProtonSecondLookSteps(ProtonAnalysisApiFactory api) : ProtonAnalysisSteps(api)
{
    protected const string Question = "We took 48,000 in October and spent 31,500. How does the cash look after that?";

    protected const string Wrong = "the 31,500 you spent is the bigger of the two";

    protected const string Right = "the 48,000 you took is the bigger of the two";

    protected const string Answer =
        "Of the two figures you gave, " + Wrong + ". On what the app holds today, the months ahead look steady, with nothing that has to be paid at once. " +
        "I would still ask for the open invoices first, since most of what comes in depends on them being paid on time.";

    protected static string Doubts(params (string Says, string Right)[] wrong)
        => FakeAnthropic.Text(JsonSerializer.Serialize(new { wrong = wrong.Select(w => new { says = w.Says, right = w.Right, shown_by = "the question" }) }));

    protected static string Ruling(params (string Find, string Replace)[] edits)
        => FakeAnthropic.Text(JsonSerializer.Serialize(new { edits = edits.Select(e => new { find = e.Find, replace = e.Replace }) }));

    protected JsonNode? Look() => LastRun()["second_look"];
}

/// <summary>
/// An analytical answer is read once more against its lookups before it is final, with a scripted model: a wrong
/// statement both models agree on is corrected where it stands, and nothing about the look can lose the answer.
/// </summary>
public class ProtonSecondLookTests(ProtonAnalysisApiFactory api) : ProtonSecondLookSteps(api), IClassFixture<ProtonAnalysisApiFactory>
{
    [Fact]
    public async Task A_wrong_statement_is_corrected_before_the_answer_is_final_and_the_next_question_knows()
    {
        var superAdmin = await SuperAdminAsync();
        Api.Anthropic.Reply(Forecast(), FakeAnthropic.Text(Answer), Doubts((Wrong, Right)), Ruling((Wrong, Right)));

        var reply = await ChatAsync(superAdmin, Question);

        var corrected = Answer.Replace(Wrong, Right);
        reply.Reply.ShouldBe(corrected);
        // the everyday model looks, and the one that wrote the answer rules
        Models().ShouldBe([Everyday, Analysis, Everyday, Analysis]);
        var (look, ruling) = (Api.Anthropic.Requests[2], Api.Anthropic.Requests[3]);
        look["tools"].ShouldBeNull();
        ruling["tools"].ShouldBeNull();
        var asked = look["messages"]![0]!["content"]!.ToJsonString();
        asked.ShouldContain("RESULT of forecast_company_cash");
        ruling["messages"]![0]!["content"]!.ToJsonString().ShouldContain("flagged");

        (Look()!["doubted"]!.GetValue<int>(), Look()!["corrected"]!.GetValue<int>(), Look()!["failed"]!.GetValue<bool>()).ShouldBe((1, 1, false));
        // paid for with the question, which is still the analysis model's
        var row = await LastRowAsync(reply.ConversationId);
        const decimal everyday = (1200 * 0.10m + 80 * 0.50m + 400 * 0.01m) / 1_000_000m;
        const decimal analysis = (1200 * 2m + 80 * 10m + 400 * 0.10m) / 1_000_000m;
        row.CostUsd.ShouldBe(2 * everyday + 2 * analysis, 0.00001m);
        (row.Model, row.RoundTrips, row.Answer).ShouldBe((Analysis, 2, corrected));

        Api.Anthropic.Reply(FakeAnthropic.Text("You're welcome."), FakeAnthropic.Text("Any time."));
        await ChatAsync(superAdmin, "Thanks.", reply.ConversationId);
        var next = Api.Anthropic.Requests[4]["messages"]!.AsArray();
        // the model's own words stay as it wrote them, and it is told what was read instead, once
        next.ToJsonString().ShouldContain(Wrong);
        next[^1]!.ToJsonString().ShouldContain($"{Right}\\u0022 instead of");
        await ChatAsync(superAdmin, "Bye.", reply.ConversationId);
        Api.Anthropic.Requests[5]["messages"]!.AsArray()[^1]!.ToJsonString().ShouldNotContain("instead of");
    }

    [Fact]
    public async Task An_answer_nothing_is_wrong_with_costs_one_small_call()
    {
        var superAdmin = await SuperAdminAsync();
        Api.Anthropic.Reply(Forecast(), FakeAnthropic.Text(Answer), Doubts());

        (await ChatAsync(superAdmin, Question)).Reply.ShouldBe(Answer);

        Models().ShouldBe([Everyday, Analysis, Everyday]);
        (Look()!["doubted"]!.GetValue<int>(), Look()!["corrected"]!.GetValue<int>()).ShouldBe((0, 0));
    }

    [Fact]
    public async Task A_doubt_the_author_doesnt_share_and_a_made_up_figure_change_nothing()
    {
        var superAdmin = await SuperAdminAsync();
        Api.Anthropic.Reply(Forecast(), FakeAnthropic.Text(Answer), Doubts((Wrong, Right)), Ruling());
        (await ChatAsync(superAdmin, Question)).Reply.ShouldBe(Answer);

        Api.Anthropic.Reply(Forecast(), FakeAnthropic.Text(Answer), Doubts((Wrong, Right)), Ruling((Wrong, "the 77,123 you took is the bigger of the two")));
        (await ChatAsync(superAdmin, Question)).Reply.ShouldBe(Answer);
        (Look()!["doubted"]!.GetValue<int>(), Look()!["corrected"]!.GetValue<int>()).ShouldBe((1, 0));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_look_that_fails_leaves_the_answer_as_it_was_written(bool afterDoubts)
    {
        var superAdmin = await SuperAdminAsync();
        Api.Anthropic.Reply(Forecast(), FakeAnthropic.Text(Answer));
        if (afterDoubts)
        {
            Api.Anthropic.Reply(Doubts((Wrong, Right)));
        }

        Api.Anthropic.Fail(HttpStatusCode.InternalServerError);

        var reply = await ChatAsync(superAdmin, Question);

        (reply.Reply, reply.Limited).ShouldBe((Answer, false));
        // asked once: a second try would only keep the user waiting
        Models().Count.ShouldBe(afterDoubts ? 4 : 3);
        Look()!["failed"]!.GetValue<bool>().ShouldBeTrue();
    }

    [Fact]
    public async Task An_everyday_answer_and_a_short_one_have_none()
    {
        var superAdmin = await SuperAdminAsync();
        Api.Anthropic.Reply(Look("a"), FakeAnthropic.Text(Answer));
        (await ChatAsync(superAdmin, Question)).Reply.ShouldBe(Answer);
        Models().ShouldBe([Everyday, Everyday]);
        Look().ShouldBeNull();

        Api.Anthropic.Reply(Forecast(), FakeAnthropic.Text("Cash holds up: 48,000 came in."));
        await ChatAsync(superAdmin, Question);
        Models().ShouldBe([Everyday, Everyday, Everyday, Analysis]);
        Look().ShouldBeNull();
    }
}

public class ProtonNoSecondLookTests(ProtonNoSecondLookApiFactory api) : ProtonSecondLookSteps(api), IClassFixture<ProtonNoSecondLookApiFactory>
{
    [Fact]
    public async Task Switched_off_no_answer_has_one()
    {
        var superAdmin = await SuperAdminAsync();
        Api.Anthropic.Reply(Forecast(), FakeAnthropic.Text(Answer));

        (await ChatAsync(superAdmin, Question)).Reply.ShouldBe(Answer);

        Models().ShouldBe([Everyday, Analysis]);
        Look().ShouldBeNull();
    }
}
