using ID_Indetails.api.Business.Clients;
using ID_Indetails.api.Business.Common;
using ID_Indetails.api.Business.WorkEntries;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Data;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Models;
using ID_Indetails.api.Repositories.Files.Abstraction;
using ID_Indetails.api.Repositories.WorkEntries.Abstraction;
using Microsoft.EntityFrameworkCore;

namespace ID_Indetails.api.Repositories.WorkEntries.Implementation;

public sealed class WorkEntryRepository(IdIndetailsDbContext db) : IWorkEntryRepository
{
    public Task LockPersonAsync(long userId, CancellationToken cancellationToken = default)
        => db.Database.ExecuteSqlAsync($"SELECT `id` FROM `users` WHERE `id` = {userId} FOR UPDATE", cancellationToken);

    public Task<WorkEntry?> GetForUpdateAsync(long id, CancellationToken cancellationToken = default)
        => db.WorkEntries.Include(e => e.Project).SingleOrDefaultAsync(e => e.Id == id && e.DeletedAt == null, cancellationToken);

    public Task<WorkEntry?> GetDeletedForUpdateAsync(long id, CancellationToken cancellationToken = default)
        => db.WorkEntries.Include(e => e.Project).SingleOrDefaultAsync(e => e.Id == id && e.DeletedAt != null, cancellationToken);

    public async Task<IReadOnlyList<WorkEntry>> ListOwnForUpdateAsync(
        long userId,
        IReadOnlyCollection<long> ids,
        CancellationToken cancellationToken = default)
        => await db.WorkEntries
            .Include(e => e.Project)
            .Where(e => ids.Contains(e.Id) && e.UserId == userId && e.DeletedAt == null)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<WorkEntryRules.Span>> SpansAsync(
        long userId,
        DateTime from,
        DateTime to,
        CancellationToken cancellationToken = default)
        => await db.WorkEntries
            .AsNoTracking()
            .Where(e => e.UserId == userId && e.DeletedAt == null && e.StartedAt < to && e.EndedAt > from)
            .Select(e => new WorkEntryRules.Span(e.Id, e.StartedAt, e.EndedAt, e.Project.Title))
            .ToListAsync(cancellationToken);

    public Task<IReadOnlyList<WorkEntryView>> DeletedViewsAsync(long userId, DateTime since, int count, CancellationToken cancellationToken = default)
        => ViewsAsync(
            db.WorkEntries
                .Where(e => e.UserId == userId && e.DeletedAt != null && e.DeletedAt >= since && e.Project.DomainCode == DomainCodes.Design)
                .OrderByDescending(e => e.DeletedAt)
                .ThenByDescending(e => e.Id)
                .Take(count),
            cancellationToken);

    public async Task<WorkEntryView?> GetViewAsync(long id, CancellationToken cancellationToken = default)
        => (await ViewsAsync(db.WorkEntries.Where(e => e.Id == id && e.DeletedAt == null), cancellationToken)).SingleOrDefault();

    public Task<IReadOnlyList<WorkEntryView>> ViewsByIdAsync(IReadOnlyCollection<long> ids, CancellationToken cancellationToken = default)
        => ViewsAsync(db.WorkEntries.Where(e => ids.Contains(e.Id) && e.DeletedAt == null), cancellationToken);

    public async Task<(IReadOnlyList<WorkEntryView> Items, int TotalCount)> SearchAsync(
        WorkEntrySearch search,
        CancellationToken cancellationToken = default)
    {
        var query = Filter(search, withText: true);
        var total = await query.CountAsync(cancellationToken);
        var page = query
            .OrderByDescending(e => e.StartedAt)
            .ThenByDescending(e => e.Id)
            .Skip((search.Page - 1) * search.PageSize)
            .Take(search.PageSize);

        return (await ViewsAsync(page, cancellationToken), total);
    }

    public Task<IReadOnlyList<WorkEntryView>> ListAsync(WorkEntrySearch search, CancellationToken cancellationToken = default)
        => ViewsAsync(Filter(search, withText: true).OrderBy(e => e.StartedAt).ThenBy(e => e.Id), cancellationToken);

