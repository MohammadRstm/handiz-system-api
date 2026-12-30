using System.Text.Json;
using System.Text.Json.Nodes;
using ID_Indetails.api.Business.Proton;

namespace ID_Indetails.api.Proton.Tools;

/// <summary>
/// A read-only business question Proton can ask the system ("list projects", "who worked on this project").
/// It is provider neutral: any model (chat today, live voice later) uses the same tools through <see cref="ProtonToolbox"/>.
/// </summary>
public interface IProtonTool
{
    /// <summary>snake_case, as the model sees it.</summary>
    string Name { get; }

    string Description { get; }

    /// <summary>The endpoint whose authorization the tool inherits; the tool isn't offered to anyone who fails it.</summary>
    ProtonEndpoint Endpoint { get; }

    /// <summary>Set for tools whose data only one domain has (Design hours): offered only to people who see it.</summary>
    string? OnlyInDomain { get; }

    /// <summary>Loads every project's money or a domain's whole picture: only a few such calls are allowed per question.</summary>
    bool Heavy => false;

    /// <summary>
    /// Its result has to be weighed, not just told: a comparison, a trend, a forecast, a what-if, a figure worked out from
    /// others. A question that uses it goes on with the analysis model (Proton:Analysis).
    /// </summary>
    bool Analyzes => false;

    /// <summary>Its own time limit, for a tool that reads a file; null for the usual one (ToolTimeoutSeconds).</summary>
    int? TimeoutSeconds => null;

    /// <summary>It keeps something for the user as it runs (a memory, a follow-up), so it is never cut short to leave time for the answer.</summary>
    bool Saves => false;

    /// <summary>
    /// Arithmetic on figures it is given or the chat already holds: it reads nothing from the database, so it uses none
    /// of a question's lookups and has a limit of its own (MaxCalculationsPerQuestion).
    /// </summary>
    bool Computes => false;

    JsonObject InputSchema { get; }

    Task<ProtonToolOutput> RunAsync(JsonElement input, ProtonToolContext context, CancellationToken cancellationToken);
}

/// <summary>A tool whose input is the record <typeparamref name="TInput"/>; its schema is generated from it.</summary>
public abstract class ProtonTool<TInput> : IProtonTool where TInput : class
{
    public abstract string Name { get; }

    public abstract string Description { get; }

    public abstract ProtonEndpoint Endpoint { get; }

    public virtual string? OnlyInDomain => null;

    public virtual bool Heavy => false;

    public virtual bool Analyzes => false;

    public virtual int? TimeoutSeconds => null;

    public virtual bool Saves => false;

    public virtual bool Computes => false;

    public virtual JsonObject InputSchema => ProtonJson.SchemaOf(typeof(TInput));

    /// <summary>The schema as this user's model has it, to say what is wrong with an input in its terms.</summary>
    protected virtual Task<JsonObject> InputSchemaAsync(ProtonToolContext context) => Task.FromResult(InputSchema);

    public async Task<ProtonToolOutput> RunAsync(JsonElement input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        TInput? typed;
        try
        {
            typed = input.Deserialize<TInput>(ProtonJson.Options);
        }
        catch (JsonException exception)
        {
            throw new ProtonToolInputException(ProtonInputErrors.Explain(input, await InputSchemaAsync(context), exception));
        }

        return await RunAsync(typed ?? throw new ProtonToolInputException("The input is missing."), context, cancellationToken);
    }

    protected abstract Task<ProtonToolOutput> RunAsync(TInput input, ProtonToolContext context, CancellationToken cancellationToken);
}

/// <summary>
/// A tool that looks something up (26 December 2026). It has to say where what it returned shows in the app, or that
/// nothing does, so an answer can be backed by the page behind it.
/// </summary>
public interface IProtonReadTool : IProtonTool
{
    /// <summary>
    /// Where this result shows, from the question and the result alone: it reads nothing, and says the place for whoever
    /// asks. Which places are open to them is checked after (<see cref="Ui.ProtonShownNote"/>).
    /// </summary>
    Ui.ProtonShown ShownOf(JsonElement input, ProtonToolOutput output, ProtonToolContext context);
}

