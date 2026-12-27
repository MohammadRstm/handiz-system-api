using System.Diagnostics;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using FluentValidation;
using ID_Indetails.api.Business.Auth;
using ID_Indetails.api.Business.Proton;
using ID_Indetails.api.Configuration.Options;
using ID_Indetails.api.Constants;
using ID_Indetails.api.DTO.Response.Proton;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Exceptions.Base;
using ID_Indetails.api.Models;
using ID_Indetails.api.Proton.Actions;
using ID_Indetails.api.Proton.Safety;
using ID_Indetails.api.Repositories.Common.Abstraction;
using ID_Indetails.api.Repositories.Proton.Abstraction;
using ID_Indetails.api.Services.Auth.Abstraction;
using ID_Indetails.api.Services.Common.Abstraction;
using ID_Indetails.api.Services.Company.Abstraction;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;

namespace ID_Indetails.api.Proton.Tools;

public enum ProtonToolStatus
{
    Ok,
    Invalid,
    NotFound,
    Forbidden,
    Refused,
    Timeout,
    Failed,
}

/// <summary>One tool call: what the model gets back, and what is logged and kept in the transcript.</summary>
public sealed record ProtonToolResult(
    string Tool,
    JsonElement Input,
    ProtonToolStatus Status,
    string Content,
    IReadOnlyList<ProtonRef> Refs,
    DayRange? Period,
    int ElapsedMs)
{
    /// <summary>Set when an action tool proposed a change: it now waits for the user's confirmation.</summary>
    public ProtonPendingAction? Pending { get; init; }

    /// <summary>Set when this call carried a change out, cancelled it or found its card closed: done at once, or answered in the user's words.</summary>
    public ProtonDecidedAction? Decided { get; init; }

    public ProtonBasis? Basis { get; init; }

    public Ui.ProtonUiCommand? UiCommand { get; init; }

    /// <summary>Set by show_evidence: where the answer's figures show, opened for this user.</summary>
    public Ui.ProtonEvidence? Evidence { get; init; }

    public IReadOnlyList<Ui.ProtonChoice>? Choices { get; init; }

    public IReadOnlyList<Ui.ProtonQuickReplyOption>? QuickReplies { get; init; }

    public IReadOnlyList<string>? Suggestions { get; init; }

    public Ui.ProtonBlock? Block { get; init; }

    /// <summary>A file's pictures or pages, sent to the model with <see cref="Content"/>.</summary>
    public IReadOnlyList<ProtonAttachment>? Attachments { get; init; }

    /// <summary>What this call saved to or removed from the user's memory file.</summary>
    public IReadOnlyList<Memory.ProtonMemoryChange>? Memory { get; init; }

    /// <summary>What this call started or stopped keeping track of for the user.</summary>
    public IReadOnlyList<DTO.Response.Proton.ProtonCommitmentChange>? Commitments { get; init; }
}

/// <summary>What the model is told of a dataset a tool returned: enough to show it, none of its values (they are in data).</summary>
/// <param name="Forms">The forms it fits as it is.</param>
/// <param name="Notes">What the answer should say with it: a period that isn't over, what was left out.</param>
/// <param name="Extremes">Which rows have the most and the least of each figure (<see cref="Ui.ProtonExtremes"/>).</param>
public sealed record ProtonDatasetNote(
    string Id, string Title, string? Period, int Rows, int TotalRows, IReadOnlyList<string> Columns, IReadOnlyList<Ui.ProtonPresentForm> Forms, IReadOnlyList<string>? Notes,
    IReadOnlyList<string>? Extremes);

/// <summary>Which conversation, model and prompt the tools are used for: recorded with every proposed action.</summary>
public sealed record ProtonOrigin(Guid ConversationId, string Model, string PromptVersion);

