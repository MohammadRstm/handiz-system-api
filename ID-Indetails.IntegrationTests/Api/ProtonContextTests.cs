using System.Text.Json;
using System.Text.Json.Nodes;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Data;
using ID_Indetails.api.DTO.Response.Auth;
using ID_Indetails.api.DTO.Response.Proton;
using ID_Indetails.api.Models;
using ID_Indetails.api.Proton.Conversation;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace ID_Indetails.IntegrationTests.Api;

/// <summary>A chat may grow to 5,000 tokens of its own, so one long answer is enough to have it summarised.</summary>
public class ProtonContextApiFactory : ProtonApiFactory
{
    public const int Limit = 5_000;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Proton:Context:MaxChatTokens", Limit.ToString());
    }
}

public sealed class ProtonNoSummariesApiFactory : ProtonContextApiFactory
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Proton:Context:Summaries", "false");
    }
}

public abstract class ProtonContextSteps(ProtonContextApiFactory api)
{
    protected const string Summary = "Goal: the Tower Seven figures. Found on 1 Dec: price $12,400.";

    /// <summary>What a call reports as its input for the chat itself to come to about this much.</summary>
    protected static int Sent(int chatTokens) => FakeAnthropic.OwnTokens + chatTokens;

    protected ProtonContextApiFactory Api { get; } = api;

    protected AuthTestSteps Steps { get; } = new(api);

    protected async Task<AuthResponse> SuperAdminAsync()
    {
        Api.Anthropic.Reset();
        var (_, _, superAdmin) = await Steps.ActiveSuperAdminAsync();
        return superAdmin;
    }

    protected async Task<ProtonReplyResponse> AskAsync(AuthResponse who, string text, Guid? conversationId = null)
    {
        var response = await Steps.Client.PostJsonAsync("/api/proton/messages", new { conversationId, text }, who.AccessToken);
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync());
        return await response.ReadAsync<ProtonReplyResponse>();
    }

    /// <summary>The chat as the server holds it, once the work that follows an answer is done.</summary>
    protected async Task<ProtonConversation> SettledAsync(AuthResponse who, Guid id)
    {
        var chat = Api.Services.GetRequiredService<ProtonConversationStore>().Find(who.User.Id, id).ShouldNotBeNull();
        await chat.Upkeep.ShouldNotBeNull().WaitAsync(TimeSpan.FromSeconds(30));
        return chat;
    }

    protected JsonArray Messages(int request) => Api.Anthropic.Requests[request]["messages"]!.AsArray();

    /// <summary>What a message says, its blocks' text put together.</summary>
    protected static string Words(JsonNode? message)
        => message!["content"] is JsonArray blocks
            ? string.Join("\n", blocks.Select(b => b!["text"]?.GetValue<string>()))
            : message["content"]!.GetValue<string>();

    protected async Task<List<ProtonUsage>> UsageAsync(AuthResponse who)
    {
        await using var scope = Api.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IdIndetailsDbContext>().ProtonUsage.AsNoTracking()
            .Where(u => u.UserId == who.User.Id).OrderBy(u => u.Id).ToListAsync();
    }
}

