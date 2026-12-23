using ID_Indetails.api.Enums;
using ID_Indetails.api.Models;

namespace ID_Indetails.api.Repositories.Execution.Abstraction;

/// <summary>The project an order is kept under, as orders show it.</summary>
/// <param name="Icon">With <paramref name="Tint"/> and <paramref name="PhotoFileId"/>, how the project looks: its tile or its photo.</param>
public sealed record SupplierOrderProjectRow(long Id, string Title, string ProjectCode, string BuildingCode, string? Location, ProjectStatus Status, bool RevenueLocked, string? Icon, string? Tint, long? PhotoFileId);

/// <summary>An order with its project and who made it. Its <see cref="SupplierOrder.Content"/> is loaded only when asked for.</summary>
public sealed record SupplierOrderView(SupplierOrder Order, SupplierOrderProjectRow Project, string CreatedByName);

/// <summary>
/// Orders on Execution projects, newest made first. <paramref name="CreatedById"/> narrows them to one person's;
/// <paramref name="Text"/> matches the number, the supplier, or the project's title or code.
/// </summary>
public sealed record SupplierOrderSearch(long? CreatedById, long? ProjectId, string? Text, int Page, int PageSize);

/// <summary>Supplier orders and their yearly numbers. Orders are soft deleted: a deleted one is never read again.</summary>
public interface ISupplierOrderRepository
{
    void Add(SupplierOrder order);

    /// <summary>Tracked, to change or delete it.</summary>
    Task<SupplierOrder?> GetForUpdateAsync(long id, CancellationToken cancellationToken = default);

    /// <summary>The whole order, its content included. Not tracked.</summary>
    Task<SupplierOrderView?> GetAsync(long id, CancellationToken cancellationToken = default);

    /// <summary>A page of orders, without their content.</summary>
    Task<(IReadOnlyList<SupplierOrderView> Items, int Total)> SearchAsync(SupplierOrderSearch search, CancellationToken cancellationToken = default);

    /// <summary>
    /// Of these projects' orders (one person's, when <paramref name="createdById"/> is given), the id of the one changed
    /// most recently on each project that has two or more, among those changed since they were made: with one order,
    /// there is nothing to tell apart.
    /// </summary>
    Task<IReadOnlySet<long>> LastEditedAsync(IReadOnlyCollection<long> projectIds, long? createdById, CancellationToken cancellationToken = default);

    /// <summary>Execution's projects, newest first: the places orders can be kept.</summary>
    Task<IReadOnlyList<SupplierOrderProjectRow>> ProjectsAsync(CancellationToken cancellationToken = default);

    /// <summary>The next number of the year, taken under a row lock: call it inside a transaction.</summary>
    Task<int> NextSequenceAsync(int year, CancellationToken cancellationToken = default);
}
