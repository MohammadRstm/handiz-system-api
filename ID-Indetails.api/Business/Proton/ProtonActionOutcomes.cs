using ID_Indetails.api.Constants;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Models;

namespace ID_Indetails.api.Business.Proton;

/// <summary>
/// What became of a change, worked out from its record alone, and how the app says so when the model can't. The record
/// is written by whoever carried the change out, so nothing here depends on an answer having been written.
/// </summary>
public static class ProtonActionOutcomes
{
    /// <summary>
    /// A change that has been running for longer lost the server that ran it: how it ended isn't known. The slowest
    /// (a whole campaign with its pictures) takes a minute or two.
    /// </summary>
    public static readonly TimeSpan LongestRun = TimeSpan.FromMinutes(10);

    /// <summary>How far back the same change asked for again is taken for a repeat, and the model is told what was just made.</summary>
    public static readonly TimeSpan Recent = TimeSpan.FromMinutes(30);

    public static ProtonActionOutcome Of(ProtonAction action, DateTime now) => action.Status switch
    {
        ProtonActionStatus.Pending => action.ExpiresAt > now ? ProtonActionOutcome.Waiting : ProtonActionOutcome.Closed,
        ProtonActionStatus.Scheduled => ProtonActionOutcome.Scheduled,
        ProtonActionStatus.Executing => now - StartedAt(action) <= LongestRun ? ProtonActionOutcome.Running : ProtonActionOutcome.Uncertain,
        ProtonActionStatus.Succeeded => ProtonActionOutcome.Done,
        ProtonActionStatus.Failed => OfFailure(action.ErrorCode),
        _ => ProtonActionOutcome.Closed,
    };

    /// <summary>What a failure's code says of the change: refused, made in part, or not known.</summary>
    public static ProtonActionOutcome OfFailure(string? code) => code switch
    {
        ErrorCodes.ProtonActionPartial => ProtonActionOutcome.PartlyDone,
        ErrorCodes.ProtonActionUncertain => ProtonActionOutcome.Uncertain,
        _ => ProtonActionOutcome.NotDone,
    };

    /// <summary>Some or all of it may already be there, so the same change is never made again without a new yes.</summary>
    public static bool MayBeThere(ProtonActionOutcome outcome)
        => outcome is ProtonActionOutcome.Running or ProtonActionOutcome.Done or ProtonActionOutcome.PartlyDone or ProtonActionOutcome.Uncertain;

    /// <summary>When it was claimed: on the yes, or for a scheduled one at its time.</summary>
    public static DateTime StartedAt(ProtonAction action)
    {
        var decided = action.DecidedAt ?? action.CreatedAt;
        return action.RunAt is { } runAt && runAt > decided ? runAt : decided;
    }

    /// <summary>One change in the app's own account of an answer the model never finished.</summary>
    /// <param name="message">What the service that made or refused it said.</param>
    public static string Line(ProtonActionOutcome outcome, string title, string? message) => outcome switch
    {
        ProtonActionOutcome.Done => $"Done: {message ?? title}",
        ProtonActionOutcome.PartlyDone => $"Partly done: \"{title}\". {message}",
        ProtonActionOutcome.NotDone => $"Not done, nothing was changed: \"{title}\". {message}",
        ProtonActionOutcome.Uncertain => $"May or may not have been done: \"{title}\". {message}",
        ProtonActionOutcome.Running => $"Still being carried out: \"{title}\".",
        ProtonActionOutcome.Scheduled => $"Not done yet: \"{title}\". {message}",
        ProtonActionOutcome.Waiting => $"Waiting for your yes: \"{title}\". Nothing changes until you confirm it.",
        _ => $"Closed: \"{title}\". {message}",
    };

    /// <summary>On a card for a change that was just made, or may have been: why it isn't simply done again.</summary>
    /// <param name="at">When the earlier one was made, in company time.</param>
    public static string RepeatNote(ProtonActionOutcome earlier, string at, string? message) => earlier switch
    {
        ProtonActionOutcome.Running => $"The same change is still being carried out, since {at}. Confirm only if you want it made twice.",
        ProtonActionOutcome.PartlyDone => $"Part of the same change was already made at {at}. {message} Confirm only if you want all of it again.",
        ProtonActionOutcome.Uncertain => $"The same change was tried at {at} and may have gone through. Check first, and confirm only if it didn't.",
        _ => $"The same change was already made at {at}. Confirm only if you want it made again.",
    };
}
