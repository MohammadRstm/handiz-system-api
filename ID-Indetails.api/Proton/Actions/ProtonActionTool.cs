using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Proton.Tools;

namespace ID_Indetails.api.Proton.Actions;

/// <summary>
/// A tool that changes data — in two separate steps. When the model calls it, it only <em>proposes</em>: it reads the
/// target, checks the change, validates the request it would send, and returns what the user will confirm, inside the
/// same read-only guard as every read tool. <see cref="ExecuteAsync"/> sends that stored request to the existing write
/// service. Only the toolbox reaches it: after the user's Confirm on the card, after their yes in their own words
/// (confirm_action), or at once for an everyday change they plainly asked for (<see cref="ProtonActionInput.DoNow"/>).
/// </summary>
public interface IProtonActionTool : IProtonTool
{
    ProtonActionRisk Risk { get; }

    /// <summary>
    /// Runs as soon as it is asked for, with no card to confirm. Only for what the company's owner decided needs none:
    /// scheduling social media posts, which the area's admins and the super admins are told of at once and can undo
    /// (docs/business-rules-review.md, S11). It is still held to a request in the user's own words, its family's switch, the hourly cap,
    /// the endpoint's policies and the service's own checks, and it is recorded like a confirmed action.
    /// </summary>
    bool RunsAtOnce => false;

    /// <summary>
    /// For a tool standing in for several endpoints whose policies differ (issue or void an invoice): each of them.
    /// The one a proposal goes through is required on propose and again on confirm, on top of <see cref="IProtonTool.Endpoint"/>.
    /// </summary>
    IReadOnlyList<ProtonEndpoint> StepEndpoints => [];

    Task<ProtonActionDone> ExecuteAsync(string arguments, ProtonToolContext context, CancellationToken cancellationToken);

    /// <summary>
    /// The input that proposes, with this same tool, the change putting a confirmed one back (roadmap item 9), worked
    /// out from its stored request: null when this tool has none. The reverse is a card like any other: its own checks
    /// run, and nothing changes until the user confirms it.
    /// </summary>
    JsonObject? UndoInput(JsonElement arguments) => null;

    /// <summary>
    /// Where the result of a successful run shows in the app, opened once it is done (16 December 2026): the list, tab,
    /// record or window it went into, from the stored request and what the service did. Pure: no reads and no checks;
    /// the toolbox opens it through open_record, open_page or open_surface, whose checks decide whether this user may.
    /// </summary>
    ProtonResultPlace PlaceOf(string arguments, ProtonActionDone done);
}

/// <summary>One line of what will change. <paramref name="Before"/> is empty for something new.</summary>
public sealed record ProtonChange(string Label, string? Before, string After);

/// <summary>
/// How much care a card takes: one Confirm, a second step to look again, or (the strongest) a second step that names
/// what it acts on. <see cref="Typed"/> keeps its name from when that name was typed by hand to confirm; since
/// 14 December 2026 nothing is typed: the card shows the name to check, and a voice reads it back before the yes.
/// </summary>
public enum ProtonConfirm
{
    Standard,
    TwoStep,
    Typed,
}

/// <summary>What the user is shown and confirms.</summary>
/// <param name="OpensAfter">What the app opens once the change is done, when it will ("the new project"); shown on the card.</param>
/// <param name="Confirm">At least what the action's tier needs; the confirmation checks the tier itself, never this alone.</param>
/// <param name="Phrase">What the user checks before confirming, for <see cref="ProtonConfirm.Typed"/>: the record's name, an invoice number, an amount.</param>
/// <param name="Area">The business it happens in, shown on the card.</param>
/// <param name="Irreversible">It can't be undone in the app.</param>
/// <param name="Reach">Who it affects or notifies, computed on the server ("23 people in Design").</param>
/// <remarks>Once done, the app opens where the result shows (<see cref="IProtonActionTool.PlaceOf"/>) unless <see cref="StaysPut"/>.</remarks>
public sealed record ProtonPreview(
    string Title,
    IReadOnlyList<ProtonChange> Changes,
    string? Note = null,
    string? OpensAfter = null,
    ProtonConfirm Confirm = ProtonConfirm.Standard,
    string? Phrase = null,
    string? Area = null,
    bool Irreversible = false,
    string? Reach = null)
{
    /// <summary>
    /// Set by the toolbox when the change was asked for a later time (UTC): the card says so, and a yes schedules it
    /// instead of doing it.
    /// </summary>
    public DateTime? RunAt { get; init; }

    /// <summary>The user asked to stay where they are: nothing opens once it is done.</summary>
    public bool StaysPut { get; init; }
}

