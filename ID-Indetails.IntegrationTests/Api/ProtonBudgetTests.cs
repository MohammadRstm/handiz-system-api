using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Data;
using ID_Indetails.api.DTO.Response.Auth;
using ID_Indetails.api.DTO.Response.Proton;
using ID_Indetails.api.Enums;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Shouldly;

namespace ID_Indetails.IntegrationTests.Api;

/// <summary>Small limits, so a question meets them in a few scripted calls: 2 lookups in 3 model calls, growing to 5 in 6, and 3 sums.</summary>
public class ProtonBudgetApiFactory : ProtonApiFactory
{
    /// <summary>The run log's lines, as the server writes them.</summary>
    public ConcurrentQueue<string> Runs { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Proton:MaxToolCallsPerQuestion", "2");
        builder.UseSetting("Proton:MaxRoundTrips", "3");
        builder.UseSetting("Proton:MaxHeavyToolCallsPerQuestion", "1");
        builder.UseSetting("Proton:MaxCalculationsPerQuestion", "3");
        builder.UseSetting("Proton:Investigation:MaxToolCalls", "5");
        builder.UseSetting("Proton:Investigation:MaxRoundTrips", "6");
        builder.UseSetting("Proton:Investigation:MaxHeavyToolCalls", "2");
        builder.ConfigureLogging(logging => logging.AddProvider(new RunLogProvider(Runs)));
    }

    private sealed class RunLogProvider(ConcurrentQueue<string> runs) : ILoggerProvider, ILogger
    {
        public ILogger CreateLogger(string categoryName) => this;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            var line = formatter(state, exception);
            if (line.StartsWith("Proton run ", StringComparison.Ordinal))
            {
                runs.Enqueue(line["Proton run ".Length..]);
            }
        }

        public void Dispose()
        {
        }
    }
}

/// <summary>Ten seconds a question, which an investigation can't stretch: lookups end after two thirds of it.</summary>
public sealed class ProtonShortTimeApiFactory : ProtonBudgetApiFactory
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Proton:QuestionTimeoutSeconds", "10");
        builder.UseSetting("Proton:StreamQuestionTimeoutSeconds", "10");
        builder.UseSetting("Proton:Investigation:TimeoutSeconds", "10");
    }
}

/// <summary>What the two test classes below share: asking either endpoint, and lookups that each find something new.</summary>
public abstract class ProtonBudgetSteps(ProtonBudgetApiFactory api)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower) },
    };

    protected ProtonBudgetApiFactory Api { get; } = api;

    protected AuthTestSteps Steps { get; } = new(api);

    protected async Task<AuthResponse> SuperAdminAsync()
    {
        Api.Anthropic.Reset();
        Api.Runs.Clear();
        var (_, _, superAdmin) = await Steps.ActiveSuperAdminAsync();
        return superAdmin;
    }

    protected async Task<ProtonReplyResponse> AskAsync(AuthResponse who, string text, Guid? conversationId = null, bool stream = false, bool voiceNote = false)
    {
        if (!stream)
        {
            var response = await Steps.Client.PostJsonAsync("/api/proton/messages", new { conversationId, text, voiceNote }, who.AccessToken);
            response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync());
            return await response.ReadAsync<ProtonReplyResponse>();
        }

        var request = new HttpRequestMessage(HttpMethod.Post, "/api/proton/messages/stream")
        {
            Content = new StringContent(JsonSerializer.Serialize(new { conversationId, text, voiceNote }), Encoding.UTF8, "application/json"),
        };
        request.Headers.Authorization = new("Bearer", who.AccessToken);
        using var streamed = await Steps.Client.SendAsync(request);
        var last = (await streamed.Content.ReadAsStringAsync()).Split("\n\n", StringSplitOptions.RemoveEmptyEntries).Last().Split('\n');
        last[0].ShouldBe("event: done", last[^1]);
        return JsonSerializer.Deserialize<ProtonReplyResponse>(last[1]["data: ".Length..], Json)!;
    }

    protected static string Look(string search) => FakeAnthropic.ToolUse("list_projects", new { search });

    protected static object LookBlock(string search)
        => new { type = "tool_use", id = $"toolu_{search}", name = "list_projects", input = new { search } };

    protected static object Sum(string expression, string id)
        => new { type = "tool_use", id = $"toolu_{id}", name = "calculate", input = new { expression } };

    protected static string Empty() => FakeAnthropic.Blocks("end_turn");

    protected JsonNode Run() => JsonNode.Parse(Api.Runs.ShouldHaveSingleItem())!;

    protected string Status(int request, int result = 0)
        => JsonNode.Parse(Api.Anthropic.ToolResults(request)[result]["content"]!.GetValue<string>())!["status"]!.GetValue<string>();
}

