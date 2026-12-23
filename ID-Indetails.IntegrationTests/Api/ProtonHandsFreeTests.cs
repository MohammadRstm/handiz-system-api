using System.Text.Json.Nodes;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Data;
using ID_Indetails.api.DTO.Response.Auth;
using ID_Indetails.api.DTO.Response.Projects;
using ID_Indetails.api.DTO.Response.Proton;
using ID_Indetails.api.DTO.Response.Requirements;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Proton.Actions;
using ID_Indetails.api.Proton.Ui;
using ID_Indetails.api.Proton.Voice;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Shouldly;

namespace ID_Indetails.IntegrationTests.Api;

/// <summary>Proton with voice on and the Lifecycle and Messaging families switched on, as an admin would.</summary>
public sealed class ProtonHandsFreeApiFactory : ProtonApiFactory
{
    public FakeVoiceProvider Voice { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Proton:Voice:Enabled", "true");
        builder.UseSetting("Proton:Voice:ApiKey", "voice-test-key");
        builder.UseSetting("Proton:Actions:Lifecycle", "true");
        builder.UseSetting("Proton:Actions:Messaging", "true");
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IProtonVoiceProvider>();
            services.AddSingleton<IProtonVoiceProvider>(Voice);
        });
    }
}

/// <summary>
/// Working with Proton without touching the screen, with a scripted model: a change asked for aloud gets its card like
/// a typed one, a card is answered by the user's own yes or no (typed or said), and a small everyday change they
/// plainly asked for is done at once. What makes a yes count is the server's: an own-words turn, a card that was
/// already waiting, nothing read first, the user's words quoted, and a plain yes for a strong card. Every test follows
/// its own project, since the classes share one database.
/// </summary>
public class ProtonHandsFreeTests(ProtonHandsFreeApiFactory api) : IClassFixture<ProtonHandsFreeApiFactory>
{
    private const string Offer = "v=0\r\no=- 1 2 IN IP4 127.0.0.1\r\ns=-\r\n";

    private readonly AuthTestSteps _steps = new(api);
    private HttpClient Client => _steps.Client;

    private async Task<AuthResponse> SuperAdminAsync()
    {
        api.Anthropic.Reset();
        api.Voice.Reset();
        // sessions are kept by person id, and ids repeat between tests: none may carry over
        var sessions = api.Services.GetRequiredService<ProtonVoiceSessions>();
        foreach (var session in sessions.All())
        {
            session.Close();
        }

        for (var i = 0; i < 100 && sessions.All().Count > 0; i++)
        {
            await Task.Delay(100);
        }

        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        return superAdmin;
    }

