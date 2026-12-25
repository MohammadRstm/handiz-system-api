using System.Security.Claims;
using FluentValidation;
using ID_Indetails.api.Business.Proton;
using ID_Indetails.api.Constants;
using ID_Indetails.api.DTO.Request.Proton;
using ID_Indetails.api.DTO.Response.Proton;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Exceptions.Base;
using ID_Indetails.api.Models;
using ID_Indetails.api.Proton.Conversation;
using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Proton.Ui;
using ID_Indetails.api.Repositories.Proton.Abstraction;
using ID_Indetails.api.Services.Auth.Abstraction;
using ID_Indetails.api.Services.Common.Abstraction;
using ID_Indetails.api.Configuration.Options;
using Microsoft.Extensions.Options;

namespace ID_Indetails.api.Proton.Actions;

/// <summary>
/// The user's answer to a proposed action: a press on its card, or a yes or no in their own words that the toolbox let
/// through (<see cref="DecideInWordsAsync"/>). Confirming runs it at most once, and only when it is the user's own
/// pending action in that conversation, not expired, still allowed (the write endpoint's policies are evaluated again
/// now), and still valid. The existing service then applies its own checks and does the write.
/// </summary>
public sealed class ProtonActionService(
    IProtonActionRepository actions,
    ProtonToolbox toolbox,
    ProtonConversationStore conversations,
    IPermissionService permissions,
    IClock clock,
    IOptions<ProtonOptions> options,
    ILoggerFactory loggers)
{
    private readonly ILogger _log = loggers.CreateLogger(ProtonToolbox.LogCategory);

    /// <param name="inWords">Confirmed in the user's own words while a question is answered: the outcome goes back to
    /// the model as that call's result, so it isn't also noted for the next question.</param>
    public async Task<ProtonActionOutcomeResponse> ConfirmAsync(
        ClaimsPrincipal caller, long userId, Guid actionId, DecideProtonActionRequest request, CancellationToken cancellationToken,
        bool inWords = false)
    {
        var action = await PendingOfAsync(userId, actionId, request.ConversationId, cancellationToken);
        var now = clock.UtcNow;
        if (action.ExpiresAt <= now)
        {
            await actions.CloseAsync(actionId, ProtonActionStatus.Expired, now, cancellationToken);
            throw new BusinessRuleException(ErrorCodes.ProtonActionExpired, "This proposal has expired. Ask me again if you still want it.");
        }

        var settings = options.Value.Actions;
        if (ProtonCoverage.FamilyOf(action.Tool) is not { } family || !settings.IsOn(family))
        {
            throw new BusinessRuleException(ErrorCodes.ProtonActionsOff, "This kind of change is switched off for Proton now. You can make it in the app.");
        }

        if (await actions.CountConfirmedSinceAsync(userId, now.AddHours(-1), cancellationToken) >= settings.MaxConfirmedActionsPerHour)
        {
            throw new BusinessRuleException(ErrorCodes.ProtonActionLimit,
                $"You've confirmed {settings.MaxConfirmedActionsPerHour} of my changes in the last hour. Try again a bit later, or make it in the app.");
        }

        // emails to people outside the company: Proton calls the service, so this cap stands in for the endpoint's own limit
        if (ProtonCoverage.SendsOutside(action.Tool)
            && await actions.CountDoneSinceAsync(userId, ProtonCoverage.SendingTools, clock.CompanyDayStartUtc(clock.CompanyToday), cancellationToken)
                >= settings.MaxExternalSendsPerDay)
        {
            throw new BusinessRuleException(ErrorCodes.ProtonActionLimit,
                $"I've sent {settings.MaxExternalSendsPerDay} emails outside the company for you today. Send more from the app.");
        }

        // proposed under other permissions: the card was made for access the user no longer has
        var call = CallOf(action);
        if (call is null || call.Fingerprint != ProtonToolbox.FingerprintOf(await permissions.GetAccessAsync(userId, cancellationToken)))
        {
            await actions.CloseAsync(actionId, ProtonActionStatus.Superseded, now, cancellationToken);
            throw new ConflictException(ErrorCodes.ProtonActionNotPending, "Your access changed since I proposed this. Ask me again.");
        }

        // Asked for a later time: the yes schedules it. It runs then, once, if their access is still what it is now.
        var followUps = options.Value.FollowUps;
        if (action.RunAt is { } runAt && !ProtonScheduleRules.RunsOnConfirm(runAt, now, followUps.ScheduleLimits))
        {
            if (!followUps.Enabled)
            {
                throw new BusinessRuleException(ErrorCodes.ProtonActionsOff, "Scheduling changes is switched off for Proton now. Ask me again to do it now, or make it in the app.");
            }

            if (await actions.CountScheduledAsync(userId, cancellationToken) >= followUps.MaxScheduled)
            {
                throw new BusinessRuleException(ErrorCodes.ProtonActionLimit,
                    $"You already have {followUps.MaxScheduled} changes scheduled, the most there can be. Cancel one first.");
            }

            if (!await actions.TryScheduleAsync(actionId, userId, now, cancellationToken))
            {
                throw NotPending(await actions.FindAsync(actionId, cancellationToken));
            }

            var when = ProtonScheduleRules.When(clock.ToCompanyTime(runAt));
            Note(userId, action, $"The user confirmed \"{Title(action)}\" for {when}: it is scheduled and has not been done yet.", tell: !inWords);
            _log.LogInformation("Proton action {ActionId} ({Tool}), confirmed {How}, is scheduled for {RunAt:o}.",
                actionId, action.Tool, inWords ? "in words" : "on its card", runAt);
            return new ProtonActionOutcomeResponse(actionId, ProtonActionStatus.Scheduled, $"Scheduled for {when}. I'll do it then and tell you how it went.", [], []);
        }

        // From here on it can never run twice: only one request moves it out of pending.
        if (!await actions.TryClaimAsync(actionId, userId, now, cancellationToken))
        {
            throw NotPending(await actions.FindAsync(actionId, cancellationToken));
        }

        var arguments = call.Args.GetRawText();
        var ended = await toolbox.CarryOutAsync(
            action, arguments,
            () => toolbox.OpenAsync(caller, userId, new ProtonOrigin(action.ConversationId, action.Model, action.PromptVersion), CancellationToken.None),
            inWords ? "confirmed in words" : "confirmed on its card");
        Note(userId, action, ended.Outcome switch
        {
            ProtonActionOutcome.Done => $"The user confirmed \"{Title(action)}\" and it was done: {ended.Message}",
            ProtonActionOutcome.PartlyDone => $"The user confirmed \"{Title(action)}\" but only part of it was done: {ended.Message} " +
                "Never propose the done part again.",
            ProtonActionOutcome.Uncertain => $"The user confirmed \"{Title(action)}\" but something went wrong while it was being made: it may or " +
                "may not have been saved. Say so, and before proposing it again, check with a tool whether it is there.",
            _ => $"The user confirmed \"{Title(action)}\" but it failed, and nothing was changed: {ended.Message}",
        }, tell: !inWords);
        if (ended is not { Done: { } done, Session: { } session })
        {
            throw ended.ToThrow();
        }

        // the app opens where the result shows, so the person sees it there (unless they asked to stay where they are)
        var opens = await session.OpensAsync(action.Tool, arguments, done, Preview(action));
        return new ProtonActionOutcomeResponse(actionId, ProtonActionStatus.Succeeded, done.Message, done.Refs, opens is null ? [] : [opens]);
    }

    public async Task<ProtonActionOutcomeResponse> CancelAsync(
        long userId, Guid actionId, DecideProtonActionRequest request, CancellationToken cancellationToken, bool inWords = false)
    {
        var action = await PendingOfAsync(userId, actionId, request.ConversationId, cancellationToken);
        if (!await actions.CloseAsync(actionId, ProtonActionStatus.Cancelled, clock.UtcNow, cancellationToken))
        {
            throw NotPending(await actions.FindAsync(actionId, cancellationToken));
        }

        Note(userId, action, $"The user cancelled \"{Title(action)}\". Nothing was changed.", tell: !inWords);
        return new ProtonActionOutcomeResponse(actionId, ProtonActionStatus.Cancelled, "Cancelled. Nothing was changed.", [], []);
    }

    /// <summary>What a yes or no in the user's own words came to.</summary>
    /// <param name="Failed">It was a yes, and it didn't make the whole change now: the card had closed (expired, access
    /// changed, answered elsewhere), or it was tried and refused, made in part, or can't be told.</param>
    public sealed record WordDecision(ProtonDecidedAction Decided, IReadOnlyList<ProtonRef> Refs, ProtonUiCommand? Opens, bool Failed = false);

    /// <summary>The cards among <paramref name="actions"/> that still wait for an answer at <paramref name="now"/>.</summary>
    public static IReadOnlyList<ProtonPendingAction> Waiting(IEnumerable<ProtonAction> actions, DateTime now)
        => actions
            .Where(a => a.Status == ProtonActionStatus.Pending && a.ExpiresAt > now)
            .Select(a => Preview(a) is { } preview ? new ProtonPendingAction(a.PublicId, a.Tool, a.Risk, preview, a.ExpiresAt) : null)
            .OfType<ProtonPendingAction>()
            .ToList();

    /// <summary>A card that takes more than one click: a strong action, or one whose card asks for a second look.</summary>
    public static bool IsStrong(ProtonPendingAction card)
        => ProtonCoverage.TierOf(card.Tool) == ProtonTier.Strong || card.Preview.Confirm != ProtonConfirm.Standard || card.Preview.Irreversible;

    /// <summary>
    /// A yes or no given in the user's own words, typed or said, once the toolbox has let it through. It answers the
    /// one card that is waiting, or the one named, and then goes through the same confirmation as the card's button,
    /// with every check of it. Claimed, a change runs to the end whatever becomes of the question that carried the yes.
    /// </summary>
    /// <param name="proposedNow">The cards made for this very question: the user's words came before them, so they can't answer them.</param>
    /// <param name="plainYes">The words quoted hold a plain yes ("yes", "go ahead", "confirm"): a strong card takes nothing less.</param>
    public async Task<WordDecision> DecideInWordsAsync(
        ClaimsPrincipal caller, long userId, Guid conversationId, Guid? actionId, bool confirm, IReadOnlySet<Guid> proposedNow, bool plainYes)
    {
        var waiting = Waiting(await actions.InConversationAsync(userId, conversationId, CancellationToken.None), clock.UtcNow)
            .Where(w => !proposedNow.Contains(w.Id))
            .ToList();
        if (waiting.Count == 0)
        {
            throw new BusinessRuleException(ErrorCodes.ProtonActionNotPending,
                "No card was waiting for an answer when the user wrote this: there is nothing to confirm or cancel. A card made for this message needs its own yes.");
        }

        var card = actionId is { } id ? waiting.FirstOrDefault(w => w.Id == id) : waiting.Count == 1 ? waiting[0] : null;
        if (card is null)
        {
            throw new BusinessRuleException(ErrorCodes.ProtonActionNotPending,
                "Say which card: " + string.Join("; ", waiting.Select(w => $"\"{w.Preview.Title}\" (action_id {w.Id})")) +
                ". Ask the user when it isn't clear which one they mean.");
        }

        if (confirm && !plainYes && IsStrong(card))
        {
            throw new BusinessRuleException(ErrorCodes.ProtonPhraseMismatch,
                $"\"{card.Preview.Title}\" needs a plain yes from the user, and their words don't hold one. Ask them to say \"yes\" or \"confirm\" to go ahead.");
        }

        var request = new DecideProtonActionRequest { ConversationId = conversationId };
        try
        {
            var outcome = confirm
                ? await ConfirmAsync(caller, userId, card.Id, request, CancellationToken.None, inWords: true)
                : await CancelAsync(userId, card.Id, request, CancellationToken.None, inWords: true);
            var opens = outcome.UiCommands.FirstOrDefault();
            return new WordDecision(new ProtonDecidedAction(card, outcome.Status, OutcomeOf(outcome.Status), outcome.Message) { Opens = opens }, outcome.Refs, opens);
        }
        catch (Exception exception) when (exception is AppException or ValidationException)
        {
            // refused with the card still waiting (a limit, a switch): the model is told why. Otherwise the card has
            // closed, and the app shows it as it now is.
            var now = clock.UtcNow;
            var after = await actions.FindAsync(card.Id, CancellationToken.None);
            if (after is null || (after.Status == ProtonActionStatus.Pending && after.ExpiresAt > now))
            {
                throw;
            }

            var failure = FailureOf(exception);
            var status = after.Status == ProtonActionStatus.Pending ? ProtonActionStatus.Expired : after.Status;
            var became = ProtonActionOutcomes.Of(after, now);
            if (status == ProtonActionStatus.Executing && failure.Code != ErrorCodes.ProtonActionNotPending)
            {
                // it ended here and only its record couldn't be written: what is known of it is what to tell
                (status, became) = (ProtonActionStatus.Failed, failure.Outcome);
            }

            return new WordDecision(new ProtonDecidedAction(card, status, became, failure.Message), [], null, Failed: true);
        }
    }

    private static ProtonActionOutcome OutcomeOf(ProtonActionStatus status) => status switch
    {
        ProtonActionStatus.Succeeded => ProtonActionOutcome.Done,
        ProtonActionStatus.Scheduled => ProtonActionOutcome.Scheduled,
        _ => ProtonActionOutcome.Closed,
    };

    /// <param name="Outcome">Refused with nothing changed, made in part, or not known.</param>
    public sealed record Failure(string Code, string Message, ProtonActionOutcome Outcome)
    {
        /// <summary>The change may have been written, or sent, before it failed.</summary>
        public bool MaybeSaved => Outcome == ProtonActionOutcome.Uncertain;
    }

    /// <summary>
    /// What a failed change tells the user and the model. A refusal (a business rule, a validation) comes before the
    /// service writes anything, unless it says which part it had already made. An outside service that was sent something
    /// and never answered may have done it, and any other error may come after a save, so neither is ever reported as
    /// "nothing changed".
    /// </summary>
    public static Failure FailureOf(Exception exception) => exception switch
    {
        PartlyDoneException partly => new Failure(
            ErrorCodes.ProtonActionPartial,
            OutcomeUnknownException.Caused(partly) ? $"{partly.Message} It may still have gone through: check before trying that part again." : partly.Message,
            ProtonActionOutcome.PartlyDone),
        _ when OutcomeUnknownException.Caused(exception) => new Failure(
            ErrorCodes.ProtonActionUncertain,
            "The service this goes through stopped answering, so it may or may not have gone through. Check before asking again.",
            ProtonActionOutcome.Uncertain),
        AppException app => new Failure(app.Code, app.Message, ProtonActionOutcomes.OfFailure(app.Code)),
        ValidationException validation => new Failure(
            ErrorCodes.ValidationFailed, string.Join(" ", validation.Errors.Select(e => e.ErrorMessage).Distinct()), ProtonActionOutcome.NotDone),
        _ => new Failure(ErrorCodes.ProtonActionUncertain,
            "Something went wrong while this was being made, and it may have been saved. Check before asking again.", ProtonActionOutcome.Uncertain),
    };

    private const int Listed = 50;

    /// <summary>The caller's own proposals, newest first: restored cards and the panel read their status here.</summary>
    public async Task<IReadOnlyList<ProtonActionSummaryResponse>> MineAsync(long userId, CancellationToken cancellationToken)
        => (await actions.MineAsync(userId, Listed, cancellationToken)).Select(a => Summary(a, null)).ToList();

    /// <summary>Everyone's proposals, for those who manage Proton: what it proposed, to whom, and what was confirmed.</summary>
    public async Task<IReadOnlyList<ProtonActionSummaryResponse>> AllAsync(CancellationToken cancellationToken)
        => (await actions.AllAsync(Listed, cancellationToken)).Select(r => Summary(r.Action, r.Who)).ToList();

    private ProtonActionSummaryResponse Summary(ProtonAction a, string? who)
    {
        // a pending proposal past its time reads as expired, as a confirmation would find it
        var now = clock.UtcNow;
        var status = a.Status == ProtonActionStatus.Pending && a.ExpiresAt <= now ? ProtonActionStatus.Expired : a.Status;
        return new ProtonActionSummaryResponse(a.PublicId, a.Tool, Title(a), status, ProtonActionOutcomes.Of(a, now), a.CreatedAt, a.DecidedAt, a.ResultType, a.ResultId, a.ErrorMessage, who);
    }

    /// <summary>The caller's own action in that conversation, still pending. Anyone else's reads as not found.</summary>
    private async Task<ProtonAction> PendingOfAsync(long userId, Guid actionId, Guid conversationId, CancellationToken cancellationToken)
    {
        var action = await actions.FindAsync(actionId, cancellationToken);
        if (action is null || action.UserId != userId || action.ConversationId != conversationId)
        {
            throw new NotFoundException(ErrorCodes.ProtonActionNotFound, "Proposal not found.");
        }

        return action.Status == ProtonActionStatus.Pending ? action : throw NotPending(action);
    }

    /// <summary>Why a card can't be answered again: what already became of it, never that it could be run a second time.</summary>
    private ConflictException NotPending(ProtonAction? action) => new(ErrorCodes.ProtonActionNotPending, action?.Status switch
    {
        ProtonActionStatus.Scheduled => "This change is already scheduled. You can cancel it before it runs.",
        ProtonActionStatus.Executing or ProtonActionStatus.Succeeded or ProtonActionStatus.Failed => ProtonActionOutcomes.Of(action, clock.UtcNow) switch
        {
            ProtonActionOutcome.Running => "This proposal is already being carried out.",
            ProtonActionOutcome.Done => "This proposal was already carried out.",
            ProtonActionOutcome.PartlyDone => $"Part of this proposal was already carried out. {action.ErrorMessage}",
            ProtonActionOutcome.Uncertain => "This proposal was already tried, and it may or may not have gone through. Check before asking for it again.",
            _ => "This proposal was already tried and failed. Ask me again if you want another go.",
        },
        ProtonActionStatus.Cancelled => "This proposal was cancelled.",
        ProtonActionStatus.Superseded => "A newer proposal replaced this one.",
        _ => "This proposal has expired. Ask me again if you still want it.",
    });

    private void Note(long userId, ProtonAction action, string note, bool tell = true)
    {
        var conversation = conversations.Find(userId, action.ConversationId);
        if (tell)
        {
            conversation?.NoteAction(note);
        }

        conversation?.Decided(action.PublicId);
    }

    internal static ProtonCall? CallOf(ProtonAction action)
    {
        try
        {
            return System.Text.Json.JsonSerializer.Deserialize<ProtonCall>(action.Arguments, ProtonJson.Options) is { Fingerprint: { Length: > 0 } } call ? call : null;
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }

    /// <summary>The card a proposal showed, as stored with it.</summary>
    public static ProtonPreview? Preview(ProtonAction action)
        => System.Text.Json.JsonSerializer.Deserialize<ProtonPreview>(action.Preview, ProtonJson.Options);

    internal static string Title(ProtonAction action) => Preview(action)?.Title ?? action.Tool;

    internal static string Short(string message) => message.Length <= 500 ? message : message[..500];
}