/// <summary>
/// The shared tool layer every Proton interface uses. It offers a caller only the tools whose endpoints they may call,
/// and runs each call read-only, inside the existing services and their authorization, with a time limit. An action
/// tool's proposal is stored here as a pending action; it runs only through <see cref="ProtonToolSession.ExecuteAsync"/>,
/// which three things reach: the user's Confirm on the card, their yes in their own words (<see cref="DecideAsync"/>),
/// and an everyday change they plainly asked for, done at once (<see cref="MayRunNow"/>).
/// </summary>
public sealed class ProtonToolbox(
    IEnumerable<IProtonTool> tools,
    IAuthorizationService authorization,
    IPermissionService permissions,
    ICompanySettingsService companySettings,
    IProtonActionRepository actions,
    IUnitOfWork unitOfWork,
    IClock clock,
    IServiceProvider services,
    IOptions<ProtonOptions> options,
    ILoggerFactory loggers)
{
    public const string LogCategory = "ID_Indetails.api.Proton";

    private const int MaxContentLength = 40_000;

    /// <summary>How many times writing down how a change ended is tried: a dropped connection must not lose what is known.</summary>
    private const int RecordTries = 3;

    private readonly ILogger _log = loggers.CreateLogger(LogCategory);

    public async Task<ProtonToolSession> OpenAsync(ClaimsPrincipal caller, long userId, ProtonOrigin origin, CancellationToken cancellationToken)
    {
        var settings = await companySettings.GetAsync(cancellationToken);
        var access = await permissions.GetAccessAsync(userId, cancellationToken);
        var context = new ProtonToolContext(
            caller,
            access,
            authorization,
            services,
            clock.CompanyToday,
            settings.WeekStart == 0 ? DayOfWeek.Sunday : DayOfWeek.Monday,
            options.Value.HiddenDomains,
            options.Value.HiddenPermissions);

        var available = new List<IProtonTool>();
        var closed = new List<IProtonTool>();
        foreach (var tool in tools)
        {
            if ((tool.OnlyInDomain is null || access.CanSee(tool.OnlyInDomain)) && await context.CanCallAsync(tool.Endpoint))
            {
                available.Add(tool);
            }
            // what a super admin lacks is an employee's own, which more access wouldn't give them
            else if (!access.IsSuperAdmin && context.Shows(Agent.ProtonToolList.DomainOf(tool)) && context.ShowsEndpoint(tool.Endpoint))
            {
                closed.Add(tool);
            }
        }

        return new ProtonToolSession(this, context, access, origin, available) { Closed = closed };
    }

    internal async Task<ProtonToolResult> RunAsync(ProtonToolSession session, string name, JsonElement input, CancellationToken cancellationToken)
    {
        var watch = Stopwatch.StartNew();
        var tool = session.Tools.FirstOrDefault(t => t.Name == name);
        session.Context.BeginCall();
        ProtonToolResult result;
        if (!await StillTheirsAsync(session, cancellationToken))
        {
            // what the question was told of their access is no longer true, so nothing more is read or changed on it
            result = Fail(name, input, ProtonToolStatus.Forbidden,
                "This user's access was changed while you were answering, so nothing more can be looked up or changed for this question. " +
                "Tell them their access has just changed and to ask again: the next answer starts from their new access.", watch);
        }
        else if (tool is null && tools.All(t => t.Name != name))
        {
            result = Fail(name, input, ProtonToolStatus.Invalid, "There is no tool of this name. Use only the tools you have.", watch);
        }
        else if (tool is null || !await session.Context.CanCallAsync(tool.Endpoint))
        {
            result = Fail(name, input, ProtonToolStatus.Forbidden,
                "This tool isn't available to this user." + (session.Closed.Any(t => t.Name == name)
                    ? " The app has what it is for, but their access doesn't include it: say that, and don't call it missing."
                    : ""), watch);
        }
        else if (tool is IProtonDecisionTool decision)
        {
            result = await DecideAsync(session, decision, input, watch);
        }
        else if (tool is IProtonActionTool && !session.Context.OwnWords && ProtonCoverage.NeedsOwnWords(name))
        {
            // A click or a suggested reply can't start a send, a delete, a money or an access change: text in the data
            // could have steered the option, so the user asks for it in their own words, typed or said aloud.
            result = Fail(name, input, ProtonToolStatus.Refused,
                "This kind of change needs the user to ask for it in their own words. Ask them to say or type what they want.", watch);
        }
        else if (tool is IProtonActionTool && (ProtonCoverage.FamilyOf(name) is not { } family || !options.Value.Actions.IsOn(family)))
        {
            // the tool stays on the list (so the prompt cache holds) and says so
            result = Fail(name, input, ProtonToolStatus.Refused,
                "This kind of change isn't switched on for Proton yet: the user does it in the app. Offer to open the place for them.", watch);
        }
        else if (tool.Heavy && session.HeavyCalls >= (session.MaxHeavyCalls ?? options.Value.MaxHeavyToolCallsPerQuestion))
        {
            result = Fail(name, input, ProtonToolStatus.Refused,
                $"This question has had its {session.MaxHeavyCalls ?? options.Value.MaxHeavyToolCallsPerQuestion} larger analyses. Answer with what you have, and say what you couldn't check.", watch);
        }
        else
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var allowed = TimeSpan.FromSeconds(tool.TimeoutSeconds ?? options.Value.ToolTimeoutSeconds);
            timeout.CancelAfter(session.MaxToolTime is { } left && left < allowed && !tool.Saves && tool is not IProtonActionTool ? left : allowed);
            if (tool.Heavy)
            {
                session.HeavyCalls++;
            }

            try
            {
                // Action tools only propose here: they run inside the same read-only guard as every read.
                var output = await RunGuardedAsync(tool, input, session.Context, timeout.Token);
                // the result's datasets are held for present_data; the model gets their ids and shapes, not their values twice
                var held = output.Datasets?.Select(d => session.Context.HoldDataset(name, d, clock.UtcNow)).ToList();
                var notes = held?.Select(h => new ProtonDatasetNote(
                    h.Id, h.Dataset.Title, h.Dataset.Period, h.Dataset.Rows.Count, h.Dataset.Total,
                    h.Dataset.Columns.Select(c => c.Unit is { } unit ? $"{c.Key} ({unit.ToString().ToLowerInvariant()})" : c.Key).ToList(),
                    Ui.ProtonPresentationRules.FormsFor(h.Dataset),
                    h.Dataset.Notes is { Count: > 0 } said ? said : null,
                    Ui.ProtonExtremes.Of(h.Dataset))).ToList();
                // where in the app this user can see what a lookup found; the rest look nothing up
                var shown = tool is IProtonReadTool read
                    ? session.Context.HoldPlace(
                        Ui.ProtonShownNote.Of(read.ShownOf(input, output, session.Context), await session.Context.ReachAsync(), session.Context))
                    : null;
                result = output.Proposal is { } proposal && tool is IProtonActionTool action
                    ? await ProposeAsync(session, action, input, proposal, output, watch, cancellationToken)
                    : output.FollowUp is { } followUp
                        ? await WriteFollowUpAsync(session, name, input, followUp, output, watch, cancellationToken)
                        : output.Evidence is { } evidence
                        ? await ShowEvidenceAsync(session, name, input, evidence, output, watch)
                        : Ok(name, input, new { status = "ok", basis = output.Basis, datasets = notes, shown, data = output.Data }, output, watch);
                if (result.Status == ProtonToolStatus.Ok)
                {
                    session.Context.Remember(output.Refs);
                }
                else
                {
                    session.Context.Drop(held ?? []);
                    if (shown?.Place is { } place)
                    {
                        session.Context.DropPlace(place);
                    }
                }
            }
            catch (ProtonToolInputException exception)
            {
                result = Fail(name, input, ProtonToolStatus.Invalid, exception.Message, watch);
            }
            catch (ValidationException exception)
            {
                result = Fail(name, input, ProtonToolStatus.Invalid, string.Join(" ", exception.Errors.Select(e => e.ErrorMessage).Distinct()), watch);
            }
            catch (NotFoundException)
            {
                // Missing and not visible read the same, as in the API: nothing about other domains leaks.
                result = Fail(name, input, ProtonToolStatus.NotFound, "Not found, or not visible to this user.", watch);
            }
            catch (ForbiddenException exception)
            {
                result = Fail(name, input, ProtonToolStatus.Forbidden, exception.Message, watch);
            }
            catch (AppException exception)
            {
                result = Fail(name, input, ProtonToolStatus.Refused, exception.Message, watch);
            }
            catch (OperationCanceledException) when (timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
                result = Fail(name, input, ProtonToolStatus.Timeout, "This took too long. Try a narrower question.", watch);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                _log.LogError(exception, "Proton tool {Tool} failed.", name);
                // what a change came to once it began is never an exception here (CarryOutAsync), so this one never began
                result = Fail(name, input, ProtonToolStatus.Failed,
                    tool is IProtonActionTool ? "The change couldn't be prepared right now. Nothing was changed." : "The data couldn't be read right now.", watch);
            }
        }

        if (tool is not IProtonDecisionTool)
        {
            session.Context.CallsSoFar++;
        }

        var level = result.Status is ProtonToolStatus.Forbidden ? LogLevel.Warning : LogLevel.Information;
        _log.Log(level, "Proton tool {Tool} {Status} in {ElapsedMs} ms with {Input}.",
            name, result.Status, result.ElapsedMs, ProtonInputSummary.Of(input));
        return result;
    }

    /// <summary>
    /// The user's yes or no to a card, in their own words instead of its buttons. The model passes the answer on; what
    /// makes it count is decided here, so text in the data can't confirm anything: the turn is one the user gave or
    /// said, nothing was read for this question before a yes, the answer quotes the user's own latest words (with a
    /// plain yes in them for a strong card), and the card was already waiting when they wrote them. The confirmation
    /// then runs as the Confirm button runs it.
    /// </summary>
    private async Task<ProtonToolResult> DecideAsync(ProtonToolSession session, IProtonDecisionTool tool, JsonElement input, Stopwatch watch)
    {
        DecideActionInput? asked;
        try
        {
            asked = input.Deserialize<DecideActionInput>(ProtonJson.Options);
        }
        catch (JsonException exception)
        {
            return Fail(tool.Name, input, ProtonToolStatus.Invalid, exception.Message, watch);
        }

        var context = session.Context;
        if (!context.OwnWords)
        {
            return Fail(tool.Name, input, ProtonToolStatus.Refused,
                "A card is answered with its own buttons, or in the user's own words, typed or said: an option they tapped can't " +
                "confirm or cancel one. Ask them to say yes, or to press Confirm on the card.", watch);
        }

        if (tool.Confirms && context.CallsSoFar > 0)
        {
            return Fail(tool.Name, input, ProtonToolStatus.Refused,
                "A yes is acted on first, before anything else is looked up for the question: nothing was done. If the user's " +
                "latest message agreed to the card, ask them to say yes once more.", watch);
        }

        var said = ProtonText.Loose(asked?.UserSaid);
        if (said.Length == 0 || !ProtonText.Loose(context.TurnWords).Contains(said, StringComparison.Ordinal))
        {
            return Fail(tool.Name, input, ProtonToolStatus.Invalid,
                "user_said must be the user's own words from their latest message, copied exactly. If they didn't answer the " +
                "card there, ask them.", watch);
        }

        try
        {
            // resolved here, not injected: the action service itself needs the toolbox
            var decision = await services.GetRequiredService<ProtonActionService>().DecideInWordsAsync(
                context.Caller, session.Access.UserId, session.Origin.ConversationId, asked!.ActionId, tool.Confirms,
                context.ProposedNow, ProtonText.SaysYes(asked.UserSaid));
            var card = decision.Decided;
            _log.LogInformation("Proton action {ActionId} ({Tool}) was answered in words on a {Turn} turn: {Status}.",
                card.Action.Id, card.Action.Tool, context.Turn, card.Status);
            if (decision.Failed)
            {
                return NotWholly(tool.Name, input, card, watch);
            }

            var scheduled = card.Status == ProtonActionStatus.Scheduled;
            var model = new
            {
                status = scheduled ? "scheduled" : tool.Confirms ? "done" : "cancelled",
                action_id = card.Action.Id,
                title = card.Action.Preview.Title,
                message = card.Message,
                opened = decision.Opens?.Label,
                note = scheduled
                    ? "The user confirmed this in their own words for a later time: it is scheduled, and nothing has been changed yet. Tell them when it will run, and that they can cancel it before then."
                    : tool.Confirms
                        ? "The user confirmed this in their own words and it has been carried out. Tell them exactly what was done." + Opened(decision.Opens)
                        : "The card is closed and nothing was changed.",
            };
            return new ProtonToolResult(tool.Name, input, ProtonToolStatus.Ok, JsonSerializer.Serialize(model, ProtonJson.Options), decision.Refs, null, Elapsed(watch))
            {
                Decided = card, UiCommand = decision.Opens,
            };
        }
        catch (Exception exception) when (exception is AppException or ValidationException)
        {
            return Fail(tool.Name, input, ProtonToolStatus.Refused, ProtonActionService.FailureOf(exception).Message, watch);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _log.LogError(exception, "Proton tool {Tool} failed.", tool.Name);
            return Fail(tool.Name, input, ProtonToolStatus.Failed,
                "What became of the card couldn't be read just now, so say neither that it was done nor that it wasn't: ask the user to look " +
                "at the card. Pressing its button again is safe, since a card never runs twice.", watch);
        }
    }

    /// <summary>
    /// The floor under Proton's own judgment of what is small enough to do with no card (do_now): the user asked in
    /// their own words, the action is an everyday one (never one that sends, deletes, moves money or changes access or
    /// rules), its card asked for no second look and can be undone, and nothing on it came from a spoken turn's
    /// amounts, names or addresses, which are read back first.
    /// </summary>
    private static bool MayRunNow(ProtonToolContext context, IProtonActionTool tool, ProtonPreview preview)
        => context.OwnWords && !context.ReadBack
           && ProtonCoverage.MayRunWithoutCard(tool.Name)
           && preview is { Confirm: ProtonConfirm.Standard, Irreversible: false };

    /// <summary>
    /// The tool inside the read-only guard. A change it staged without saving would be written by the next save in the
    /// request (the proposal row, the usage record), so it is dropped and the call refused, as a database write is.
    /// Nothing of a business this app doesn't show opens, whichever tool asked for it.
    /// </summary>
    private async Task<ProtonToolOutput> RunGuardedAsync(IProtonTool tool, JsonElement input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var stagedBefore = unitOfWork.HasChanges;
        var leaked = false;
        ProtonToolOutput? output = null;
        try
        {
            output = await ProtonReadOnly.RunAsync(() => tool.RunAsync(input, context, cancellationToken));
        }
        finally
        {
            if (!stagedBefore && unitOfWork.HasChanges)
            {
                unitOfWork.DiscardChanges();
                leaked = true;
            }
        }

        if (leaked)
        {
            throw new ProtonWriteRefusedException("Proton tools are read-only: a change staged during a lookup was dropped.");
        }

        return output!.UiCommand?.Domain is { } domain && options.Value.HiddenDomains.Contains(domain)
            ? throw new ProtonToolInputException(ProtonHiddenDomains.Refusal(domain))
            : output!;
    }

    /// <summary>
    /// Stores a proposal as a pending action, up to the cap per conversation. An earlier card for the same tool and
    /// target is superseded, so a changed request always needs a new confirmation; other cards stay. Tells the model
    /// nothing has changed yet. A change that was just made, or may have been (<see cref="RepeatedAsync"/>), always gets
    /// a card that says so, even when it would have been done at once.
    /// </summary>
    private async Task<ProtonToolResult> ProposeAsync(
        ProtonToolSession session, IProtonActionTool tool, JsonElement input, ProtonProposal proposal, ProtonToolOutput output,
        Stopwatch watch, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;
        DateTime? runAt = null;
        if (proposal.RunAt is { } later)
        {
            // It will run with nobody watching, so the floor is the one under running with no card, and it still takes a yes.
            var followUps = options.Value.FollowUps;
            if (!followUps.Enabled || tool.RunsAtOnce || !ProtonCoverage.MayRunWithoutCard(tool.Name)
                || proposal.Preview is not { Confirm: ProtonConfirm.Standard, Irreversible: false })
            {
                throw new BusinessRuleException(ErrorCodes.ProtonActionNotSchedulable,
                    "This change can't be scheduled for later: only everyday changes can wait for a time, never one that sends outside " +
                    "the company, moves money, deletes, changes access or rules, or can't be undone. Offer to remind the user at that " +
                    "time instead (keep_follow_up), so they make it themselves.");
            }

            runAt = clock.FromCompanyTime(later.Day, later.Minutes);
            if (ProtonScheduleRules.Problem(runAt.Value, now, await actions.CountScheduledAsync(session.Access.UserId, cancellationToken), followUps.ScheduleLimits) is { } problem)
            {
                throw new BusinessRuleException(ErrorCodes.ProtonActionNotSchedulable, problem);
            }

            proposal = proposal with { Preview = proposal.Preview with { RunAt = runAt } };
        }

        // Not begun once the question was stopped or its time is over. From here on it isn't left half stored.
        cancellationToken.ThrowIfCancellationRequested();
        var targetType = proposal.Target?.Type.ToString().ToLowerInvariant();
        if (await actions.CountPendingAsync(session.Origin.ConversationId, tool.Name, targetType, proposal.Target?.Id, now, CancellationToken.None) >= options.Value.Actions.MaxPendingActions)
        {
            throw new BusinessRuleException(ErrorCodes.ProtonTooManyPending,
                $"{options.Value.Actions.MaxPendingActions} changes are already waiting for the user's Confirm: ask them to confirm or cancel one first.");
        }

        var settings = options.Value.Actions;
        var atOnce = runAt is null && (tool.RunsAtOnce || (proposal.AskedAtOnce && MayRunNow(session.Context, tool, proposal.Preview)));
        var overCap = false;
        // Looked up and claimed under the person's lock: the same question sent twice at the same moment makes the change once.
        await using var claiming = await unitOfWork.BeginTransactionAsync(CancellationToken.None);
        await actions.LockProposerAsync(session.Access.UserId, CancellationToken.None);
        var repeats = await RepeatedAsync(session, tool, proposal, targetType, now);
        if (repeats is not null)
        {
            atOnce = false;
            proposal = proposal with { Preview = proposal.Preview with { Note = $"{repeats} {proposal.Preview.Note}".TrimEnd() } };
        }

        var pending = new ProtonAction
        {
            PublicId = Guid.NewGuid(),
            UserId = session.Access.UserId,
            Role = session.Access.Role,
            DomainCode = session.Access.Domain,
            ConversationId = session.Origin.ConversationId,
            Tool = tool.Name,
            Risk = tool.Risk,
            Arguments = JsonSerializer.Serialize(new ProtonCall(FingerprintOf(session.Access), JsonSerializer.Deserialize<JsonElement>(proposal.Arguments)), ProtonJson.Options),
            Preview = JsonSerializer.Serialize(proposal.Preview, ProtonJson.Options),
            TargetType = targetType,
            TargetId = proposal.Target?.Id,
            Status = ProtonActionStatus.Pending,
            CreatedAt = now,
            ExpiresAt = now.AddMinutes(options.Value.ActionMinutes),
            RunAt = runAt,
            Model = session.Origin.Model,
            PromptVersion = session.Origin.PromptVersion,
        };
        actions.Add(pending);
        await unitOfWork.SaveChangesAsync(CancellationToken.None);
        await actions.SupersedeAsync(pending.ConversationId, pending.Tool, pending.TargetType, pending.TargetId, pending.PublicId, now, CancellationToken.None);
        if (atOnce)
        {
            overCap = await actions.CountConfirmedSinceAsync(pending.UserId, now.AddHours(-1), CancellationToken.None) >= settings.MaxConfirmedActionsPerHour;
            if (overCap || !await actions.TryClaimAsync(pending.PublicId, pending.UserId, now, CancellationToken.None))
            {
                await actions.CloseAsync(pending.PublicId, ProtonActionStatus.Cancelled, now, CancellationToken.None);
                overCap = true;
            }
        }

        await claiming.CommitAsync(CancellationToken.None);
        if (atOnce)
        {
            return overCap
                ? Fail(tool.Name, input, ProtonToolStatus.Refused,
                    $"{settings.MaxConfirmedActionsPerHour} changes were made through Proton in the last hour. Nothing was done: ask again a bit later, or make it in the app.", watch)
                : await RunAtOnceAsync(session, tool, input, pending, proposal, output, watch);
        }

        session.Context.ActionPending = true;
        session.Context.ProposedNow.Add(pending.PublicId);
        _log.LogInformation("Proton proposed {Tool} as action {ActionId}.", tool.Name, pending.PublicId);

        var note = "Nothing has changed yet. The user now sees a card with exactly this. It is carried out when they press " +
                   "Confirm on it, or when they tell you yes in their own words (then call confirm_action). Tell them what " +
                   "will happen and ask them to confirm; never say it is done.";
        if (repeats is not null)
        {
            note += $" {repeats} Tell the user that first: it is only made again if they say so, now that they know.";
        }
        else if (proposal.AskedAtOnce)
        {
            note += " It wasn't done at once: this change waits for the user's yes.";
        }

        var runsAt = runAt is { } at ? ProtonScheduleRules.When(clock.ToCompanyTime(at)) : null;
        if (runsAt is not null)
        {
            note = $"Nothing has changed yet, and nothing is scheduled yet. The user now sees a card saying this will be done on {runsAt} " +
                   "(company time). When they press Confirm, or tell you yes in their own words (then call confirm_action), it waits " +
                   "until then, runs once as them, and they are told how it went; they can cancel it before. Tell them what will " +
                   "happen and when, and ask them to confirm; never say it is scheduled or done.";
        }

        if (session.Context.Turn == ProtonTurnOrigin.Spoken)
        {
            note += " They are speaking, so read the card back to them (what it does, to what, each amount, name and address) and ask whether to go ahead.";
        }
        else if (session.Context.Turn == ProtonTurnOrigin.VoiceNote)
        {
            note += " They sent a voice note, so ask them to check what was heard on the card: each amount, name and address.";
        }

        if (session.Context.Heard.Count > 0)
        {
            note += $" Heard, and not in the transcript as written: {string.Join("; ", session.Context.Heard)}. Say each of these " +
                    "back exactly (spell an address) and ask whether it is right before they confirm.";
        }

        var model = new
        {
            status = "proposed",
            action_id = pending.PublicId,
            proposal = proposal.Preview,
            expires_at = pending.ExpiresAt,
            runs_at = runsAt,
            note,
        };
        return Ok(tool.Name, input, model, output, watch) with
        {
            Pending = new ProtonPendingAction(pending.PublicId, tool.Name, tool.Risk, proposal.Preview, pending.ExpiresAt, proposal.Target),
        };
    }

    /// <summary>
    /// Writes what a follow-up tool asked for to the user's own list. These aren't cards: they change nothing in
    /// Hourline and tell nobody, and each is shown under the answer. Keeping or moving one starts only from a message
    /// the user typed or said themselves, so text in the data can't plant a reminder; closing one or cancelling a
    /// scheduled change only ever takes something away, so a tapped answer may do it too.
    /// </summary>
    private async Task<ProtonToolResult> WriteFollowUpAsync(
        ProtonToolSession session, string name, JsonElement input, FollowUps.ProtonFollowUpWrite write, ProtonToolOutput output,
        Stopwatch watch, CancellationToken cancellationToken)
    {
        var context = session.Context;
        if (!options.Value.FollowUps.Enabled)
        {
            return Fail(name, input, ProtonToolStatus.Refused, "Following up is switched off for Proton. Say so; nothing was kept.", watch);
        }

        if (context.Turn == ProtonTurnOrigin.Continue || (write is FollowUps.KeepFollowUp or FollowUps.ChangeFollowUp && !context.OwnWords))
        {
            return Fail(name, input, ProtonToolStatus.Refused,
                "This starts from what the user typed or said themselves. Ask them to say what they want kept track of, and when.", watch);
        }

        if (context.FollowUpWrites >= ProtonCommitmentRules.MaxPerQuestion)
        {
            return Fail(name, input, ProtonToolStatus.Refused,
                $"This question has made its {ProtonCommitmentRules.MaxPerQuestion} changes to the user's follow-ups. Tell them what is left and ask them to go on.", watch);
        }

        context.FollowUpWrites++;
        var commitments = services.GetRequiredService<FollowUps.ProtonCommitmentService>();
        var access = session.Access;
        switch (write)
        {
            case FollowUps.KeepFollowUp keep:
            {
                var (kept, refused) = await commitments.KeepAsync(access, keep.Kind, keep.Text, keep.Due, keep.Project, keep.Client, keep.Person, cancellationToken);
                return kept is null
                    ? Fail(name, input, ProtonToolStatus.Refused, refused!, watch)
                    : Tracked(name, input, "kept", ProtonCommitmentChangeKind.Kept, kept,
                        kept.DueAt is null
                            ? "You are now keeping track of this, with no time: it is listed, and you bring it up when it bears on what they ask. Tell them so in a few words."
                            : "You are now keeping track of this. At its time the user gets a notification, and you bring it up when it bears on what they ask, until they say it is done. Tell them in a few words what and when, and nothing about other notes.",
                        commitments, output, watch);
            }

            case FollowUps.ChangeFollowUp change:
            {
                var (changed, refused) = await commitments.ChangeAsync(access, change.Id, change.Text, change.Due, change.NoTime, cancellationToken);
                return changed is null
                    ? Fail(name, input, ProtonToolStatus.Refused, refused!, watch)
                    : Tracked(name, input, "changed", ProtonCommitmentChangeKind.Changed, changed, "It is changed. Tell the user its new time or wording in a few words.", commitments, output, watch);
            }

            case FollowUps.CloseFollowUp close:
            {
                var closed = await commitments.CloseAsync(access, close.Id, close.Outcome, cancellationToken);
                var done = closed.Status == ProtonCommitmentStatus.Done;
                return Tracked(name, input, done ? "done" : "dropped", done ? ProtonCommitmentChangeKind.Done : ProtonCommitmentChangeKind.Dropped, closed,
                    "It is closed and won't be brought up again. Confirm in a few words.", commitments, output, watch);
            }

            case FollowUps.CancelScheduledChange cancel:
            {
                var cancelled = await services.GetRequiredService<FollowUps.ProtonScheduledChangeService>().CancelAsync(access.UserId, cancel.ActionId, inWords: true, cancellationToken);
                return Ok(name, input, new { status = "cancelled", action_id = cancel.ActionId, title = cancelled.Action.Preview.Title, message = cancelled.Message }, output, watch) with
                {
                    Decided = cancelled,
                };
            }

            default:
                throw new InvalidOperationException($"{name}: unknown follow-up write.");
        }
    }

    /// <summary>
    /// Opens the places an answer rests on, each through its open tool with that tool's own checks. The model is told
    /// what the user is given, and that the app decides whether the page opens, so it neither promises nor claims it.
    /// </summary>
    private async Task<ProtonToolResult> ShowEvidenceAsync(
        ProtonToolSession session, string name, JsonElement input, Ui.ProtonEvidenceAsked asked, ProtonToolOutput output, Stopwatch watch)
    {
        var opened = new Dictionary<string, Ui.ProtonEvidencePlace>(StringComparer.Ordinal);
        foreach (var held in asked.Links.Prepend(asked.Main).OfType<Ui.ProtonHeldPlace>().DistinctBy(p => p.Id))
        {
            if (await OpenAsync(session, name, held.Place) is { } opens)
            {
                opened[held.Id] = new Ui.ProtonEvidencePlace(opens, held.Fit, held.Why);
            }
        }

        var evidence = Ui.ProtonEvidenceRules.Of(
            asked.Main is { } main ? opened.GetValueOrDefault(main.Id) : null,
            asked.Links.Select(l => opened.GetValueOrDefault(l.Id)).OfType<Ui.ProtonEvidencePlace>().ToList());
        if (evidence is null)
        {
            return Fail(name, input, ProtonToolStatus.Refused, "None of these pages opens for this user now. Write your answer without them.", watch);
        }

        var model = new
        {
            status = "ok",
            main = evidence.Main?.Opens.Label,
            links = evidence.Links.Select(l => l.Opens.Label).ToList(),
            note = "The user gets these with your answer: the app opens the main page beside the chat, or offers it as a button when they are in the middle "
                + "of something, so don't say it is open. Nothing else is on their screen yet: write your whole answer now.",
        };
        return Ok(name, input, model, output, watch) with { Evidence = evidence };
    }

    private static ProtonToolResult Tracked(
        string name, JsonElement input, string status, ProtonCommitmentChangeKind kind, ProtonCommitmentResponse commitment, string note,
        FollowUps.ProtonCommitmentService commitments, ProtonToolOutput output, Stopwatch watch)
    {
        var model = new
        {
            status,
            id = commitment.Id,
            kind = commitment.Kind,
            text = commitment.Text,
            due = commitment.DueAt is { } due ? commitments.Local(due) : null,
            note,
        };
        return Ok(name, input, model, output, watch) with { Commitments = [new ProtonCommitmentChange(kind, commitment)] };
    }

    /// <summary>
    /// The same change the user already had made lately, or that may have gone through, said for its card; null when there
    /// is none. A lost answer or a double tap is asked again word for word, and only the user knows whether they want it
    /// twice. A change that was refused may simply be asked for again.
    /// </summary>
    private async Task<string?> RepeatedAsync(ProtonToolSession session, IProtonActionTool tool, ProtonProposal proposal, string? targetType, DateTime now)
    {
        // a planning run in the background has no one to show a card to, and its own limits
        if (session.Context.Background)
        {
            return null;
        }

        var asked = JsonSerializer.Deserialize<JsonElement>(proposal.Arguments);
        var tried = await actions.TriedSinceAsync(
            session.Access.UserId, tool.Name, targetType, proposal.Target?.Id, now - ProtonActionOutcomes.Recent, CancellationToken.None);
        // compared by meaning: the database keeps JSON in its own order and spacing
        var same = tried.FirstOrDefault(a => ProtonActionOutcomes.MayBeThere(ProtonActionOutcomes.Of(a, now))
            && ProtonActionService.CallOf(a) is { } call && JsonElement.DeepEquals(call.Args, asked));
        return same is null ? null
            : ProtonActionOutcomes.RepeatNote(
                ProtonActionOutcomes.Of(same, now),
                clock.ToCompanyTime(ProtonActionOutcomes.StartedAt(same)).ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture),
                same.ErrorMessage);
    }

    /// <summary>
    /// Carries out a change that was claimed, and writes down how it ended: the one way every confirmed, at-once and
    /// scheduled change runs. Claimed, it runs to the end on its own time, whatever becomes of the question, the
    /// connection or the model; how it ended is known and recorded before a word is written about it; and it is never
    /// tried again here, since a second try could do it twice.
    /// </summary>
    /// <param name="open">Opens the tools with the user's access as it is now.</param>
    /// <param name="how">How it came to run, for the log.</param>
    internal async Task<ProtonCarriedOut> CarryOutAsync(ProtonAction action, string arguments, Func<Task<ProtonToolSession>> open, string how)
    {
        ProtonCarriedOut ended;
        ProtonActionService.Failure? failure = null;
        try
        {
            var session = await open();
            var done = await ExecuteAsync(session, action.Id, action.Tool, arguments, CancellationToken.None);
            ended = new ProtonCarriedOut(ProtonActionOutcome.Done, done.Message, done, session);
            _log.LogInformation("Proton action {ActionId} ({Tool}), {How}, succeeded on {ResultType} {ResultId}.",
                action.PublicId, action.Tool, how, done.ResultType, done.ResultId);
        }
        catch (Exception exception)
        {
            // whatever the service staged before it failed must not be saved with the next thing this request writes
            unitOfWork.DiscardChanges();
            failure = ProtonActionService.FailureOf(exception);
            ended = new ProtonCarriedOut(failure.Outcome, failure.Message, null, null, exception);
            _log.Log(failure.Outcome == ProtonActionOutcome.Uncertain ? LogLevel.Error : LogLevel.Warning, exception,
                "Proton action {ActionId} ({Tool}), {How}, ended as {Outcome} with {Code}.", action.PublicId, action.Tool, how, ended.Outcome, failure.Code);
        }

        await RecordAsync(action, ended, failure?.Code);
        return ended;
    }

    /// <summary>
    /// Writes down how a change ended. Only the writing is tried again, never the change. If it can't be written, the
    /// answer still tells what happened, and the record goes on saying it is running, then that no one knows: it can't be
    /// run again either way.
    /// </summary>
    private async Task RecordAsync(ProtonAction action, ProtonCarriedOut ended, string? code)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await actions.FinishAsync(action.PublicId, ended.Status, ended.Done?.ResultType, ended.Done?.ResultId, code,
                    ended.Done is null ? ProtonActionService.Short(ended.Message) : null, clock.UtcNow, CancellationToken.None);
                return;
            }
            catch (Exception exception) when (attempt < RecordTries)
            {
                _log.LogWarning(exception, "Proton action {ActionId} ended as {Outcome}, which couldn't be recorded yet.", action.PublicId, ended.Outcome);
                await Task.Delay(TimeSpan.FromMilliseconds(250 * attempt));
            }
            catch (Exception exception)
            {
                _log.LogError(exception, "Proton action {ActionId} ({Tool}) ended as {Outcome}, which couldn't be recorded.", action.PublicId, action.Tool, ended.Outcome);
                return;
            }
        }
    }

    /// <summary>What the model is told of a change that wasn't wholly done, by how it ended. The app shows its card as it now is.</summary>
    private static ProtonToolResult NotWholly(string name, JsonElement input, ProtonDecidedAction card, Stopwatch watch)
    {
        var said = card.Outcome switch
        {
            ProtonActionOutcome.Done => $"It had already been carried out, and wasn't done a second time. {card.Message}",
            ProtonActionOutcome.Running => $"It is already being carried out, and wasn't started a second time. {card.Message}",
            ProtonActionOutcome.PartlyDone => $"Only part of it was done: {card.Message} Tell the user which part was and which wasn't, and never propose the done part again.",
            ProtonActionOutcome.Uncertain => $"It may or may not have been done: {card.Message} Say exactly that, never that it was done or that it failed, " +
                "and check with a tool whether it is there before it is proposed again.",
            ProtonActionOutcome.NotDone => $"It failed, and nothing was changed: {card.Message}",
            _ => $"It wasn't done: {card.Message}",
        };
        return Fail(name, input, card.Outcome == ProtonActionOutcome.Uncertain ? ProtonToolStatus.Failed : ProtonToolStatus.Refused, said, watch) with { Decided = card };
    }

    /// <summary>
    /// Runs an action with no card, the way a confirmation would run it: counted against the same hourly cap and claimed
    /// (<see cref="ProposeAsync"/>) so it can never run twice, outside the read-only guard, and recorded with how it
    /// ended. The app is told, so the person sees what was done, or that it wasn't.
    /// </summary>
    private async Task<ProtonToolResult> RunAtOnceAsync(
        ProtonToolSession session, IProtonActionTool tool, JsonElement input, ProtonAction pending, ProtonProposal proposal, ProtonToolOutput output,
        Stopwatch watch)
    {
        var ended = await CarryOutAsync(pending, proposal.Arguments, () => Task.FromResult(session), "run at once");
        var decided = new ProtonDecidedAction(
            new ProtonPendingAction(pending.PublicId, tool.Name, tool.Risk, proposal.Preview, pending.ExpiresAt, proposal.Target),
            ended.Status, ended.Outcome, ended.Message, AtOnce: true);
        if (ended.Done is not { } done)
        {
            return NotWholly(tool.Name, input, decided, watch);
        }

        var opens = await OpensAsync(session, tool.Name, proposal.Arguments, done, proposal.Preview);
        var model = new
        {
            status = "done",
            action_id = pending.PublicId,
            message = done.Message,
            opened = opens?.Label,
            note = "This was done at once: there is no card, and nothing for the user to confirm. Tell them exactly what was done, " +
                   "what wasn't and why, and who was told." + Opened(opens),
        };
        // told as done whatever became of its result: one too long for the model is still a change that was made
        var result = Ok(tool.Name, input, model, output, watch);
        return result with { Decided = decided with { Opens = opens }, UiCommand = opens ?? result.UiCommand };
    }

    /// <summary>
    /// Where the app opens once a change is done (16 December 2026): the place its tool says the result shows, opened
    /// through open_record, open_page or open_surface with their own checks, so only a place this user could open by
    /// asking. Nothing when they asked to stay where they are, when the result has no place, or when the place won't
    /// open for them. The change stands either way: nothing here can fail it.
    /// </summary>
    internal async Task<Ui.ProtonUiCommand?> OpensAsync(
        ProtonToolSession session, string name, string arguments, ProtonActionDone done, ProtonPreview? preview)
    {
        if (preview?.StaysPut == true)
        {
            return null;
        }

        ProtonResultPlace? place;
        try
        {
            place = session.Tools.OfType<IProtonActionTool>().FirstOrDefault(t => t.Name == name)?.PlaceOf(arguments, done);
        }
        catch (Exception exception)
        {
            _log.LogWarning(exception, "Proton action {Tool} succeeded; where its result shows couldn't be worked out.", name);
            return null;
        }

        if (place is null)
        {
            return null;
        }

        foreach (var each in place is ProtonResultPlace.FirstOf first ? first.Places : [place])
        {
            if (await OpenAsync(session, name, each) is { } command)
            {
                return command;
            }
        }

        return null;
    }

    /// <summary>Tells the model what the app opened once a change was done, so it says so and opens nothing more.</summary>
    private static string Opened(Ui.ProtonUiCommand? opens) => opens is null
        ? ""
        : $" The app has opened {opens.Label} to show it: mention that in a few words, and don't open anything else for it.";

    /// <summary>
    /// Opens one place as its open tool would for this user, or nothing when it won't open for them. A part they aren't
    /// shown, or a row that is gone, still opens its page, at the top.
    /// </summary>
    private async Task<Ui.ProtonUiCommand?> OpenAsync(ProtonToolSession session, string name, ProtonResultPlace place)
        => await OpenAsItIsAsync(session, name, place) ?? (place.WithoutSpot is { } plain ? await OpenAsItIsAsync(session, name, plain) : null);

    private async Task<Ui.ProtonUiCommand?> OpenAsItIsAsync(ProtonToolSession session, string name, ProtonResultPlace place)
    {
        if (place.Opener is not { } opener || session.Tools.FirstOrDefault(t => t.Name == opener.Tool) is not { } open)
        {
            return null;
        }

        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(options.Value.ToolTimeoutSeconds));
            var input = JsonSerializer.SerializeToElement(opener.Input, opener.Input.GetType(), ProtonJson.Options);
            var output = await RunGuardedAsync(open, input, session.Context, timeout.Token);
            return output.UiCommand is { Navigates: true } command ? command : null;
        }
        catch (Exception exception)
        {
            // a place this user can't open (a tab, a page, a record they don't see) is no failure: nothing opens
            var refused = exception is AppException or ProtonToolInputException or ValidationException;
            _log.Log(refused ? LogLevel.Information : LogLevel.Warning, refused ? null : exception,
                "Proton tool {Tool} went through; a place it shows on ({Opener}) didn't open: {Reason}.", name, opener.Tool, exception.GetType().Name);
            return null;
        }
    }

    /// <summary>
    /// Runs a confirmed action: only if the user still passes the write endpoint's policies now, and outside the
    /// read-only guard. The tool re-validates its stored request and calls the existing service.
    /// </summary>
    private async Task<ProtonActionDone> ExecuteAsync(
        ProtonToolSession session, long actionId, string name, string arguments, CancellationToken cancellationToken)
    {
        var tool = session.Tools.OfType<IProtonActionTool>().FirstOrDefault(t => t.Name == name);
        if (tool is null || !await session.Context.CanCallAsync(tool.Endpoint))
        {
            throw new ForbiddenException(ErrorCodes.Forbidden, "You're no longer allowed to do this.");
        }

        session.Context.ConfirmedActionId = actionId;
        return await tool.ExecuteAsync(arguments, session.Context, cancellationToken);
    }

    /// <summary>
    /// Whether the person's access is still the one the question opened with. A permission given or taken away while
    /// Proton answers counts from the next tool call, not from the next question.
    /// </summary>
    private async Task<bool> StillTheirsAsync(ProtonToolSession session, CancellationToken cancellationToken)
        => FingerprintOf(await permissions.GetAccessAsync(session.Access.UserId, cancellationToken)) == session.Fingerprint;

    /// <summary>What answers and proposals depend on: if any of it changes, a conversation ends and its cards can't be confirmed.</summary>
    public static string FingerprintOf(UserAccess access)
        => string.Join('|', access.Role, access.Domain, string.Join(',', access.VisibleDomains), string.Join(',', access.Permissions.Order(StringComparer.Ordinal)));

    private static ProtonToolResult Ok(string tool, JsonElement input, object content, ProtonToolOutput output, Stopwatch watch)
    {
        var json = JsonSerializer.Serialize(content, ProtonJson.Options);
        return json.Length > MaxContentLength
            ? Fail(tool, input, ProtonToolStatus.Invalid, "The result is too large. Ask for fewer rows or a shorter period.", watch)
            : new ProtonToolResult(tool, input, ProtonToolStatus.Ok, json, output.Refs, output.Period, Elapsed(watch))
            {
                Basis = output.Basis, UiCommand = output.UiCommand, Choices = output.Choices, QuickReplies = output.QuickReplies, Suggestions = output.Suggestions,
                Block = output.Block, Attachments = output.Attachments, Memory = output.Memory,
            };
    }

    private static ProtonToolResult Fail(string tool, JsonElement input, ProtonToolStatus status, string message, Stopwatch watch)
        => new(tool, input, status,
            JsonSerializer.Serialize(new { status, message }, ProtonJson.Options),
            [], null, Elapsed(watch));

    private static int Elapsed(Stopwatch watch) => (int)watch.ElapsedMilliseconds;
}

