using ID_Indetails.api.DTO.Request.Reports;
using ID_Indetails.api.DTO.Response.Reports;

namespace ID_Indetails.api.Services.Reports.Abstraction;

/// <summary>
/// Design's logged hours to analyse: each entry with all it can be grouped by, what is unusual in them, and the hours
/// people have to log in months to come. Hours only, never pay. Needs report:view, as the reports do; a caller who can't
/// see Design gets not found.
/// </summary>
public interface IWorkAnalysisService
{
    /// <summary>The entries of the query's days (all of them without a first day), oldest first.</summary>
    Task<IReadOnlyList<WorkFactResponse>> FactsAsync(WorkReportQuery query, CancellationToken cancellationToken = default);

    /// <summary>What the rules (<c>Business/WorkEntries/HourAnomalyRules</c>) call unusual from one day to another.</summary>
    Task<UnusualHoursResponse> UnusualAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken = default);

    /// <summary>The hours there are to log in whole months to come, person by person.</summary>
    /// <param name="firstMonth">The first day of a month after this one.</param>
    Task<TeamCapacityResponse> CapacityAsync(DateOnly firstMonth, int months, long? teamId, CancellationToken cancellationToken = default);
}