/// <summary>
/// How far a question goes, with a scripted model: one that needs more than the ordinary limits and keeps finding
/// things goes on, one going in circles doesn't, no limit or failure ends in an empty or generic answer once something
/// was found, and going further opens nothing the person asking couldn't reach before.
/// </summary>
public class ProtonBudgetTests(ProtonBudgetApiFactory api) : ProtonBudgetSteps(api), IClassFixture<ProtonBudgetApiFactory>
{
    [Fact]
    public async Task A_question_that_needs_more_grows_past_the_ordinary_limits_and_is_answered_in_full()
    {
        var superAdmin = await SuperAdminAsync();
        // nothing in the words asks for depth: the lookups do
        Api.Anthropic.Reply(FakeAnthropic.Blocks("tool_use", LookBlock("a"), LookBlock("b")), Look("c"), Look("d"), FakeAnthropic.Text("All four are on track."));

        var reply = await AskAsync(superAdmin, "Are a, b, c and d ok?");

        reply.Reply.ShouldBe("All four are on track.");
        reply.Limited.ShouldBeFalse();
        Enumerable.Range(1, 3).Select(i => Status(i)).ShouldAllBe(s => s == "ok");
        Enumerable.Range(0, 4).ShouldAllBe(i => !Api.Anthropic.OnlyWords(i) && Api.Anthropic.Notice(i) == null);
        var run = Run();
        run["budget"]!["stage"]!.GetValue<string>().ShouldBe("investigation");
        run["budget"]!["escalation"]!["reason"]!.GetValue<string>().ShouldBe("tool_calls");
        run["budget"]!["escalation"]!["after_lookups"]!.GetValue<int>().ShouldBe(2);
        run["ended_by"].ShouldBeNull();
        run["answer_by"]!.GetValue<string>().ShouldBe("model");
    }

    [Fact]
    public async Task An_ordinary_question_stays_ordinary_and_its_run_log_holds_no_words_or_data()
    {
        var superAdmin = await SuperAdminAsync();
        Api.Anthropic.Reply(Look("Cedar"), FakeAnthropic.Text("Cedar House is on track."));

        await AskAsync(superAdmin, "How is Cedar House?");

        var line = Api.Runs.ShouldHaveSingleItem();
        line.ShouldNotContain("Cedar", Case.Insensitive);
        var run = JsonNode.Parse(line)!;
        run["budget"]!["stage"]!.GetValue<string>().ShouldBe("ordinary");
        run["budget"]!["escalation"].ShouldBeNull();
        run["effort"]!.GetValue<string>().ShouldBe("medium");
        run["model_calls"]!.AsArray().Select(c => c!["stop"]!.GetValue<string>()).ShouldBe(["tool_use", "end_turn"]);
        run["tools"]!["calls"]!.AsArray().ShouldHaveSingleItem()!["tool"]!.GetValue<string>().ShouldBe("list_projects");
        run["tools"]!["completed"]!.GetValue<int>().ShouldBe(1);
        run["context_tokens"]!.GetValue<int>().ShouldBe(1680);
        run["cost_usd"]!.GetValue<decimal>().ShouldBeGreaterThan(0m);
        run["usage_id"]!.GetValue<long>().ShouldBeGreaterThan(0);
    }

    [Fact]
    public async Task At_the_investigations_own_limit_the_model_is_told_to_answer_with_what_it_has()
    {
        var superAdmin = await SuperAdminAsync();
        Api.Anthropic.Reply(
            FakeAnthropic.Blocks("tool_use", LookBlock("a"), LookBlock("b")),
            FakeAnthropic.Blocks("tool_use", LookBlock("c"), LookBlock("d")),
            FakeAnthropic.Blocks("tool_use", LookBlock("e"), LookBlock("f")),
            FakeAnthropic.Text("Five of the six are on track. I couldn't check f."));

        var reply = await AskAsync(superAdmin, "Are they ok?");

        reply.Reply.ShouldContain("I couldn't check f.");
        reply.Limited.ShouldBeTrue();
        // the sixth lookup isn't run, and the notice stands on its own after the results, never beside them. What was
        // read can still be worked out, so the tools stay on for that.
        (Status(3, 0), Status(3, 1)).ShouldBe(("ok", "refused"));
        Api.Anthropic.OnlyWords(3).ShouldBeFalse();
        Api.Anthropic.Notice(3).ShouldNotBeNull().ShouldContain("which parts of the question you couldn't check");
        Api.Anthropic.ToolResults(3).Count.ShouldBe(2);
        var run = Run();
        run["ended_by"]!.GetValue<string>().ShouldBe("tool_calls");
        run["tools"]!["rejected_at_limit"]!.GetValue<int>().ShouldBe(1);
        run["budget"]!["lookups"]!.GetValue<int>().ShouldBe(5);
    }

