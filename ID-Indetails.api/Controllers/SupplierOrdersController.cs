using ID_Indetails.api.Authorization;
using ID_Indetails.api.Constants;
using ID_Indetails.api.DTO.Request.Execution;
using ID_Indetails.api.DTO.Response.Common;
using ID_Indetails.api.DTO.Response.Execution;
using ID_Indetails.api.RateLimiting;
using ID_Indetails.api.Services.Execution.Abstraction;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace ID_Indetails.api.Controllers;

/// <summary>
/// Orders Execution employees draft to send to suppliers, kept under Execution projects and apart from their money.
/// Each person reaches their own orders; supplier_order:manage reaches everyone's.
/// </summary>
[ApiController]
[Route("api")]
[HasAnyPermission(PermissionCodes.SupplierOrderCreate, PermissionCodes.SupplierOrderManage)]
public sealed class SupplierOrdersController(ISupplierOrderService orders) : ControllerBase
{
    /// <summary>Execution's projects, the places orders are kept; only open ones take new orders or changes.</summary>
    [HttpGet("supplier-orders/projects")]
    public Task<IReadOnlyList<SupplierOrderProjectResponse>> Projects(CancellationToken cancellationToken)
        => orders.ProjectsAsync(cancellationToken);

    /// <summary>The caller's orders (everyone's with the manage permission), newest made first.</summary>
    [HttpGet("supplier-orders")]
    public Task<PagedResponse<SupplierOrderSummaryResponse>> List([FromQuery] SupplierOrderListQuery query, CancellationToken cancellationToken)
        => orders.ListAsync(query, cancellationToken);

    /// <summary>The company's LBP rate in force on a day, so the editor shows the other currency as an order is typed.</summary>
    [HttpGet("supplier-orders/rate")]
    public Task<SupplierOrderRateResponse> Rate([FromQuery] SupplierOrderRateQuery query, CancellationToken cancellationToken)
        => orders.RateAsync(query, cancellationToken);

    [HttpGet("supplier-orders/{id:long}")]
    public Task<SupplierOrderResponse> Get(long id, CancellationToken cancellationToken) => orders.GetAsync(id, cancellationToken);

    [HttpPost("projects/{projectId:long}/supplier-orders")]
    [HasPermission(PermissionCodes.SupplierOrderCreate)]
    public async Task<ActionResult<SupplierOrderResponse>> Create(long projectId, CreateSupplierOrderRequest request, CancellationToken cancellationToken)
        => StatusCode(StatusCodes.Status201Created, await orders.CreateAsync(projectId, request, cancellationToken));

    /// <summary>Saves the whole order. With <c>updatedAt</c>, an order someone saved since is refused (409).</summary>
    [HttpPut("supplier-orders/{id:long}")]
    public Task<SupplierOrderResponse> Save(long id, SaveSupplierOrderRequest request, CancellationToken cancellationToken)
        => orders.SaveAsync(id, request, cancellationToken);

    [HttpPost("supplier-orders/{id:long}/duplicate")]
    [HasPermission(PermissionCodes.SupplierOrderCreate)]
    public async Task<ActionResult<SupplierOrderResponse>> Duplicate(long id, CancellationToken cancellationToken)
        => StatusCode(StatusCodes.Status201Created, await orders.DuplicateAsync(id, cancellationToken));

    [HttpDelete("supplier-orders/{id:long}")]
    public async Task<IActionResult> Delete(long id, CancellationToken cancellationToken)
    {
        await orders.DeleteAsync(id, cancellationToken);
        return NoContent();
    }

    /// <summary>The order as a PDF, in Arabic and English, made when asked for and never stored.</summary>
    [HttpGet("supplier-orders/{id:long}/pdf")]
    [EnableRateLimiting(RateLimitPolicies.Export)]
    public async Task<IActionResult> Pdf(long id, CancellationToken cancellationToken)
    {
        var pdf = await orders.PdfAsync(id, cancellationToken);
        return File(pdf.Content, "application/pdf", pdf.FileName);
    }
}
