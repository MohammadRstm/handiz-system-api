using System.Net;
using System.Text.Json.Nodes;
using ID_Indetails.api.Constants;
using ID_Indetails.api.DTO.Response.Auth;
using ID_Indetails.api.DTO.Response.Projects;
using ID_Indetails.api.DTO.Response.Proton;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Proton.Actions;
using Shouldly;

namespace ID_Indetails.IntegrationTests.Api;

/// <summary>
/// What Proton changed (roadmap item 9): the changes made through Proton, listed with what their cards showed, and
/// put back with one card: the same tool the other way, proposed in the conversation the change came from, confirmed
/// like any other, and refused when the record moved on since. Only one's own change is put back.
/// </summary>
public class ProtonChangesTests(ProtonApiFactory api) : IClassFixture<ProtonApiFactory>
{
    private readonly AuthTestSteps _steps = new(api);
    private HttpClient Client => _steps.Client;

    private async Task<ProtonReplyResponse> ProposeAsync(AuthResponse who, string tool, object input, Guid? conversationId = null)
    {
        api.Anthropic.Reply(FakeAnthropic.ToolUse(tool, input), FakeAnthropic.Text("Here is the change for you to confirm."));
        var response = await Client.PostJsonAsync("/api/proton/messages", new { conversationId, text = "Please make that change." }, who.AccessToken);
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync());
        return await response.ReadAsync<ProtonReplyResponse>();
    }

    private async Task ConfirmAsync(AuthResponse who, Guid actionId, Guid conversationId)
    {
        var response = await Client.PostJsonAsync($"/api/proton/actions/{actionId}/confirm", new { conversationId }, who.AccessToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
    }

    private async Task<ProtonChangesResponse> ChangesAsync(AuthResponse who, string query = "")
        => await (await Client.GetAsync($"/api/proton/changes{query}", who.AccessToken)).ReadAsync<ProtonChangesResponse>();

    private async Task<ProjectStatus> StatusAsync(AuthResponse who, long projectId)
        => (await (await Client.GetAsync($"/api/projects/{projectId}", who.AccessToken)).ReadAsync<ProjectResponse>()).Status;

    [Fact]
    public async Task A_change_is_listed_as_its_card_showed_it_and_put_back_with_one_confirmed_card()
    {
        api.Anthropic.Reset();
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var project = await new ProjectTestSteps(_steps).CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Design);

        var hold = await ProposeAsync(superAdmin, "propose_change_project_status", new { project_id = project.Id, change = "hold" });
        await ConfirmAsync(superAdmin, hold.PendingAction!.Id, hold.ConversationId);
        (await StatusAsync(superAdmin, project.Id)).ShouldBe(ProjectStatus.Hold);

        var listed = (await ChangesAsync(superAdmin)).Items.Single(c => c.Id == hold.PendingAction.Id);
        listed.ShouldSatisfyAllConditions(
            c => c.Title.ShouldBe($"Put {project.Title} on hold"),
            c => c.Changes.ShouldHaveSingleItem().ShouldBe(new ProtonChange("Status", "Active", "On hold")),
            c => c.Status.ShouldBe(ProtonActionStatus.Succeeded),
            c => c.At.ShouldNotBeNull(),
            c => c.Who.ShouldBeNull(),
            c => c.CanUndo.ShouldBeTrue());

        // Undo proposes the reverse card in the same conversation; nothing changes until it is confirmed
        var undo = await Client.PostEmptyAsync($"/api/proton/changes/{hold.PendingAction.Id}/undo", superAdmin.AccessToken);
        undo.StatusCode.ShouldBe(HttpStatusCode.OK, await undo.Content.ReadAsStringAsync());
        var card = await undo.ReadAsync<ProtonUndoResponse>();
        card.ConversationId.ShouldBe(hold.ConversationId);
        card.Card.Tool.ShouldBe("propose_change_project_status");
        card.Card.Preview.Changes.ShouldHaveSingleItem().ShouldBe(new ProtonChange("Status", "On hold", "Active"));
        (await StatusAsync(superAdmin, project.Id)).ShouldBe(ProjectStatus.Hold);

        await ConfirmAsync(superAdmin, card.Card.Id, card.ConversationId);
        (await StatusAsync(superAdmin, project.Id)).ShouldBe(ProjectStatus.Active);

        // the first change can't be put back twice: the project is active already, so the card is refused
        var again = await Client.PostEmptyAsync($"/api/proton/changes/{hold.PendingAction.Id}/undo", superAdmin.AccessToken);
        again.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        JsonNode.Parse(await again.Content.ReadAsStringAsync())!["code"]!.GetValue<string>().ShouldBe(ErrorCodes.ProtonUndoUnavailable);
        (await ChangesAsync(superAdmin)).Items.Select(c => c.Id).ShouldContain(card.Card.Id);
    }

    [Fact]
    public async Task A_ticked_requirement_is_reopened_and_only_its_owner_puts_it_back()
    {
        api.Anthropic.Reset();
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var (_, _, designAdmin) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Admin, DomainCodes.Design);
        var project = await new ProjectTestSteps(_steps).CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Design);
        var added = await Client.PostJsonAsync($"/api/projects/{project.Id}/requirements", new { text = "Site survey" }, superAdmin.AccessToken);
        var requirementId = JsonNode.Parse(await added.Content.ReadAsStringAsync())!["id"]!.GetValue<long>();

        var tick = await ProposeAsync(designAdmin, "propose_set_requirement_done", new { project_id = project.Id, requirement_id = requirementId, done = true });
        await ConfirmAsync(designAdmin, tick.PendingAction!.Id, tick.ConversationId);

        // someone else can't put it back, nor see everyone's changes unless they manage Proton
        (await Client.PostEmptyAsync($"/api/proton/changes/{tick.PendingAction.Id}/undo", superAdmin.AccessToken)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await Client.GetAsync("/api/proton/changes?everyone=true", designAdmin.AccessToken)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await Client.GetAsync("/api/proton/changes?days=0", designAdmin.AccessToken)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var everyone = (await ChangesAsync(superAdmin, "?everyone=true")).Items.Single(c => c.Id == tick.PendingAction.Id);
        everyone.Who.ShouldNotBeNullOrWhiteSpace();
        everyone.CanUndo.ShouldBeFalse();

        var undo = await (await Client.PostEmptyAsync($"/api/proton/changes/{tick.PendingAction.Id}/undo", designAdmin.AccessToken)).ReadAsync<ProtonUndoResponse>();
        undo.Card.Tool.ShouldBe("propose_set_requirement_done");
        await ConfirmAsync(designAdmin, undo.Card.Id, undo.ConversationId);

        var requirements = JsonNode.Parse(await (await Client.GetAsync($"/api/projects/{project.Id}/requirements", superAdmin.AccessToken)).Content.ReadAsStringAsync())!;
        requirements["items"]!.AsArray().Single(r => r!["id"]!.GetValue<long>() == requirementId)!["isDone"]!.GetValue<bool>().ShouldBeFalse();
    }
}