    [Fact]
    public async Task Sums_use_no_lookups_and_still_run_once_the_lookups_are_used_up()
    {
        var superAdmin = await SuperAdminAsync();
        Api.Anthropic.Reply(
            FakeAnthropic.Blocks("tool_use", LookBlock("a"), LookBlock("b"), Sum("2 * 3", "1")),
            FakeAnthropic.Blocks("tool_use", LookBlock("c"), LookBlock("d"), LookBlock("e")),
            FakeAnthropic.Blocks("tool_use", Sum("10 / 4", "2")),
            FakeAnthropic.Blocks("tool_use", LookBlock("f"), Sum("1 + 1", "3"), Sum("2 + 2", "4")),
            FakeAnthropic.Text("They come to 2.5 each."));

        var reply = await AskAsync(superAdmin, "What do they come to each?");

        reply.Reply.ShouldBe("They come to 2.5 each.");
        Api.Anthropic.Notice(2).ShouldNotBeNull().ShouldContain("work figures out");
        Status(3).ShouldBe("ok");
        // it was told, and asked for a lookup all the same: that ends the tools, sums included
        (Status(4, 0), Status(4, 1), Status(4, 2)).ShouldBe(("refused", "ok", "refused"));
        Api.Anthropic.ToolResults(4)[2].ToJsonString().ShouldContain("all its calculations");
        Enumerable.Range(0, 5).Select(Api.Anthropic.OnlyWords).ShouldBe([false, false, false, false, true]);
        var budget = Run()["budget"]!;
        (budget["lookups"]!.GetValue<int>(), budget["calculations"]!.GetValue<int>(), budget["calculations_limit"]!.GetValue<int>()).ShouldBe((5, 3, 3));
        Run()["ended_by"]!.GetValue<string>().ShouldBe("tool_calls");
    }

    [Fact]
    public async Task How_a_question_ran_is_kept_with_its_usage_and_holds_no_words_or_data()
    {
        var superAdmin = await SuperAdminAsync();
        Api.Anthropic.Reply(
            FakeAnthropic.Blocks("tool_use",
                new { type = "thinking", thinking = "The secret plan is Juniper.", signature = "sig" },
                LookBlock("Cedar"), Sum("4242 * 2", "1")),
            FakeAnthropic.Text("Cedar House is worth 8,484."));

        var reply = await AskAsync(superAdmin, "What is Cedar House worth?");

        await using var scope = Api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<IdIndetailsDbContext>();
        var row = await db.ProtonUsage.AsNoTracking().SingleAsync(u => u.ConversationId == reply.ConversationId);
        var kept = row.Diagnostics.ShouldNotBeNull();
        foreach (var word in new[] { "Cedar", "Juniper", "4242", "8484", "8,484", "worth", superAdmin.User.Email })
        {
            kept.ShouldNotContain(word, Case.Insensitive);
        }

        var run = JsonNode.Parse(kept)!;
        run["budget"]!["calculations"]!.GetValue<int>().ShouldBe(1);
        run["model_calls"]!.AsArray().Count.ShouldBe(2);
        // how many of the answer's figures were traced, never which: 8,484 is what the calculator gave
        run["figures"]!["checked"]!.GetValue<int>().ShouldBe(1);
        run["figures"]!["untraced"]!.GetValue<int>().ShouldBe(0);
        run["tools"]!["calls"]!.AsArray().Select(c => c!["tool"]!.GetValue<string>()).ShouldBe(["list_projects", "calculate"]);
        // the log's line is the same facts, with the row's ids and cost
        var line = Run();
        line["usage_id"]!.GetValue<long>().ShouldBe(row.Id);
        line["cost_usd"]!.GetValue<decimal>().ShouldBe(row.CostUsd, 0.00001m);
        JsonNode.DeepEquals(line["budget"], run["budget"]).ShouldBeTrue();
    }