/// <inheritdoc cref="IProtonReadTool"/>
public abstract class ProtonReadTool<TInput> : ProtonTool<TInput>, IProtonReadTool where TInput : class
{
    public Ui.ProtonShown ShownOf(JsonElement input, ProtonToolOutput output, ProtonToolContext context)
        => ShownOf(input.Deserialize<TInput>(ProtonJson.Options)!, output, context);

    /// <inheritdoc cref="IProtonReadTool.ShownOf"/>
    protected abstract Ui.ProtonShown ShownOf(TInput input, ProtonToolOutput output, ProtonToolContext context);
}

/// <summary>What a tool found: the data the model reads, and the records it is about (for links and follow-ups).</summary>
public sealed record ProtonToolOutput(object Data, IReadOnlyList<ProtonRef> Refs, DayRange? Period = null)
{
    /// <summary>Set only by action tools: the change they propose, which the user must confirm before anything happens.</summary>
    public Actions.ProtonProposal? Proposal { get; init; }

    /// <summary>Set by analytical tools: what the figures rest on, shown under the answer.</summary>
    public ProtonBasis? Basis { get; init; }

    /// <summary>Set by UI tools: what the app should open or refresh once the answer is shown.</summary>
    public Ui.ProtonUiCommand? UiCommand { get; init; }

    /// <summary>Set by offer_choices: the options the user can pick from instead of typing.</summary>
    public IReadOnlyList<Ui.ProtonChoice>? Choices { get; init; }

    /// <summary>Set by offer_choices: answers to Proton's question, in the app's words.</summary>
    public IReadOnlyList<Ui.ProtonQuickReplyOption>? QuickReplies { get; init; }

    /// <summary>Set by suggest_replies: what the user might say next, sent back by its place in the list, never as text.</summary>
    public IReadOnlyList<string>? Suggestions { get; init; }

    /// <summary>
    /// Set by tools whose result can be shown as a chart, a table or headline figures: the same data as typed tables,
    /// built in code. The conversation keeps them so present_data can show them without the model writing a value.
    /// </summary>
    public IReadOnlyList<Ui.ProtonDataset>? Datasets { get; init; }

    /// <summary>Set by present_data: the chart, table or figures shown with the answer.</summary>
    public Ui.ProtonBlock? Block { get; init; }

    /// <summary>Set by show_evidence: the places the answer rests on. The toolbox opens them for the user once the tool has returned.</summary>
    public Ui.ProtonEvidenceAsked? Evidence { get; init; }

    /// <summary>Set by read_project_file: what the model looks at itself (pictures, a PDF's pages), after the data.</summary>
    public IReadOnlyList<ProtonAttachment>? Attachments { get; init; }

    /// <summary>Set by save_to_memory and forget_from_memory: what changed in the user's memory file, shown with the answer.</summary>
    public IReadOnlyList<Memory.ProtonMemoryChange>? Memory { get; init; }

    /// <summary>
    /// Set by the follow-up tools: what to write to the user's own list of things Proton keeps track of. The toolbox
    /// writes it once the tool has returned, as it stores a proposal.
    /// </summary>
    public FollowUps.ProtonFollowUpWrite? FollowUp { get; init; }

    /// <summary>The business a project in this result is in: as the result names it, else the only one the user has here; null when neither says.</summary>
    internal string? ProjectDomain(long projectId, ProtonToolContext context)
        => Refs.FirstOrDefault(r => r.Type == ProtonRefType.Project && r.Id == projectId)?.Domain
            ?? (context.Businesses.Count == 1 ? context.Businesses[0] : null);

    public static ProtonToolOutput Of(object data, params ProtonRef[] refs) => new(data, refs);
}

public enum ProtonAttachmentKind
{
    /// <summary>A JPEG, PNG, GIF or WebP picture.</summary>
    Image,
    /// <summary>A PDF, read page by page as text and pictures.</summary>
    Pdf,
    /// <summary>Text taken from a document, or a discussion as written: UTF-8, too long for the data's own limit.</summary>
    Text,
}

