using ID_Indetails.api.DTO.Response.Insights;

namespace ID_Indetails.api.Services.Insights.Abstraction;

public interface IPipelineService
{
    /// <summary>
    /// The company's pipeline today: leads worth a look (lead_search:view only), open opportunities (opportunity:view only), prices sent and not agreed, agreed work
    /// not yet invoiced and invoices not yet paid, for each business the caller sees. Needs financial:view and company:view.
    /// </summary>
    Task<PipelineResponse> PipelineAsync(CancellationToken cancellationToken = default);
}