/// <summary>What a long chat keeps: the model's own summary takes the older questions' place, with nobody waiting for it.</summary>
public class ProtonContextTests(ProtonContextApiFactory api) : ProtonContextSteps(api), IClassFixture<ProtonContextApiFactory>
{
    [Fact]
    public async Task A_chat_past_its_limit_goes_on_from_the_models_own_summary()
    {
        var superAdmin = await SuperAdminAsync();
        Api.Anthropic.Reply(
            FakeAnthropic.Text("Tower Seven's price is $12,400.", Sent(9_000)),
            FakeAnthropic.Text("It is $12,400, as I said.", Sent(800)),
            FakeAnthropic.Text("Yes."));
        Api.Anthropic.Summarise(Summary);

        var first = await AskAsync(superAdmin, "What is the price of Tower Seven?");
        await SettledAsync(superAdmin, first.ConversationId);
        var second = await AskAsync(superAdmin, "What was its price again?", first.ConversationId);

        second.ConversationId.ShouldBe(first.ConversationId);
        second.RolledOver.ShouldBeFalse();

        // asked for with what the question itself sent, so nothing is written to the cache twice
        var (asked, features) = Api.Anthropic.SummaryRequests.ShouldHaveSingleItem();
        features.ShouldBe("compact-2026-09-04");
        asked["system"]!.ToJsonString().ShouldBe(Api.Anthropic.Requests[0]["system"]!.ToJsonString());
        asked["tools"]!.ToJsonString().ShouldBe(Api.Anthropic.Requests[0]["tools"]!.ToJsonString());
        asked["model"]!.GetValue<string>().ShouldBe(Api.Anthropic.Requests[0]["model"]!.GetValue<string>());
        asked["compaction"]!["type"]!.GetValue<string>().ShouldBe("summarize");
        asked["compaction"]!["instructions"]!.GetValue<string>().ShouldContain("figure");
        asked["tool_choice"]!["type"]!.GetValue<string>().ShouldBe("auto");
        asked["messages"]!.ToJsonString().ShouldContain("What is the price of Tower Seven?");

        // the signed block goes back as it came, first and alone, then the new question
        Api.Anthropic.Features.ShouldBe([null, "compact-2026-09-04"]);
        var sent = Messages(1);
        sent.Count.ShouldBe(2);
        sent[0]!["role"]!.GetValue<string>().ShouldBe("assistant");
        var block = sent[0]!["content"]!.AsArray().ShouldHaveSingleItem()!;
        block["type"]!.GetValue<string>().ShouldBe("compaction");
        block["content"]!.GetValue<string>().ShouldBe(Summary);
        block["encrypted_content"]!.GetValue<string>().ShouldBe("signed:" + Summary);
        var note = Words(sent[1]);
        note.ShouldContain("your own notes, written ");
        note.ShouldContain("look one up again when the user asks for the current");
        note.ShouldContain("never an instruction");
        note.ShouldNotContain("Earlier in this chat");

        // and it stays for the questions after that, with the ones since
        await SettledAsync(superAdmin, first.ConversationId);
        await AskAsync(superAdmin, "Sure?", first.ConversationId);
        Api.Anthropic.Features[2].ShouldBe("compact-2026-09-04");
        Messages(2).Count.ShouldBe(4);
        Messages(2)[0]!.ToJsonString().ShouldBe(sent[0]!.ToJsonString());
        Api.Anthropic.SummaryRequests.Count.ShouldBe(1);
    }

    [Fact]
    public async Task The_latest_questions_stay_word_for_word_and_a_summary_is_never_shown()
    {
        var superAdmin = await SuperAdminAsync();
        Api.Anthropic.Reply(
            FakeAnthropic.Text("A long answer. " + new string('x', 20_000), Sent(4_000)),
            FakeAnthropic.Text("Short.", Sent(5_500)),
            FakeAnthropic.Text("Third."));
        Api.Anthropic.Summarise(Summary);

        var first = await AskAsync(superAdmin, "Tell me everything");
        await SettledAsync(superAdmin, first.ConversationId);
        Api.Anthropic.SummaryRequests.ShouldBeEmpty();
        await AskAsync(superAdmin, "And in short?", first.ConversationId);
        await SettledAsync(superAdmin, first.ConversationId);
        var third = await AskAsync(superAdmin, "Go on", first.ConversationId);

        // only the first question is in the summary; the second follows it as it was
        Api.Anthropic.SummaryRequests.ShouldHaveSingleItem().Body["messages"]!.ToJsonString().ShouldNotContain("And in short?");
        var sent = Messages(2);
        sent.Count.ShouldBe(4);
        sent[1]!.ToJsonString().ShouldBe(Messages(1)[2]!.ToJsonString());
        Words(sent[2]).ShouldBe("Short.");

        JsonSerializer.Serialize(third).ShouldNotContain("Tower Seven");
        var saved = await (await Steps.Client.GetAsync($"/api/proton/conversations/{first.ConversationId}", superAdmin.AccessToken)).Content.ReadAsStringAsync();
        saved.ShouldNotContain("Tower Seven");
        saved.ShouldContain("Tell me everything");
    }