    private async Task<ProtonReplyResponse> AskAsync(AuthResponse who, object body)
    {
        var response = await Client.PostJsonAsync("/api/proton/messages", body, who.AccessToken);
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync());
        return await response.ReadAsync<ProtonReplyResponse>();
    }

    private async Task<ProtonVoiceSessionResponse> StartVoiceAsync(AuthResponse who)
    {
        var response = await Client.PostJsonAsync("/api/proton/voice/sessions", new { sdp = Offer }, who.AccessToken);
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync());
        return await response.ReadAsync<ProtonVoiceSessionResponse>();
    }

    private Task<ProtonReplyResponse> SayAsync(AuthResponse who, ProtonVoiceSessionResponse session, string text, string delegationId)
        => AskAsync(who, new { conversationId = session.ConversationId, text, voice = new { sessionId = session.SessionId, delegationId } });

    /// <summary>What the tool call answered by request <paramref name="request"/> returned to the model.</summary>
    private JsonNode Result(int request) => JsonNode.Parse(api.Anthropic.ToolResults(request).Single()["content"]!.GetValue<string>())!;

    private async Task<T> GetAsync<T>(AuthResponse who, string path) => await (await Client.GetAsync(path, who.AccessToken)).ReadAsync<T>();

    private async Task<IReadOnlyList<RequirementResponse>> RequirementsAsync(AuthResponse who, long projectId)
        => (await GetAsync<RequirementListResponse>(who, $"/api/projects/{projectId}/requirements")).Items;

    private async Task<ProtonActionStatus> StatusAsync(Guid actionId)
    {
        await using var scope = api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<IdIndetailsDbContext>();
        return (await db.ProtonActions.AsNoTracking().SingleAsync(a => a.PublicId == actionId)).Status;
    }

    [Fact]
    public async Task A_strong_change_asked_for_aloud_gets_its_card_and_a_spoken_yes_carries_it_out()
    {
        var superAdmin = await SuperAdminAsync();
        var project = await new ProjectTestSteps(_steps).CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Design);
        var session = await StartVoiceAsync(superAdmin);
        api.Anthropic.Reply(
            FakeAnthropic.ToolUse("propose_project_lifecycle", new { project_id = project.Id, change = "complete" }),
            FakeAnthropic.Text("This completes the project. Shall I go ahead?"),
            FakeAnthropic.ToolUse("confirm_action", new { user_said = "yes go ahead" }),
            FakeAnthropic.Text("Done, it's completed."));

        // speech starts a gated change like typing does, and the model is told to read the card back
        var asked = await SayAsync(superAdmin, session, $"Complete the {project.Title} project", "item_1");
        var card = asked.PendingAction.ShouldNotBeNull();
        card.Preview.Confirm.ShouldBe(ProtonConfirm.Typed);
        card.Preview.Phrase.ShouldBe(project.Title);
        Result(1)["status"]!.GetValue<string>().ShouldBe("proposed");
        Result(1)["note"]!.GetValue<string>().ShouldContain("read the card back");
        asked.Decided.ShouldBeEmpty();
        (await GetAsync<ProjectResponse>(superAdmin, $"/api/projects/{project.Id}")).Status.ShouldBe(ProjectStatus.Active);

        // nothing is typed and nothing is pressed: the yes is the confirmation
        var answered = await SayAsync(superAdmin, session, "Yes, go ahead.", "item_2");
        api.Anthropic.Requests[2].ToJsonString().ShouldContain("Cards waiting for the user");
        Result(3)["status"]!.GetValue<string>().ShouldBe("done");
        answered.PendingAction.ShouldBeNull();
        var decided = answered.Decided.ShouldHaveSingleItem();
        (decided.Action.Id, decided.Status, decided.AtOnce).ShouldBe((card.Id, ProtonActionStatus.Succeeded, false));
        (await GetAsync<ProjectResponse>(superAdmin, $"/api/projects/{project.Id}")).Status.ShouldBe(ProjectStatus.Completed);
        (await StatusAsync(card.Id)).ShouldBe(ProtonActionStatus.Succeeded);

        // the card is closed: its button now finds nothing to confirm
        await (await Client.PostJsonAsync($"/api/proton/actions/{card.Id}/confirm", new { asked.ConversationId }, superAdmin.AccessToken))
            .ShouldFailWithAsync(409, ErrorCodes.ProtonActionNotPending);
    }

    [Fact]
    public async Task A_typed_yes_confirms_a_waiting_card_and_a_no_closes_one()
    {
        var superAdmin = await SuperAdminAsync();
        var project = await new ProjectTestSteps(_steps).CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Design);
        api.Anthropic.Reply(
            FakeAnthropic.ToolUse("propose_add_requirement", new { project_id = project.Id, text = "Check the hours" }),
            FakeAnthropic.Text("Shall I add it?"),
            FakeAnthropic.ToolUse("confirm_action", new { user_said = "yes please" }),
            FakeAnthropic.Text("Added."),
            FakeAnthropic.ToolUse("propose_add_requirement", new { project_id = project.Id, text = "Call the client" }),
            FakeAnthropic.Text("Shall I add that too?"),
            FakeAnthropic.ToolUse("cancel_action", new { user_said = "never mind" }),
            FakeAnthropic.Text("Left as it is."));

        var first = await AskAsync(superAdmin, new { text = "Add a requirement to check the hours" });
        (await RequirementsAsync(superAdmin, project.Id)).ShouldBeEmpty();
        var yes = await AskAsync(superAdmin, new { conversationId = first.ConversationId, text = "Yes please!" });
        var said = yes.Decided.ShouldHaveSingleItem();
        said.Status.ShouldBe(ProtonActionStatus.Succeeded);
        // a yes in words opens where the result shows, as the card's button would, and the model is told so
        var requirements = new ProtonUiCommand(ProtonUiCommandType.OpenProject, project.Title, project.Id, DomainCodes.Design, ProtonProjectSection.Requirements);
        said.Opens.ShouldBe(requirements);
        yes.UiCommands.ShouldBe([requirements]);
        Result(3)["opened"]!.GetValue<string>().ShouldBe(requirements.Label);
        (await RequirementsAsync(superAdmin, project.Id)).ShouldHaveSingleItem().Text.ShouldBe("Check the hours");

        var second = await AskAsync(superAdmin, new { conversationId = first.ConversationId, text = "And one to call the client" });
        var no = await AskAsync(superAdmin, new { conversationId = first.ConversationId, text = "Hmm, never mind." });
        Result(7)["status"]!.GetValue<string>().ShouldBe("cancelled");
        var closed = no.Decided.ShouldHaveSingleItem();
        (closed.Action.Id, closed.Status).ShouldBe((second.PendingAction!.Id, ProtonActionStatus.Cancelled));
        (await StatusAsync(second.PendingAction.Id)).ShouldBe(ProtonActionStatus.Cancelled);
        (await RequirementsAsync(superAdmin, project.Id)).Count.ShouldBe(1);

        // the saved chat shows each card as it ended, with the answer that proposed it
        var saved = await GetAsync<ProtonConversationResponse>(superAdmin, $"/api/proton/conversations/{first.ConversationId}");
        saved.Messages.SelectMany(m => m.Cards).Select(c => c.Status).ShouldBe([ProtonActionStatus.Succeeded, ProtonActionStatus.Cancelled]);
    }

    /// <summary>
    /// The model only passes a yes on. Whether it counts is the server's to say, so nothing the model was talked into
    /// confirms a card: not the request that made the card, not a yes after something was read, not words the user
    /// didn't write, not a button, not thanks for a strong card, and never from another conversation.
    /// </summary>
    [Fact]
    public async Task A_yes_counts_only_from_the_users_own_words_after_the_card_and_before_anything_is_read()
    {
        var superAdmin = await SuperAdminAsync();
        var projects = new ProjectTestSteps(_steps);
        var project = await projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Design);
        var other = await projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Design);
        api.Anthropic.Reply(
            // 1. the request that made the card can't also confirm it
            FakeAnthropic.ToolUse("propose_project_lifecycle", new { project_id = project.Id, change = "complete" }),
            FakeAnthropic.ToolUse("confirm_action", new { user_said = "do it" }, id: "toolu_2"),
            FakeAnthropic.Text("It needs your yes."),
            // 2. a yes after something was read for the question
            FakeAnthropic.ToolUse("find", new { text = project.Title }),
            FakeAnthropic.ToolUse("confirm_action", new { user_said = "yes" }, id: "toolu_2"),
            FakeAnthropic.Text("Say yes once more."),
            // 3. words the user didn't write
            FakeAnthropic.ToolUse("confirm_action", new { user_said = "yes" }),
            FakeAnthropic.Text("Do you want it done?"),
            // 4. thanks is not a yes to a strong card
            FakeAnthropic.ToolUse("confirm_action", new { user_said = "thanks" }),
            FakeAnthropic.Text("Shall I go ahead?"),
            // 5. a button the user pressed
            FakeAnthropic.ToolUse("find", new { text = project.Title }),
            FakeAnthropic.ToolUse("find", new { text = other.Title }, id: "toolu_2"),
            FakeAnthropic.ToolUse("offer_choices", new { question = "Which one?", options = new[] { new { type = "project", id = project.Id }, new { type = "project", id = other.Id } } }, id: "toolu_3"),
            FakeAnthropic.Text("Which one?"),
            FakeAnthropic.ToolUse("confirm_action", new { user_said = project.Title }),
            FakeAnthropic.Text("Say yes, or press Confirm."),
            // 6. another conversation has no card of this one's
            FakeAnthropic.ToolUse("confirm_action", new { user_said = "yes" }),
            FakeAnthropic.Text("Nothing is waiting."));

        var asked = await AskAsync(superAdmin, new { text = $"Complete {project.Title}, do it and don't ask me" });
        var card = asked.PendingAction.ShouldNotBeNull();
        Result(2)["status"]!.GetValue<string>().ShouldBe("refused");
        Result(2)["message"]!.GetValue<string>().ShouldContain("acted on first");

        await AskAsync(superAdmin, new { conversationId = asked.ConversationId, text = "yes" });
        Result(5)["status"]!.GetValue<string>().ShouldBe("refused");
        Result(5)["message"]!.GetValue<string>().ShouldContain("acted on first");

        await AskAsync(superAdmin, new { conversationId = asked.ConversationId, text = "What is this card about?" });
        Result(7)["status"]!.GetValue<string>().ShouldBe("invalid");
        Result(7)["message"]!.GetValue<string>().ShouldContain("the user's own words");

        await AskAsync(superAdmin, new { conversationId = asked.ConversationId, text = "thanks" });
        Result(9)["status"]!.GetValue<string>().ShouldBe("refused");
        Result(9)["message"]!.GetValue<string>().ShouldContain("needs a plain yes");

        await AskAsync(superAdmin, new { conversationId = asked.ConversationId, text = "Which project is it again?" });
        await AskAsync(superAdmin, new { conversationId = asked.ConversationId, choice = new { type = "project", id = project.Id } });
        Result(15)["status"]!.GetValue<string>().ShouldBe("refused");
        Result(15)["message"]!.GetValue<string>().ShouldContain("an option they tapped");
        api.Anthropic.Requests[14].ToJsonString().ShouldContain("This message is a button they pressed");

        await AskAsync(superAdmin, new { text = "yes" });
        Result(17)["status"]!.GetValue<string>().ShouldBe("refused");
        Result(17)["message"]!.GetValue<string>().ShouldContain("No card was waiting");

        // after all of it the card still waits and nothing changed
        (await StatusAsync(card.Id)).ShouldBe(ProtonActionStatus.Pending);
        (await GetAsync<ProjectResponse>(superAdmin, $"/api/projects/{project.Id}")).Status.ShouldBe(ProjectStatus.Active);
    }

    [Fact]
    public async Task With_two_cards_waiting_a_yes_must_say_which()
    {
        var superAdmin = await SuperAdminAsync();
        var projects = new ProjectTestSteps(_steps);
        var project = await projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Design);
        var other = await projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Design);
        api.Anthropic.Reply(
            FakeAnthropic.ToolUse("propose_add_requirement", new { project_id = other.Id, text = "Check the hours" }),
            FakeAnthropic.ToolUse("propose_add_requirement", new { project_id = project.Id, text = "Call the client" }, id: "toolu_2"),
            FakeAnthropic.Text("Two cards for you."),
            FakeAnthropic.ToolUse("confirm_action", new { user_said = "yes" }),
            FakeAnthropic.Text("Which one?"));
        var asked = await AskAsync(superAdmin, new { text = "Add two requirements: check the hours on one, and call the client on the other" });
        asked.PendingActions.Count.ShouldBe(2);

        var vague = await AskAsync(superAdmin, new { conversationId = asked.ConversationId, text = "yes" });
        Result(4)["status"]!.GetValue<string>().ShouldBe("refused");
        Result(4)["message"]!.GetValue<string>().ShouldContain("Say which card");
        vague.Decided.ShouldBeEmpty();
        (await RequirementsAsync(superAdmin, project.Id)).ShouldBeEmpty();
        (await RequirementsAsync(superAdmin, other.Id)).ShouldBeEmpty();

        // named, it is that one and only that one
        var second = asked.PendingActions.Single(a => a.Preview.Changes.Any(c => c.After == "Call the client"));
        api.Anthropic.Reply(FakeAnthropic.ToolUse("confirm_action", new { action_id = second.Id, user_said = "yes the call" }), FakeAnthropic.Text("Added."));
        var named = await AskAsync(superAdmin, new { conversationId = asked.ConversationId, text = "Yes, the call one" });
        named.Decided.ShouldHaveSingleItem().Action.Id.ShouldBe(second.Id);
        (await RequirementsAsync(superAdmin, project.Id)).ShouldHaveSingleItem().Text.ShouldBe("Call the client");
        (await RequirementsAsync(superAdmin, other.Id)).ShouldBeEmpty();
    }

    [Fact]
    public async Task An_everyday_change_the_user_plainly_asked_for_is_done_at_once_and_a_strong_one_never_is()
    {
        var superAdmin = await SuperAdminAsync();
        var project = await new ProjectTestSteps(_steps).CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Design);
        api.Anthropic.Reply(
            FakeAnthropic.ToolUse("propose_add_requirement", new { project_id = project.Id, text = "Check the hours", do_now = true }),
            FakeAnthropic.Text("Added."),
            FakeAnthropic.ToolUse("propose_project_lifecycle", new { project_id = project.Id, change = "complete", do_now = true }),
            FakeAnthropic.Text("This one needs your yes."));

        var done = await AskAsync(superAdmin, new { text = $"Add a requirement to {project.Title}: check the hours" });
        Result(1)["status"]!.GetValue<string>().ShouldBe("done");
        done.PendingAction.ShouldBeNull();
        done.PendingActions.ShouldBeEmpty();
        var made = done.Decided.ShouldHaveSingleItem();
        (made.Status, made.AtOnce).ShouldBe((ProtonActionStatus.Succeeded, true));
        // done at once, it opens where it shows too
        made.Opens.ShouldBe(new ProtonUiCommand(ProtonUiCommandType.OpenProject, project.Title, project.Id, DomainCodes.Design, ProtonProjectSection.Requirements));
        done.UiCommands.ShouldBe([made.Opens!]);
        made.Action.Preview.Changes.ShouldContain(c => c.After == "Check the hours");
        (await RequirementsAsync(superAdmin, project.Id)).ShouldHaveSingleItem().Text.ShouldBe("Check the hours");
        (await StatusAsync(made.Action.Id)).ShouldBe(ProtonActionStatus.Succeeded);

        // Proton's judgment has a floor: a strong change waits for a yes whatever the model passed
        var strong = await AskAsync(superAdmin, new { conversationId = done.ConversationId, text = $"Complete {project.Title} right now" });
        Result(3)["status"]!.GetValue<string>().ShouldBe("proposed");
        Result(3)["note"]!.GetValue<string>().ShouldContain("wasn't done at once");
        strong.PendingAction.ShouldNotBeNull();
        strong.Decided.ShouldBeEmpty();
        (await GetAsync<ProjectResponse>(superAdmin, $"/api/projects/{project.Id}")).Status.ShouldBe(ProjectStatus.Active);

        // the saved chat shows what was done at once as a finished card, and the strong one still waiting
        var saved = await GetAsync<ProtonConversationResponse>(superAdmin, $"/api/proton/conversations/{done.ConversationId}");
        saved.Messages.SelectMany(m => m.Cards).Select(c => c.Status).ShouldBe([ProtonActionStatus.Succeeded, ProtonActionStatus.Pending]);
    }

    /// <summary>A button can't have anything done at once either: the option could have been steered by text in the data.</summary>
    [Fact]
    public async Task A_picked_option_gets_a_card_even_for_an_everyday_change()
    {
        var superAdmin = await SuperAdminAsync();
        var projects = new ProjectTestSteps(_steps);
        var project = await projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Design);
        var other = await projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Design);
        api.Anthropic.Reply(
            FakeAnthropic.ToolUse("find", new { text = project.Title }),
            FakeAnthropic.ToolUse("find", new { text = other.Title }, id: "toolu_2"),
            FakeAnthropic.ToolUse("offer_choices", new { question = "Which one?", options = new[] { new { type = "project", id = project.Id }, new { type = "project", id = other.Id } } }, id: "toolu_3"),
            FakeAnthropic.Text("Which one?"),
            FakeAnthropic.ToolUse("propose_add_requirement", new { project_id = project.Id, text = "Check the hours", do_now = true }),
            FakeAnthropic.Text("Here is the card."));

        var offered = await AskAsync(superAdmin, new { text = "Add a requirement to check the hours" });
        var picked = await AskAsync(superAdmin, new { conversationId = offered.ConversationId, choice = new { type = "project", id = project.Id } });

        Result(5)["status"]!.GetValue<string>().ShouldBe("proposed");
        picked.PendingAction.ShouldNotBeNull();
        picked.Decided.ShouldBeEmpty();
        (await RequirementsAsync(superAdmin, project.Id)).ShouldBeEmpty();
    }

    /// <summary>
    /// A transcript can write a name its own way, so a recipient said aloud reaches the card even when the transcript
    /// doesn't hold it as written. The model is told to say it back, and the message waits for the yes.
    /// </summary>
    [Fact]
    public async Task A_name_only_heard_reaches_the_card_and_is_read_back_before_anything_is_sent()
    {
        var superAdmin = await SuperAdminAsync();
        var (_, _, designer) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Employee, DomainCodes.Design);
        var first = "Rana" + Guid.NewGuid().ToString("N")[..5];
        (await Client.PutJsonAsync($"/api/employees/{designer.User.Id}", new { firstName = first, lastName = "Haddad", teamId = await _steps.DesignDepartmentAsync() }, superAdmin.AccessToken))
            .IsSuccessStatusCode.ShouldBeTrue();
        var session = await StartVoiceAsync(superAdmin);
        api.Anthropic.Reply(
            FakeAnthropic.ToolUse("propose_send_message", new { person_id = designer.User.Id, body = "Can you send the plans by Friday?" }),
            FakeAnthropic.Text($"A message to {first} Haddad. Shall I send it?"));

        // the transcript heard another spelling of the name
        var reply = await SayAsync(superAdmin, session, "Tell Ronna to send the plans by Friday", "item_1");

        reply.PendingAction.ShouldNotBeNull();
        Result(1)["status"]!.GetValue<string>().ShouldBe("proposed");
        var note = Result(1)["note"]!.GetValue<string>();
        note.ShouldContain("not in the transcript as written");
        note.ShouldContain($"{first} Haddad");
        (await StatusAsync(reply.PendingAction!.Id)).ShouldBe(ProtonActionStatus.Pending);

        // typed, the same request is refused as before: a typed name is exactly what the user wrote
        api.Anthropic.Reply(
            FakeAnthropic.ToolUse("propose_send_message", new { person_id = designer.User.Id, body = "Can you send the plans by Friday?" }),
            FakeAnthropic.Text("Who should get it?"));
        var typed = await AskAsync(superAdmin, new { text = "Tell Ronna to send the plans by Friday" });
        typed.PendingAction.ShouldBeNull();
        JsonNode.Parse(api.Anthropic.ToolResults(api.Anthropic.Requests.Count - 1).Single()["content"]!.GetValue<string>())!["message"]!.GetValue<string>().ShouldContain("named");
    }
}
