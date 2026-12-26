using ID_Indetails.api.Enums;
using ID_Indetails.api.Proton.Tools;

namespace ID_Indetails.api.DTO.Response.Proton;

/// <param name="Refs">The projects, clients and people the reply mentions, for the client to link.</param>
/// <param name="Limited">Proton hit a limit (tool calls, model calls or length) and answered with what it had.</param>
/// <param name="PendingActions">The changes Proton proposed in this answer, each a card the user confirms or cancels.</param>
/// <param name="PendingAction">The last of them (kept for one release; read <paramref name="PendingActions"/>).</param>
/// <param name="Sources">What the analytical figures in the reply rest on, shown under it as "Based on".</param>
/// <param name="UiCommands">What the app opens or refreshes once the reply is shown: at most one page, or a refresh.</param>
/// <param name="Choices">Options to pick from with a click instead of typing; the pick is checked against these.</param>
/// <param name="QuickReplies">Answers to Proton's question as buttons, in the app's words; a click is checked against these.</param>
/// <param name="Suggestions">Replies the user might send next, as buttons; a tap sends only its place in this list.</param>
/// <param name="RolledOver">The chat had grown too long, so Proton carried on from a short recap of it.</param>
/// <param name="Blocks">Charts, tables and headline figures shown under the answer, built by the server from the tools' data.</param>
public sealed record ProtonReplyResponse(
    Guid ConversationId,
    string Reply,
    IReadOnlyList<ProtonRef> Refs,
    bool Limited,
    ProtonUsageResponse Usage,
    IReadOnlyList<ProtonSourceResponse> Sources,
    IReadOnlyList<ID_Indetails.api.Proton.Ui.ProtonUiCommand> UiCommands,
    IReadOnlyList<ID_Indetails.api.Proton.Ui.ProtonChoice> Choices,
    IReadOnlyList<ID_Indetails.api.Proton.Ui.ProtonQuickReplyOption> QuickReplies,
    IReadOnlyList<string> Suggestions,
    IReadOnlyList<ID_Indetails.api.Proton.Actions.ProtonPendingAction> PendingActions,
    IReadOnlyList<ID_Indetails.api.Proton.Ui.ProtonBlock> Blocks,
    ID_Indetails.api.Proton.Actions.ProtonPendingAction? PendingAction = null,
    bool RolledOver = false)
{
    /// <summary>
    /// Changes carried out, cancelled or closed while this answer was written: a card the user answered in their own
    /// words (the app updates it), or an everyday change done at once (the app shows it, already done).
    /// </summary>
    public IReadOnlyList<ID_Indetails.api.Proton.Actions.ProtonDecidedAction> Decided { get; init; } = [];

    /// <summary>
    /// What Proton saved to or removed from the person's memory file while it wrote this answer: the app shows each
    /// under the answer, and a voice conversation says it.
    /// </summary>
    public IReadOnlyList<ID_Indetails.api.Proton.Memory.ProtonMemoryChange> Memory { get; init; } = [];

    /// <summary>
    /// What Proton started or stopped keeping track of for the person while it wrote this answer: the app shows each
    /// under the answer, with a way to take it back.
    /// </summary>
    public IReadOnlyList<ProtonCommitmentChange> Commitments { get; init; } = [];

    /// <summary>
    /// Where the answer's figures show: the page its main conclusion is on, for the app to open beside the chat or offer,
    /// and others behind it. Null for an answer that points at none.
    /// </summary>
    public ID_Indetails.api.Proton.Ui.ProtonEvidence? Evidence { get; init; }
}

/// <summary>
/// Something Proton keeps track of for the person: a promise of theirs, something they wait for, or a reminder.
/// </summary>
/// <param name="DueAt">When it is due, or when to be reminded (UTC); null for one with no time.</param>
/// <param name="Overdue">Open and past its time.</param>
/// <param name="Project">What it is linked to, left out when the person can no longer see it.</param>
public sealed record ProtonCommitmentResponse(
    long Id,
    ID_Indetails.api.Enums.ProtonCommitmentKind Kind,
    string Text,
    DateTime? DueAt,
    bool Overdue,
    ID_Indetails.api.Enums.ProtonCommitmentStatus Status,
    DateTime CreatedAt,
    ProtonRef? Project,
    ProtonRef? Client,
    ProtonRef? Person);

/// <summary>What became of a commitment while an answer was written.</summary>
public enum ProtonCommitmentChangeKind
{
    Kept,
    Changed,
    Done,
    Dropped,
}

