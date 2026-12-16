using ID_Indetails.api.Models;

namespace ID_Indetails.api.Repositories.Proton.Abstraction;

/// <summary>What people asked Proton to keep track of. Each row is its owner's alone: every read is by user id.</summary>
public interface IProtonCommitmentRepository
{
    /// <summary>Staged; saved with the unit of work.</summary>
    void Add(ProtonCommitment commitment);

    /// <summary>The person's own commitment with what it is linked to, tracked; null for anyone else's.</summary>
    Task<ProtonCommitment?> FindAsync(long userId, long id, CancellationToken cancellationToken = default);

    /// <summary>The person's open commitments with what they are linked to, soonest first and those with no time last. Not tracked.</summary>
    Task<List<ProtonCommitment>> OpenAsync(long userId, CancellationToken cancellationToken = default);

    Task<int> CountOpenAsync(long userId, CancellationToken cancellationToken = default);

    /// <summary>
    /// The person's commitments due from <paramref name="from"/> to before <paramref name="until"/>, open or closed, with
    /// what they are linked to, soonest first. Not tracked.
    /// </summary>
    Task<List<ProtonCommitment>> DueBetweenAsync(long userId, DateTime from, DateTime until, CancellationToken cancellationToken = default);

    /// <summary>
    /// Open commitments past their time whose owner hasn't been told since it passed, or was last told before
    /// <paramref name="raisedBefore"/> about one due since <paramref name="dueSince"/>. Oldest due first, tracked.
    /// </summary>
    Task<List<ProtonCommitment>> DueAsync(DateTime now, DateTime raisedBefore, DateTime dueSince, int take, CancellationToken cancellationToken = default);

    /// <summary>Deletes the commitments closed before <paramref name="before"/>; how many went.</summary>
    Task<int> DeleteClosedBeforeAsync(DateTime before, CancellationToken cancellationToken = default);
}
