using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ID_Indetails.api.Configuration.Options;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Data;
using ID_Indetails.api.DTO.Response.Auth;
using ID_Indetails.api.DTO.Response.Common;
using ID_Indetails.api.DTO.Response.Notifications;
using ID_Indetails.api.DTO.Response.Projects;
using ID_Indetails.api.DTO.Response.Proton;
using ID_Indetails.api.DTO.Response.Requirements;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Exceptions.Base;
using ID_Indetails.api.Models;
using ID_Indetails.api.Proton.FollowUps;
using ID_Indetails.api.Repositories.Proton.Abstraction;
using ID_Indetails.api.Repositories.Proton.Implementation;
using ID_Indetails.api.Services.Requirements.Abstraction;
using ID_Indetails.api.Services.Requirements.Implementation;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Shouldly;

namespace ID_Indetails.IntegrationTests.Api;

/// <summary>
/// Proton with a scripted model and a scripted change: <see cref="Script"/> decides what adding a requirement meets, and
/// <see cref="LostRecords"/> how many times writing down how a change ended fails.
/// </summary>
public class ProtonRecoveryApiFactory : ProtonApiFactory
{
    public ChangeScript Script { get; } = new();

    public LostRecords Lost { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Proton:Actions:Messaging", "true");
        builder.ConfigureTestServices(services =>
        {
            services.AddScoped<RequirementService>();
            services.RemoveAll<IRequirementService>();
            services.AddScoped<IRequirementService>(s => new ScriptedRequirements(s.GetRequiredService<RequirementService>(), Script));
            services.AddScoped<ProtonActionRepository>();
            services.RemoveAll<IProtonActionRepository>();
            services.AddScoped(s => LosingRecords.Around(s.GetRequiredService<ProtonActionRepository>(), Lost));
        });
    }
}

/// <summary>Ten seconds a question, on either endpoint.</summary>
public sealed class ProtonRecoveryShortTimeApiFactory : ProtonRecoveryApiFactory
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Proton:QuestionTimeoutSeconds", "10");
        builder.UseSetting("Proton:StreamQuestionTimeoutSeconds", "10");
        builder.UseSetting("Proton:Investigation:TimeoutSeconds", "10");
    }
}

public sealed class LostRecords
{
    /// <summary>How many of the next writes of an outcome fail.</summary>
    public int Next { get; set; }
}

/// <summary>The real repository, except that writing how an action ended can fail, as when the database drops the connection.</summary>
public class LosingRecords : DispatchProxy
{
    private IProtonActionRepository _real = null!;
    private LostRecords _lost = null!;

    public static IProtonActionRepository Around(IProtonActionRepository real, LostRecords lost)
    {
        var proxy = Create<IProtonActionRepository, LosingRecords>();
        ((LosingRecords)(object)proxy)._real = real;
        ((LosingRecords)(object)proxy)._lost = lost;
        return proxy;
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        if (targetMethod!.Name == nameof(IProtonActionRepository.FinishAsync) && _lost.Next > 0)
        {
            _lost.Next--;
            throw new InvalidOperationException("Simulated: the database is gone.");
        }

        return targetMethod.Invoke(_real, args);
    }
}

