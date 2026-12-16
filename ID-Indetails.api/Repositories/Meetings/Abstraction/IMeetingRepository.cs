using ID_Indetails.api.Business.Meetings;
using ID_Indetails.api.Models;

namespace ID_Indetails.api.Repositories.Meetings.Abstraction;

public sealed record MeetingPerson(long Id, string Name);

/// <param name="Team">Their team's name, if they are in one.</param>
public sealed record MeetingPersonCard(long Id, string Name, long? PhotoFileId, string? Team);

/// <param name="ProjectId">Null for a general meeting.</param>
/// <param name="Domain">The project's domain, or a general meeting's own; null for a company-wide meeting.</param>
public sealed record MeetingView(
    long Id,
    long? ProjectId,
    string? ProjectTitle,
    string? Domain,
    DateTime StartsAt,
    DateTime EndsAt,
    string? Topic,
    string? Description,
    long? CreatedById,
    string? CreatedByName,
    DateTime CreatedAt,
    DateTime? UpdatedAt,
    string? ProjectIcon,
    string? ProjectTint,
    IReadOnlyList<MeetingPerson> Attendees,
    string? Notes = null,
    DateTime? NotesUpdatedAt = null,
    MeetingPerson? NotesUpdatedBy = null);

/// <summary>
/// Live meetings of projects in <paramref name="Domains"/>, and the general meetings <paramref name="Viewer"/> may see
/// there or company-wide (<see cref="MeetingRules.CanSeeGeneral"/>). Times are UTC: a meeting matches when it overlaps
/// [From, To). With <paramref name="ProjectId"/>, that project's meetings only.
/// </summary>
public sealed record MeetingSearch(
    IReadOnlyList<string> Domains,
    MeetingRules.Viewer Viewer,
    long? ProjectId = null,
    long? CreatedById = null,
    DateTime? From = null,
    DateTime? To = null);

/// <param name="DomainCode">Null for a super admin.</param>
public sealed record MeetingInvitee(long Id, string? DomainCode);

/// <summary>A meeting someone is in (invited or attending), by its times only.</summary>
public sealed record MeetingTime(long UserId, DateTime StartsAt, DateTime EndsAt);

public interface IMeetingRepository
{
    /// <summary>Oldest first. Not tracked.</summary>
    Task<IReadOnlyList<MeetingView>> ListAsync(MeetingSearch search, CancellationToken cancellationToken = default);

    /// <summary>A live meeting. Not tracked.</summary>
    Task<MeetingView?> GetViewAsync(long id, CancellationToken cancellationToken = default);

    /// <summary>A live meeting, tracked, with its project and attendees.</summary>
    Task<ProjectMeeting?> GetForUpdateAsync(long id, CancellationToken cancellationToken = default);

    /// <summary>Those of the given people who are active, for choosing attendees.</summary>
    Task<IReadOnlyList<MeetingInvitee>> ActivePeopleAsync(IReadOnlyCollection<long> ids, CancellationToken cancellationToken = default);

    /// <summary>The given people, by name.</summary>
    Task<IReadOnlyList<MeetingPersonCard>> PeopleAsync(IReadOnlyCollection<long> ids, CancellationToken cancellationToken = default);

    /// <summary>Live meetings with invitees or attendees that start after <paramref name="after"/> and by <paramref name="by"/>. Not tracked.</summary>
    Task<IReadOnlyList<MeetingView>> StartingAsync(DateTime after, DateTime by, CancellationToken cancellationToken = default);

    /// <summary>
    /// The live meetings these people are in (invited or attending) that overlap [<paramref name="fromUtc"/>,
    /// <paramref name="toUtc"/>): those of the domain's projects, and general meetings of the domain or the whole
    /// company. One row per person and meeting.
    /// </summary>
    Task<IReadOnlyList<MeetingTime>> AttendingAsync(
        IReadOnlyCollection<long> userIds, string domain, DateTime fromUtc, DateTime toUtc, CancellationToken cancellationToken = default);

    void Add(ProjectMeeting meeting);
}
