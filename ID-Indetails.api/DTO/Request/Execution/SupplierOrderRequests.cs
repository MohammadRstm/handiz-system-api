using ID_Indetails.api.Models;

namespace ID_Indetails.api.DTO.Request.Execution;

/// <summary>A new order starts with the company's usual fields and columns, and no rows.</summary>
/// <param name="Currency">USD (the default) or LBP.</param>
/// <param name="OrderDate">Today in company time by default.</param>
public sealed record CreateSupplierOrderRequest(string? SupplierName = null, string? Currency = null, DateOnly? OrderDate = null);

/// <summary>Saves the whole order.</summary>
/// <param name="UpdatedAt">The order's <c>updatedAt</c> as the editor loaded it: if someone saved since, nothing is saved.</param>
public sealed record SaveSupplierOrderRequest(
    string? SupplierName, string Currency, DateOnly OrderDate, SupplierOrderContent Content, DateTime? UpdatedAt = null);

public sealed record SupplierOrderListQuery
{
    public long? ProjectId { get; init; }

    /// <summary>The order's number, the supplier, or the project's title or code.</summary>
    public string? Search { get; init; }

    public int Page { get; init; } = 1;

    public int PageSize { get; init; } = 25;
}

public sealed record SupplierOrderRateQuery
{
    /// <summary>Today in company time by default.</summary>
    public DateOnly? Date { get; init; }
}