/// <summary>The tools one caller may use, for one question or one confirmation.</summary>
public sealed class ProtonToolSession(
    ProtonToolbox toolbox, ProtonToolContext context, UserAccess access, ProtonOrigin origin, IReadOnlyList<IProtonTool> tools)
{
    public IReadOnlyList<IProtonTool> Tools => tools;

    /// <summary>The app's tools their access leaves out, but not those of a business this app doesn't show: never run, only told apart from what doesn't exist.</summary>
    public IReadOnlyList<IProtonTool> Closed { get; init; } = [];

    /// <summary>The access the question opened with (<see cref="ProtonToolbox.FingerprintOf"/>).</summary>
    internal string Fingerprint { get; } = ProtonToolbox.FingerprintOf(access);

    internal ProtonToolContext Context => context;

    internal UserAccess Access => access;

    /// <summary>What a card this question prepares is recorded as coming from; its model changes when the question's does.</summary>
    internal ProtonOrigin Origin { get; set; } = origin;

    /// <summary>Heavy tool calls so far: a session serves one question.</summary>
    internal int HeavyCalls { get; set; }

    /// <summary>The larger analyses the question may have at its present stage; null for the usual limit.</summary>
    internal int? MaxHeavyCalls { get; set; }

    /// <summary>What is left of the question's time for lookups: a lookup gets no longer, a tool that prepares or saves a change keeps its own limit.</summary>
    internal TimeSpan? MaxToolTime { get; set; }

    /// <summary>Running it can change something: a tool that proposes a change (it may be done at once), or a yes to a card.</summary>
    internal bool Changes(string name) => tools.Any(t => t.Name == name && t is IProtonActionTool or IProtonDecisionTool { Confirms: true });

    internal bool IsHeavy(string name) => tools.Any(t => t.Name == name && t.Heavy);

    internal bool Analyzes(string name) => tools.Any(t => t.Name == name && t.Analyzes);

    internal bool Computes(string name) => tools.Any(t => t.Name == name && t.Computes);

    public Task<ProtonToolResult> RunAsync(string name, JsonElement input, CancellationToken cancellationToken)
        => toolbox.RunAsync(this, name, input, cancellationToken);

    /// <summary>Where the app opens once a confirmed change is done: its result's place, if this user may open it.</summary>
    internal Task<Ui.ProtonUiCommand?> OpensAsync(string name, string arguments, ProtonActionDone done, ProtonPreview? preview)
        => toolbox.OpensAsync(this, name, arguments, done, preview);
}

/// <summary>
/// Tool inputs for logs and the usage record: ids, numbers, dates and enum values as they are; other text only as its
/// length, so a question's names, notes and messages are never kept through its tool calls.
/// </summary>
public static class ProtonInputSummary
{
    public static string Of(JsonElement input) => Summarize(input).ToJsonString();

    public static JsonObject Summarize(JsonElement input)
    {
        var summary = new JsonObject();
        if (input.ValueKind != JsonValueKind.Object)
        {
            return summary;
        }

        foreach (var property in input.EnumerateObject())
        {
            summary[property.Name] = property.Value.ValueKind switch
            {
                JsonValueKind.String when IsCode(property.Value.GetString()!) => property.Value.GetString(),
                JsonValueKind.String => $"text({property.Value.GetString()!.Length})",
                JsonValueKind.Array => $"list({property.Value.GetArrayLength()})",
                JsonValueKind.Object => "object",
                _ => JsonNode.Parse(property.Value.GetRawText()),
            };
        }

        return summary;
    }

    private static bool IsCode(string value)
        => value.Length <= 32 && value.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '_' or '-');
}