    public async Task<IReadOnlyList<WorkRow>> RowsAsync(WorkEntrySearch search, CancellationToken cancellationToken = default)
        => await Filter(search, withText: false)
            .Select(e => new WorkRow(e.Id, e.UserId, e.ProjectId, e.StartedAt, e.EndedAt, e.DurationMinutes, e.CreatedAt))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<WorkFact>> FactsAsync(WorkEntrySearch search, CancellationToken cancellationToken = default)
    {
        var rows = await Filter(search, withText: false)
            .OrderBy(e => e.StartedAt).ThenBy(e => e.Id)
            .Select(e => new
            {
                e.ProjectId, e.Project.Title, e.Project.Status, e.Project.ClientId,
                ClientName = e.Project.Client == null ? null : e.Project.Client.Name,
                Organisation = e.Project.Client == null ? null : e.Project.Client.Organisation,
                e.UserId, e.User.FirstName, e.User.LastName, e.User.Email, e.TeamId,
                Department = db.Teams.Where(t => t.Id == e.TeamId).Select(t => t.Name).FirstOrDefault(),
                e.StartedAt, e.DurationMinutes, e.OutsideScope,
            })
            .ToListAsync(cancellationToken);
        return rows.Select(r => new WorkFact(
            r.ProjectId, r.Title, r.Status, r.ClientId, r.ClientName is null ? null : ClientRules.DisplayName(r.ClientName, r.Organisation),
            r.UserId, PersonName.Of(r.FirstName, r.LastName, r.Email), r.TeamId, r.Department, r.StartedAt, r.DurationMinutes, r.OutsideScope)).ToList();
    }

    public async Task<IReadOnlyList<CalendarEntry>> CalendarEntriesAsync(DateTime from, DateTime to, CancellationToken cancellationToken = default)
    {
        var rows = await Filter(new WorkEntrySearch(From: from, To: to), withText: false)
            .OrderBy(e => e.StartedAt).ThenBy(e => e.Id)
            .Select(e => new
            {
                e.Id, e.UserId, e.User.FirstName, e.User.LastName, e.User.Email, e.ProjectId, e.Project.Title,
                Code = e.Project.ProjectCode + "-" + e.Project.BuildingCode, e.Project.Tint,
                Department = db.Teams.Where(t => t.Id == e.TeamId).Select(t => t.Name).FirstOrDefault(),
                e.StartedAt, e.EndedAt, e.DurationMinutes, e.Description,
            })
            .ToListAsync(cancellationToken);
        return rows.Select(r => new CalendarEntry(
            r.Id, r.UserId, PersonName.Of(r.FirstName, r.LastName, r.Email), r.ProjectId, r.Title, r.Code, r.Tint, r.Department,
            r.StartedAt, r.EndedAt, r.DurationMinutes, r.Description)).ToList();
    }

    public async Task<int> MinutesAsync(WorkEntrySearch search, CancellationToken cancellationToken = default)
        => await Filter(search, withText: false).SumAsync(e => (int?)e.DurationMinutes, cancellationToken) ?? 0;

    public async Task<IReadOnlyDictionary<long, PersonWorkTotal>> PersonTotalsAsync(CancellationToken cancellationToken = default)
        => await Filter(new WorkEntrySearch(), withText: false)
            .GroupBy(e => e.UserId)
            .Select(g => new PersonWorkTotal(g.Key, g.Sum(e => e.DurationMinutes), g.Count(), g.Max(e => e.StartedAt)))
            .ToDictionaryAsync(t => t.UserId, cancellationToken);

    public async Task<ProjectWorkTotal> ProjectTotalAsync(long projectId, CancellationToken cancellationToken = default)
    {
        var entries = Filter(new WorkEntrySearch(ProjectId: projectId), withText: false);
        return new ProjectWorkTotal(
            await entries.Select(e => e.UserId).Distinct().CountAsync(cancellationToken),
            await entries.SumAsync(e => (int?)e.DurationMinutes, cancellationToken) ?? 0);
    }

    public Task<IReadOnlyList<WorkEntryView>> LatestByOthersAsync(long projectId, long exceptUserId, int count, CancellationToken cancellationToken = default)
        => ViewsAsync(
            Filter(new WorkEntrySearch(ProjectId: projectId), withText: false)
                .Where(e => e.UserId != exceptUserId)
                .OrderByDescending(e => e.StartedAt)
                .ThenBy(e => e.Id)
                .Take(count),
            cancellationToken);

