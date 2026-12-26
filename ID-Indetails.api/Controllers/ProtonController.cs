using ID_Indetails.api.Authorization;
using ID_Indetails.api.Business.Files;
using ID_Indetails.api.Constants;
using ID_Indetails.api.DTO.Request.Proton;
using ID_Indetails.api.DTO.Response.Proton;
using ID_Indetails.api.Proton.Actions;
using ID_Indetails.api.Proton.Agent;
using ID_Indetails.api.Proton.Analysis;
using ID_Indetails.api.Proton.FollowUps;
using ID_Indetails.api.Proton.Memory;
using ID_Indetails.api.Proton.Offers;
using ID_Indetails.api.Proton.Suggestions;
using ID_Indetails.api.Proton.Usage;
using ID_Indetails.api.Proton.History;
using ID_Indetails.api.Proton.Voice;
using ID_Indetails.api.DTO.Response.Common;
using ID_Indetails.api.RateLimiting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace ID_Indetails.api.Controllers;

/// <summary>
/// Proton, the company assistant. Its answers only ever contain what the asker could see in the app themselves, and
/// it changes nothing unless the asker confirms a proposal: every tool runs under the authorization of its endpoint.
/// </summary>
[ApiController]
[Route("api/proton")]
public sealed class ProtonController(
    ProtonChatAgent agent,
    ProtonStreamingService streaming,
    ProtonActionService actions,
    ProtonChangesService changes,
    ProtonUsageService usage,
    ProtonBriefingService briefing,
    ProtonOfferService offers,
    ProtonCommitmentService commitments,
    ProtonScheduledChangeService scheduled,
    ProtonMemoryService memories,
    ProtonMemoryFileService memoryFile,
    ProtonCompanyFactsService companyFacts,
    ProtonVoiceService voice,
    ProtonVoiceNoteService voiceNotes,
    ProtonHistoryService history,
    ProtonReplySuggester suggester,
    ICurrentUser currentUser) : ControllerBase
{
    /// <summary>Room for the multipart envelope around a voice note.</summary>
    private const long VoiceNoteEnvelopeBytes = 1024 * 1024;

    /// <summary>
    /// A reply Proton suggests to the latest client message in a project's discussion, for the person to take with Tab
    /// and send themselves. None, with why, when suggestions are off, there is nothing to reply to, or the day's are used.
    /// </summary>
    [HttpPost("reply-suggestions")]
    [HasPermission(PermissionCodes.ProtonUse)]
    [EnableRateLimiting(RateLimitPolicies.Proton)]
    public Task<ProtonReplySuggestion> SuggestReply(SuggestReplyRequest request, CancellationToken cancellationToken)
        => suggester.SuggestAsync(request.ProjectId, cancellationToken);

    [HttpPost("messages")]
    [HasPermission(PermissionCodes.ProtonUse)]
    [EnableRateLimiting(RateLimitPolicies.Proton)]
    public Task<ProtonReplyResponse> Ask(AskProtonRequest request, CancellationToken cancellationToken)
        => agent.AskAsync(User, currentUser.Id, request, cancellationToken);

    /// <summary>
    /// The same question, answered live as Server-Sent Events (status, delta, then done or error). A refusal before the
    /// answer starts is an ordinary error response.
    /// </summary>
    [HttpPost("messages/stream")]
    [HasPermission(PermissionCodes.ProtonUse)]
    [EnableRateLimiting(RateLimitPolicies.Proton)]
    [Produces("text/event-stream")]
    public Task Stream(AskProtonRequest request, CancellationToken cancellationToken)
        => streaming.StreamAsync(HttpContext, currentUser.Id, request, cancellationToken);

    /// <summary>
    /// Starts a voice conversation: the server asks the provider for a session with the browser's WebRTC offer and
    /// returns its answer. The questions in it are then asked on the streaming endpoint, like typed ones.
    /// </summary>
    [HttpPost("voice/sessions")]
    [HasPermission(PermissionCodes.ProtonUse)]
    [EnableRateLimiting(RateLimitPolicies.Proton)]
    public Task<ProtonVoiceSessionResponse> StartVoice(StartProtonVoiceRequest request, CancellationToken cancellationToken)
        => voice.StartAsync(User, currentUser.Id, request, cancellationToken);

    /// <summary>Ends the person's voice conversation: the server closes it with the provider. Ending one that already ended is fine.</summary>
    [HttpPost("voice/sessions/{sessionId}/end")]
    [HasPermission(PermissionCodes.ProtonUse)]
    public IActionResult EndVoice(string sessionId)
    {
        voice.End(currentUser.Id, sessionId);
        return NoContent();
    }

    /// <summary>
    /// Writes out a voice note (WebM, Ogg or MP4 audio, up to 10 MB) in words, which the app then asks on the streaming
    /// endpoint with <c>voiceNote</c>. The recording isn't kept.
    /// </summary>
    [HttpPost("voice-notes")]
    [HasPermission(PermissionCodes.ProtonUse)]
    [EnableRateLimiting(RateLimitPolicies.Proton)]
    [RequestSizeLimit(FileRules.MaxAudioBytes + VoiceNoteEnvelopeBytes)]
    [Consumes("multipart/form-data")]
    public Task<ProtonVoiceNoteResponse> WriteOutVoiceNote(IFormFile file, CancellationToken cancellationToken)
        => voiceNotes.WriteOutAsync(currentUser.Id, file, cancellationToken);

    /// <summary>
    /// Carries out a change Proton proposed, once. Only the proposer, in its conversation, before it expires — and only
    /// if they still pass the permissions of the endpoint that makes the change, which are checked again here.
    /// </summary>
    [HttpPost("actions/{actionId:guid}/confirm")]
    [HasPermission(PermissionCodes.ProtonUse)]
    [EnableRateLimiting(RateLimitPolicies.Proton)]
    public Task<ProtonActionOutcomeResponse> Confirm(Guid actionId, DecideProtonActionRequest request, CancellationToken cancellationToken)
        => actions.ConfirmAsync(User, currentUser.Id, actionId, request, cancellationToken);

    [HttpPost("actions/{actionId:guid}/cancel")]
    [HasPermission(PermissionCodes.ProtonUse)]
    public Task<ProtonActionOutcomeResponse> Cancel(Guid actionId, DecideProtonActionRequest request, CancellationToken cancellationToken)
        => actions.CancelAsync(currentUser.Id, actionId, request, cancellationToken);

    /// <summary>The caller's own proposals and what became of them (decision 37).</summary>
    [HttpGet("actions")]
    [HasPermission(PermissionCodes.ProtonUse)]
    public Task<IReadOnlyList<ProtonActionSummaryResponse>> Actions(CancellationToken cancellationToken)
        => actions.MineAsync(currentUser.Id, cancellationToken);

    /// <summary>Everyone's proposals, with who they were for: the record of what Proton did, for those who manage it.</summary>
    [HttpGet("actions/all")]
    [HasPermission(PermissionCodes.ProtonBudgetManage)]
    public Task<IReadOnlyList<ProtonActionSummaryResponse>> AllActions(CancellationToken cancellationToken)
        => actions.AllAsync(cancellationToken);

    /// <summary>
    /// What Proton changed: the caller's changes made through Proton in the last days (everyone's, with whose, for those
    /// who manage Proton), with those scheduled for later first, and which of their own a card can put back.
    /// </summary>
    [HttpGet("changes")]
    [HasPermission(PermissionCodes.ProtonUse)]
    public Task<ProtonChangesResponse> Changes([FromQuery] ProtonChangesQuery query, CancellationToken cancellationToken)
        => changes.ListAsync(currentUser.Id, query, cancellationToken);

    /// <summary>
    /// Proposes the card that puts one of the caller's changes back, in the conversation it came from; it is confirmed
    /// like any other card (actions/{id}/confirm). Nothing changes here.
    /// </summary>
    [HttpPost("changes/{actionId:guid}/undo")]
    [HasPermission(PermissionCodes.ProtonUse)]
    [EnableRateLimiting(RateLimitPolicies.Proton)]
    public Task<ProtonUndoResponse> UndoChange(Guid actionId, CancellationToken cancellationToken)
        => changes.UndoAsync(User, currentUser.Id, actionId, cancellationToken);

    /// <summary>What Proton remembers for the caller between conversations, in their words.</summary>
    [HttpGet("memories")]
    [HasPermission(PermissionCodes.ProtonUse)]
    public Task<IReadOnlyList<ProtonMemoryResponse>> Memories(CancellationToken cancellationToken)
        => memories.MineAsync(currentUser.Id, cancellationToken);

    /// <summary>Remembers something the caller typed in that conversation ("Remember this"): a preference, at most 20.</summary>
    [HttpPost("memories")]
    [HasPermission(PermissionCodes.ProtonUse)]
    [EnableRateLimiting(RateLimitPolicies.Proton)]
    public async Task<ActionResult<ProtonMemoryResponse>> Remember(SaveProtonMemoryRequest request, CancellationToken cancellationToken)
        => StatusCode(StatusCodes.Status201Created, await memories.SaveAsync(currentUser.Id, request, cancellationToken));

    [HttpDelete("memories/{id:long}")]
    [HasPermission(PermissionCodes.ProtonUse)]
    public async Task<IActionResult> Forget(long id, CancellationToken cancellationToken)
    {
        await memories.ForgetAsync(currentUser.Id, id, cancellationToken);
        return NoContent();
    }

    /// <summary>The memory file Proton keeps about the caller: the notes it took by itself from what they told it.</summary>
    [HttpGet("memory-file")]
    [HasPermission(PermissionCodes.ProtonUse)]
    [HasPermission(PermissionCodes.ProtonMemoryUse)]
    public Task<ProtonMemoryFileResponse> MemoryFile(CancellationToken cancellationToken)
        => memoryFile.MineAsync(currentUser.Id, cancellationToken);

    /// <summary>The caller deletes one of the notes Proton keeps about them.</summary>
    [HttpDelete("memory-file/notes/{noteId:regex(^[[a-z0-9]]{{1,12}}$)}")]
    [HasPermission(PermissionCodes.ProtonUse)]
    [HasPermission(PermissionCodes.ProtonMemoryUse)]
    public async Task<IActionResult> ForgetMemoryNote(string noteId, CancellationToken cancellationToken)
    {
        await memoryFile.ForgetAsync(currentUser.Id, noteId, cancellationToken);
        return NoContent();
    }

    /// <summary>The caller empties the memory file Proton keeps about them.</summary>
    [HttpDelete("memory-file")]
    [HasPermission(PermissionCodes.ProtonUse)]
    [HasPermission(PermissionCodes.ProtonMemoryUse)]
    public async Task<IActionResult> ClearMemoryFile(CancellationToken cancellationToken)
    {
        await memoryFile.ClearAsync(currentUser.Id, cancellationToken);
        return NoContent();
    }

    /// <summary>
    /// The company's standing facts that Proton tells the caller: those for everyone, the money ones only to those who
    /// see the money, an area's only to those who see it. Those who manage the company's settings get all of them.
    /// </summary>
    [HttpGet("company-facts")]
    [HasAnyPermission(PermissionCodes.ProtonUse, PermissionCodes.CompanySettingsManage)]
    public Task<ProtonCompanyFactsResponse> CompanyFacts(CancellationToken cancellationToken)
        => companyFacts.ListAsync(cancellationToken);

    /// <summary>Saves a standing fact about the company for Proton, taking the place of those it replaces.</summary>
    [HttpPost("company-facts")]
    [HasPermission(PermissionCodes.CompanySettingsManage)]
    public async Task<IActionResult> SaveCompanyFact(SaveCompanyFactRequest request, CancellationToken cancellationToken)
        => StatusCode(StatusCodes.Status201Created, await companyFacts.SaveAsync(request, cancellationToken));

    /// <summary>Removes a company fact: Proton no longer tells it to anyone.</summary>
    [HttpDelete("company-facts/{factId:regex(^[[a-z0-9]]{{1,12}}$)}")]
    [HasPermission(PermissionCodes.CompanySettingsManage)]
    public async Task<IActionResult> ForgetCompanyFact(string factId, CancellationToken cancellationToken)
    {
        await companyFacts.ForgetAsync(factId, cancellationToken);
        return NoContent();
    }

    /// <summary>The caller's saved chats, most recently used first.</summary>
    [HttpGet("conversations")]
    [HasPermission(PermissionCodes.ProtonUse)]
    public Task<PagedResponse<ProtonConversationSummaryResponse>> Conversations([FromQuery] ProtonConversationListQuery query, CancellationToken cancellationToken)
        => history.ListAsync(currentUser.Id, query, cancellationToken);

    /// <summary>One of the caller's saved chats, as they saw it; anyone else's is not found.</summary>
    [HttpGet("conversations/{conversationId:guid}")]
    [HasPermission(PermissionCodes.ProtonUse)]
    public Task<ProtonConversationResponse> Conversation(Guid conversationId, CancellationToken cancellationToken)
        => history.GetAsync(currentUser.Id, conversationId, cancellationToken);

    [HttpPatch("conversations/{conversationId:guid}")]
    [HasPermission(PermissionCodes.ProtonUse)]
    public Task<ProtonConversationSummaryResponse> RenameConversation(
        Guid conversationId, RenameProtonConversationRequest request, CancellationToken cancellationToken)
        => history.RenameAsync(currentUser.Id, conversationId, request, cancellationToken);

    /// <summary>Deletes one of the caller's chats, saved and held, and its words in the usage ledger. Fine if it's already gone.</summary>
    [HttpDelete("conversations/{conversationId:guid}")]
    [HasPermission(PermissionCodes.ProtonUse)]
    public async Task<IActionResult> DeleteConversation(Guid conversationId, CancellationToken cancellationToken)
    {
        await history.DeleteAsync(currentUser.Id, conversationId, cancellationToken);
        return NoContent();
    }

    /// <summary>
    /// The few things most worth a look, for Proton's greeting: what get_attention would find for the caller, read the
    /// same way. No model call, so it uses no question.
    /// </summary>
    [HttpGet("briefing")]
    [HasPermission(PermissionCodes.ProtonUse)]
    [EnableRateLimiting(RateLimitPolicies.Proton)]
    public Task<ProtonBriefingResponse> Briefing(CancellationToken cancellationToken)
        => briefing.BriefAsync(User, currentUser.Id, cancellationToken);

    /// <summary>
    /// What Proton is asking the caller, if anything: it never speaks first, it asks first. The offer still waiting for
    /// their answer, or a new one when the attention rules found something they haven't been offered lately. No model
    /// call and no question used; the question shown names a project at most. The app asks on every project it opens,
    /// so this is under the general limit only: the Proton policy is a person's questions a minute, and must stay theirs.
    /// </summary>
    [HttpPost("offers/next")]
    [HasPermission(PermissionCodes.ProtonUse)]
    public Task<ProtonOfferResponse> NextOffer(NextProtonOfferRequest request, CancellationToken cancellationToken)
        => offers.NextAsync(User, currentUser.Id, request.ProjectId, cancellationToken);

    /// <summary>The caller's answer to one of their own offers: yes, not now, or it went away unanswered.</summary>
    [HttpPost("offers/{offerId:long}/answer")]
    [HasPermission(PermissionCodes.ProtonUse)]
    public async Task<IActionResult> AnswerOffer(long offerId, ProtonOfferAnswerRequest request, CancellationToken cancellationToken)
    {
        await offers.AnswerAsync(currentUser.Id, offerId, request, cancellationToken);
        return NoContent();
    }

    /// <summary>
    /// What Proton is keeping track of for the caller (their promises, what they wait for from others, their reminders)
    /// and the changes they confirmed for a later time, soonest first. Their own only.
    /// </summary>
    [HttpGet("follow-ups")]
    [HasPermission(PermissionCodes.ProtonUse)]
    public async Task<ProtonFollowUpsResponse> FollowUps(CancellationToken cancellationToken)
        => new(await commitments.MineAsync(currentUser.Id, cancellationToken), await scheduled.MineAsync(currentUser.Id, cancellationToken));

    /// <summary>
    /// What the caller's Calendar shows of Proton on some company days (both inclusive, at most 62): their own
    /// commitments due then, open or closed, and the changes they confirmed for then, waiting or done. Their own only.
    /// </summary>
    [HttpGet("follow-ups/calendar")]
    [HasPermission(PermissionCodes.ProtonUse)]
    public async Task<ProtonCalendarResponse> FollowUpsCalendar([FromQuery] ProtonCalendarQuery query, CancellationToken cancellationToken)
        => new(
            await commitments.OnDaysAsync(currentUser.Id, query.From!.Value, query.To!.Value, cancellationToken),
            await scheduled.OnDaysAsync(currentUser.Id, query.From!.Value, query.To!.Value, cancellationToken));

    /// <summary>The caller marks one of their own commitments done, or drops it. Anyone else's is not found.</summary>
    [HttpPost("commitments/{commitmentId:long}/close")]
    [HasPermission(PermissionCodes.ProtonUse)]
    public Task<ProtonCommitmentResponse> CloseCommitment(long commitmentId, CloseProtonCommitmentRequest request, CancellationToken cancellationToken)
        => commitments.CloseMineAsync(currentUser.Id, commitmentId, request.Done == true, cancellationToken);

    /// <summary>The caller cancels a change they confirmed for later, before it runs. Nothing in Hourline changes.</summary>
    [HttpPost("scheduled/{actionId:guid}/cancel")]
    [HasPermission(PermissionCodes.ProtonUse)]
    public async Task<ProtonActionOutcomeResponse> CancelScheduled(Guid actionId, CancellationToken cancellationToken)
    {
        var cancelled = await scheduled.CancelAsync(currentUser.Id, actionId, inWords: false, cancellationToken);
        return new ProtonActionOutcomeResponse(actionId, cancelled.Status, cancelled.Message, [], []);
    }

    /// <summary>The caller's question allowance this month. Never money.</summary>
    [HttpGet("usage")]
    [HasPermission(PermissionCodes.ProtonUse)]
    public Task<ProtonUsageResponse> Usage(CancellationToken cancellationToken)
        => usage.MineAsync(currentUser.Id, cancellationToken);

    [HttpGet("budget")]
    [HasPermission(PermissionCodes.ProtonBudgetManage)]
    public Task<ProtonBudgetResponse> Budget(CancellationToken cancellationToken)
        => usage.BudgetAsync(cancellationToken);

    [HttpPost("budget/top-ups")]
    [HasPermission(PermissionCodes.ProtonBudgetManage)]
    public async Task<ActionResult<ProtonBudgetResponse>> TopUp(TopUpProtonBudgetRequest request, CancellationToken cancellationToken)
        => StatusCode(StatusCodes.Status201Created, await usage.TopUpAsync(currentUser.Id, request, cancellationToken));
}
