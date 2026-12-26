using System.Net;
using System.Text.Json.Nodes;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Data;
using ID_Indetails.api.DTO.Response.Auth;
using ID_Indetails.api.DTO.Response.Projects;
using ID_Indetails.api.DTO.Response.Proton;
using ID_Indetails.api.Enums;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace ID_Indetails.IntegrationTests.Api;

/// <summary>Voice and the analysis model on, and the family whose cards take a plain yes.</summary>
public sealed class ProtonVoiceNoteApiFactory : ProtonAnalysisApiFactory
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Proton:Voice:Enabled", "true");
        builder.UseSetting("Proton:Voice:ApiKey", "voice-test-key");
        builder.UseSetting("Proton:Actions:Lifecycle", "true");
    }
}

/// <summary>
/// Voice notes to Proton, with a fake transcriber and a scripted model: the recording comes back as words and is kept
/// nowhere, the words are asked in the chat like a typed question (the analysis model included), and what may have been
/// misheard is checked as in a voice conversation.
/// </summary>
public class ProtonVoiceNoteTests(ProtonVoiceNoteApiFactory api) : ProtonAnalysisSteps(api), IClassFixture<ProtonVoiceNoteApiFactory>
{
    private async Task<AuthResponse> StartAsync(string words = "Will we be ok?")
    {
        var superAdmin = await SuperAdminAsync();
        (api.Transcriber.Words, api.Transcriber.Seconds, api.Transcriber.Refuse) = (words, 20, null);
        api.Transcriber.Heard.Clear();
        return superAdmin;
    }

    private Task<HttpResponseMessage> SendAsync(string? accessToken, byte[]? recording = null)
        => FileTests.UploadAsync(Steps.Client, recording ?? FileTests.WebmVoice, "Rami at the site.webm", accessToken, "/api/proton/voice-notes");

    private Task<ProtonReplyResponse> AskNoteAsync(AuthResponse who, string words, Guid? conversationId = null)
        => AskAsync(who, words, conversationId, stream: true, voiceNote: true);

    private JsonNode Result(int request) => JsonNode.Parse(Api.Anthropic.ToolResults(request).Single()["content"]!.GetValue<string>())!;

    [Fact]
    public async Task A_voice_note_is_written_out_and_kept_nowhere_and_its_cost_is_no_question()
    {
        var superAdmin = await StartAsync("  Will we be ok?  ");
        await using var scope = Api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<IdIndetailsDbContext>();

        var response = await SendAsync(superAdmin.AccessToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        (await response.ReadAsync<ProtonVoiceNoteResponse>()).Text.ShouldBe("Will we be ok?");
        // the provider gets the recording alone, never the name of the person's file
        var sent = api.Transcriber.Heard.ShouldHaveSingleItem();
        (sent.MimeType, sent.FileName).ShouldBe(("audio/webm", "voice-note.webm"));
        sent.Data.ShouldBe(FileTests.WebmVoice);
        (await db.Files.AsNoTracking().AnyAsync(f => f.UploadedById == superAdmin.User.Id)).ShouldBeFalse();

        var row = await db.ProtonUsage.AsNoTracking().SingleAsync(u => u.UserId == superAdmin.User.Id);
        (row.Model, row.Channel, row.VoiceSeconds, row.CostUsd).ShouldBe(("gpt-transcribe", ProtonChannel.Voice, 20, 0.0015m));
        // the words aren't kept until they are asked
        (row.Question, row.Answer, row.ConversationId).ShouldBe(("[voice note]", null, Guid.Empty));
        Api.Anthropic.Requests.ShouldBeEmpty();

        var usage = await (await Steps.Client.GetAsync("/api/proton/usage", superAdmin.AccessToken)).ReadAsync<ProtonUsageResponse>();
        usage.QuestionsUsed.ShouldBe(0);
        var mine = (await BudgetAsync(superAdmin)).ByUser.Single(u => u.UserId == superAdmin.User.Id);
        (mine.Questions, mine.CostUsd).ShouldBe((0, 0.0015m));
        (await BudgetAsync(superAdmin)).Voice.Notes.ShouldBeGreaterThan(0);
    }

    [Fact]
    public async Task A_voice_note_is_answered_in_the_chat_by_the_analysis_model_when_it_needs_it()
    {
        var superAdmin = await StartAsync();
        Api.Anthropic.Reply(Forecast(), FakeAnthropic.Text("Cash holds up."));

        var reply = await AskNoteAsync(superAdmin, "Will we be ok?");

        reply.Reply.ShouldBe("Cash holds up.");
        Models().ShouldBe([Everyday, Analysis]);
        var asked = Api.Anthropic.Requests[0]["messages"]!.ToJsonString();
        asked.ShouldContain("sent this as a voice note");
        asked.ShouldNotContain("read aloud");
        Run()["voice_note"]!.GetValue<bool>().ShouldBeTrue();
        (await LastRowAsync(reply.ConversationId)).Channel.ShouldBe(ProtonChannel.Text);

        // the saved chat remembers it was said
        var saved = await (await Steps.Client.GetAsync($"/api/proton/conversations/{reply.ConversationId}", superAdmin.AccessToken)).ReadAsync<ProtonConversationResponse>();
        saved.Messages[0].Origin.ShouldBe(ProtonMessageOrigin.Spoken);
        saved.Messages[0].Text.ShouldBe("Will we be ok?");
    }

    [Fact]
    public async Task A_change_asked_for_in_a_voice_note_waits_on_a_card_to_check_and_a_yes_in_another_confirms_it()
    {
        var superAdmin = await StartAsync();
        var project = await new ProjectTestSteps(Steps).CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Design);
        Api.Anthropic.Reply(
            FakeAnthropic.ToolUse("propose_project_lifecycle", new { project_id = project.Id, change = "complete" }), FakeAnthropic.Text("Shall I go ahead?"),
            FakeAnthropic.ToolUse("confirm_action", new { user_said = "yes go ahead" }), FakeAnthropic.Text("Done."));

        var asked = await AskNoteAsync(superAdmin, $"Complete the {project.Title} project");

        asked.PendingAction.ShouldNotBeNull();
        asked.Decided.ShouldBeEmpty();
        Result(1)["note"]!.GetValue<string>().ShouldContain("check what was heard");
        (await ProjectAsync()).Status.ShouldBe(ProjectStatus.Active);

        var answered = await AskNoteAsync(superAdmin, "Yes, go ahead.", asked.ConversationId);

        answered.Decided.ShouldHaveSingleItem().Status.ShouldBe(ProtonActionStatus.Succeeded);
        (await ProjectAsync()).Status.ShouldBe(ProjectStatus.Completed);

        async Task<ProjectResponse> ProjectAsync()
            => await (await Steps.Client.GetAsync($"/api/projects/{project.Id}", superAdmin.AccessToken)).ReadAsync<ProjectResponse>();
    }