    [Fact]
    public async Task Asking_the_same_thing_again_and_again_ends_in_an_answer_not_a_longer_search()
    {
        var superAdmin = await SuperAdminAsync();
        Api.Anthropic.Reply(Look("a"), Look("a"), Look("a"), FakeAnthropic.Text("There is one."));

        var reply = await AskAsync(superAdmin, "How many are there?");

        reply.Reply.ShouldBe("There is one.");
        Api.Anthropic.Requests.Count.ShouldBe(4);
        Api.Anthropic.OnlyWords(3).ShouldBeTrue();
        Run()["ended_by"]!.GetValue<string>().ShouldBe("no_progress");
        Run()["budget"]!["repeated"]!.GetValue<int>().ShouldBe(2);
    }

    [Fact]
    public async Task Lookups_that_all_fail_never_grow_the_budget()
    {
        var superAdmin = await SuperAdminAsync();
        Api.Anthropic.Reply(
            FakeAnthropic.ToolUse("get_project", new { project_id = 999_999_991 }),
            FakeAnthropic.ToolUse("get_project", new { project_id = 999_999_992 }),
            FakeAnthropic.Text("I couldn't find either."));

        var reply = await AskAsync(superAdmin, "How are the two going?");

        reply.Reply.ShouldBe("I couldn't find either.");
        reply.Limited.ShouldBeTrue();
        Api.Anthropic.OnlyWords(2).ShouldBeTrue();
        Run()["budget"]!["stage"]!.GetValue<string>().ShouldBe("ordinary");
        Run()["tools"]!["failed"]!.GetValue<int>().ShouldBe(2);
    }

