using ID_Indetails.api.Data;
using ID_Indetails.api.Models;
using ID_Indetails.api.Repositories.Proton.Abstraction;
using Microsoft.EntityFrameworkCore;

namespace ID_Indetails.api.Repositories.Proton.Implementation;

public sealed class ProtonOfferRepository(IdIndetailsDbContext db) : IProtonOfferRepository
{
    public void Add(ProtonOffer offer) => db.ProtonOffers.Add(offer);

    public Task<List<ProtonOffer>> SinceAsync(long userId, DateTime since, CancellationToken cancellationToken = default)
        => db.ProtonOffers.Where(o => o.UserId == userId && o.CreatedAt >= since)
            .OrderByDescending(o => o.CreatedAt).ThenByDescending(o => o.Id).ToListAsync(cancellationToken);

    public Task<ProtonOffer?> FindAsync(long userId, long id, CancellationToken cancellationToken = default)
        => db.ProtonOffers.FirstOrDefaultAsync(o => o.UserId == userId && o.Id == id, cancellationToken);

    public Task<int> DeleteBeforeAsync(DateTime before, CancellationToken cancellationToken = default)
        => db.ProtonOffers.Where(o => o.CreatedAt < before).ExecuteDeleteAsync(cancellationToken);
}