    public async Task<IReadOnlyList<WorkProject>> OpenProjectsAsync(CancellationToken cancellationToken = default)
        => await db.Projects
            .AsNoTracking()
            .Where(p => p.DomainCode == DomainCodes.Design && (p.Status == ProjectStatus.Active || p.Status == ProjectStatus.Hold))
            .OrderByDescending(p => p.CreatedAt)
            .ThenByDescending(p => p.Id)
            .Select(p => new WorkProject(
                p.Id, p.Title, p.Description, p.Client != null ? p.Client.Name : null, p.Status, p.ProgressPct, p.StartDate, p.CreatedAt, p.Icon, p.Tint, p.Location,
                p.ProjectCode + "-" + p.BuildingCode))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Contribution>> ContributionsAsync(
        IReadOnlyCollection<long> projectIds,
        CancellationToken cancellationToken = default)
    {
        var rows = await db.WorkEntries
            .AsNoTracking()
            .Where(e => projectIds.Contains(e.ProjectId) && e.DeletedAt == null)
            .GroupBy(e => new { e.ProjectId, e.UserId })
            .Select(g => new
            {
                g.Key.ProjectId,
                g.Key.UserId,
                Minutes = g.Sum(e => e.DurationMinutes),
                Entries = g.Count(),
                LastStartedAt = g.Max(e => e.StartedAt),
            })
            .ToListAsync(cancellationToken);

        var names = (await PeopleAsync(rows.Select(r => r.UserId).Distinct().ToList(), cancellationToken)).ToDictionary(p => p.Id, p => p.Name);
        return rows
            .Select(r => new Contribution(r.ProjectId, r.UserId, names.GetValueOrDefault(r.UserId, ""), r.Minutes, r.Entries, r.LastStartedAt))
            .ToList();
    }

    public async Task<IReadOnlyList<DesignPerson>> DesignPeopleAsync(CancellationToken cancellationToken = default)
    {
        var rows = await db.Users
            .AsNoTracking()
            .Where(u => u.DomainCode == DomainCodes.Design && u.Status != UserStatus.Deactivated)
            .Select(u => new
            {
                u.Id,
                u.FirstName,
                u.LastName,
                u.Email,
                u.Position,
                u.TeamId,
                TeamName = u.Team != null ? u.Team.Name : null,
                u.RoleCode,
                u.Status,
                u.LastSeenAt,
                u.PhotoFileId,
            })
            .ToListAsync(cancellationToken);

        return rows
            .Select(u => new DesignPerson(
                u.Id,
                PersonName.Of(u.FirstName, u.LastName, u.Email),
                u.Email,
                u.Position,
                u.TeamId,
                u.TeamName,
                u.RoleCode,
                u.Status,
                u.LastSeenAt,
                u.PhotoFileId))
            .OrderBy(p => p.Name)
            .ToList();
    }