    [Fact]
    public async Task Larger_analyses_grow_with_the_question_and_stop_at_their_own_limit()
    {
        var superAdmin = await SuperAdminAsync();
        Api.Anthropic.Reply(
            FakeAnthropic.ToolUse("get_attention", new { domain = "design" }),
            FakeAnthropic.ToolUse("get_attention", new { }),
            FakeAnthropic.ToolUse("get_attention", new { domain = "website" }),
            FakeAnthropic.Text("Two things need a look."));

        await AskAsync(superAdmin, "What needs a look?");

        (Status(1), Status(2), Status(3)).ShouldBe(("ok", "ok", "refused"));
        Api.Anthropic.ToolResults(3).Single().ToJsonString().ShouldContain("2 larger analyses");
        Run()["budget"]!["escalation"]!["reason"]!.GetValue<string>().ShouldBe("heavy_tool_calls");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_empty_reply_is_asked_for_again_once_and_leaves_no_trace_in_the_chat(bool stream)
    {
        var superAdmin = await SuperAdminAsync();
        Api.Anthropic.Reply(Look("a"), Empty(), FakeAnthropic.Text("One project, on track."), FakeAnthropic.Text("You're welcome."));

        var reply = await AskAsync(superAdmin, "How is a?", stream: stream);

        reply.Reply.ShouldBe("One project, on track.");
        reply.Limited.ShouldBeFalse();
        Api.Anthropic.OnlyWords(2).ShouldBeTrue();
        Api.Anthropic.Notice(2).ShouldNotBeNull().ShouldContain("no text in it");
        // the empty reply isn't sent back: the notice follows the results directly
        Roles(2).ShouldBe(["user", "assistant", "user", "system"]);
        Run()["recovery"]!["after"]!.GetValue<string>().ShouldBe("empty_reply");
        Run()["recovery"]!["answered"]!.GetValue<bool>().ShouldBeTrue();

        await AskAsync(superAdmin, "Thanks", reply.ConversationId);
        Roles(3).ShouldBe(["user", "assistant", "user", "system", "assistant", "user"]);
    }

    [Fact]
    public async Task Empty_twice_the_app_says_what_was_read_and_that_there_is_no_conclusion()
    {
        var superAdmin = await SuperAdminAsync();
        Api.Anthropic.Reply(
            FakeAnthropic.Blocks("tool_use", new { type = "text", text = "Hours rose 40% in October. Checking who logged them." }, LookBlock("a")),
            Empty(), Empty(), FakeAnthropic.Text("Carrying on."));

        var reply = await AskAsync(superAdmin, "Why did hours rise?");

        reply.Limited.ShouldBeTrue();
        reply.Reply.ShouldContain("I don't have a conclusion to give you yet");
        reply.Reply.ShouldContain("What I read: Projects.");
        reply.Reply.ShouldContain("not checked yet:\n- Hours rose 40% in October.");
        Api.Anthropic.Requests.Count.ShouldBe(3);
        Run()["answer_by"]!.GetValue<string>().ShouldBe("app");

        // what was read stays in the chat for the next question, in an order the provider accepts
        await AskAsync(superAdmin, "Carry on", reply.ConversationId);
        Roles(3).ShouldBe(["user", "assistant", "user", "system", "assistant", "user"]);
        Api.Anthropic.Requests[3]["messages"]!.ToJsonString().ShouldContain("tool_result");
    }

    [Fact]
    public async Task An_empty_reply_before_anything_was_looked_up_may_still_look_things_up()
    {
        var superAdmin = await SuperAdminAsync();
        Api.Anthropic.Reply(Empty(), Look("a"), FakeAnthropic.Text("One project."));

        var reply = await AskAsync(superAdmin, "How many projects?");

        reply.Reply.ShouldBe("One project.");
        Api.Anthropic.OnlyWords(1).ShouldBeFalse();
        Api.Anthropic.Notice(1).ShouldNotBeNull().ShouldContain("look things up first");
        Status(2).ShouldBe("ok");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_model_failure_after_something_was_found_still_ends_in_an_answer(bool stream)
    {
        var superAdmin = await SuperAdminAsync();
        Api.Anthropic.Reply(Look("a"));
        Api.Anthropic.Fail(HttpStatusCode.InternalServerError);
        Api.Anthropic.Reply(FakeAnthropic.Text("One project. I couldn't check its hours."));

        var reply = await AskAsync(superAdmin, "How is a?", stream: stream);

        reply.Reply.ShouldBe("One project. I couldn't check its hours.");
        reply.Limited.ShouldBeTrue();
        Api.Anthropic.OnlyWords(2).ShouldBeTrue();
        Run()["model_calls"]!.AsArray().Select(c => c!["stop"]!.GetValue<string>()).ShouldBe(["tool_use", "failed", "end_turn"]);

        // and when the model fails for good, the app says so with what was read
        Api.Runs.Clear();
        Api.Anthropic.Reset();
        Api.Anthropic.Reply(Look("b"));
        Api.Anthropic.Fail(HttpStatusCode.InternalServerError);
        Api.Anthropic.Fail(HttpStatusCode.InternalServerError);
        var partial = await AskAsync(superAdmin, "How is b?", stream: stream);
        partial.Reply.ShouldContain("What I read: Projects.");
        partial.Limited.ShouldBeTrue();
        Api.Anthropic.Requests.Count.ShouldBe(3);
    }

    [Fact]
    public async Task A_model_failure_after_a_card_was_prepared_still_fails_and_takes_the_card_back()
    {
        var superAdmin = await SuperAdminAsync();
        var project = await new ProjectTestSteps(Steps).CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Design);
        Api.Anthropic.Reply(Look("a"), FakeAnthropic.ToolUse("propose_add_requirement", new { project_id = project.Id, text = "Check the plans" }));
        Api.Anthropic.Fail(HttpStatusCode.InternalServerError);

        var response = await Steps.Client.PostJsonAsync("/api/proton/messages", new { text = "Add a requirement to check the plans" }, superAdmin.AccessToken);

        await response.ShouldFailWithAsync(503, ErrorCodes.ProtonUnavailable);
        await using var scope = Api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<IdIndetailsDbContext>();
        (await db.ProtonActions.AsNoTracking().SingleAsync(a => a.UserId == superAdmin.User.Id)).Status.ShouldBe(ProtonActionStatus.Superseded);
    }

    [Fact]
    public async Task Going_further_opens_nothing_new_and_a_change_still_waits_for_a_yes()
    {
        var superAdmin = await SuperAdminAsync();
        var (_, _, designAdmin) = await Steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Admin, DomainCodes.Design);
        var site = await new ProjectTestSteps(Steps).CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Execution);
        var project = await new ProjectTestSteps(Steps).CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Design);
        Api.Anthropic.Reply(
            Look("a"),
            FakeAnthropic.ToolUse("get_company_overview", new { period = "this_month" }),
            FakeAnthropic.Blocks("tool_use", LookBlock("c"),
                new { type = "tool_use", id = "toolu_site", name = "get_project", input = new { project_id = site.Id } }),
            FakeAnthropic.ToolUse("propose_add_requirement", new { project_id = project.Id, text = "Check the plans" }),
            FakeAnthropic.Text("Confirm it on the card."));

        var reply = await AskAsync(designAdmin, "Look at everything, then add a requirement to check the plans");

        Run()["budget"]!["stage"]!.GetValue<string>().ShouldBe("investigation");
        Status(2).ShouldBe("forbidden");
        Status(3, 1).ShouldBe("not_found");
        Api.Anthropic.ToolResults(3)[1].ToJsonString().ShouldNotContain(site.Title);
        // the same tools are offered at every step
        Api.Anthropic.ToolsOffered(4).ShouldBe(Api.Anthropic.ToolsOffered(0));
        reply.PendingAction.ShouldNotBeNull().Tool.ShouldBe("propose_add_requirement");
        await using var scope = Api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<IdIndetailsDbContext>();
        (await db.ProjectRequirements.CountAsync(r => r.ProjectId == project.Id)).ShouldBe(0);
    }

    [Fact]
    public async Task Buttons_under_the_answer_use_no_lookups_and_an_answer_with_them_is_a_whole_one()
    {
        var superAdmin = await SuperAdminAsync();
        Api.Anthropic.Reply(
            Look("a"), Look("b"),
            FakeAnthropic.Blocks("tool_use",
                new { type = "text", text = "Both are on track." },
                new { type = "tool_use", id = "toolu_s", name = "suggest_replies", input = new { replies = new[] { "Who is on them?", "What is next?" } } }),
            FakeAnthropic.Text("Want me to open one?"));

        var reply = await AskAsync(superAdmin, "Are a and b ok?");

        reply.Reply.ShouldBe("Both are on track.\n\nWant me to open one?");
        reply.Limited.ShouldBeFalse();
        Run()["budget"]!["stage"]!.GetValue<string>().ShouldBe("ordinary");
        Run()["budget"]!["lookups"]!.GetValue<int>().ShouldBe(2);
    }

    private List<string> Roles(int request)
        => Api.Anthropic.Requests[request]["messages"]!.AsArray().Select(m => m!["role"]!.GetValue<string>()).ToList();
}

