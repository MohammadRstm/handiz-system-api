using ID_Indetails.api.Data;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Models;
using ID_Indetails.api.Repositories.Proton.Abstraction;
using Microsoft.EntityFrameworkCore;

namespace ID_Indetails.api.Repositories.Proton.Implementation;

public sealed class ProtonCommitmentRepository(IdIndetailsDbContext db) : IProtonCommitmentRepository
{
    public void Add(ProtonCommitment commitment) => db.ProtonCommitments.Add(commitment);

    public Task<ProtonCommitment?> FindAsync(long userId, long id, CancellationToken cancellationToken = default)
        => Linked(db.ProtonCommitments).FirstOrDefaultAsync(c => c.UserId == userId && c.Id == id, cancellationToken);

    public Task<List<ProtonCommitment>> OpenAsync(long userId, CancellationToken cancellationToken = default)
        => Linked(db.ProtonCommitments.AsNoTracking())
            .Where(c => c.UserId == userId && c.Status == ProtonCommitmentStatus.Open)
            .OrderBy(c => c.DueAt == null).ThenBy(c => c.DueAt).ThenBy(c => c.Id)
            .ToListAsync(cancellationToken);

    public Task<int> CountOpenAsync(long userId, CancellationToken cancellationToken = default)
        => db.ProtonCommitments.CountAsync(c => c.UserId == userId && c.Status == ProtonCommitmentStatus.Open, cancellationToken);

    public Task<List<ProtonCommitment>> DueBetweenAsync(long userId, DateTime from, DateTime until, CancellationToken cancellationToken = default)
        => Linked(db.ProtonCommitments.AsNoTracking())
            .Where(c => c.UserId == userId && c.DueAt >= from && c.DueAt < until)
            .OrderBy(c => c.DueAt).ThenBy(c => c.Id)
            .ToListAsync(cancellationToken);

    public Task<List<ProtonCommitment>> DueAsync(DateTime now, DateTime raisedBefore, DateTime dueSince, int take, CancellationToken cancellationToken = default)
        => db.ProtonCommitments
            .Where(c => c.Status == ProtonCommitmentStatus.Open && c.DueAt <= now
                && (c.LastRaisedAt == null || c.LastRaisedAt < c.DueAt
                    || (c.Kind != ProtonCommitmentKind.Reminder && c.LastRaisedAt <= raisedBefore && c.DueAt >= dueSince)))
            .OrderBy(c => c.DueAt).ThenBy(c => c.Id)
            .Take(take)
            .ToListAsync(cancellationToken);

    public Task<int> DeleteClosedBeforeAsync(DateTime before, CancellationToken cancellationToken = default)
        => db.ProtonCommitments.Where(c => c.Status != ProtonCommitmentStatus.Open && c.ClosedAt < before).ExecuteDeleteAsync(cancellationToken);

    private static IQueryable<ProtonCommitment> Linked(IQueryable<ProtonCommitment> commitments)
        => commitments.Include(c => c.Project).Include(c => c.Client).Include(c => c.Person);
}