/// <summary>What the two test classes below share.</summary>
public abstract class ProtonRecoverySteps(ProtonRecoveryApiFactory api)
{
    protected const string Task1 = "Check the plans";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower) },
    };

    protected ProtonRecoveryApiFactory Api => api;

    protected AuthTestSteps Steps { get; } = new(api);

    protected HttpClient Client => Steps.Client;

    protected async Task<(AuthResponse Who, ProjectResponse Project)> StartAsync()
    {
        api.Anthropic.Reset();
        api.Script.Reset();
        api.Lost.Next = 0;
        var (_, _, superAdmin) = await Steps.ActiveSuperAdminAsync();
        return (superAdmin, await new ProjectTestSteps(Steps).CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Design));
    }

    /// <summary>The model adds a requirement at once, as when the user plainly asked for it.</summary>
    protected static string Add(ProjectResponse project, string text = Task1, bool atOnce = true)
        => FakeAnthropic.ToolUse("propose_add_requirement", AddInput(project, text, atOnce));

    protected static object AddInput(ProjectResponse project, string text, bool atOnce = true)
        => new { project_id = project.Id, text, do_now = atOnce };

    /// <summary>The model fails this many times in a row.</summary>
    protected void ModelFails(int times = 2)
    {
        for (var i = 0; i < times; i++)
        {
            api.Anthropic.Fail(HttpStatusCode.InternalServerError);
        }
    }

    protected Task<HttpResponseMessage> StreamAsync(AuthResponse who, object body)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/proton/messages/stream")
        {
            Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json"),
        };
        request.Headers.Authorization = new("Bearer", who.AccessToken);
        return Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
    }

    protected async Task<ProtonReplyResponse> AskAsync(AuthResponse who, string text, Guid? conversationId = null, bool stream = false)
    {
        object body = conversationId is { } id ? new { conversationId = id, text } : new { text };
        if (!stream)
        {
            var response = await Client.PostJsonAsync("/api/proton/messages", body, who.AccessToken);
            response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync());
            return await response.ReadAsync<ProtonReplyResponse>();
        }

        using var streamed = await StreamAsync(who, body);
        var events = (await streamed.Content.ReadAsStringAsync()).Split("\n\n", StringSplitOptions.RemoveEmptyEntries);
        var last = events.Last(e => e.StartsWith("event: ", StringComparison.Ordinal)).Split('\n');
        last[0].ShouldBe("event: done", last[1]);
        return JsonSerializer.Deserialize<ProtonReplyResponse>(last[1]["data: ".Length..], Json)!;
    }

    protected Task<HttpResponseMessage> ConfirmAsync(AuthResponse who, ProtonReplyResponse asked, CancellationToken cancellationToken = default)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, $"/api/proton/actions/{asked.PendingAction!.Id}/confirm")
        {
            Content = new StringContent(JsonSerializer.Serialize(new { conversationId = asked.ConversationId }), Encoding.UTF8, "application/json"),
        };
        request.Headers.Authorization = new("Bearer", who.AccessToken);
        return Client.SendAsync(request, cancellationToken);
    }

    protected async Task<T> GetAsync<T>(AuthResponse who, string path) => await (await Client.GetAsync(path, who.AccessToken)).ReadAsync<T>();

    protected async Task<IReadOnlyList<string>> RequirementsAsync(AuthResponse who, ProjectResponse project)
        => (await GetAsync<RequirementListResponse>(who, $"/api/projects/{project.Id}/requirements")).Items.Select(r => r.Text).ToList();

    protected async Task<ProtonActionSummaryResponse> ListedAsync(AuthResponse who, Guid actionId)
        => (await GetAsync<List<ProtonActionSummaryResponse>>(who, "/api/proton/actions")).Single(a => a.Id == actionId);

    protected async Task<T> InDbAsync<T>(Func<IdIndetailsDbContext, Task<T>> read)
    {
        await using var scope = api.Services.CreateAsyncScope();
        return await read(scope.ServiceProvider.GetRequiredService<IdIndetailsDbContext>());
    }

    protected Task<List<ProtonAction>> ActionsAsync(AuthResponse who)
        => InDbAsync(db => db.ProtonActions.AsNoTracking().Where(a => a.UserId == who.User.Id).OrderBy(a => a.Id).ToListAsync());

    /// <summary>What the tool call answered by request <paramref name="request"/> returned to the model.</summary>
    protected JsonNode Result(int request) => JsonNode.Parse(api.Anthropic.ToolResults(request).Single()["content"]!.GetValue<string>())!;

    /// <summary>An outside service was sent something and never answered, as the services report it.</summary>
    protected static ServiceUnavailableException NoAnswer()
        => new(ErrorCodes.EmailDeliveryFailed, "The email couldn't be sent, so nothing was saved.", new OutcomeUnknownException("Timed out."));

    protected static async Task Eventually(Func<Task<bool>> condition)
    {
        for (var i = 0; i < 150; i++)
        {
            if (await condition())
            {
                return;
            }

            await Task.Delay(100);
        }

        throw new TimeoutException("It didn't happen within 15 seconds.");
    }
}

