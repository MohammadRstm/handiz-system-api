using ID_Indetails.api.Business.WorkEntries;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Models;
using ID_Indetails.api.Repositories.Files.Abstraction;

namespace ID_Indetails.api.Repositories.WorkEntries.Abstraction;

/// <summary>A work entry with what the API shows about it.</summary>
public sealed record WorkEntryView(
    long Id,
    long UserId,
    string UserName,
    long ProjectId,
    string ProjectTitle,
    ProjectStatus ProjectStatus,
    string ProjectDomain,
    long? ClientId,
    string? ClientName,
    string Description,
    DateTime StartedAt,
    DateTime EndedAt,
    int Minutes,
    DateTime CreatedAt,
    DateTime? UpdatedAt,
    int CommentCount,
    FileView? Attachment,
    string? ProjectIcon = null,
    string? ProjectTint = null,
    bool OutsideScope = false,
    string? ProjectCode = null);

/// <summary>
/// Live entries on Design projects. Times are UTC; <paramref name="From"/> is inclusive and <paramref name="To"/>
/// exclusive, both on the start time. <paramref name="Text"/> matches the description or project title.
/// <paramref name="InternalOnly"/> keeps work on projects with no client.
/// </summary>
public sealed record WorkEntrySearch(
    long? UserId = null,
    long? ProjectId = null,
    long? ClientId = null,
    DateTime? From = null,
    DateTime? To = null,
    string? Text = null,
    int Page = 1,
    int PageSize = 25,
    bool InternalOnly = false);

/// <summary>A person's Design work over all time, counted by the database.</summary>
public sealed record PersonWorkTotal(long UserId, int Minutes, int Entries, DateTime LastStartedAt);

/// <summary>A project's work over all time: how many people logged it, and how many minutes.</summary>
public sealed record ProjectWorkTotal(int People, int Minutes);

/// <summary>The few fields totals and charts are calculated from.</summary>
public sealed record WorkRow(long Id, long UserId, long ProjectId, DateTime StartedAt, DateTime EndedAt, int Minutes, DateTime CreatedAt);

public sealed record WorkPerson(long Id, string Name, string Email, string? TeamName, string? DomainCode);

/// <summary>A project as the Design work pages list it.</summary>
public sealed record WorkProject(
    long Id,
    string Title,
    string? Description,
    string? ClientName,
    ProjectStatus Status,
    int ProgressPct,
    DateOnly StartDate,
    DateTime CreatedAt,
    string? Icon,
    string? Tint,
    string? Location,
    string Code);

/// <summary>
/// An entry as the company calendar's day shows it: the project, and the department the hours were logged in (the
/// logger's at the time, null when they had none).
/// </summary>
public sealed record CalendarEntry(
    long Id,
    long UserId,
    string UserName,
    long ProjectId,
    string ProjectTitle,
    string ProjectCode,
    string? ProjectTint,
    string? Department,
    DateTime StartedAt,
    DateTime EndedAt,
    int Minutes,
    string Description);

/// <summary>An entry as an analysis adds it up: what it can be grouped by, and its minutes.</summary>
/// <param name="TeamId">The department the hours were logged in: the logger's at the time, null when they had none.</param>
public sealed record WorkFact(
    long ProjectId,
    string Project,
    ProjectStatus ProjectStatus,
    long? ClientId,
    string? Client,
    long UserId,
    string Person,
    long? TeamId,
    string? Department,
    DateTime StartedAt,
    int Minutes,
    bool OutsideScope);

/// <summary>One person's live work on one project.</summary>
public sealed record Contribution(long ProjectId, long UserId, string UserName, int Minutes, int Entries, DateTime LastStartedAt);

/// <summary>What a project looks like on cards and lists.</summary>
public sealed record ProjectCard(long Id, string Title, string? Icon, string? Tint);

/// <summary>Someone of the Design domain, as the Employees page lists them.</summary>
public sealed record DesignPerson(
    long Id,
    string Name,
    string Email,
    string? Position,
    long? TeamId,
    string? TeamName,
    string Role,
    UserStatus Status,
    DateTime? LastSeenAt,
    long? PhotoFileId);

public interface IWorkEntryRepository
{
    /// <summary>
    /// Locks the person's user row until the transaction ends, so two changes to their entries are
    /// checked for overlaps one after the other.
    /// </summary>
    Task LockPersonAsync(long userId, CancellationToken cancellationToken = default);

    /// <summary>Tracked, with its project. Live entries only.</summary>
    Task<WorkEntry?> GetForUpdateAsync(long id, CancellationToken cancellationToken = default);

    /// <summary>Tracked, with its project. Deleted entries only.</summary>
    Task<WorkEntry?> GetDeletedForUpdateAsync(long id, CancellationToken cancellationToken = default);