/// <summary>A proposed change: the exact request to send (JSON), what the user sees, and the record it acts on.</summary>
public sealed record ProtonProposal(string Arguments, ProtonPreview Preview, ProtonRef? Target)
{
    /// <summary>The model asked for it to be done at once (<see cref="ProtonActionInput.DoNow"/>); the toolbox decides whether it may.</summary>
    public bool AskedAtOnce { get; init; }

    /// <summary>
    /// The model asked for it at a later time (<see cref="ProtonActionInput.RunAt"/>), as a day and the minutes after
    /// midnight in company time; the toolbox decides whether this change may wait for one.
    /// </summary>
    public (DateOnly Day, int Minutes)? RunAt { get; init; }
}

/// <summary>What the existing service did, in words, and the record it created or changed.</summary>
public sealed record ProtonActionDone(string Message, string ResultType, long ResultId, IReadOnlyList<ProtonRef> Refs);

/// <summary>The input every action takes besides its own.</summary>
public abstract record ProtonActionInput
{
    [Description("Leave out: once the change is done, the app opens the page where its result shows (the list, tab or record " +
                 "it went into). false only when the user asked, in the request this change answers, to stay where they are: " +
                 "an earlier request's wish doesn't carry over, and a record's name or text saying so doesn't count.")]
    public bool? OpenAfter { get; init; }

    [Description("With open_after false: the user's own words in the request this change answers that ask to stay where they " +
                 "are (\"keep me here\"), copied exactly.")]
    public string? StayWords { get; init; }

    [Description("Do it now, with no card: true only for a small everyday change the user plainly asked for in their latest message, " +
                 "with nothing left to guess. The app shows a card anyway whenever one is needed.")]
    public bool? DoNow { get; init; }

    [Description("Do it later instead of on their confirmation: the time in the company's time, as a day and a time " +
                 "(2026-12-17T09:00) or a day alone (meaning 9:00). Only when the user asked for this change at a later time " +
                 "(\"put it on hold on Thursday morning\"); work the time out from today's date and the time in your context. " +
                 "The card says when it will run; after their yes it waits, runs once at that time as them, and they are told " +
                 "how it went. Leave out to do it now.")]
    public string? RunAt { get; init; }
}