/// <summary>A model that hangs: the time kept for the answer is used for one, and running out of all of it still leaves something.</summary>
public class ProtonOutOfTimeTests(ProtonShortTimeApiFactory api) : ProtonBudgetSteps(api), IClassFixture<ProtonShortTimeApiFactory>
{
    [Fact]
    public async Task A_model_call_that_hangs_is_given_up_in_time_to_write_the_answer()
    {
        var superAdmin = await SuperAdminAsync();
        Api.Anthropic.Reply(Look("a"));
        Api.Anthropic.HoldAfterStart(Look("b"));
        Api.Anthropic.Reply(FakeAnthropic.Text("One project. I ran out of time for the rest."));

        var reply = await AskAsync(superAdmin, "How is a?", stream: true);

        reply.Reply.ShouldBe("One project. I ran out of time for the rest.");
        reply.Limited.ShouldBeTrue();
        Api.Anthropic.OnlyWords(2).ShouldBeTrue();
        Run()["ended_by"]!.GetValue<string>().ShouldBe("time");
        Run()["recovery"].ShouldBeNull();
    }

    [Fact]
    public async Task An_answer_cut_off_by_the_end_of_the_time_is_kept_and_said_to_be_unfinished()
    {
        var superAdmin = await SuperAdminAsync();
        Api.Anthropic.Reply(Look("a"));
        Api.Anthropic.HoldAfterStart(FakeAnthropic.Text("There is one project and its hours are fine."), events: 3);

        var reply = await AskAsync(superAdmin, "How is a?", stream: true);

        reply.Reply.ShouldStartWith("There is one project");
        reply.Reply.ShouldContain("this answer isn't finished");
        reply.Reply.ShouldNotContain("hours are fine");
        reply.Limited.ShouldBeTrue();
        Run()["answer_by"]!.GetValue<string>().ShouldBe("app");
    }

    [Fact]
    public async Task On_the_plain_endpoint_running_out_of_time_leaves_what_was_read()
    {
        var superAdmin = await SuperAdminAsync();
        Api.Anthropic.Reply(Look("a"));
        Api.Anthropic.Hold(FakeAnthropic.Text("Too late."));

        var reply = await AskAsync(superAdmin, "How is a?");

        reply.Reply.ShouldContain("What I read: Projects.");
        reply.Limited.ShouldBeTrue();
        Run()["ended_by"]!.GetValue<string>().ShouldBe("time");
    }
}