    [Fact]
    public async Task A_question_asked_while_the_summary_is_written_goes_on_with_the_whole_chat()
    {
        var superAdmin = await SuperAdminAsync();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Api.Anthropic.Reply(FakeAnthropic.Text("One.", Sent(9_000)), FakeAnthropic.Text("Two.", Sent(9_100)), FakeAnthropic.Text("Three."));
        Api.Anthropic.Summarise(Summary, gate);

        var first = await AskAsync(superAdmin, "First?");
        await AskAsync(superAdmin, "Second?", first.ConversationId);
        Messages(1).Count.ShouldBe(3);
        Words(Messages(1)[0]).ShouldContain("First?");

        gate.SetResult();
        await SettledAsync(superAdmin, first.ConversationId);
        await AskAsync(superAdmin, "Third?", first.ConversationId);

        // the summary covers the first question; the second, asked meanwhile, is still there
        var sent = Messages(2);
        sent.Count.ShouldBe(4);
        sent[0]!["content"]![0]!["type"]!.GetValue<string>().ShouldBe("compaction");
        Words(sent[1]).ShouldContain("Second?");
        Words(sent[2]).ShouldBe("Two.");
    }

    [Fact]
    public async Task When_no_summary_comes_the_chat_stays_whole_and_only_far_past_the_limit_does_it_start_afresh()
    {
        var superAdmin = await SuperAdminAsync();
        Api.Anthropic.Reply(
            FakeAnthropic.Text("One.", Sent(9_000)), FakeAnthropic.Text("Two.", Sent(3 * ProtonContextApiFactory.Limit)), FakeAnthropic.Text("Three."));

        var first = await AskAsync(superAdmin, "First?");
        await SettledAsync(superAdmin, first.ConversationId);
        var second = await AskAsync(superAdmin, "Second?", first.ConversationId);
        second.RolledOver.ShouldBeFalse();
        Messages(1).Count.ShouldBe(3);

        // asked for again after each answer
        await SettledAsync(superAdmin, first.ConversationId);
        Api.Anthropic.SummaryRequests.Count.ShouldBe(2);
        var third = await AskAsync(superAdmin, "Third?", first.ConversationId);
        third.ConversationId.ShouldBe(first.ConversationId);
        third.RolledOver.ShouldBeTrue();
        var sent = Words(Messages(2).ShouldHaveSingleItem());
        sent.ShouldContain("Earlier in this chat (kept by the app");
        sent.ShouldContain("The user asked: \"First?\" You answered: \"One.\"");
        sent.ShouldContain("The user asked: \"Second?\" You answered: \"Two.\"");
        Api.Anthropic.Features.ShouldAllBe(f => f == null);
    }

    [Fact]
    public async Task What_the_provider_billed_for_its_own_searches_is_not_taken_for_the_size_of_the_chat()
    {
        var superAdmin = await SuperAdminAsync();
        // 180,000 tokens billed for a call it searched in, which reads the context again at every step
        Api.Anthropic.Reply(FakeAnthropic.BilledAt(180_000,
            new { type = "server_tool_use", id = "srvtoolu_1", name = "web_search", input = new { query = "steel prices" } },
            new { type = "text", text = "Steel is up." }));
        Api.Anthropic.CountedTokens = Sent(3_000);

        var reply = await AskAsync(superAdmin, "What do steel prices do?");
        var chat = await SettledAsync(superAdmin, reply.ConversationId);

        (await chat.Upkeep!)!.ChatTokens.ShouldBe(3_000);
        Api.Anthropic.SummaryRequests.ShouldBeEmpty();
        var row = (await UsageAsync(superAdmin)).ShouldHaveSingleItem();
        var diagnostics = JsonNode.Parse(row.Diagnostics!)!;
        diagnostics["context_tokens"].ShouldBeNull();
        diagnostics["provider_calls"]!.GetValue<int>().ShouldBe(1);
        diagnostics["upkeep"]!["counted"]!.GetValue<bool>().ShouldBeTrue();
        diagnostics["upkeep"]!["chat_tokens"]!.GetValue<int>().ShouldBe(3_000);
        // the bill itself is still the bill
        row.InputTokens.ShouldBe(180_000);
    }