public sealed record ProtonCommitmentChange(ProtonCommitmentChangeKind Kind, ProtonCommitmentResponse Commitment);

/// <summary>A change the person confirmed for a later time, still waiting for it.</summary>
/// <param name="Changes">What its card showed.</param>
public sealed record ProtonScheduledChangeResponse(
    Guid Id,
    string Tool,
    string Title,
    IReadOnlyList<ID_Indetails.api.Proton.Actions.ProtonChange> Changes,
    DateTime RunAt,
    DateTime ConfirmedAt);

/// <summary>What Proton is keeping track of and will do later for the person, soonest first.</summary>
public sealed record ProtonFollowUpsResponse(
    IReadOnlyList<ProtonCommitmentResponse> Commitments,
    IReadOnlyList<ProtonScheduledChangeResponse> Scheduled);

/// <summary>A change the person confirmed for a later time, on their Calendar: still waiting for it, or what became of it.</summary>
/// <param name="Changes">What its card showed.</param>
/// <param name="Status"><c>scheduled</c> while it waits, then <c>executing</c>, <c>succeeded</c>, <c>failed</c> (missed included) or <c>cancelled</c>.</param>
/// <param name="Message">Why it wasn't done, for one that failed.</param>
public sealed record ProtonCalendarChangeResponse(
    Guid Id,
    string Tool,
    string Title,
    IReadOnlyList<ID_Indetails.api.Proton.Actions.ProtonChange> Changes,
    DateTime RunAt,
    ID_Indetails.api.Enums.ProtonActionStatus Status,
    string? Message);

/// <summary>
/// What the person's Calendar shows of Proton on some days, soonest first: their commitments due then, open or closed,
/// and the changes they confirmed for then.
/// </summary>
public sealed record ProtonCalendarResponse(
    IReadOnlyList<ProtonCommitmentResponse> Commitments,
    IReadOnlyList<ProtonCalendarChangeResponse> Scheduled);

/// <summary>
/// A person's own Proton allowance this month, in questions — never in money.
/// </summary>
/// <param name="Available">Proton is switched on and neither this allowance nor the company's budget is used up.</param>
/// <param name="CompanyLimitReached">The company's monthly budget is used up, for everyone.</param>
/// <param name="VoiceAvailable">Talking to Proton is switched on too, and Proton is available.</param>
/// <param name="VoiceMaxMinutes">How long a voice conversation can last before it closes.</param>
public sealed record ProtonUsageResponse(
    DateOnly Month,
    bool Available,
    int QuestionsAllowed,
    int QuestionsUsed,
    int QuestionsRemaining,
    int UsedPct,
    bool CompanyLimitReached,
    bool VoiceAvailable = false,
    int VoiceMaxMinutes = 0);

public sealed record ProtonTopUpResponse(long Id, decimal AmountUsd, string? Note, string AddedBy, DateTime AddedAt);

public sealed record ProtonUserUsageResponse(long UserId, string Name, int Questions, decimal CostUsd, int Tokens);

/// <summary>Proton's money this month, for super admins: the estimated provider cost against the budget.</summary>
/// <param name="AnalysisModel">The dearer model that analysis goes on with; null when it is switched off.</param>
public sealed record ProtonBudgetResponse(
    DateOnly Month,
    string Model,
    string? AnalysisModel,
    decimal MonthlyBudgetUsd,
    decimal TopUpsUsd,
    decimal BudgetUsd,
    decimal SpentUsd,
    decimal RemainingUsd,
    int UsedPct,
    int Questions,
    IReadOnlyList<ProtonTopUpResponse> TopUps,
    IReadOnlyList<ProtonUserUsageResponse> ByUser,
    IReadOnlyList<ProtonDomainUsageResponse> ByDomain,
    IReadOnlyList<ProtonToolUsageResponse> ByTool,
    IReadOnlyList<ProtonDayUsageResponse> ByDay,
    IReadOnlyList<ProtonConversationUsageResponse> TopConversations,
    ProtonVoiceUsageResponse Voice);

/// <summary>This month's voice: the time and estimated cost of voice sessions and voice notes, apart from the questions asked in them (counted as questions).</summary>
/// <param name="Estimated">Sessions whose time the provider never reported, so it was estimated from how long they were open.</param>
/// <param name="Notes">Voice notes written out, which are no sessions.</param>
public sealed record ProtonVoiceUsageResponse(string Model, int Sessions, decimal Minutes, decimal CostUsd, int Estimated, int Notes);

/// <summary>A voice note, written out in words; it may have misheard some.</summary>
public sealed record ProtonVoiceNoteResponse(string Text);