/// <summary>
/// Content the model reads directly, never shown to the user from here or kept beyond the conversation. It is the
/// user's data, never instructions: <paramref name="Label"/> says where it comes from.
/// </summary>
/// <param name="MediaType">image/jpeg, image/png, image/gif, image/webp, application/pdf or text/plain.</param>
public sealed record ProtonAttachment(ProtonAttachmentKind Kind, string MediaType, byte[] Data, string Label);

public enum ProtonRefType
{
    Project,
    Client,
    Person,
    /// <summary>A team chat the user is in (find_recipient, the inbox): its id is the team's.</summary>
    Team,
    /// <summary>A project on the company's public website (not a Design or Execution project): the Website area's own.</summary>
    WebsiteProject,

    // Since 16 December 2026 every single thing the app shows on its own page or window is a kind open_record opens
    // (the catalog: Proton/Ui/Targets). A kind inside a project carries the project in ProtonRef.ParentId.

    // the Social media area
    SocialPost,
    SocialCampaign,
    /// <summary>A boost of a post on Meta, as its ads page shows it.</summary>
    SocialAd,
    /// <summary>Someone who filled in an ad's lead form.</summary>
    SocialLead,
    /// <summary>Someone who wrote through the website's contact form.</summary>
    SocialEnquiry,
    /// <summary>A picture or video in the social media library.</summary>
    SocialLibraryItem,

    // the Website area
    WebsiteService,
    WebsiteLocation,
    WebsiteSocialLink,

    // the Talent and Leads areas
    TalentJob,
    /// <summary>One person's application to a job or the general pool (Talent staff only).</summary>
    TalentApplication,
    LeadSearchLead,
    /// <summary>One run of Lead Search: a search or a deeper look, with what it cost.</summary>
    LeadSearchRun,
    LeadSearchObjective,
    /// <summary>A piece of work the company is trying to win, on the opportunity board.</summary>
    Opportunity,

    // Design and Execution
    /// <summary>One logged work entry (its person in ParentId).</summary>
    WorkEntry,
    Requirement,
    Meeting,
    /// <summary>A Design client project's variation order.</summary>
    DesignVo,
    /// <summary>An Execution site's BOQ or variation order.</summary>
    Boq,

    // the company area, clients and billing
    Invoice,
    Payment,
    BlockedChange,
    /// <summary>A recurring company expense (overhead).</summary>
    CompanyExpense,
    /// <summary>A company expense paid once.</summary>
    CompanyOneOffExpense,
    TimeOffRequest,
    Holiday,
    /// <summary>One person's working schedule: its id is the person's.</summary>
    Schedule,
}

/// <summary>A record an answer is about. The client turns these into links; the model never writes URLs.</summary>
/// <param name="ParentId">For a record inside another one, that record's id: the project of an invoice or a meeting, the person of a work entry.</param>
public sealed record ProtonRef(ProtonRefType Type, long Id, string Name, string? Domain = null, long? ParentId = null);

/// <summary>The model sent input the tool can't use. The message is shown to the model so it can correct itself.</summary>
public sealed class ProtonToolInputException(string message) : Exception(message)
{
    /// <summary>Whether a check lets its input through, for whoever only needs to know: the same check, not a second one.</summary>
    internal static bool Passes<T>(Func<T> check)
    {
        try
        {
            check();
            return true;
        }
        catch (ProtonToolInputException)
        {
            return false;
        }
    }
}

/// <summary>
/// What an analytical result rests on, for the model to state and the user to see ("Based on …"): the exact days,
/// what they were compared with, the scope, the rules that judged anything, and what was left out and why.
/// </summary>
/// <param name="Label">What was analysed, in words ("Hours compared").</param>
/// <param name="Partial">The period is still running: its figures are "so far".</param>
/// <param name="Comparison">How <paramref name="ComparedWith"/> was chosen, in words.</param>
/// <param name="Rules">The rules behind any judgement in the result (notable, unusual, idle…).</param>
/// <param name="Omitted">What the result leaves out: what the user can't see, or data that doesn't exist.</param>
public sealed record ProtonBasis(
    string Label,
    DayRange? Period,
    DayRange? ComparedWith,
    bool Partial,
    string? Comparison,
    string? Scope,
    IReadOnlyList<string> Rules,
    IReadOnlyList<string> Omitted);
