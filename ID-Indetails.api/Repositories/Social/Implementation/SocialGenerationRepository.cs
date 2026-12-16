using ID_Indetails.api.Data;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Models;
using ID_Indetails.api.Repositories.Social.Abstraction;
using Microsoft.EntityFrameworkCore;

namespace ID_Indetails.api.Repositories.Social.Implementation;

public sealed class SocialGenerationRepository(IdIndetailsDbContext db) : ISocialGenerationRepository
{
    public void Add(SocialGeneration generation) => db.SocialGenerations.Add(generation);

    public Task<SocialGeneration?> GetAsync(long id, CancellationToken cancellationToken = default)
        => db.SocialGenerations.SingleOrDefaultAsync(g => g.Id == id, cancellationToken);

    public Task<SocialGenerationRow?> GetRowAsync(long id, CancellationToken cancellationToken = default)
        => Rows(db.SocialGenerations.AsNoTracking().Where(g => g.Id == id)).SingleOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<SocialGenerationRow>> ListAsync(int take, CancellationToken cancellationToken = default)
        => await Rows(db.SocialGenerations.AsNoTracking().OrderByDescending(g => g.Id).Take(take)).ToListAsync(cancellationToken);

    public async Task<decimal> UsedSinceAsync(DateTime since, CancellationToken cancellationToken = default)
        => await db.SocialGenerations
            .Where(g => g.CreatedAt >= since)
            .SumAsync(g => g.Status == SocialGenerationStatus.Queued || g.Status == SocialGenerationStatus.Running ? g.EstimateUsd : g.CostUsd, cancellationToken);

    public async Task<decimal> UsedByPlanRunAsync(long runId, CancellationToken cancellationToken = default)
        => await db.SocialGenerations
            .Where(g => g.PlanRunId == runId)
            .SumAsync(g => g.Status == SocialGenerationStatus.Queued || g.Status == SocialGenerationStatus.Running ? g.EstimateUsd : g.CostUsd, cancellationToken);

    public async Task<IReadOnlyList<SocialGeneration>> OfPlanRunAsync(long runId, DateTime since, CancellationToken cancellationToken = default)
        => await db.SocialGenerations.AsNoTracking()
            .Where(g => g.PlanRunId == runId && g.CreatedAt >= since)
            .OrderBy(g => g.Id)
            .ToListAsync(cancellationToken);

    public Task<SocialGeneration?> NextQueuedAsync(CancellationToken cancellationToken = default)
        => db.SocialGenerations.Where(g => g.Status == SocialGenerationStatus.Queued).OrderBy(g => g.Id).FirstOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<SocialGeneration>> RunningAsync(CancellationToken cancellationToken = default)
        => await db.SocialGenerations.Where(g => g.Status == SocialGenerationStatus.Running).OrderBy(g => g.Id).ToListAsync(cancellationToken);

    public Task<bool> AnyOpenAsync(CancellationToken cancellationToken = default)
        => db.SocialGenerations.AnyAsync(g => g.Status == SocialGenerationStatus.Queued || g.Status == SocialGenerationStatus.Running, cancellationToken);

    public async Task<IReadOnlyDictionary<long, SocialGenerationOrigin>> OriginsAsync(
        IReadOnlyCollection<long> generationIds, CancellationToken cancellationToken = default)
    {
        if (generationIds.Count == 0)
        {
            return new Dictionary<long, SocialGenerationOrigin>();
        }

        return await (
                from g in db.SocialGenerations.AsNoTracking()
                join a in db.SocialAssets on g.SourceAssetId equals a.Id
                where generationIds.Contains(g.Id)
                select new SocialGenerationOrigin(g.Id, g.Kind, g.Preset, g.SourceAssetId, a.Name, a.DeletedAt == null ? a.ThumbKey : null, g.ByProton))
            .ToDictionaryAsync(o => o.GenerationId, cancellationToken);
    }

    public async Task<IReadOnlyList<SocialGenerationSpendRow>> SpendSinceAsync(DateTime since, CancellationToken cancellationToken = default)
        => await (
                from g in db.SocialGenerations.AsNoTracking()
                join user in db.Users.AsNoTracking() on g.RequestedById equals user.Id
                where g.CreatedAt >= since
                orderby g.Id
                select new SocialGenerationSpendRow(
                    g.Id, g.Kind, g.Status, g.RequestedById, (user.FirstName + " " + user.LastName).Trim(), g.ByProton, g.PlanRunId,
                    g.CreatedAt, g.EstimateUsd, g.CostUsd))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<SocialGenerationRow>> OpenAsync(CancellationToken cancellationToken = default)
        => await Rows(db.SocialGenerations.AsNoTracking()
                .Where(g => g.Status == SocialGenerationStatus.Queued || g.Status == SocialGenerationStatus.Running)
                .OrderBy(g => g.Id))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<SocialGenerationCharge>> ChargedAsync(DateTime from, DateTime to, CancellationToken cancellationToken = default)
        => await db.SocialGenerations.AsNoTracking()
            .Where(g => g.CreatedAt >= from && g.CreatedAt < to && g.CostUsd > 0)
            .Select(g => new SocialGenerationCharge(g.CreatedAt, g.CostUsd))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<SocialPlanRunSummary>> PlanRunsAsync(IReadOnlyCollection<long> ids, CancellationToken cancellationToken = default)
    {
        if (ids.Count == 0)
        {
            return [];
        }

        return await (
                from r in db.SocialPlanRuns.AsNoTracking()
                join user in db.Users.AsNoTracking() on r.StartedById equals user.Id
                where ids.Contains(r.Id)
                select new SocialPlanRunSummary(
                    r.Id, r.Status, r.StartedById, (user.FirstName + " " + user.LastName).Trim(), r.DateFrom, r.DateTo, r.MediaLimitUsd, r.CreatedAt))
            .ToListAsync(cancellationToken);
    }

    public void AddCap(SocialGenerationCap cap) => db.SocialGenerationCaps.Add(cap);

    public async Task<decimal?> CapOfAsync(DateOnly month, CancellationToken cancellationToken = default)
        => await db.SocialGenerationCaps.AsNoTracking()
            .Where(c => c.Month <= month)
            .OrderByDescending(c => c.Month).ThenByDescending(c => c.Id)
            .Select(c => (decimal?)c.AmountUsd)
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<SocialGenerationCapRow>> CapsAsync(CancellationToken cancellationToken = default)
        => await (
                from c in db.SocialGenerationCaps.AsNoTracking()
                join user in db.Users.AsNoTracking() on c.SetById equals user.Id
                orderby c.Month descending, c.Id descending
                select new SocialGenerationCapRow(c.Id, c.Month, c.AmountUsd, c.Note, (user.FirstName + " " + user.LastName).Trim(), c.SetAt))
            .ToListAsync(cancellationToken);

    private IQueryable<SocialGenerationRow> Rows(IQueryable<SocialGeneration> generations)
        => from g in generations
           join source in db.SocialAssets on g.SourceAssetId equals source.Id
           join second in db.SocialAssets on g.SecondAssetId equals (long?)second.Id into seconds
           from second in seconds.DefaultIfEmpty()
           join user in db.Users.AsNoTracking() on g.RequestedById equals user.Id
           select new SocialGenerationRow(g, source.Name, second == null ? null : second.Name, (user.FirstName + " " + user.LastName).Trim());
}