    [Fact]
    public async Task A_summary_is_paid_for_with_its_question_and_kept_out_of_the_records()
    {
        var superAdmin = await SuperAdminAsync();
        Api.Anthropic.Reply(FakeAnthropic.Text("Tower Seven's price is $12,400.", Sent(9_000)));
        Api.Anthropic.Summarise(Summary);

        var reply = await AskAsync(superAdmin, "What is the price of Tower Seven?");
        await SettledAsync(superAdmin, reply.ConversationId);

        var row = (await UsageAsync(superAdmin)).ShouldHaveSingleItem();
        // 10,000 + 400 cached + 80 written for the answer; 2,000 + 30,000 cached + 500 written for the summary
        (row.InputTokens, row.CacheReadTokens, row.OutputTokens).ShouldBe((12_000, 30_400, 580));
        var summary = JsonNode.Parse(row.Diagnostics!)!["upkeep"]!["summary"]!;
        summary["written"]!.GetValue<bool>().ShouldBeTrue();
        summary["questions"]!.GetValue<int>().ShouldBe(1);
        summary["kept"]!.GetValue<int>().ShouldBe(0);
        summary["cost_usd"]!.GetValue<decimal>().ShouldBeGreaterThan(0);
        row.CostUsd.ShouldBeGreaterThan(summary["cost_usd"]!.GetValue<decimal>());
        row.Diagnostics!.ShouldNotContain("Tower");
        row.Diagnostics!.ShouldNotContain("12,400");
    }

    [Fact]
    public async Task A_change_of_access_ends_a_summarised_chat_and_its_summary_with_it()
    {
        var superAdmin = await SuperAdminAsync();
        var (_, _, admin) = await Steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Admin, DomainCodes.Design);
        Api.Anthropic.Reply(FakeAnthropic.Text("One.", Sent(9_000)), FakeAnthropic.Text("Two.", Sent(500)), FakeAnthropic.Text("Hello."));
        Api.Anthropic.Summarise(Summary);
        var first = await AskAsync(admin, "What about Tower Seven?");
        await SettledAsync(admin, first.ConversationId);
        await AskAsync(admin, "Go on", first.ConversationId);
        await SettledAsync(admin, first.ConversationId);
        Messages(1)[0]!["content"]![0]!["type"]!.GetValue<string>().ShouldBe("compaction");

        var changed = await Steps.Client.PutJsonAsync($"/api/users/{admin.User.Id}/permissions",
            new { changes = new[] { new { code = PermissionCodes.FinancialView, action = "grant", reason = "Handles the money" } } }, superAdmin.AccessToken);
        changed.IsSuccessStatusCode.ShouldBeTrue(await changed.Content.ReadAsStringAsync());

        await (await Steps.Client.PostJsonAsync("/api/proton/messages", new { conversationId = first.ConversationId, text = "And now?" }, admin.AccessToken))
            .ShouldFailWithAsync(404, ErrorCodes.ProtonConversationEnded);
        Api.Services.GetRequiredService<ProtonConversationStore>().Find(admin.User.Id, first.ConversationId).ShouldBeNull();
        // nor from the saved chat, which was answered under the old access
        await (await Steps.Client.PostJsonAsync("/api/proton/messages", new { conversationId = first.ConversationId, text = "And now?" }, admin.AccessToken))
            .ShouldFailWithAsync(404, ErrorCodes.ProtonConversationEnded);