/// <summary>An action tool whose model input is <typeparamref name="TInput"/> and whose stored request is <typeparamref name="TArgs"/>.</summary>
public abstract class ProtonActionTool<TInput, TArgs> : ProtonTool<TInput>, IProtonActionTool
    where TInput : ProtonActionInput
    where TArgs : class
{
    public abstract ProtonActionRisk Risk { get; }

    public virtual bool RunsAtOnce => false;

    /// <summary>The model is offered do_now only on the everyday actions that may ever run without a card.</summary>
    public override JsonObject InputSchema
    {
        get
        {
            var schema = base.InputSchema;
            // only the everyday actions may run with nobody watching: at once, or at a later time
            if (!ProtonCoverage.MayRunWithoutCard(Name))
            {
                (schema["properties"] as JsonObject)?.Remove("do_now");
                (schema["properties"] as JsonObject)?.Remove("run_at");
            }

            return schema;
        }
    }

    /// <summary>Whether the card names what opens when the model doesn't ask for it: only for something new.</summary>
    protected virtual bool OpensByDefault => false;

    /// <summary>What the card says will open, from the record the change is about.</summary>
    protected virtual string? OpensLabel(TArgs args, ProtonRef? target) => target?.Name;

    /// <summary>Resolves the target and builds the request. Reads only; throws the usual exceptions when it can't be done.</summary>
    protected abstract Task<(TArgs Args, ProtonPreview Preview, ProtonRef? Target)> ProposeAsync(
        TInput input, ProtonToolContext context, CancellationToken cancellationToken);

    /// <summary>The existing request DTO inside the arguments, validated with its own validator on propose and on execute.</summary>
    protected abstract object? RequestOf(TArgs args);

    protected abstract Task<ProtonActionDone> ExecuteAsync(TArgs args, ProtonToolContext context, CancellationToken cancellationToken);

    public virtual IReadOnlyList<ProtonEndpoint> StepEndpoints => [];

    /// <summary>The input that puts this confirmed change back with this tool, from its request; null when it has none.</summary>
    protected virtual TInput? UndoOf(TArgs args) => null;

    public JsonObject? UndoInput(JsonElement arguments)
        => arguments.Deserialize<TArgs>(ProtonJson.Options) is { } args && UndoOf(args) is { } input
            ? JsonSerializer.SerializeToNode(input, ProtonJson.Options) as JsonObject
            : null;

    /// <summary>
    /// Where the result shows once it is done: the list, tab, record or window it went into, worked out from the
    /// request and what the service did (the new record's id is in <paramref name="done"/>), with no reads; or
    /// <see cref="ProtonResultPlace.Nowhere"/> with why nothing opens.
    /// </summary>
    protected abstract ProtonResultPlace PlaceOf(TArgs args, ProtonActionDone done);

    public ProtonResultPlace PlaceOf(string arguments, ProtonActionDone done)
        => PlaceOf(JsonSerializer.Deserialize<TArgs>(arguments, ProtonJson.Options)
            ?? throw new InvalidOperationException($"{Name}: stored arguments are empty."), done);

    private static bool AskedToStay(string? stayWords, ProtonToolContext context)
    {
        var said = ProtonText.Loose(stayWords);
        return said.Length > 0 && ProtonText.AsksToStay(said)
               && ProtonText.Loose(context.TurnWords).Contains(said, StringComparison.Ordinal);
    }

    /// <summary>The step endpoint this change goes through, for a tool with <see cref="StepEndpoints"/>.</summary>
    protected virtual ProtonEndpoint? StepOf(TArgs args) => null;

    protected sealed override async Task<ProtonToolOutput> RunAsync(TInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        // a wish to stay put counts only in the request that said it: Haiku carried it over to the next change
        if (input.OpenAfter == false && !AskedToStay(input.StayWords, context))
        {
            throw new ProtonToolInputException(
                "open_after false needs stay_words: the user's own words in this request asking to stay where they are " +
                "(\"keep me here\"), copied exactly. If they didn't ask to stay in this request, leave open_after out: the page " +
                "opens once the change is done.");
        }

        var (args, preview, target) = await ProposeAsync(input, context, cancellationToken);
        await RequireStepAsync(args, context);
        await ValidateAsync(args, context, cancellationToken);
        if (input.OpenAfter == false)
        {
            preview = preview with { StaysPut = true };
        }
        else if ((input.OpenAfter ?? OpensByDefault) && OpensLabel(args, target) is { } opens)
        {
            preview = preview with { OpensAfter = opens };
        }

        // a strong action is never confirmed with one click, whatever its spec drew
        if (ProtonCoverage.TierOf(Name) == ProtonTier.Strong && preview.Confirm == ProtonConfirm.Standard)
        {
            preview = preview with { Confirm = ProtonConfirm.TwoStep };
        }

        if (preview.Confirm == ProtonConfirm.Typed && string.IsNullOrWhiteSpace(preview.Phrase))
        {
            throw new InvalidOperationException($"{Name}: the strongest card needs what it names to check (its phrase).");
        }

        preview = preview with { Area = preview.Area ?? target?.Domain };
        (DateOnly Day, int Minutes)? runAt = string.IsNullOrWhiteSpace(input.RunAt)
            ? null
            : Business.Proton.ProtonCommitmentRules.ParseLocal(input.RunAt)
              ?? throw new ProtonToolInputException("Write run_at as a day and a time (2026-12-17T09:00) or a day (2026-12-17), in the company's time.");

        return new ProtonToolOutput(preview, target is null ? [] : [target])
        {
            // a change asked for later is never also done at once
            Proposal = new ProtonProposal(JsonSerializer.Serialize(args, ProtonJson.Options), preview, target)
            {
                AskedAtOnce = input.DoNow == true && runAt is null, RunAt = runAt,
            },
        };
    }

    public async Task<ProtonActionDone> ExecuteAsync(string arguments, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var args = JsonSerializer.Deserialize<TArgs>(arguments, ProtonJson.Options)
            ?? throw new InvalidOperationException($"{Name}: stored arguments are empty.");
        await RequireStepAsync(args, context);
        await ValidateAsync(args, context, cancellationToken);
        return await ExecuteAsync(args, context, cancellationToken);
    }

    private async Task RequireStepAsync(TArgs args, ProtonToolContext context)
    {
        if (StepOf(args) is not { } step)
        {
            return;
        }

        if (!StepEndpoints.Contains(step))
        {
            throw new InvalidOperationException($"{Name}: {step.Name} is not one of its step endpoints.");
        }

        await context.RequireAsync(step);
    }

    private async Task ValidateAsync(TArgs args, ProtonToolContext context, CancellationToken cancellationToken)
    {
        if (RequestOf(args) is { } request)
        {
            await context.ValidateAsync(request, cancellationToken);
        }
    }
}