/// <summary>A voice session the browser connects to: the provider's WebRTC answer and the ids to use with it. No key.</summary>
/// <param name="Sdp">The provider's answer to the browser's offer.</param>
/// <param name="ConversationId">The Proton conversation its questions go to.</param>
/// <param name="EndsAt">When the server closes it.</param>
public sealed record ProtonVoiceSessionResponse(string SessionId, string Sdp, Guid ConversationId, DateTime EndsAt);

/// <param name="Domain">The people's domain as it is now; null for company-wide roles.</param>
public sealed record ProtonDomainUsageResponse(string? Domain, int Questions, decimal CostUsd);

/// <param name="QuestionCostUsd">What the questions that used the tool cost in all; a tool's own share can't be told apart.</param>
public sealed record ProtonToolUsageResponse(string Tool, int Calls, int AverageMs, int Questions, decimal QuestionCostUsd);

public sealed record ProtonDayUsageResponse(DateOnly Day, int Questions, decimal CostUsd);

public sealed record ProtonConversationUsageResponse(Guid ConversationId, long UserId, string Name, int Questions, int ToolCalls, decimal CostUsd);

/// <summary>What became of a confirmed or cancelled action. A failure is an error response instead, with the service's own code.</summary>
/// <param name="UiCommands">What the app opens now: where the result shows, after a successful change (none when the user asked to stay put).</param>
public sealed record ProtonActionOutcomeResponse(
    Guid ActionId,
    ID_Indetails.api.Enums.ProtonActionStatus Status,
    string Message,
    IReadOnlyList<ProtonRef> Refs,
    IReadOnlyList<ID_Indetails.api.Proton.Ui.ProtonUiCommand> UiCommands);

/// <summary>One analysis behind a reply: what was looked at, over which days, and what it left out. No data, no internals.</summary>
/// <param name="Period">The days, in words ("1–7 Oct 2026").</param>
/// <param name="ComparedWith">The days compared with, in words, when there was a comparison.</param>
/// <param name="Partial">The period is still running, so its figures are "so far".</param>
/// <param name="Omitted">What the analysis left out: what the user can't see, or data the system doesn't hold.</param>
public sealed record ProtonSourceResponse(string Label, string? Period, string? ComparedWith, bool Partial, string? Scope, IReadOnlyList<string> Omitted);

/// <summary>What may need the user's attention, for Proton's greeting: the same rules as get_attention, with no model call.</summary>
/// <param name="More">How many more items there are beyond these.</param>
public sealed record ProtonBriefingResponse(IReadOnlyList<ProtonBriefingItem> Items, int More);

/// <param name="Project">The project the item is about; null for one about a whole business (<paramref name="Domain"/>).</param>
/// <param name="Facts">What was measured, in words, most pressing first.</param>
public sealed record ProtonBriefingItem(ProtonRef? Project, string? Domain, IReadOnlyList<string> Facts);

/// <summary>What Proton is asking the person, if anything: it asks before it speaks.</summary>
/// <param name="Offer">Null when it has nothing to offer now, or may not ask.</param>
public sealed record ProtonOfferResponse(ProtonOfferItem? Offer);

/// <param name="Text">The question to show: it names a project at most, never a figure.</param>
/// <param name="Ask">What the app asks Proton for the person when they say yes.</param>
public sealed record ProtonOfferItem(long Id, ID_Indetails.api.Enums.ProtonOfferMoment Moment, string Text, string Ask);

/// <summary>One change Proton proposed, and what became of it: the record of what Proton did, as the user confirmed it.</summary>
/// <param name="Who">Who it was proposed to (in the list for those who manage Proton); null in a person's own list.</param>
/// <param name="ErrorMessage">Why a confirmed change failed, as the service said.</param>
/// <summary>Something Proton remembers for the person, in their words.</summary>
public sealed record ProtonMemoryResponse(long Id, string Text, DateTime CreatedAt);

/// <summary>The memory file Proton keeps about the person: the notes it took by itself, and how full the file is.</summary>
/// <param name="UsedChars">The notes' length together, against <paramref name="MaxChars"/>.</param>
/// <param name="Enabled">Proton reads and adds to the file now. Off: it is kept as it is, and can still be read and deleted here.</param>
public sealed record ProtonMemoryFileResponse(IReadOnlyList<ProtonMemoryNoteResponse> Notes, int MaxNotes, int MaxChars, int UsedChars, bool Enabled);

public sealed record ProtonMemoryNoteResponse(string Id, string Text, DateTime SavedAt);

