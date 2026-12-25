using ID_Indetails.api.DTO.Response.Dashboard;

namespace ID_Indetails.api.Services.Dashboard.Abstraction;

public interface IDashboardService
{
    Task<DashboardResponse> GetAsync(string domain, CancellationToken cancellationToken = default);

    Task<UpcomingDeadlinesResponse> DeadlinesAsync(string domain, CancellationToken cancellationToken = default);

    /// <summary>
    /// How many open requirements of each active or on-hold project are past their deadline, all of them counted (the
    /// dashboard's list stops at its first few), for whoever may see that list.
    /// </summary>
    Task<IReadOnlyList<OverdueRequirementsResponse>> OverdueByProjectAsync(string domain, CancellationToken cancellationToken = default);
}
