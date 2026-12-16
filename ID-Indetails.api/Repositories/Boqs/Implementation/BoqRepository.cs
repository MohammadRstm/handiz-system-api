using ID_Indetails.api.Business.Common;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Data;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Models;
using ID_Indetails.api.Repositories.Boqs.Abstraction;
using Microsoft.EntityFrameworkCore;

namespace ID_Indetails.api.Repositories.Boqs.Implementation;

public sealed class BoqRepository(IdIndetailsDbContext db) : IBoqRepository
{
    public async Task<IReadOnlyList<BoqListRow>> ListAsync(long projectId, CancellationToken cancellationToken = default)
    {
        var boqs = await db.Boqs
            .AsNoTracking()
            .Where(b => b.ProjectId == projectId && b.DeletedAt == null)
            .Include(b => b.Deliveries)
            .OrderByDescending(b => b.CreatedAt)
            .ThenByDescending(b => b.Id)
            .ToListAsync(cancellationToken);

        var counts = await db.BoqLines
            .Where(l => l.Boq.ProjectId == projectId && l.Boq.DeletedAt == null)
            .GroupBy(l => l.BoqId)
            .Select(g => new { BoqId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.BoqId, x => x.Count, cancellationToken);

        return boqs.Select(b => new BoqListRow(b, counts.GetValueOrDefault(b.Id))).ToList();
    }

    public async Task<IReadOnlyList<SentDraftRow>> SentDraftsAsync(IReadOnlyCollection<long> projectIds, CancellationToken cancellationToken = default)
        => await db.Boqs
            .AsNoTracking()
            .Where(b => projectIds.Contains(b.ProjectId) && b.DeletedAt == null && b.Status == BoqStatus.Draft
                && (b.Kind == BoqKind.Client || b.Kind == BoqKind.Vo) && b.Deliveries.Any())
            .Select(b => new SentDraftRow(b.Id, b.ProjectId, b.Kind, b.Number, b.Title, b.TotalUsd, b.PermitsUsd,
                b.Deliveries.Min(d => d.SentAt), b.Deliveries.Max(d => d.SentAt)))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlySet<long>> ClientAgreedAsync(IReadOnlyCollection<long> projectIds, CancellationToken cancellationToken = default)
        => (await db.Boqs
            .Where(b => projectIds.Contains(b.ProjectId) && b.DeletedAt == null && b.Status == BoqStatus.Agreed && b.Kind == BoqKind.Client)
            .Select(b => b.ProjectId)
            .Distinct()
            .ToListAsync(cancellationToken))
            .ToHashSet();

    public async Task<IReadOnlyList<Project>> AuthorSitesAsync(CancellationToken cancellationToken = default)
        => await db.Projects
            .AsNoTracking()
            .Where(p => p.DomainCode == DomainCodes.Execution && p.BillingType == BillingType.Client && p.Status == ProjectStatus.Active)
            .OrderBy(p => p.Title)
            .ToListAsync(cancellationToken);

    public Task<Boq?> GetAsync(long id, CancellationToken cancellationToken = default)
        => db.Boqs
            .AsNoTracking()
            .Include(b => b.Project).ThenInclude(p => p.Client)
            .Include(b => b.Lines)
            .Include(b => b.Deliveries)
            .AsSplitQuery()
            .SingleOrDefaultAsync(b => b.Id == id && b.DeletedAt == null, cancellationToken);

    public Task<Boq?> GetForUpdateAsync(long id, CancellationToken cancellationToken = default)
        => db.Boqs
            .Include(b => b.Lines)
            .Include(b => b.Deliveries)
            .AsSplitQuery()
            .SingleOrDefaultAsync(b => b.Id == id && b.DeletedAt == null, cancellationToken);

    public async Task<AgreedBoqs> AgreedAsync(long projectId, CancellationToken cancellationToken = default)
    {
        var agreed = await db.Boqs
            .AsNoTracking()
            .Where(b => b.ProjectId == projectId && b.DeletedAt == null && b.Status == BoqStatus.Agreed)
            .Select(b => new { b.Kind, b.TotalUsd, b.PermitsUsd })
            .ToListAsync(cancellationToken);
        var client = agreed.Where(b => b.Kind == BoqKind.Client).ToList();
        var vos = agreed.Where(b => b.Kind == BoqKind.Vo).ToList();

        return new AgreedBoqs(client.Count > 0, client.Sum(b => b.TotalUsd), vos.Select(b => b.TotalUsd).ToList(),
            client.Sum(b => b.PermitsUsd), vos.Sum(b => b.PermitsUsd));
    }

    public async Task<int> NextSequenceAsync(string prefix, int year, CancellationToken cancellationToken = default)
    {
        await db.Database.ExecuteSqlAsync(
            $"INSERT INTO `boq_sequences` (`prefix`, `year`, `last_number`) VALUES ({prefix}, {year}, 1) ON DUPLICATE KEY UPDATE `last_number` = `last_number` + 1",
            cancellationToken);

        return await db.Database
            .SqlQuery<int>($"SELECT `last_number` AS `Value` FROM `boq_sequences` WHERE `prefix` = {prefix} AND `year` = {year}")
            .SingleAsync(cancellationToken);
    }

    public async Task<IReadOnlyDictionary<long, string>> NamesAsync(IReadOnlyCollection<long> userIds, CancellationToken cancellationToken = default)
        => (await db.Users.AsNoTracking()
                .Where(u => userIds.Contains(u.Id))
                .Select(u => new { u.Id, u.FirstName, u.LastName, u.Email })
                .ToListAsync(cancellationToken))
            .ToDictionary(u => u.Id, u => PersonName.Of(u.FirstName, u.LastName, u.Email));

    public void Add(Boq boq) => db.Boqs.Add(boq);

    public void AddDelivery(BoqDelivery delivery) => db.BoqDeliveries.Add(delivery);
}