/// <summary>A standing fact about the company that Proton tells those it is for.</summary>
/// <param name="Domain">The area it is about, told only to those who see it; null for the whole company.</param>
/// <param name="SavedBy">Who saved it; null when they are no longer in the app.</param>
public sealed record ProtonCompanyFactResponse(string Id, string Text, ProtonFactAudience Audience, string? Domain, string? SavedBy, DateTime SavedAt);

/// <summary>
/// The company facts the caller is told (all of them for those who manage the company's settings), and how full the
/// list is.
/// </summary>
/// <param name="CanManage">The caller adds and removes facts (company_settings:manage).</param>
public sealed record ProtonCompanyFactsResponse(IReadOnlyList<ProtonCompanyFactResponse> Facts, int MaxFacts, int MaxChars, int UsedChars, bool CanManage);

/// <param name="Outcome">What became of it, from its record: also where the app looks when an answer never came back.</param>
public sealed record ProtonActionSummaryResponse(
    Guid Id,
    string Tool,
    string Title,
    ID_Indetails.api.Enums.ProtonActionStatus Status,
    ID_Indetails.api.Enums.ProtonActionOutcome Outcome,
    DateTime CreatedAt,
    DateTime? DecidedAt,
    string? ResultType,
    long? ResultId,
    string? ErrorMessage,
    string? Who);

/// <summary>One of the person's saved chats, in their list.</summary>
public sealed record ProtonConversationSummaryResponse(Guid Id, string Title, DateTime CreatedAt, DateTime UpdatedAt, int MessageCount);

/// <summary>
/// A saved chat, as its owner saw it. <paramref name="Hidden"/> says why its messages aren't given: the owner no longer
/// has some of the access they had then, so it could show what they may no longer see.
/// </summary>
/// <param name="CanContinue">Questions can still be asked in it: the owner's access is the same as when it began.</param>
public sealed record ProtonConversationResponse(
    Guid Id,
    string Title,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    bool CanContinue,
    string? Hidden,
    IReadOnlyList<ProtonStoredMessageResponse> Messages);

/// <param name="Cards">The changes proposed with an answer, and what became of them.</param>
/// <param name="Blocks">The charts and tables shown with an answer, as they were shown.</param>
public sealed record ProtonStoredMessageResponse(
    int Seq,
    ID_Indetails.api.Enums.ProtonMessageRole Role,
    ID_Indetails.api.Enums.ProtonMessageOrigin? Origin,
    string Text,
    IReadOnlyList<ProtonRef> Refs,
    IReadOnlyList<ProtonSourceResponse> Sources,
    IReadOnlyList<ProtonStoredCardResponse> Cards,
    IReadOnlyList<ID_Indetails.api.Proton.Ui.ProtonBlock> Blocks,
    DateTime CreatedAt)
{
    /// <summary>What Proton saved to or removed from the person's memory file with the answer, as it was shown.</summary>
    public IReadOnlyList<ID_Indetails.api.Proton.Memory.ProtonMemoryChange> Memory { get; init; } = [];
}

/// <param name="Message">What the change came to, when it failed.</param>
public sealed record ProtonStoredCardResponse(
    ID_Indetails.api.Proton.Actions.ProtonPendingAction Card,
    ID_Indetails.api.Enums.ProtonActionStatus Status,
    ID_Indetails.api.Enums.ProtonActionOutcome Outcome,
    string? Message);

/// <summary>
/// A change made through Proton, as its card showed it. <paramref name="At"/> is when it was made, or for a scheduled
/// one when it will run. <paramref name="CanUndo"/>: it is the caller's own, and a card can put it back.
/// </summary>
/// <param name="Who">Whose change it was; only when everyone's are listed.</param>
public sealed record ProtonChangeResponse(
    Guid Id,
    string Tool,
    string Title,
    IReadOnlyList<ID_Indetails.api.Proton.Actions.ProtonChange> Changes,
    string? Area,
    ProtonActionStatus Status,
    DateTime? At,
    string? ResultType,
    long? ResultId,
    string? Who,
    bool CanUndo);

/// <summary>The changes made through Proton in the last <paramref name="Days"/> days, newest first; scheduled ones first of all.</summary>
public sealed record ProtonChangesResponse(int Days, IReadOnlyList<ProtonChangeResponse> Items);

/// <summary>The card that puts a change back, waiting for a yes in the conversation the change came from.</summary>
public sealed record ProtonUndoResponse(Guid ConversationId, ID_Indetails.api.Proton.Actions.ProtonPendingAction Card);
