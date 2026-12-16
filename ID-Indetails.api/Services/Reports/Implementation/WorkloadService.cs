using ID_Indetails.api.Authorization;
using ID_Indetails.api.Business.Auth;
using ID_Indetails.api.Business.Common;
using ID_Indetails.api.Business.Reports;
using ID_Indetails.api.Business.TimeOff;
using ID_Indetails.api.Business.WorkEntries;
using ID_Indetails.api.Configuration.Options;
using ID_Indetails.api.Constants;
using ID_Indetails.api.DTO.Request.Reports;
using ID_Indetails.api.DTO.Response.Insights;
using ID_Indetails.api.DTO.Response.Reports;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Exceptions.Base;
using ID_Indetails.api.Models;
using ID_Indetails.api.Repositories.Execution.Abstraction;
using ID_Indetails.api.Repositories.Meetings.Abstraction;
using ID_Indetails.api.Repositories.Payroll.Abstraction;
using ID_Indetails.api.Repositories.Projects.Abstraction;
using ID_Indetails.api.Repositories.Requirements.Abstraction;
using ID_Indetails.api.Repositories.TimeOff.Abstraction;
using ID_Indetails.api.Repositories.WorkEntries.Abstraction;
using ID_Indetails.api.Services.Auth.Abstraction;
using ID_Indetails.api.Services.Common.Abstraction;
using ID_Indetails.api.Services.Payroll.Abstraction;
using ID_Indetails.api.Services.Reports.Abstraction;
using Microsoft.Extensions.Options;

namespace ID_Indetails.api.Services.Reports.Implementation;

