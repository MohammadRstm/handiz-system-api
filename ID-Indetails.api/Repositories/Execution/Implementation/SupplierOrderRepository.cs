using ID_Indetails.api.Business.Common;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Data;
using ID_Indetails.api.Models;
using ID_Indetails.api.Repositories.Execution.Abstraction;
using Microsoft.EntityFrameworkCore;

namespace ID_Indetails.api.Repositories.Execution.Implementation;

public sealed class SupplierOrderRepository(IdIndetailsDbContext db) : ISupplierOrderRepository
{
    public void Add(SupplierOrder order) => db.SupplierOrders.Add(order);

    public Task<SupplierOrder?> GetForUpdateAsync(long id, CancellationToken cancellationToken = default)
        => db.SupplierOrders.FirstOrDefaultAsync(o => o.Id == id && o.DeletedAt == null, cancellationToken);

    public async Task<SupplierOrderView?> GetAsync(long id, CancellationToken cancellationToken = default)
        => (await Views(Live().Where(o => o.Id == id), withContent: true, cancellationToken)).FirstOrDefault();

    public async Task<(IReadOnlyList<SupplierOrderView> Items, int Total)> SearchAsync(SupplierOrderSearch search, CancellationToken cancellationToken = default)
    {
        var orders = Live();
        if (search.CreatedById is { } person)
        {
            orders = orders.Where(o => o.CreatedById == person);
        }

        if (search.ProjectId is { } project)
        {
            orders = orders.Where(o => o.ProjectId == project);
        }

        if (!string.IsNullOrWhiteSpace(search.Text))
        {
            var text = search.Text.Trim();
            orders = orders.Where(o => o.Number.Contains(text) || o.SupplierName.Contains(text)
                || o.Project.Title.Contains(text) || o.Project.ProjectCode.Contains(text));
        }

        var total = await orders.CountAsync(cancellationToken);
        var page = orders.OrderByDescending(o => o.CreatedAt).ThenByDescending(o => o.Id)
            .Skip((search.Page - 1) * search.PageSize).Take(search.PageSize);
        return (await Views(page, withContent: false, cancellationToken), total);
    }

    public async Task<IReadOnlySet<long>> LastEditedAsync(IReadOnlyCollection<long> projectIds, long? createdById, CancellationToken cancellationToken = default)
    {
        var orders = await Live()
            .Where(o => projectIds.Contains(o.ProjectId) && (createdById == null || o.CreatedById == createdById))
            .Select(o => new { o.Id, o.ProjectId, o.CreatedAt, o.UpdatedAt })
            .ToListAsync(cancellationToken);
        return orders.GroupBy(o => o.ProjectId)
            .Where(g => g.Count() > 1)
            .Select(g => g.Where(o => o.UpdatedAt > o.CreatedAt).MaxBy(o => o.UpdatedAt)?.Id)
            .OfType<long>()
            .ToHashSet();
    }

    /// <summary>Ordered before the rows are made: a query can't sort by a record's constructor arguments.</summary>
    public async Task<IReadOnlyList<SupplierOrderProjectRow>> ProjectsAsync(CancellationToken cancellationToken = default)
        => await db.Projects.AsNoTracking()
            .Where(p => p.DomainCode == DomainCodes.Execution)
            .OrderByDescending(p => p.Id)
            .Select(p => new SupplierOrderProjectRow(p.Id, p.Title, p.ProjectCode, p.BuildingCode, p.Location, p.Status, p.RevenueLockedAt != null, p.Icon, p.Tint, p.PhotoFileId))
            .ToListAsync(cancellationToken);

    public async Task<int> NextSequenceAsync(int year, CancellationToken cancellationToken = default)
    {
        await db.Database.ExecuteSqlAsync(
            $"INSERT INTO `supplier_order_sequences` (`year`, `last_number`) VALUES ({year}, 1) ON DUPLICATE KEY UPDATE `last_number` = `last_number` + 1",
            cancellationToken);

        return await db.Database
            .SqlQuery<int>($"SELECT `last_number` AS `Value` FROM `supplier_order_sequences` WHERE `year` = {year}")
            .SingleAsync(cancellationToken);
    }

    private IQueryable<SupplierOrder> Live()
        => db.SupplierOrders.AsNoTracking().Where(o => o.DeletedAt == null && o.Project.DomainCode == DomainCodes.Execution);

    /// <summary>The list leaves out each order's content, which only the order itself needs.</summary>
    private static async Task<IReadOnlyList<SupplierOrderView>> Views(IQueryable<SupplierOrder> orders, bool withContent, CancellationToken cancellationToken)
    {
        var rows = await orders
            .Select(o => new
            {
                Order = new SupplierOrder
                {
                    Id = o.Id,
                    ProjectId = o.ProjectId,
                    Number = o.Number,
                    SupplierName = o.SupplierName,
                    Currency = o.Currency,
                    OrderDate = o.OrderDate,
                    Total = o.Total,
                    Content = withContent ? o.Content : "{}",
                    CreatedById = o.CreatedById,
                    CreatedAt = o.CreatedAt,
                    UpdatedAt = o.UpdatedAt,
                },
                Project = new SupplierOrderProjectRow(o.Project.Id, o.Project.Title, o.Project.ProjectCode, o.Project.BuildingCode,
                    o.Project.Location, o.Project.Status, o.Project.RevenueLockedAt != null, o.Project.Icon, o.Project.Tint, o.Project.PhotoFileId),
                o.CreatedBy.FirstName,
                o.CreatedBy.LastName,
                o.CreatedBy.Email,
            })
            .ToListAsync(cancellationToken);
        return rows.Select(r => new SupplierOrderView(r.Order, r.Project, PersonName.Of(r.FirstName, r.LastName, r.Email))).ToList();
    }
}
