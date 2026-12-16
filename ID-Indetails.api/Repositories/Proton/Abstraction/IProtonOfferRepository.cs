using ID_Indetails.api.Models;

namespace ID_Indetails.api.Repositories.Proton.Abstraction;

public interface IProtonOfferRepository
{
    void Add(ProtonOffer offer);

    /// <summary>The person's offers made since <paramref name="since"/>, newest first, tracked so one can be answered.</summary>
    Task<List<ProtonOffer>> SinceAsync(long userId, DateTime since, CancellationToken cancellationToken = default);

    /// <summary>One of the person's own offers, or null.</summary>
    Task<ProtonOffer?> FindAsync(long userId, long id, CancellationToken cancellationToken = default);

    /// <summary>Deletes every offer made before <paramref name="before"/>; how many went.</summary>
    Task<int> DeleteBeforeAsync(DateTime before, CancellationToken cancellationToken = default);
}