/// <summary>
/// What Proton tells the user about a change when something breaks after it was carried out: always what was recorded,
/// never a guess, and never by doing it again. The model and the change are both scripted; no real record or outside
/// service is touched. Every test follows its own person and project, since the classes share one database.
/// </summary>
public class ProtonActionRecoveryTests(ProtonRecoveryApiFactory api) : ProtonRecoverySteps(api), IClassFixture<ProtonRecoveryApiFactory>
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_change_made_before_the_model_fails_is_told_from_its_record(bool stream)
    {
        var (who, project) = await StartAsync();
        Api.Anthropic.Reply(Add(project));
        ModelFails();

        var reply = await AskAsync(who, $"Add a requirement to {project.Title}: check the plans", stream: stream);

        reply.Reply.ShouldContain("Done: Added the requirement \"Check the plans\".");
        reply.Limited.ShouldBeTrue();
        var made = reply.Decided.ShouldHaveSingleItem();
        (made.Outcome, made.Status, made.AtOnce).ShouldBe((ProtonActionOutcome.Done, ProtonActionStatus.Succeeded, true));
        // the model was asked once more, for words only: nothing could run again
        Api.Anthropic.Requests.Count.ShouldBe(3);
        Api.Anthropic.OnlyWords(2).ShouldBeTrue();
        Api.Script.Tried.ShouldBe(1);
        (await RequirementsAsync(who, project)).ShouldBe([Task1]);

        // the saved chat tells it too, and the next question goes on from there, knowing what was made
        var saved = await GetAsync<ProtonConversationResponse>(who, $"/api/proton/conversations/{reply.ConversationId}");
        saved.Messages[^1].Text.ShouldBe(reply.Reply);
        saved.Messages[^1].Cards.ShouldHaveSingleItem().Outcome.ShouldBe(ProtonActionOutcome.Done);
        Api.Anthropic.Reply(FakeAnthropic.Text("Yes, it's there."));
        (await AskAsync(who, "Was it added?", reply.ConversationId)).Reply.ShouldBe("Yes, it's there.");
        Api.Anthropic.Requests[^1]["messages"]!.AsArray().Last(m => m!["role"]!.GetValue<string>() == "user")!.ToJsonString()
            .ShouldContain("Changes already made from this chat");
    }

    [Fact]
    public async Task One_lost_model_call_after_a_change_still_gets_the_models_own_answer()
    {
        var (who, project) = await StartAsync();
        Api.Anthropic.Reply(Add(project));
        ModelFails(1);
        Api.Anthropic.Reply(FakeAnthropic.Text("I've added it."));

        var reply = await AskAsync(who, "Add a requirement: check the plans");

        reply.Reply.ShouldBe("I've added it.");
        reply.Decided.ShouldHaveSingleItem().Outcome.ShouldBe(ProtonActionOutcome.Done);
        Api.Anthropic.OnlyWords(2).ShouldBeTrue();
        Api.Script.Tried.ShouldBe(1);
    }

    [Fact]
    public async Task A_change_confirmed_in_words_before_the_model_fails_is_told_from_its_record()
    {
        var (who, project) = await StartAsync();
        Api.Anthropic.Reply(Add(project, atOnce: false), FakeAnthropic.Text("Shall I?"), FakeAnthropic.ToolUse("confirm_action", new { user_said = "yes" }));
        ModelFails();

        var asked = await AskAsync(who, "Add a requirement: check the plans");
        var reply = await AskAsync(who, "Yes", asked.ConversationId);

        reply.Reply.ShouldContain("Done: Added the requirement");
        reply.Decided.ShouldHaveSingleItem().Outcome.ShouldBe(ProtonActionOutcome.Done);
        (await RequirementsAsync(who, project)).ShouldBe([Task1]);
    }

    [Fact]
    public async Task A_refused_change_is_told_as_not_made()
    {
        var (who, project) = await StartAsync();
        Api.Script.Refuse(new BusinessRuleException("test_refused", "The list is closed."));
        Api.Anthropic.Reply(Add(project));
        ModelFails();

        var reply = await AskAsync(who, "Add a requirement: check the plans");

        reply.Reply.ShouldContain($"Not done, nothing was changed: \"Add a requirement to {project.Title}\". The list is closed.");
        reply.Reply.ShouldNotContain("Done:");
        reply.Decided.ShouldHaveSingleItem().Outcome.ShouldBe(ProtonActionOutcome.NotDone);
        Result(1)["message"]!.GetValue<string>().ShouldContain("nothing was changed");
        (await RequirementsAsync(who, project)).ShouldBeEmpty();

        // refused, it may simply be asked for again
        Api.Anthropic.Reply(Add(project), FakeAnthropic.Text("Added."));
        (await AskAsync(who, "Try again", reply.ConversationId)).Decided.ShouldHaveSingleItem().Outcome.ShouldBe(ProtonActionOutcome.Done);
    }

    [Fact]
    public async Task A_change_whose_outside_service_never_answered_is_told_as_uncertain_and_not_tried_again()
    {
        var (who, project) = await StartAsync();
        Api.Script.LoseAnswer(NoAnswer());
        Api.Anthropic.Reply(Add(project));
        ModelFails();

        var reply = await AskAsync(who, "Add a requirement: check the plans");

        reply.Reply.ShouldContain("May or may not have been done");
        reply.Reply.ShouldNotContain("nothing was saved");
        var card = reply.Decided.ShouldHaveSingleItem();
        card.Outcome.ShouldBe(ProtonActionOutcome.Uncertain);
        Result(1)["message"]!.GetValue<string>().ShouldContain("may or may not");
        Api.Script.Tried.ShouldBe(1);
        var row = (await ActionsAsync(who)).ShouldHaveSingleItem();
        (row.Status, row.ErrorCode).ShouldBe((ProtonActionStatus.Failed, ErrorCodes.ProtonActionUncertain));
        (await ListedAsync(who, card.Action.Id)).Outcome.ShouldBe(ProtonActionOutcome.Uncertain);

        // asked for again, it isn't sent a second time on its own: a card says it may already have gone through
        Api.Anthropic.Reply(Add(project), FakeAnthropic.Text("It may already be there. Shall I?"));
        var again = await AskAsync(who, "Add it", reply.ConversationId);
        again.Decided.ShouldBeEmpty();
        again.PendingAction.ShouldNotBeNull().Preview.Note.ShouldNotBeNull().ShouldContain("may have gone through");
        Api.Script.Tried.ShouldBe(1);
    }

    [Fact]
    public async Task A_confirmed_card_with_no_answer_back_is_uncertain_wherever_it_is_shown()
    {
        var (who, project) = await StartAsync();
        Api.Script.LoseAnswer(NoAnswer());
        Api.Anthropic.Reply(Add(project, atOnce: false), FakeAnthropic.Text("Shall I?"));
        var asked = await AskAsync(who, "Add a requirement: check the plans");

        (await (await ConfirmAsync(who, asked)).ShouldFailWithAsync(409, ErrorCodes.ProtonActionUncertain)).Message.ShouldContain("may or may not");
        (await (await ConfirmAsync(who, asked)).ShouldFailWithAsync(409, ErrorCodes.ProtonActionNotPending)).Message.ShouldContain("may or may not");

        Api.Script.Tried.ShouldBe(1);
        (await ListedAsync(who, asked.PendingAction!.Id)).Outcome.ShouldBe(ProtonActionOutcome.Uncertain);
        var saved = await GetAsync<ProtonConversationResponse>(who, $"/api/proton/conversations/{asked.ConversationId}");
        saved.Messages[^1].Cards.ShouldHaveSingleItem().Outcome.ShouldBe(ProtonActionOutcome.Uncertain);
    }

    [Fact]
    public async Task An_email_that_went_out_with_no_answer_back_is_never_said_to_have_failed_and_is_sent_once()
    {
        var (who, _) = await StartAsync();
        var support = Api.Services.GetRequiredService<IOptions<BugReportOptions>>().Value.ToAddress;
        var before = Api.Emails.CountTo(support);
        var report = new { description = "The overview went blank " + Guid.NewGuid().ToString("N")[..6], page = "/design/overview" };
        Api.Anthropic.Reply(FakeAnthropic.ToolUse("propose_report_bug", report), FakeAnthropic.Text("Shall I send it?"));
        var asked = await AskAsync(who, "Tell the developer the overview went blank");

        Api.Emails.LoseNextAnswer = true;
        var lost = await (await ConfirmAsync(who, asked)).ShouldFailWithAsync(409, ErrorCodes.ProtonActionUncertain);
        lost.Message.ShouldContain("may or may not have gone through");
        await (await ConfirmAsync(who, asked)).ShouldFailWithAsync(409, ErrorCodes.ProtonActionNotPending);
        Api.Emails.CountTo(support).ShouldBe(before + 1);
        (await ListedAsync(who, asked.PendingAction!.Id)).Outcome.ShouldBe(ProtonActionOutcome.Uncertain);

        // the model is told, and asking again gives a card that says so, not a second email
        Api.Anthropic.Reply(FakeAnthropic.ToolUse("propose_report_bug", report), FakeAnthropic.Text("It may have gone out."));
        var again = await AskAsync(who, "Send it again", asked.ConversationId);
        Api.Anthropic.Requests[^2].ToJsonString().ShouldContain("may or may not have been");
        again.PendingAction.ShouldNotBeNull().Preview.Note.ShouldNotBeNull().ShouldContain("may have gone through");
        Api.Emails.CountTo(support).ShouldBe(before + 1);

        // a server that refused it outright sent nothing, and that is said too
        Api.Emails.FailNextSend = true;
        (await (await ConfirmAsync(who, again)).ShouldFailWithAsync(503, ErrorCodes.EmailDeliveryFailed)).Message.ShouldContain("couldn't be sent");
        (await ListedAsync(who, again.PendingAction!.Id)).Outcome.ShouldBe(ProtonActionOutcome.NotDone);
        Api.Emails.CountTo(support).ShouldBe(before + 1);
    }

    [Fact]
    public async Task A_change_made_in_part_says_which_part_and_keeps_the_refusals_own_error()
    {
        var (who, project) = await StartAsync();
        Api.Script.LoseAnswer(new PartlyDoneException(new BusinessRuleException("test_refused", "The second was refused."), "The first was added."));
        Api.Anthropic.Reply(Add(project, atOnce: false), FakeAnthropic.Text("Shall I?"));
        var asked = await AskAsync(who, "Add both");

        (await (await ConfirmAsync(who, asked)).ShouldFailWithAsync(422, "test_refused")).Message.ShouldBe("The first was added. The second was refused.");

        var listed = await ListedAsync(who, asked.PendingAction!.Id);
        (listed.Status, listed.Outcome, listed.ErrorMessage).ShouldBe(
            (ProtonActionStatus.Failed, ProtonActionOutcome.PartlyDone, "The first was added. The second was refused."));
        (await ActionsAsync(who)).ShouldHaveSingleItem().ErrorCode.ShouldBe(ErrorCodes.ProtonActionPartial);
        Api.Anthropic.Reply(FakeAnthropic.Text("The first is in."));
        await AskAsync(who, "And?", asked.ConversationId);
        Api.Anthropic.Requests[^1].ToJsonString().ShouldContain("only part of it was done");
    }

    [Fact]
    public async Task Several_changes_with_different_ends_are_each_told_as_they_ended()
    {
        var (who, project) = await StartAsync();
        Api.Script.Next(write => write());
        Api.Script.Refuse(new BusinessRuleException("test_refused", "The list is closed."));
        Api.Script.LoseAnswer(NoAnswer());
        Api.Script.LoseAnswer(new PartlyDoneException(new BusinessRuleException("test_refused", "The second was refused."), "The first was added."));
        object Use(string id, string text, bool atOnce = true) => new { type = "tool_use", id, name = "propose_add_requirement", input = AddInput(project, text, atOnce) };
        Api.Anthropic.Reply(FakeAnthropic.Blocks("tool_use", Use("toolu_1", "One"), Use("toolu_2", "Two"), Use("toolu_3", "Three"), Use("toolu_4", "Four"),
            Use("toolu_5", "Five", atOnce: false)));
        ModelFails();

        var reply = await AskAsync(who, "Add one, two, three, four and five");

        reply.Decided.Select(d => d.Outcome).ShouldBe(
            [ProtonActionOutcome.Done, ProtonActionOutcome.NotDone, ProtonActionOutcome.Uncertain, ProtonActionOutcome.PartlyDone]);
        var lines = reply.Reply.Split('\n').Where(l => l.StartsWith("- ", StringComparison.Ordinal)).ToList();
        lines.Count.ShouldBe(5);
        lines[0].ShouldStartWith("- Done:");
        lines[1].ShouldStartWith("- Not done, nothing was changed:");
        lines[2].ShouldStartWith("- May or may not have been done:");
        lines[3].ShouldStartWith("- Partly done:");
        lines[4].ShouldStartWith("- Waiting for your yes:");

        // the card it prepared still waits, and still takes the user's own yes
        var card = reply.PendingAction.ShouldNotBeNull();
        (await ListedAsync(who, card.Id)).Outcome.ShouldBe(ProtonActionOutcome.Waiting);
        Api.Script.Tried.ShouldBe(4);
        (await ConfirmAsync(who, reply)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await RequirementsAsync(who, project)).ShouldContain("Five");
    }

    [Fact]
    public async Task The_same_change_asked_for_again_waits_for_a_yes_whichever_chat_it_comes_from()
    {
        var (who, project) = await StartAsync();
        Api.Anthropic.Reply(
            Add(project), FakeAnthropic.Text("Added."),
            Add(project), FakeAnthropic.ToolUse("confirm_action", new { user_said = "Add a requirement" }), FakeAnthropic.Text("It is already there. Again?"));
        await AskAsync(who, "Add a requirement: check the plans");

        // the answer was lost on the way, so the user sends it again from a new chat; the model can't answer the card for them
        var again = await AskAsync(who, "Add a requirement: check the plans");

        Result(3)["status"]!.GetValue<string>().ShouldBe("proposed");
        Result(3)["note"]!.GetValue<string>().ShouldContain("already made");
        Result(4)["status"]!.GetValue<string>().ShouldBe("refused");
        again.Decided.ShouldBeEmpty();
        again.PendingAction.ShouldNotBeNull().Preview.Note.ShouldNotBeNull().ShouldContain("already made");
        (await RequirementsAsync(who, project)).ShouldBe([Task1]);

        // wanted twice, it is made twice, on their yes; anything else goes on being done at once
        (await ConfirmAsync(who, again)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await RequirementsAsync(who, project)).ShouldBe([Task1, Task1]);
        Api.Anthropic.Reply(Add(project, "Call the client"), FakeAnthropic.Text("Added."));
        (await AskAsync(who, "Add another: call the client")).Decided.ShouldHaveSingleItem().Outcome.ShouldBe(ProtonActionOutcome.Done);
    }

    [Fact]
    public async Task The_same_question_sent_twice_at_once_makes_the_change_once()
    {
        var (who, project) = await StartAsync();
        var gate = Api.Script.Hold();
        Api.Anthropic.Reply(Add(project), Add(project), FakeAnthropic.Text("Here it is."), FakeAnthropic.Text("Here it is."));

        var both = new[] { AskAsync(who, "Add a requirement: check the plans"), AskAsync(who, "Add a requirement: check the plans") };
        await Eventually(async () => (await ActionsAsync(who)).Count == 2 && Api.Script.Tried > 0);
        await Task.Delay(500);
        gate.SetResult();
        var replies = await Task.WhenAll(both);

        Api.Script.Tried.ShouldBe(1);
        replies.Count(r => r.Decided.Count == 1).ShouldBe(1);
        replies.Count(r => r.PendingAction is not null).ShouldBe(1);
        (await RequirementsAsync(who, project)).ShouldBe([Task1]);
    }

    [Fact]
    public async Task A_card_confirmed_twice_at_once_runs_once_and_says_it_is_being_carried_out()
    {
        var (who, project) = await StartAsync();
        var gate = Api.Script.Hold();
        Api.Anthropic.Reply(Add(project, atOnce: false), FakeAnthropic.Text("Shall I?"));
        var asked = await AskAsync(who, "Add a requirement: check the plans");

        var first = ConfirmAsync(who, asked);
        await Eventually(() => Task.FromResult(Api.Script.Tried == 1));
        (await (await ConfirmAsync(who, asked)).ShouldFailWithAsync(409, ErrorCodes.ProtonActionNotPending)).Message.ShouldContain("being carried out");
        (await ListedAsync(who, asked.PendingAction!.Id)).Outcome.ShouldBe(ProtonActionOutcome.Running);
        gate.SetResult();

        (await first).StatusCode.ShouldBe(HttpStatusCode.OK);
        Api.Script.Tried.ShouldBe(1);
        (await RequirementsAsync(who, project)).ShouldBe([Task1]);
    }

    [Fact]
    public async Task Leaving_while_a_change_runs_finishes_it_once_and_the_chat_tells_it_later()
    {
        var (who, project) = await StartAsync();
        Api.Anthropic.Reply(FakeAnthropic.Text("Hello!"));
        var hello = await AskAsync(who, "Hi");
        var gate = Api.Script.Hold();
        // the same reply also prepares a card, which the person never sees
        object Use(string id, string text, bool atOnce) => new { type = "tool_use", id, name = "propose_add_requirement", input = AddInput(project, text, atOnce) };
        Api.Anthropic.Reply(FakeAnthropic.Blocks("tool_use", Use("toolu_0", "Never seen", false), Use("toolu_1", Task1, true)));

        var response = await StreamAsync(who, new { conversationId = hello.ConversationId, text = "Add a requirement: check the plans" });
        await Eventually(() => Task.FromResult(Api.Script.Tried == 1));
        response.Dispose();
        await Task.Delay(300);
        gate.SetResult();

        ProtonConversationResponse? saved = null;
        await Eventually(async () => (saved = await GetAsync<ProtonConversationResponse>(who, $"/api/proton/conversations/{hello.ConversationId}")).Messages.Count == 4);
        saved!.Messages[^1].Text.ShouldContain("Done: Added the requirement");
        (await ActionsAsync(who)).Select(a => a.Status).ShouldBe([ProtonActionStatus.Superseded, ProtonActionStatus.Succeeded]);
        Api.Script.Tried.ShouldBe(1);
        (await RequirementsAsync(who, project)).ShouldBe([Task1]);

        // back in the chat, Proton knows it was made
        Api.Anthropic.Reply(FakeAnthropic.Text("It was added."));
        (await AskAsync(who, "Did it work?", hello.ConversationId)).Reply.ShouldBe("It was added.");
    }

    [Fact]
    public async Task A_confirm_whose_connection_drops_still_runs_once_and_can_be_looked_up()
    {
        var (who, project) = await StartAsync();
        var gate = Api.Script.Hold();
        Api.Anthropic.Reply(Add(project, atOnce: false), FakeAnthropic.Text("Shall I?"));
        var asked = await AskAsync(who, "Add a requirement: check the plans");

        using var connection = new CancellationTokenSource();
        var confirming = ConfirmAsync(who, asked, connection.Token);
        await Eventually(() => Task.FromResult(Api.Script.Tried == 1));
        await connection.CancelAsync();
        (await ListedAsync(who, asked.PendingAction!.Id)).Outcome.ShouldBe(ProtonActionOutcome.Running);
        gate.SetResult();

        // nobody got its answer: the test's server lets go of a dropped request only once it has ended
        (await Record.ExceptionAsync(() => confirming)).ShouldNotBeNull();
        await Eventually(async () => (await ListedAsync(who, asked.PendingAction!.Id)).Outcome == ProtonActionOutcome.Done);
        (await (await ConfirmAsync(who, asked)).ShouldFailWithAsync(409, ErrorCodes.ProtonActionNotPending)).Message.ShouldContain("already carried out");
        (await RequirementsAsync(who, project)).ShouldBe([Task1]);
    }

    [Fact]
    public async Task An_outcome_that_cant_be_written_down_at_first_is_written_on_another_try()
    {
        var (who, project) = await StartAsync();
        Api.Lost.Next = 2;
        Api.Anthropic.Reply(Add(project), FakeAnthropic.Text("Added."));

        var reply = await AskAsync(who, "Add a requirement: check the plans");

        reply.Decided.ShouldHaveSingleItem().Outcome.ShouldBe(ProtonActionOutcome.Done);
        (await ActionsAsync(who)).ShouldHaveSingleItem().Status.ShouldBe(ProtonActionStatus.Succeeded);
        Api.Script.Tried.ShouldBe(1);
    }

    [Fact]
    public async Task A_change_whose_outcome_was_never_written_down_is_told_and_never_run_again()
    {
        var (who, project) = await StartAsync();
        Api.Lost.Next = 100;
        Api.Anthropic.Reply(Add(project, atOnce: false), FakeAnthropic.Text("Shall I?"));
        var asked = await AskAsync(who, "Add a requirement: check the plans");

        // the person is told it was done, though the record still says it is running
        var confirmed = await ConfirmAsync(who, asked);
        confirmed.StatusCode.ShouldBe(HttpStatusCode.OK, await confirmed.Content.ReadAsStringAsync());
        (await ListedAsync(who, asked.PendingAction!.Id)).Outcome.ShouldBe(ProtonActionOutcome.Running);
        Api.Lost.Next = 0;

        // later it reads as uncertain, and a second yes is refused
        await InDbAsync(db => db.ProtonActions.Where(a => a.PublicId == asked.PendingAction.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.DecidedAt, a => DateTime.UtcNow.AddMinutes(-20))));
        (await ListedAsync(who, asked.PendingAction.Id)).Outcome.ShouldBe(ProtonActionOutcome.Uncertain);
        (await (await ConfirmAsync(who, asked)).ShouldFailWithAsync(409, ErrorCodes.ProtonActionNotPending)).Message.ShouldContain("may or may not");
        Api.Script.Tried.ShouldBe(1);
        (await RequirementsAsync(who, project)).ShouldBe([Task1]);
    }

    /// <summary>A requirement to add tomorrow at nine, confirmed.</summary>
    private async Task<Guid> ScheduledAsync(AuthResponse who, ProjectResponse project)
    {
        var at = $"{DateTime.UtcNow.AddDays(1):yyyy-MM-dd}T09:00";
        Api.Anthropic.Reply(
            FakeAnthropic.ToolUse("propose_add_requirement", new { project_id = project.Id, text = Task1, run_at = at }), FakeAnthropic.Text("Tomorrow at 9. Confirm?"));
        var asked = await AskAsync(who, "Add a requirement tomorrow at 9: check the plans");
        (await ConfirmAsync(who, asked)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await ListedAsync(who, asked.PendingAction!.Id)).Outcome.ShouldBe(ProtonActionOutcome.Scheduled);
        return asked.PendingAction.Id;
    }

    private async Task<T> WithRunnerAsync<T>(Func<ProtonScheduledChangeRunner, Task<T>> run)
    {
        await using var scope = Api.Services.CreateAsyncScope();
        return await run(scope.ServiceProvider.GetRequiredService<ProtonScheduledChangeRunner>());
    }

    private async Task<string> ToldAsync(AuthResponse who)
        => (await GetAsync<PagedResponse<NotificationResponse>>(who, "/api/notifications")).Items
            .Where(n => n.Kind == NotificationKinds.ProtonScheduledChange).ShouldHaveSingleItem().Payload!.Value.GetProperty("status").GetString()!;

    [Theory]
    [InlineData(false, "uncertain", ProtonActionOutcome.Uncertain)]
    [InlineData(true, "partly", ProtonActionOutcome.PartlyDone)]
    public async Task A_scheduled_change_that_half_worked_is_told_as_it_ended_and_runs_once(bool partly, string status, ProtonActionOutcome outcome)
    {
        var (who, project) = await StartAsync();
        var id = await ScheduledAsync(who, project);
        Api.Script.LoseAnswer(partly ? new PartlyDoneException(new BusinessRuleException("test_refused", "The second was refused."), "The first was added.") : NoAnswer());
        DateTime? due = DateTime.UtcNow.AddMinutes(-1);
        await InDbAsync(db => db.ProtonActions.Where(a => a.PublicId == id).ExecuteUpdateAsync(s => s.SetProperty(a => a.RunAt, due)));

        (await WithRunnerAsync(r => r.RunAsync(id))).ShouldBeTrue();
        (await WithRunnerAsync(r => r.RunAsync(id))).ShouldBeFalse();

        (await ListedAsync(who, id)).Outcome.ShouldBe(outcome);
        (await ToldAsync(who)).ShouldBe(status);
        Api.Script.Tried.ShouldBe(1);
    }

    [Fact]
    public async Task A_scheduled_change_whose_server_went_away_is_said_to_be_uncertain_once_and_never_run_again()
    {
        var (who, project) = await StartAsync();
        var id = await ScheduledAsync(who, project);
        DateTime? then = DateTime.UtcNow.AddMinutes(-20);
        await InDbAsync(db => db.ProtonActions.Where(a => a.PublicId == id).ExecuteUpdateAsync(s => s
            .SetProperty(a => a.Status, ProtonActionStatus.Executing).SetProperty(a => a.RunAt, then).SetProperty(a => a.DecidedAt, then)));

        for (var i = 0; i < 2; i++)
        {
            await WithRunnerAsync(async r =>
            {
                await r.SettleStuckAsync(CancellationToken.None);
                return true;
            });
        }

        (await ToldAsync(who)).ShouldBe("uncertain");
        (await WithRunnerAsync(r => r.RunAsync(id))).ShouldBeFalse();
        Api.Script.Tried.ShouldBe(0);
        var row = (await ActionsAsync(who)).ShouldHaveSingleItem();
        (row.Status, row.ErrorCode).ShouldBe((ProtonActionStatus.Failed, ErrorCodes.ProtonActionUncertain));

        // it was only slow, and ends after all: what really happened replaces "no one knows", and nothing replaces that
        await using var scope = Api.Services.CreateAsyncScope();
        var actions = scope.ServiceProvider.GetRequiredService<IProtonActionRepository>();
        (await actions.FinishAsync(id, ProtonActionStatus.Succeeded, "project", project.Id, null, null, DateTime.UtcNow)).ShouldBeTrue();
        (await actions.FinishAsync(id, ProtonActionStatus.Failed, null, null, ErrorCodes.ProtonActionUncertain, "?", DateTime.UtcNow)).ShouldBeFalse();
        (await ListedAsync(who, id)).Outcome.ShouldBe(ProtonActionOutcome.Done);
    }

    [Fact]
    public async Task Recovery_gives_no_one_a_change_they_may_not_make()
    {
        var (superAdmin, project) = await StartAsync();
        var (_, _, admin) = await Steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Admin, DomainCodes.Design);
        Api.Anthropic.Reply(Add(project, atOnce: false), FakeAnthropic.Text("Shall I?"));
        var asked = await AskAsync(admin, "Add a requirement: check the plans");
        (await Client.PutJsonAsync($"/api/users/{admin.User.Id}/permissions",
            new { changes = new[] { new { code = PermissionCodes.RequirementManage, action = "revoke", reason = "Test" } } }, superAdmin.AccessToken))
            .IsSuccessStatusCode.ShouldBeTrue();

        // the card was made for access they no longer have
        await (await ConfirmAsync(admin, asked)).ShouldFailWithAsync(409, ErrorCodes.ProtonActionNotPending);
        (await ListedAsync(admin, asked.PendingAction!.Id)).Outcome.ShouldBe(ProtonActionOutcome.Closed);

        // asked for at once, it is refused; when the model then fails too, nothing is said to have been done
        Api.Anthropic.Reply(Add(project));
        ModelFails();
        var response = await Client.PostJsonAsync("/api/proton/messages", new { text = "Add a requirement: check the plans" }, admin.AccessToken);
        await response.ShouldFailWithAsync(503, ErrorCodes.ProtonUnavailable);
        Api.Script.Tried.ShouldBe(0);
        (await RequirementsAsync(superAdmin, project)).ShouldBeEmpty();
    }
}

