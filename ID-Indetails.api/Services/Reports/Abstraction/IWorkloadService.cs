using ID_Indetails.api.DTO.Request.Reports;
using ID_Indetails.api.DTO.Response.Reports;

namespace ID_Indetails.api.Services.Reports.Abstraction;

/// <summary>
/// Who of a business is overloaded and who has room (<c>Business/Reports/WorkloadRules</c>): Design employees from their
/// hours and what is ahead of them, site staff from their sites. Needs report:view; a business the caller can't see, or
/// one that isn't Design or Execution, is not found. Never pay.
/// </summary>
public interface IWorkloadService
{
    Task<WorkloadResponse> ReadAsync(string domain, WorkloadQuery query, CancellationToken cancellationToken = default);
}