    public async Task<IReadOnlyDictionary<long, string>> ProjectTitlesAsync(IReadOnlyCollection<long> ids, CancellationToken cancellationToken = default)
        => await db.Projects.AsNoTracking().Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Title, cancellationToken);

    public async Task<IReadOnlyDictionary<long, ProjectCard>> ProjectCardsAsync(IReadOnlyCollection<long> ids, CancellationToken cancellationToken = default)
        => await db.Projects.AsNoTracking()
            .Where(p => ids.Contains(p.Id))
            .Select(p => new ProjectCard(p.Id, p.Title, p.Icon, p.Tint))
            .ToDictionaryAsync(p => p.Id, cancellationToken);

    public async Task<IReadOnlyList<WorkPerson>> PeopleAsync(IReadOnlyCollection<long> ids, CancellationToken cancellationToken = default)
    {
        var rows = await db.Users
            .AsNoTracking()
            .Where(u => ids.Contains(u.Id))
            .Select(u => new { u.Id, u.FirstName, u.LastName, u.Email, TeamName = u.Team != null ? u.Team.Name : null, u.DomainCode })
            .ToListAsync(cancellationToken);

        return rows
            .Select(u => new WorkPerson(u.Id, PersonName.Of(u.FirstName, u.LastName, u.Email), u.Email, u.TeamName, u.DomainCode))
            .ToList();
    }

    public Task LockDomainAsync(string domainCode, CancellationToken cancellationToken = default)
        => db.Database.ExecuteSqlAsync($"SELECT `code` FROM `domains` WHERE `code` = {domainCode} FOR UPDATE", cancellationToken);

    public void Add(WorkEntry entry) => db.WorkEntries.Add(entry);

    private IQueryable<WorkEntry> Filter(WorkEntrySearch search, bool withText)
    {
        var query = db.WorkEntries.AsNoTracking().Where(e => e.DeletedAt == null && e.Project.DomainCode == DomainCodes.Design);
        if (search.UserId is { } userId)
        {
            query = query.Where(e => e.UserId == userId);
        }

        if (search.ProjectId is { } projectId)
        {
            query = query.Where(e => e.ProjectId == projectId);
        }

        if (search.ClientId is { } clientId)
        {
            query = query.Where(e => e.Project.ClientId == clientId);
        }

        if (search.InternalOnly)
        {
            query = query.Where(e => e.Project.ClientId == null);
        }

        if (search.From is { } from)
        {
            query = query.Where(e => e.StartedAt >= from);
        }

        if (search.To is { } to)
        {
            query = query.Where(e => e.StartedAt < to);
        }

        if (withText && !string.IsNullOrWhiteSpace(search.Text))
        {
            foreach (var word in search.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                query = query.Where(e => e.Description.Contains(word) || e.Project.Title.Contains(word));
            }
        }

        return query;
    }

    private sealed record Raw(
        long Id, long UserId, string? FirstName, string? LastName, string Email, long ProjectId, string ProjectTitle,
        ProjectStatus ProjectStatus, string ProjectDomain, long? ClientId, string? ClientName, string? ClientOrganisation, string Description,
        DateTime StartedAt, DateTime EndedAt, int Minutes, DateTime CreatedAt, DateTime? UpdatedAt, int CommentCount,
        long? AttachmentId, string? AttachmentName, string? AttachmentMimeType, long? AttachmentSize, DateTime? AttachmentCreatedAt,
        string? ProjectIcon, string? ProjectTint, bool OutsideScope, string ProjectCode);

    /// <summary>Loads the entries of an already ordered and paged query, with the details shown for each.</summary>
    private static async Task<IReadOnlyList<WorkEntryView>> ViewsAsync(IQueryable<WorkEntry> entries, CancellationToken cancellationToken)
    {
        var rows = await entries.AsNoTracking().Select(e => new Raw(
            e.Id, e.UserId, e.User.FirstName, e.User.LastName, e.User.Email, e.ProjectId, e.Project.Title,
            e.Project.Status, e.Project.DomainCode, e.Project.ClientId, e.Project.Client != null ? e.Project.Client.Name : null,
            e.Project.Client != null ? e.Project.Client.Organisation : null, e.Description, e.StartedAt, e.EndedAt, e.DurationMinutes, e.CreatedAt, e.UpdatedAt, e.Comments.Count(),
            e.AttachmentFileId, e.AttachmentFile!.OriginalName, e.AttachmentFile.MimeType, e.AttachmentFile.SizeBytes, e.AttachmentFile.CreatedAt,
            e.Project.Icon, e.Project.Tint, e.OutsideScope, e.Project.ProjectCode + "-" + e.Project.BuildingCode))
            .ToListAsync(cancellationToken);

        return rows.Select(r => new WorkEntryView(
            r.Id, r.UserId, PersonName.Of(r.FirstName, r.LastName, r.Email), r.ProjectId, r.ProjectTitle, r.ProjectStatus,
            r.ProjectDomain, r.ClientId, r.ClientName is { } client ? ClientRules.DisplayName(client, r.ClientOrganisation) : null, r.Description, r.StartedAt, r.EndedAt, r.Minutes, r.CreatedAt,
            r.UpdatedAt, r.CommentCount,
            r.AttachmentId is { } fileId
                ? new FileView(fileId, r.AttachmentName!, r.AttachmentMimeType!, r.AttachmentSize ?? 0, r.AttachmentCreatedAt ?? r.CreatedAt)
                : null,
            r.ProjectIcon,
            r.ProjectTint,
            r.OutsideScope,
            r.ProjectCode)).ToList();
    }
}
