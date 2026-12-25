using ID_Indetails.api.Authorization;
using ID_Indetails.api.Business.Auth;
using ID_Indetails.api.Business.Common;
using ID_Indetails.api.Business.Projects;
using ID_Indetails.api.Business.Requirements;
using ID_Indetails.api.Constants;
using ID_Indetails.api.DTO.Response.Common;
using ID_Indetails.api.DTO.Response.Dashboard;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Exceptions.Base;
using ID_Indetails.api.Repositories.MoneySummaries.Abstraction;
using ID_Indetails.api.Repositories.Requirements.Abstraction;
using ID_Indetails.api.Services.Auth.Abstraction;
using ID_Indetails.api.Services.Common.Abstraction;
using ID_Indetails.api.Services.Dashboard.Abstraction;

namespace ID_Indetails.api.Services.Dashboard.Implementation;

/// <summary>A domain the caller can't see is not found.</summary>
public sealed class DashboardService(
    ICurrentUser currentUser,
    IPermissionService permissions,
    IMoneySummaryRepository summaries,
    IRequirementRepository requirements,
    IClock clock) : IDashboardService
{
    public const int LongestRunningCount = 3;
    public const int DeadlineDays = 14;
    public const int DeadlineItems = 8;

    public async Task<DashboardResponse> GetAsync(string domain, CancellationToken cancellationToken = default)
    {
        (await permissions.GetAccessAsync(currentUser.Id, cancellationToken)).Require(PermissionCodes.ReportView);
        await CheckDomainAsync(domain, cancellationToken);
        // counted by the database: the cards need no project or client loaded
        var statuses = await summaries.StatusCountsAsync(domain, cancellationToken);
        var running = await summaries.LongestRunningAsync(domain, LongestRunningCount, cancellationToken);
        var today = clock.CompanyToday;

        return new DashboardResponse(
            domain,
            statuses.Where(s => s.Status == ProjectStatus.Active).Sum(s => s.Count),
            await summaries.ActiveClientCountAsync(domain, cancellationToken),
            statuses.Select(s => new StatusTotalResponse(s.Status, s.Count)).OrderBy(s => s.Status).ToList(),
            running.Select(p => new RunningProjectResponse(p.Id, p.Title, p.Code, p.StartDate, today.DayNumber - p.StartDate.DayNumber)).ToList());
    }

    public async Task<UpcomingDeadlinesResponse> DeadlinesAsync(string domain, CancellationToken cancellationToken = default)
    {
        (await permissions.GetAccessAsync(currentUser.Id, cancellationToken)).Require(PermissionCodes.ReportView);
        await CheckDomainAsync(domain, cancellationToken);
        var today = clock.CompanyToday;
        var due = await requirements.OpenDueByAsync(domain, today.AddDays(DeadlineDays), cancellationToken);

        return new UpcomingDeadlinesResponse(
            due.Count,
            due.Count(r => RequirementRules.IsOverdue(r.Deadline, r.IsDone, today)),
            due.Take(DeadlineItems)
                .Select(r => new DeadlineResponse(
                    r.Id,
                    r.Text,
                    r.Deadline!.Value,
                    RequirementRules.IsOverdue(r.Deadline, r.IsDone, today),
                    r.Deadline!.Value.DayNumber - today.DayNumber,
                    new DeadlineProjectResponse(
                        r.Project.Id, r.Project.Title, ProjectCodeRules.Full(r.Project.ProjectCode, r.Project.BuildingCode), r.Project.Icon, r.Project.Tint),
                    r.Assignees
                        .Select(a => new PersonRefResponse(a.UserId, PersonName.Of(a.User.FirstName, a.User.LastName, a.User.Email)))
                        .OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase)
                        .ToList()))
                .ToList());
    }

    public async Task<IReadOnlyList<OverdueRequirementsResponse>> OverdueByProjectAsync(string domain, CancellationToken cancellationToken = default)
    {
        (await permissions.GetAccessAsync(currentUser.Id, cancellationToken)).Require(PermissionCodes.ReportView);
        await CheckDomainAsync(domain, cancellationToken);
        var today = clock.CompanyToday;
        return (await requirements.OpenDueByAsync(domain, today, cancellationToken))
            .Where(r => RequirementRules.IsOverdue(r.Deadline, r.IsDone, today))
            .GroupBy(r => r.ProjectId)
            .Select(g => new OverdueRequirementsResponse(g.Key, g.First().Project.Title, g.Count(), g.Min(r => r.Deadline!.Value)))
            .ToList();
    }

    /// <summary>A domain the caller can't see is not found.</summary>
    private async Task CheckDomainAsync(string domain, CancellationToken cancellationToken)
    {
        var actor = await permissions.GetAccessAsync(currentUser.Id, cancellationToken);
        if (!DomainCodes.IsBusiness(domain) || !actor.CanSee(domain))
        {
            throw new NotFoundException("Domain not found.");
        }
    }
}