    [Fact]
    public async Task A_recording_no_question_can_be_made_of_is_refused_in_plain_words()
    {
        var superAdmin = await StartAsync("  ");

        await (await SendAsync(superAdmin.AccessToken)).ShouldFailWithAsync(422, ErrorCodes.ProtonVoiceNoteUnclear);

        api.Transcriber.Words = new string('a', 6_001);
        await (await SendAsync(superAdmin.AccessToken)).ShouldFailWithAsync(422, ErrorCodes.ProtonVoiceNoteUnclear);

        api.Transcriber.Refuse = true;
        await (await SendAsync(superAdmin.AccessToken)).ShouldFailWithAsync(422, ErrorCodes.ProtonVoiceNoteUnclear);

        // busy, not refused: worth trying again
        api.Transcriber.Refuse = false;
        await (await SendAsync(superAdmin.AccessToken)).ShouldFailWithAsync(503, ErrorCodes.ProtonVoiceUnavailable);
    }

    [Fact]
    public async Task Only_a_recording_from_someone_who_may_use_Proton_reaches_the_provider()
    {
        var superAdmin = await StartAsync();
        var (_, _, employee) = await Steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Employee, DomainCodes.Design);
        (await Steps.Client.PutJsonAsync($"/api/users/{employee.User.Id}/permissions",
            new { changes = new[] { new { code = PermissionCodes.ProtonUse, action = "revoke", reason = "test" } } }, superAdmin.AccessToken)).IsSuccessStatusCode.ShouldBeTrue();

        (await SendAsync(null)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        await (await SendAsync(employee.AccessToken)).ShouldFailWithAsync(403, ErrorCodes.Forbidden);
        await (await SendAsync(superAdmin.AccessToken, FileTests.Png)).ShouldFailWithAsync(422, ErrorCodes.FileTypeNotAllowed);
        await (await SendAsync(superAdmin.AccessToken, [1, 2, 3])).ShouldFailWithAsync(422, ErrorCodes.FileTypeNotAllowed);
        await (await SendAsync(superAdmin.AccessToken, [.. FileTests.WebmVoice, .. new byte[10 * 1024 * 1024]])).ShouldFailWithAsync(422, ErrorCodes.FileTooLarge);

        api.Transcriber.Heard.ShouldBeEmpty();
    }
}