/// <summary>The same when the question's time runs out: ten seconds here.</summary>
public class ProtonActionTimeoutTests(ProtonRecoveryShortTimeApiFactory api) : ProtonRecoverySteps(api), IClassFixture<ProtonRecoveryShortTimeApiFactory>
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_change_made_before_the_time_runs_out_is_told_from_its_record(bool stream)
    {
        var (who, project) = await StartAsync();
        Api.Anthropic.Reply(Add(project));
        Api.Anthropic.Hold(FakeAnthropic.Text("Never comes."));
        Api.Anthropic.Hold(FakeAnthropic.Text("Nor this."));

        var reply = await AskAsync(who, "Add a requirement: check the plans", stream: stream);

        reply.Reply.ShouldContain("Done: Added the requirement");
        reply.Decided.ShouldHaveSingleItem().Outcome.ShouldBe(ProtonActionOutcome.Done);
        Api.Script.Tried.ShouldBe(1);
        (await RequirementsAsync(who, project)).ShouldBe([Task1]);
    }

    [Fact]
    public async Task A_change_slower_than_the_question_is_waited_for_and_told()
    {
        var (who, project) = await StartAsync();
        var gate = Api.Script.Hold();
        object Use(string id, string text) => new { type = "tool_use", id, name = "propose_add_requirement", input = AddInput(project, text) };
        // the second is never reached: the time is over when the first ends
        Api.Anthropic.Reply(FakeAnthropic.Blocks("tool_use", Use("toolu_1", Task1), Use("toolu_2", "Never started")));

        var asking = AskAsync(who, "Add both", stream: true);
        await Task.Delay(TimeSpan.FromSeconds(12));
        asking.IsCompleted.ShouldBeFalse();
        gate.SetResult();
        var reply = await asking;

        reply.Reply.ShouldContain("Done: Added the requirement");
        reply.Reply.ShouldContain("Not started");
        reply.Decided.ShouldHaveSingleItem().Outcome.ShouldBe(ProtonActionOutcome.Done);
        Api.Script.Tried.ShouldBe(1);
        (await RequirementsAsync(who, project)).ShouldBe([Task1]);

        // the chat goes on from there
        Api.Anthropic.Reply(FakeAnthropic.Text("The first is in."));
        (await AskAsync(who, "And the second?", reply.ConversationId)).Reply.ShouldBe("The first is in.");
    }
}
