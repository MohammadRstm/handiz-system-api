using ID_Indetails.api.Enums;

namespace ID_Indetails.api.Proton.Actions;

/// <summary>A proposed change waiting for the user: what the confirmation card shows.</summary>
/// <param name="Target">The record it changes, when it changes one: a later card for the same tool and record replaces this one.</param>
public sealed record ProtonPendingAction(Guid Id, string Tool, ProtonActionRisk Risk, ProtonPreview Preview, DateTime ExpiresAt, Tools.ProtonRef? Target = null);

/// <summary>
/// A change that was carried out, cancelled or refused while an answer was being written: the user confirmed or
/// cancelled its card in their own words, or it was an everyday change done at once. The card in its final state.
/// </summary>
/// <param name="Outcome">What became of it, in the words the app and the user share: a failed one may be refused, made in part, or uncertain.</param>
/// <param name="Message">What was done, or why it wasn't, as the service said.</param>
/// <param name="AtOnce">It ran with no card shown before: the app shows it now, already done.</param>
public sealed record ProtonDecidedAction(ProtonPendingAction Action, ProtonActionStatus Status, ProtonActionOutcome Outcome, string Message, bool AtOnce = false)
{
    /// <summary>Where the app opened once it was done: the place its result shows. Null when nothing opened.</summary>
    public Ui.ProtonUiCommand? Opens { get; init; }
}
