using ID_Indetails.api.Constants;
using ID_Indetails.api.DTO.Response.Proton;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Exceptions.Base;
using ID_Indetails.api.Models;
using ID_Indetails.api.Proton.Actions;
using ID_Indetails.api.Proton.Conversation;
using ID_Indetails.api.Repositories.Proton.Abstraction;
using ID_Indetails.api.Services.Common.Abstraction;

namespace ID_Indetails.api.Proton.FollowUps;

/// <summary>
/// The changes a person confirmed for a later time and that still wait for it: listing them, and cancelling one before
/// it runs. Running them is <see cref="ProtonScheduledChangeRunner"/>.
/// </summary>
public sealed class ProtonScheduledChangeService(IProtonActionRepository actions, ProtonConversationStore conversations, IClock clock)
{
    /// <summary>The person's own scheduled changes, soonest first.</summary>
    public async Task<IReadOnlyList<ProtonScheduledChangeResponse>> MineAsync(long userId, CancellationToken cancellationToken)
        => (await actions.ScheduledOfAsync(userId, cancellationToken))
            .Select(a => a.RunAt is { } runAt && ProtonActionService.Preview(a) is { } preview
                ? new ProtonScheduledChangeResponse(a.PublicId, a.Tool, preview.Title, preview.Changes, runAt, a.DecidedAt ?? a.CreatedAt)
                : null)
            .OfType<ProtonScheduledChangeResponse>()
            .ToList();

    /// <summary>
    /// The person's own changes confirmed for a time on these company days, for their Calendar: those waiting, and what
    /// became of the others. Why one failed is the message they were told.
    /// </summary>
    public async Task<IReadOnlyList<ProtonCalendarChangeResponse>> OnDaysAsync(long userId, DateOnly from, DateOnly to, CancellationToken cancellationToken)
        => (await actions.ScheduledBetweenAsync(userId, clock.FromCompanyTime(from, 0), clock.FromCompanyTime(to.AddDays(1), 0), cancellationToken))
            .Select(a => a.RunAt is { } runAt && ProtonActionService.Preview(a) is { } preview
                ? new ProtonCalendarChangeResponse(
                    a.PublicId, a.Tool, preview.Title, preview.Changes, runAt, a.Status, a.Status == ProtonActionStatus.Failed ? a.ErrorMessage : null)
                : null)
            .OfType<ProtonCalendarChangeResponse>()
            .ToList();

    /// <summary>
    /// Cancels the person's own scheduled change before it runs. Anyone else's reads as not found; one that already ran
    /// or was cancelled is a conflict. Nothing in Hourline changes: it simply won't run.
    /// </summary>
    /// <param name="inWords">Asked of Proton while it answers: the outcome is that call's result, so it isn't also noted for the next question.</param>
    public async Task<ProtonDecidedAction> CancelAsync(long userId, Guid actionId, bool inWords, CancellationToken cancellationToken)
    {
        var action = await actions.FindAsync(actionId, cancellationToken);
        if (action is null || action.UserId != userId || ProtonActionService.Preview(action) is not { } preview
            || action.Status is ProtonActionStatus.Pending or ProtonActionStatus.Superseded or ProtonActionStatus.Expired)
        {
            throw new NotFoundException(ErrorCodes.ProtonActionNotFound, "Scheduled change not found.");
        }

        if (!await actions.TryCancelScheduledAsync(actionId, userId, clock.UtcNow, cancellationToken))
        {
            throw new ConflictException(ErrorCodes.ProtonActionNotScheduled, "That change is no longer waiting: it already ran or was cancelled.");
        }

        if (!inWords)
        {
            conversations.Find(userId, action.ConversationId)?.NoteAction($"The user cancelled the scheduled change \"{preview.Title}\". It won't run, and nothing was changed.");
        }

        return new ProtonDecidedAction(
            new ProtonPendingAction(action.PublicId, action.Tool, action.Risk, preview, action.ExpiresAt), ProtonActionStatus.Cancelled, ProtonActionOutcome.Closed,
            "Cancelled. It won't run, and nothing was changed.");
    }
}