    /// <summary>Tracked, with their projects. Live entries of <paramref name="userId"/> only.</summary>
    Task<IReadOnlyList<WorkEntry>> ListOwnForUpdateAsync(long userId, IReadOnlyCollection<long> ids, CancellationToken cancellationToken = default);

    /// <summary>The person's live entries overlapping [from, to). Not tracked.</summary>
    Task<IReadOnlyList<WorkEntryRules.Span>> SpansAsync(long userId, DateTime from, DateTime to, CancellationToken cancellationToken = default);

    /// <summary>The person's Design entries deleted since <paramref name="since"/>, most recently deleted first. Not tracked.</summary>
    Task<IReadOnlyList<WorkEntryView>> DeletedViewsAsync(long userId, DateTime since, int count, CancellationToken cancellationToken = default);

    /// <summary>A live entry. Not tracked.</summary>
    Task<WorkEntryView?> GetViewAsync(long id, CancellationToken cancellationToken = default);

    /// <summary>The live ones among the given entries. Not tracked.</summary>
    Task<IReadOnlyList<WorkEntryView>> ViewsByIdAsync(IReadOnlyCollection<long> ids, CancellationToken cancellationToken = default);

    /// <summary>Newest first (by start). Not tracked.</summary>
    Task<(IReadOnlyList<WorkEntryView> Items, int TotalCount)> SearchAsync(WorkEntrySearch search, CancellationToken cancellationToken = default);

    /// <summary>Every matching entry, oldest first, ignoring the search's paging. Not tracked.</summary>
    Task<IReadOnlyList<WorkEntryView>> ListAsync(WorkEntrySearch search, CancellationToken cancellationToken = default);

    /// <summary>Every matching entry's totals fields, ignoring the search's text and paging. Not tracked.</summary>
    Task<IReadOnlyList<WorkRow>> RowsAsync(WorkEntrySearch search, CancellationToken cancellationToken = default);

    /// <summary>Every matching entry as an analysis adds it up, ignoring the search's text and paging, oldest first. Not tracked.</summary>
    Task<IReadOnlyList<WorkFact>> FactsAsync(WorkEntrySearch search, CancellationToken cancellationToken = default);

    /// <summary>Every live Design entry starting in [from, to), oldest first, with its project and department. Not tracked.</summary>
    Task<IReadOnlyList<CalendarEntry>> CalendarEntriesAsync(DateTime from, DateTime to, CancellationToken cancellationToken = default);

    /// <summary>The minutes of every matching entry, ignoring the search's text and paging, added up by the database.</summary>
    Task<int> MinutesAsync(WorkEntrySearch search, CancellationToken cancellationToken = default);

    /// <summary>Each person's Design work over all time, by user id.</summary>
    Task<IReadOnlyDictionary<long, PersonWorkTotal>> PersonTotalsAsync(CancellationToken cancellationToken = default);

    /// <summary>The project's work over all time.</summary>
    Task<ProjectWorkTotal> ProjectTotalAsync(long projectId, CancellationToken cancellationToken = default);

    /// <summary>The project's latest entries by anyone but <paramref name="exceptUserId"/>, newest first. Not tracked.</summary>
    Task<IReadOnlyList<WorkEntryView>> LatestByOthersAsync(long projectId, long exceptUserId, int count, CancellationToken cancellationToken = default);

    /// <summary>Active and on-hold Design projects, newest first. Not tracked.</summary>
    Task<IReadOnlyList<WorkProject>> OpenProjectsAsync(CancellationToken cancellationToken = default);

    /// <summary>Each person's minutes, entries and latest start on each of the projects. Not tracked.</summary>
    Task<IReadOnlyList<Contribution>> ContributionsAsync(IReadOnlyCollection<long> projectIds, CancellationToken cancellationToken = default);

    /// <summary>Everyone of the Design domain who isn't deactivated, by name. Not tracked.</summary>
    Task<IReadOnlyList<DesignPerson>> DesignPeopleAsync(CancellationToken cancellationToken = default);

    /// <summary>Titles of the given projects. Not tracked.</summary>
    Task<IReadOnlyDictionary<long, string>> ProjectTitlesAsync(IReadOnlyCollection<long> ids, CancellationToken cancellationToken = default);

    /// <summary>These projects' titles, icons and tints, by id. Not tracked.</summary>
    Task<IReadOnlyDictionary<long, ProjectCard>> ProjectCardsAsync(IReadOnlyCollection<long> ids, CancellationToken cancellationToken = default);

    /// <summary>Names, emails, teams and domains of the given people. Not tracked.</summary>
    Task<IReadOnlyList<WorkPerson>> PeopleAsync(IReadOnlyCollection<long> ids, CancellationToken cancellationToken = default);

    /// <summary>Locks the domain row until the transaction ends, to serialise updates of shared digest notifications.</summary>
    Task LockDomainAsync(string domainCode, CancellationToken cancellationToken = default);

    void Add(WorkEntry entry);
}