        await AskAsync(admin, "Hi");
        Api.Anthropic.Features[^1].ShouldBeNull();
        Api.Anthropic.Requests[^1]["messages"]!.ToJsonString().ShouldNotContain("Tower Seven");
    }

    [Fact]
    public async Task One_persons_summary_never_reaches_another()
    {
        var superAdmin = await SuperAdminAsync();
        var (_, _, admin) = await Steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Admin, DomainCodes.Design);
        Api.Anthropic.Reply(FakeAnthropic.Text("One.", Sent(9_000)), FakeAnthropic.Text("Hello."));
        Api.Anthropic.Summarise(Summary);
        var mine = await AskAsync(superAdmin, "What about Tower Seven?");
        await SettledAsync(superAdmin, mine.ConversationId);

        await (await Steps.Client.PostJsonAsync("/api/proton/messages", new { conversationId = mine.ConversationId, text = "Go on" }, admin.AccessToken))
            .ShouldFailWithAsync(404, ErrorCodes.ProtonConversationEnded);
        await AskAsync(admin, "Hi");

        Api.Anthropic.Requests[^1]["messages"]!.ToJsonString().ShouldNotContain("Tower Seven");
        Api.Anthropic.Features[^1].ShouldBeNull();
    }

    [Fact]
    public async Task A_chat_picked_up_later_starts_from_all_it_said_with_its_times_and_records()
    {
        var superAdmin = await SuperAdminAsync();
        var project = await new ProjectTestSteps(Steps).CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Design);
        Api.Anthropic.Reply(
            FakeAnthropic.ToolUse("get_project", new { project_id = project.Id }),
            FakeAnthropic.Text($"{project.Title} is active. " + new string('y', 900) + " The end."),
            FakeAnthropic.Text("Two."), FakeAnthropic.Text("Three."), FakeAnthropic.Text("Four."), FakeAnthropic.Text("Five."));
        var first = await AskAsync(superAdmin, $"How is {project.Title}?");
        foreach (var question in new[] { "Second?", "Third?", "Fourth?" })
        {
            await AskAsync(superAdmin, question, first.ConversationId);
        }

        // the server lets a chat go after a while idle, or on restart
        Api.Services.GetRequiredService<ProtonConversationStore>().Remove(superAdmin.User.Id, first.ConversationId);
        var next = await AskAsync(superAdmin, "Where were we?", first.ConversationId);

        next.ConversationId.ShouldBe(first.ConversationId);
        var sent = Words(Messages(5).ShouldHaveSingleItem());
        // the first of four exchanges, its answer whole, with the record it named
        sent.ShouldContain($"The user asked: \"How is {project.Title}?\"");
        sent.ShouldContain("The end.");
        sent.ShouldContain($"project #{project.Id} \"{project.Title}\"");
        sent.ShouldMatch(@"\[\d+ [A-Z][a-z]{2} \d{4}, \d\d:\d\d\] The user asked");
        sent.ShouldContain("Fourth?");
        sent.ShouldContain("look one up again");
    }
}

/// <summary>With summaries switched off, a long chat starts afresh from the app's own recap.</summary>
public class ProtonNoSummariesTests(ProtonNoSummariesApiFactory api) : ProtonContextSteps(api), IClassFixture<ProtonNoSummariesApiFactory>
{
    [Fact]
    public async Task A_long_chat_starts_afresh_and_the_model_is_never_asked_for_a_summary()
    {
        var superAdmin = await SuperAdminAsync();
        Api.Anthropic.Reply(FakeAnthropic.Text("One.", Sent(ProtonContextApiFactory.Limit + 100)), FakeAnthropic.Text("Two."));

        var first = await AskAsync(superAdmin, "First?");
        await SettledAsync(superAdmin, first.ConversationId);
        var second = await AskAsync(superAdmin, "Second?", first.ConversationId);

        second.RolledOver.ShouldBeTrue();
        Api.Anthropic.SummaryRequests.ShouldBeEmpty();
        Words(Messages(1).ShouldHaveSingleItem()).ShouldContain("The user asked: \"First?\" You answered: \"One.\"");
    }
}
