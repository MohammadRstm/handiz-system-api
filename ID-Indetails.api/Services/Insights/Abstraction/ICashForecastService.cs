using ID_Indetails.api.DTO.Request.Insights;
using ID_Indetails.api.DTO.Response.Insights;

namespace ID_Indetails.api.Services.Insights.Abstraction;

public interface ICashForecastService
{
    /// <summary>The company's cash over this month and the months ahead, in three cases. Needs financial:view and company:view.</summary>
    Task<CashForecastResponse> ForecastAsync(CashForecastQuery query, CancellationToken cancellationToken = default);
}
