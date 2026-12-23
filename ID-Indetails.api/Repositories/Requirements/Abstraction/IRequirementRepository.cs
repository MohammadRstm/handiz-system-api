using ID_Indetails.api.Business.Requirements;
using ID_Indetails.api.Models;

namespace ID_Indetails.api.Repositories.Requirements.Abstraction;

/// <summary>An open requirement with a deadline, its project and who it is assigned to.</summary>
public sealed record RequirementDeadline(
    long Id,
    long ProjectId,
    string ProjectTitle,
    string DomainCode,
    string Text,
    DateOnly Deadline,
    IReadOnlyList<long> AssigneeIds);

public interface IRequirementRepository
{
    /// <summary>
    /// Live requirements of the project, not tracked, with assignees and the person who ticked them.
    /// Open ones first (oldest first), then done ones (most recently done first).
    /// </summary>
    Task<IReadOnlyList<ProjectRequirement>> ListAsync(long projectId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Live requirements assigned to the user on active or on-hold projects of <paramref name="domains"/>,
    /// done or not, with their project and assignees; not tracked.
    /// </summary>
    Task<IReadOnlyList<ProjectRequirement>> AssignedToAsync(long userId, IReadOnlyCollection<string> domains, CancellationToken cancellationToken = default);

    /// <summary>A live requirement of the project, tracked, with its assignees.</summary>
    /// <summary>
    /// The requirements <paramref name="userId"/> added and assigned to someone else, on active and on-hold projects of
    /// <paramref name="domains"/>: open ones, and those done since <paramref name="doneSince"/>.
    /// </summary>
    Task<IReadOnlyList<ProjectRequirement>> AddedByAsync(long userId, IReadOnlyCollection<string> domains, DateTime doneSince, CancellationToken cancellationToken = default);

    Task<ProjectRequirement?> GetForUpdateAsync(long projectId, long requirementId, CancellationToken cancellationToken = default);

    /// <summary>The project a live requirement belongs to, or null when there is none.</summary>
    Task<long?> ProjectOfAsync(long requirementId, CancellationToken cancellationToken = default);

    /// <summary>Who these people are, for checking assignees. Unknown ids are left out.</summary>
    Task<IReadOnlyList<RequirementRules.Person>> GetPeopleAsync(IReadOnlyCollection<long> userIds, CancellationToken cancellationToken = default);

    /// <summary>Display names (full name, or email before signup) by user id.</summary>
    Task<IReadOnlyDictionary<long, string>> GetNamesAsync(IReadOnlyCollection<long> userIds, CancellationToken cancellationToken = default);

    /// <summary>How many live (not deleted) requirements the project has, and how many are done.</summary>
    Task<(int Total, int Done)> CountAsync(long projectId, CancellationToken cancellationToken = default);

    /// <summary>Ticks every open requirement as done automatically (when the project is finalised). Runs immediately.</summary>
    Task AutoTickOpenAsync(long projectId, DateTime doneAt, long doneById, CancellationToken cancellationToken = default);

    /// <summary>Reopens exactly the requirements that were ticked automatically. Runs immediately.</summary>
    Task UntickAutoDoneAsync(long projectId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Open requirements of the domain's active and on-hold projects with a deadline on or before <paramref name="to"/>,
    /// overdue ones included, soonest first, with their project and assignees. Not tracked.
    /// </summary>
    Task<IReadOnlyList<ProjectRequirement>> OpenDueByAsync(string domain, DateOnly to, CancellationToken cancellationToken = default);

    /// <summary>Open requirements of active projects due from <paramref name="from"/> to <paramref name="to"/>, both inclusive. Not tracked.</summary>
    Task<IReadOnlyList<RequirementDeadline>> DueBetweenAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken = default);

    void Add(ProjectRequirement requirement);
}