/// <summary>
/// Workload from what is already recorded: a Design employee's hours over the last 4 weeks come from the hours ledger's
/// calculators (as the not-logging page counts them, <see cref="NotLoggingRules.HoursOf"/>), never a second formula;
/// what is ahead from their open requirements, the open projects they worked on, their meetings and their time off. Site
/// staff are read from the sites they oversee. The judgements are <see cref="WorkloadRules"/>, with the owner's
/// thresholds (<c>Proton:Insights</c>). Nothing here reads or returns pay.
/// </summary>
public sealed class WorkloadService(
    ICurrentUser currentUser,
    IPermissionService permissions,
    IPayrollRepository payroll,
    IPayrollInputs payrollInputs,
    IWorkEntryRepository entries,
    IProjectRepository projects,
    IRequirementRepository requirements,
    IMeetingRepository meetings,
    ITimeOffRepository timeOff,
    ISiteTeamRepository siteTeam,
    IClock clock,
    IOptions<ProtonOptions> options) : IWorkloadService
{
    /// <summary>One person's reading with what the response shows of them.</summary>
    private sealed record Row(
        User User,
        WorkloadRules.Reading Reading,
        WorkloadHoursResponse? Hours,
        IReadOnlyList<WorkloadProjectResponse> Projects,
        WorkloadAwayResponse? Away);

    /// <summary>Someone's open requirements on open projects of the business, counted.</summary>
    private sealed record Assigned(int Overdue, int DueSoon, DateOnly? Next);

    public async Task<WorkloadResponse> ReadAsync(string domain, WorkloadQuery query, CancellationToken cancellationToken = default)
    {
        var actor = (await permissions.GetAccessAsync(currentUser.Id, cancellationToken)).Require(PermissionCodes.ReportView);
        if (domain is not (DomainCodes.Design or DomainCodes.Execution) || !actor.CanSee(domain))
        {
            throw new NotFoundException("Domain not found.");
        }

        var today = clock.CompanyToday;
        var aheadTo = today.AddDays(WorkloadRules.AheadDays - 1);
        var thresholds = ThresholdsOf(options.Value.Insights);

        // the people the rules read: active employees of the business (admins and super admins log no hours)
        var people = (await payroll.PeopleAsync([domain], false, domain, null, today, cancellationToken))
            .Where(u => u.Status == UserStatus.Active && u.RoleCode == RoleCodes.Employee)
            .Where(u => query.TeamId is null || u.TeamId == query.TeamId)
            .Where(u => query.UserId is null || u.Id == query.UserId)
            .ToList();

        var open = (await projects.MatchingAsync(
                new ProjectSearch([domain], null, null, null, null, domain, 1, 1, CountTotal: false, ExcludeArchived: true), cancellationToken))
            .Where(p => p.Status is ProjectStatus.Active or ProjectStatus.Hold)
            .ToDictionary(p => p.Id);
        var assigned = people.Count == 0
            ? new Dictionary<long, Assigned>()
            : AssignedOf(await requirements.OpenDueByAsync(domain, aheadTo, cancellationToken), today);
        var inMeetings = people.Count == 0
            ? new Dictionary<long, WorkloadMeetingsResponse>()
            : await MeetingsAsync(people, domain, today, cancellationToken);

        var rows = domain == DomainCodes.Design
            ? await DesignAsync(people, today, aheadTo, open, assigned, thresholds, cancellationToken)
            : await SitesAsync(people, aheadTo, open, assigned, thresholds, cancellationToken);
        var ranks = WorkloadRules.RoomRanks(rows.Select(r => (r.User.Id, NameOf(r.User), r.Reading)));

        var listed = rows
            .OrderBy(r => r.Reading.Level)
            .ThenByDescending(r => ranks[r.User.Id])
            .Select(r => new WorkloadPersonResponse(
                r.User.Id,
                NameOf(r.User),
                r.User.PhotoFileId,
                r.User.TeamId,
                r.User.Team?.Name,
                r.Reading.Level,
                ranks[r.User.Id],
                r.Hours,
                r.Projects,
                RequirementsOf(assigned.GetValueOrDefault(r.User.Id)),
                inMeetings.GetValueOrDefault(r.User.Id) ?? new WorkloadMeetingsResponse(0, 0),
                r.Away,
                r.Reading.Signs.Select(ToResponse).ToList(),
                r.Reading.Room.Select(ToResponse).ToList(),
                r.Reading.Caveats.Select(ToResponse).ToList()))
            .ToList();

        var design = domain == DomainCodes.Design;
        return new WorkloadResponse(
            domain,
            today,
            design ? today.AddDays(-WorkloadRules.LookBackDays) : null,
            design ? today.AddDays(-1) : null,
            aheadTo,
            new WorkloadCountsResponse(
                listed.Count(p => p.Level == WorkloadLevel.Overloaded),
                listed.Count(p => p.Level == WorkloadLevel.Busy),
                listed.Count(p => p.Level == WorkloadLevel.Steady),
                listed.Count(p => p.Level == WorkloadLevel.HasRoom)),
            listed,
            BasisOf(design, thresholds));
    }

    /// <summary>Design employees: their hours, the open projects they worked on, their requirements and time off.</summary>
    private async Task<IReadOnlyList<Row>> DesignAsync(
        IReadOnlyList<User> people,
        DateOnly today,
        DateOnly aheadTo,
        IReadOnlyDictionary<long, Project> open,
        IReadOnlyDictionary<long, Assigned> assigned,
        WorkloadRules.Thresholds thresholds,
        CancellationToken cancellationToken)
    {
        if (people.Count == 0)
        {
            return [];
        }

        // hours over the 4 weeks to yesterday, from each month those days touch
        var hoursFrom = today.AddDays(-WorkloadRules.LookBackDays);
        var hoursTo = today.AddDays(-1);
        var months = new[] { WorkStats.MonthStartOf(hoursFrom), WorkStats.MonthStartOf(hoursTo) }.Distinct().ToList();
        var inputs = (await payrollInputs.ForAsync(people, months, cancellationToken)).ToLookup(m => m.User.Id, m => m.Input);

        // the open projects each person logged on in the last 2 weeks, most minutes first
        var spreadFrom = today.AddDays(-(WorkloadRules.SpreadDays - 1));
        var work = await entries.RowsAsync(
            new WorkEntrySearch(From: clock.CompanyDayStartUtc(spreadFrom), To: clock.CompanyDayStartUtc(today.AddDays(1))), cancellationToken);
        var worked = work
            .Where(w => open.ContainsKey(w.ProjectId))
            .GroupBy(w => w.UserId)
            .ToDictionary(
                g => g.Key,
                g => g.GroupBy(w => w.ProjectId)
                    .Select(p => (ProjectId: p.Key, Minutes: p.Sum(w => w.Minutes)))
                    .OrderByDescending(p => p.Minutes)
                    .ThenBy(p => p.ProjectId)
                    .ToList());

        var away = await AwayAsync(people, today, aheadTo, cancellationToken);
        var rows = new List<Row>();
        foreach (var person in people)
        {
            var hours = NotLoggingRules.HoursOf(hoursFrom, hoursTo, inputs[person.Id]);
            var projectRows = (worked.GetValueOrDefault(person.Id) ?? [])
                .Select(p => (Project: open[p.ProjectId], p.Minutes))
                .Select(p => new WorkloadProjectResponse(
                    p.Project.Id, p.Project.Title, p.Project.Status, p.Project.TargetDate, IsDue(p.Project, aheadTo), p.Minutes))
                .ToList();
            var mine = assigned.GetValueOrDefault(person.Id);
            var off = away.GetValueOrDefault(person.Id);
            var reading = WorkloadRules.Design(
                new WorkloadRules.DesignFacts(
                    hours.Logged,
                    hours.Expected,
                    hours.Overtime,
                    projectRows.Count,
                    mine?.Overdue ?? 0,
                    mine?.DueSoon ?? 0,
                    projectRows.Count(p => p.Due),
                    off is null ? null : new WorkloadRules.Away(off.FirstDay, off.LastDay, off.WorkingDays)),
                thresholds);
            rows.Add(new Row(
                person,
                reading,
                new WorkloadHoursResponse(hours.Logged, hours.Expected, hours.Overtime, reading.Pace),
                projectRows,
                off));
        }

        return rows;
    }

    /// <summary>Site staff: the open sites they oversee (only active ones count) and their requirements.</summary>
    private async Task<IReadOnlyList<Row>> SitesAsync(
        IReadOnlyList<User> people,
        DateOnly aheadTo,
        IReadOnlyDictionary<long, Project> open,
        IReadOnlyDictionary<long, Assigned> assigned,
        WorkloadRules.Thresholds thresholds,
        CancellationToken cancellationToken)
    {
        if (people.Count == 0)
        {
            return [];
        }

        var staff = open.Count == 0 ? [] : await siteTeam.StaffAsync(open.Keys.ToList(), cancellationToken);
        var sitesOf = staff.GroupBy(s => s.UserId).ToDictionary(g => g.Key, g => g.Select(s => open[s.ProjectId]).ToList());
        var rows = new List<Row>();
        foreach (var person in people)
        {
            var sites = (sitesOf.GetValueOrDefault(person.Id) ?? [])
                .OrderBy(p => p.Status != ProjectStatus.Active)
                .ThenBy(p => p.TargetDate is null)
                .ThenBy(p => p.TargetDate)
                .ThenBy(p => p.Title, StringComparer.OrdinalIgnoreCase)
                .Select(p => new WorkloadProjectResponse(
                    p.Id, p.Title, p.Status, p.TargetDate, p.Status == ProjectStatus.Active && IsDue(p, aheadTo), null))
                .ToList();
            var mine = assigned.GetValueOrDefault(person.Id);
            var reading = WorkloadRules.Site(
                new WorkloadRules.SiteFacts(
                    sites.Count(s => s.Status == ProjectStatus.Active),
                    mine?.Overdue ?? 0,
                    mine?.DueSoon ?? 0,
                    sites.Count(s => s.Due),
                    null),
                thresholds);
            rows.Add(new Row(person, reading, null, sites, null));
        }

        return rows;
    }

    /// <summary>Each person's granted time off in the next 2 weeks, with how many of its days are their working days.</summary>
    private async Task<IReadOnlyDictionary<long, WorkloadAwayResponse>> AwayAsync(
        IReadOnlyList<User> people, DateOnly today, DateOnly aheadTo, CancellationToken cancellationToken)
    {
        var granted = await timeOff.GrantedAsync(people.Select(p => p.Id).ToList(), today, aheadTo, cancellationToken);
        if (granted.Count == 0)
        {
            return new Dictionary<long, WorkloadAwayResponse>();
        }

        var calendars = await payrollInputs.CalendarsAsync(granted.Select(g => g.UserId).Distinct().ToList(), cancellationToken);
        var away = new Dictionary<long, WorkloadAwayResponse>();
        foreach (var person in granted.GroupBy(g => g.UserId))
        {
            var days = TimeOffRules.DaysBetween(today, aheadTo).Where(d => person.Any(g => g.Period.IsOff(d))).ToList();
            if (days.Count == 0)
            {
                continue;
            }

            var calendar = calendars[person.Key];
            away[person.Key] = new WorkloadAwayResponse(
                days[0], days[^1], days.Count(d => calendar.WorkingHoursOn(d) is not null), days[0] == today);
        }

        return away;
    }

    /// <summary>How many meetings each person is in over the next 7 days, and their minutes.</summary>
    private async Task<IReadOnlyDictionary<long, WorkloadMeetingsResponse>> MeetingsAsync(
        IReadOnlyList<User> people, string domain, DateOnly today, CancellationToken cancellationToken)
        => (await meetings.AttendingAsync(
                people.Select(p => p.Id).ToList(),
                domain,
                clock.CompanyDayStartUtc(today),
                clock.CompanyDayStartUtc(today.AddDays(WorkloadRules.MeetingDays)),
                cancellationToken))
            .GroupBy(m => m.UserId)
            .ToDictionary(
                g => g.Key,
                g => new WorkloadMeetingsResponse(g.Count(), g.Sum(m => (int)Math.Round((m.EndsAt - m.StartsAt).TotalMinutes))));

    /// <summary>Each assignee's overdue requirements, those due today or in the 13 days after, and the soonest of those.</summary>
    private static Dictionary<long, Assigned> AssignedOf(IEnumerable<ProjectRequirement> due, DateOnly today)
        => due
            .SelectMany(r => r.Assignees.Select(a => (a.UserId, Deadline: r.Deadline!.Value)))
            .GroupBy(x => x.UserId)
            .ToDictionary(
                g => g.Key,
                g =>
                {
                    var soon = g.Where(x => x.Deadline >= today).Select(x => x.Deadline).ToList();
                    return new Assigned(g.Count(x => x.Deadline < today), soon.Count, soon.Count > 0 ? soon.Min() : null);
                });

    private static WorkloadRequirementsResponse RequirementsOf(Assigned? assigned)
        => new(assigned?.Overdue ?? 0, assigned?.DueSoon ?? 0, assigned?.Next);

    /// <summary>Its target date is within the next 2 weeks, or already past.</summary>
    private static bool IsDue(Project project, DateOnly aheadTo) => project.TargetDate is { } target && target <= aheadTo;

    private static WorkloadSignResponse ToResponse(WorkloadRules.Sign s) => new(s.Kind, s.Hard, s.Fact, s.Rule);

    private static string NameOf(User user) => PersonName.Of(user.FirstName, user.LastName, user.Email);

    private static WorkloadRules.Thresholds ThresholdsOf(ProtonInsightOptions o)
        => new(o.LoadOvertimeHours, o.LoadDueRequirements, o.LoadDueProjects, o.LoadSpreadProjects, o.LoadManySites, o.LoadSites,
            o.LoadRoomPacePct, o.LoadAwayWorkingDays);

    private static InsightBasisResponse BasisOf(bool design, WorkloadRules.Thresholds t)
    {
        var levels = "Overloaded: a hard sign, or two signs or more. Busy: one sign. Has room: no sign, and room shown. Steady: the rest.";
        var ranking = "Room rank: has room, steady, busy, overloaded; then fewer signs, not away for long soon, the lowest pace (none last), " +
                      "the fewest things due, the fewest projects or sites, and name.";
        var deadlines = $"Due soon: {WorkloadRules.DueRule(t, design ? "projects" : "sites")}. Overdue: {WorkloadRules.OverdueRule}.";
        return design
            ? new InsightBasisResponse(
                "Each Design employee's hours over the 4 weeks to yesterday, from the hours ledger's calculators, and what is ahead of " +
                "them: their open requirements, the open projects they worked on in the last 2 weeks and their target dates, the " +
                "meetings they are in over the next 7 days and their time off in the next 2 weeks. A level comes only from the signs that fired.",
                [
                    levels,
                    $"Overtime: {WorkloadRules.OvertimeRule(t)}.",
                    deadlines,
                    $"Spread: {WorkloadRules.SpreadRule(t)}.",
                    $"Room: {WorkloadRules.UnderHoursRule(t)}; or {WorkloadRules.FewProjectsRule}.",
                    $"Away: {WorkloadRules.AwayRule(t)}.",
                    $"Pace is logged ÷ what there was to log (expected hours less excused days and time off); {WorkloadRules.LimitedHistoryRule}.",
                    ranking,
                ],
                [
                    "Admins and super admins: on fixed salaries, they log no hours and aren't read.",
                    "Pay: never part of workload.",
                    "Excused minutes (not whole days) stay in the hours there were to log.",
                    "Meetings are shown, never counted as a sign.",
                ])
            : new InsightBasisResponse(
                "Each site staff member's active sites and their target dates (sites on hold are listed, not counted), their open " +
                "requirements, and the meetings they are in over the next 7 days. A level comes only from the signs that fired.",
                [
                    levels,
                    $"Sites: {WorkloadRules.ManySitesRule(t)}; {WorkloadRules.SitesRule(t)}.",
                    deadlines,
                    $"Room: {WorkloadRules.FewSitesRule}.",
                    ranking,
                ],
                [
                    "Admins and super admins: their load isn't read.",
                    "Hours: site staff log none, so there is no pace or overtime.",
                    "Daily logs, labour and site expenses: what someone records says nothing about their load.",
                    "Pay: never part of workload.",
                    "Meetings are shown, never counted as a sign.",
                ]);
    }
}
