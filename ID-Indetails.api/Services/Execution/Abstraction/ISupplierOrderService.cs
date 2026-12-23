using ID_Indetails.api.DTO.Request.Execution;
using ID_Indetails.api.DTO.Response.Common;
using ID_Indetails.api.DTO.Response.Execution;
using ID_Indetails.api.Services.Documents.Abstraction;

namespace ID_Indetails.api.Services.Execution.Abstraction;

/// <summary>
/// Orders to suppliers, kept under Execution projects. Each person reaches their own; holders of
/// supplier_order:manage reach everyone's. Nothing here touches a project's money.
/// </summary>
public interface ISupplierOrderService
{
    Task<IReadOnlyList<SupplierOrderProjectResponse>> ProjectsAsync(CancellationToken cancellationToken = default);

    Task<PagedResponse<SupplierOrderSummaryResponse>> ListAsync(SupplierOrderListQuery query, CancellationToken cancellationToken = default);

    Task<SupplierOrderResponse> GetAsync(long id, CancellationToken cancellationToken = default);

    /// <summary>On an open Execution project, with the usual fields and columns and the year's next number.</summary>
    Task<SupplierOrderResponse> CreateAsync(long projectId, CreateSupplierOrderRequest request, CancellationToken cancellationToken = default);

    Task<SupplierOrderResponse> SaveAsync(long id, SaveSupplierOrderRequest request, CancellationToken cancellationToken = default);

    /// <summary>A new order of the caller's, with the same supplier, currency, fields, columns and rows, dated today.</summary>
    Task<SupplierOrderResponse> DuplicateAsync(long id, CancellationToken cancellationToken = default);

    Task DeleteAsync(long id, CancellationToken cancellationToken = default);

    Task<SupplierOrderRateResponse> RateAsync(SupplierOrderRateQuery query, CancellationToken cancellationToken = default);

    Task<PdfFile> PdfAsync(long id, CancellationToken cancellationToken = default);
}
