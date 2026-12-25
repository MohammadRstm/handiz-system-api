using ID_Indetails.api.Enums;
using ID_Indetails.api.Models;

namespace ID_Indetails.api.Repositories.Proton.Abstraction;

/// <summary>
/// Proton's proposed actions. Every status change is one conditional UPDATE that runs immediately, so two requests can
/// never both move the same action out of pending, and nothing else staged in the request is saved with it.
/// </summary>
public interface IProtonActionRepository
{
    /// <summary>Staged; saved with the unit of work.</summary>
    void Add(ProtonAction action);

    /// <summary>Not tracked.</summary>
    Task<ProtonAction?> FindAsync(Guid publicId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Marks the conversation's other pending proposals of the same tool for the same record superseded: a changed
    /// request replaces the card it changes, and other cards stay.
    /// </summary>
    Task SupersedeAsync(
        Guid conversationId, string tool, string? targetType, long? targetId, Guid exceptPublicId, DateTime at, CancellationToken cancellationToken = default);

    /// <summary>
    /// The conversation's proposals still waiting for a Confirm (pending, not expired), apart from the one a new
    /// proposal for the same tool and target would replace.
    /// </summary>
    Task<int> CountPendingAsync(
        Guid conversationId, string tool, string? targetType, long? targetId, DateTime at, CancellationToken cancellationToken = default);

    /// <summary>The proposals the user confirmed since <paramref name="since"/> (carried out, or tried).</summary>
    Task<int> CountConfirmedSinceAsync(long userId, DateTime since, CancellationToken cancellationToken = default);

    /// <summary>
    /// How many of the user's <paramref name="tool"/> actions were carried out since <paramref name="since"/>: done, running, done in
    /// part, or tried with no way to know (an email that may have gone out counts as sent).
    /// </summary>
    Task<int> CountDoneSinceAsync(long userId, string tool, DateTime since, CancellationToken cancellationToken = default);

    /// <summary>The same, for any of <paramref name="tools"/>.</summary>
    Task<int> CountDoneSinceAsync(long userId, IReadOnlyCollection<string> tools, DateTime since, CancellationToken cancellationToken = default);

    /// <summary>The user's own proposals, newest first: what Proton proposed and what became of each.</summary>
    Task<IReadOnlyList<ProtonAction>> MineAsync(long userId, int take, CancellationToken cancellationToken = default);

    /// <summary>The person's proposals in one of their conversations, oldest first.</summary>
    Task<IReadOnlyList<ProtonAction>> InConversationAsync(long userId, Guid conversationId, CancellationToken cancellationToken = default);

    /// <summary>Everyone's proposals, newest first, with who proposed them: for those who manage Proton.</summary>
    Task<IReadOnlyList<(ProtonAction Action, string Who)>> AllAsync(int take, CancellationToken cancellationToken = default);

    /// <summary>
    /// The changes made through Proton since then (one person's, or everyone's when null), newest first, and those
    /// confirmed for a later time still waiting, with whose they are.
    /// </summary>
    Task<IReadOnlyList<(ProtonAction Action, string Who)>> ChangesAsync(long? userId, DateTime since, int take, CancellationToken cancellationToken = default);

    /// <summary>
    /// Makes the user's proposals wait for each other until the transaction ends, so two requests can't both find that a
    /// change hasn't been made yet. Call inside a transaction.
    /// </summary>
    Task LockProposerAsync(long userId, CancellationToken cancellationToken = default);

    /// <summary>The user's changes with this tool on this record that were claimed since <paramref name="since"/>, whatever came of them, newest first.</summary>
    Task<IReadOnlyList<ProtonAction>> TriedSinceAsync(
        long userId, string tool, string? targetType, long? targetId, DateTime since, CancellationToken cancellationToken = default);

    /// <summary>Pending → executing for its own proposer before it expires. False when another request got there first.</summary>
    Task<bool> TryClaimAsync(Guid publicId, long userId, DateTime at, CancellationToken cancellationToken = default);

    /// <summary>Pending → <paramref name="status"/> (cancelled or expired). False when it was no longer pending.</summary>
    Task<bool> CloseAsync(Guid publicId, ProtonActionStatus status, DateTime at, CancellationToken cancellationToken = default);

    /// <summary>Pending → scheduled for its own proposer before it expires: confirmed, and waiting for its time. False when another request got there first.</summary>
    Task<bool> TryScheduleAsync(Guid publicId, long userId, DateTime at, CancellationToken cancellationToken = default);

    /// <summary>Scheduled → executing once its time has come. False when it was cancelled, or another instance took it.</summary>
    Task<bool> TryClaimScheduledAsync(Guid publicId, DateTime now, CancellationToken cancellationToken = default);

    /// <summary>Scheduled → cancelled, by its own proposer. False when it was no longer waiting.</summary>
    Task<bool> TryCancelScheduledAsync(Guid publicId, long userId, DateTime at, CancellationToken cancellationToken = default);

    /// <summary>The person's changes confirmed for later and still waiting, soonest first. Not tracked.</summary>
    Task<IReadOnlyList<ProtonAction>> ScheduledOfAsync(long userId, CancellationToken cancellationToken = default);

    Task<int> CountScheduledAsync(long userId, CancellationToken cancellationToken = default);

    /// <summary>
    /// The person's changes confirmed for a time from <paramref name="from"/> to before <paramref name="until"/>: those
    /// still waiting, and those that ran, failed or were cancelled while they waited. A card for a later time that was
    /// never confirmed isn't one. Soonest first, not tracked.
    /// </summary>
    Task<IReadOnlyList<ProtonAction>> ScheduledBetweenAsync(long userId, DateTime from, DateTime until, CancellationToken cancellationToken = default);

    /// <summary>The scheduled changes whose time has come, oldest first.</summary>
    Task<IReadOnlyList<Guid>> DueScheduledAsync(DateTime now, int take, CancellationToken cancellationToken = default);

    /// <summary>The scheduled changes claimed before <paramref name="before"/> and still running: the server that ran them is gone.</summary>
    Task<IReadOnlyList<ProtonAction>> StuckScheduledAsync(DateTime before, int take, CancellationToken cancellationToken = default);

    /// <summary>
    /// Executing → succeeded or failed, with what it produced or why it failed. How a change really ended also replaces
    /// "uncertain", which only says that no one knew. False when it had already ended.
    /// </summary>
    Task<bool> FinishAsync(
        Guid publicId, ProtonActionStatus status, string? resultType, long? resultId, string? errorCode, string? errorMessage,
        DateTime at, CancellationToken cancellationToken = default);
}
