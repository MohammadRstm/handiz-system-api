using ID_Indetails.api.Authorization;
using ID_Indetails.api.Constants;
using ID_Indetails.api.DTO.Request.Insights;
using ID_Indetails.api.DTO.Response.Insights;
using ID_Indetails.api.Services.Insights.Abstraction;
using Microsoft.AspNetCore.Mvc;

namespace ID_Indetails.api.Controllers;

/// <summary>
/// Financial Intelligence: derived judgements and simulations, kept apart from the Financials page's established
/// figures (<see cref="FinanceController"/>) and built only on the shared calculator. A project, or a domain, the caller
/// can't see is 404.
/// </summary>
[ApiController]
[Route("api/finance/insights")]
[HasPermission(PermissionCodes.FinancialView)]
public sealed class FinanceInsightsController(
    IFinanceInsightService insights,
    IDomainInsightService domains,
    ICashForecastService forecast,
    IPipelineService pipeline) : ControllerBase
{
    /// <summary>The company's cash this month and the months ahead, in three cases: company-wide, so company:view too.</summary>
    [HttpGet("company/forecast")]
    [HasPermission(PermissionCodes.CompanyView)]
    public Task<CashForecastResponse> Forecast([FromQuery] CashForecastQuery query, CancellationToken cancellationToken)
        => forecast.ForecastAsync(query, cancellationToken);

    /// <summary>
    /// The company's pipeline: leads worth a look (lead_search:view only), prices sent and not agreed, agreed work not yet
    /// invoiced and invoices not yet paid, for each business the caller sees. Company-wide, so company:view too.
    /// </summary>
    [HttpGet("company/pipeline")]
    [HasPermission(PermissionCodes.CompanyView)]
    public Task<PipelineResponse> Pipeline(CancellationToken cancellationToken)
        => pipeline.PipelineAsync(cancellationToken);

    /// <summary>The domain's client projects with a financial risk, most pressing first, each risk with the rule that fired.</summary>
    [HttpGet("{domain}/risks")]
    public Task<ProjectRisksResponse> Risks(string domain, CancellationToken cancellationToken)
        => domains.RisksAsync(domain, cancellationToken);

    /// <summary>The domain's spending by category, month by month in USD, and what the owner's rules call unusual in it.</summary>
    [HttpGet("{domain}/expenses")]
    public Task<ExpenseTrendsResponse> Expenses(string domain, [FromQuery] ExpenseTrendsQuery query, CancellationToken cancellationToken)
        => domains.ExpensesAsync(domain, query, cancellationToken);

    /// <summary>Design labour by month, project and department, with the part logged outside the scope; never a person.</summary>
    [HttpGet("{domain}/labour")]
    public Task<LabourInsightResponse> Labour(string domain, [FromQuery] LabourInsightQuery query, CancellationToken cancellationToken)
        => domains.LabourAsync(domain, query, cancellationToken);

    /// <summary>One project's profitability, all time: agreed revenue, cost by source, profit, where it comes from and its standing.</summary>
    [HttpGet("projects/{id:long}")]
    public Task<ProjectInsightResponse> Project(long id, CancellationToken cancellationToken)
        => insights.ProjectAsync(id, cancellationToken);

    /// <summary>The project's figures today and with the changes asked for. Nothing is saved.</summary>
    [HttpGet("projects/{id:long}/scenario")]
    public Task<ProjectScenarioResponse> Scenario(long id, [FromQuery] ProjectScenarioQuery query, CancellationToken cancellationToken)
        => insights.ScenarioAsync(id, query, cancellationToken);
}
