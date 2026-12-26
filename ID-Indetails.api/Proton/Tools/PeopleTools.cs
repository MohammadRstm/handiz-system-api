using System.ComponentModel;
using ID_Indetails.api.Business.Proton;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Controllers;
using ID_Indetails.api.DTO.Request.Employees;
using ID_Indetails.api.DTO.Request.Payroll;
using ID_Indetails.api.DTO.Request.WorkEntries;
using ID_Indetails.api.DTO.Response.WorkEntries;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Proton.Actions;
using ID_Indetails.api.Proton.Ui;
using ID_Indetails.api.Services.Common.Abstraction;
using ID_Indetails.api.Services.Employees.Abstraction;
using ID_Indetails.api.Services.Payroll.Abstraction;
using ID_Indetails.api.Services.Teams.Abstraction;
using ID_Indetails.api.Services.WorkEntries.Abstraction;
using ID_Indetails.api.Services.WorkEntries.Implementation;

namespace ID_Indetails.api.Proton.Tools;

public sealed record PersonIdInput
{
    public required long UserId { get; init; }
}

public sealed record PersonCard(
    long Id,
    string Name,
    string Email,
    string? Phone,
    string Role,
    string? Domain,
    string? Team,
    string? Position,
    UserStatus Status,
    DateOnly? JoinedOn,
    DateOnly? LeftOn,
    DateTime? LastSeenAt,
    bool Online);

/// <summary>A person's profile, as GET /api/employees/{id} returns it, without their pay.</summary>
public sealed class GetPersonTool(IEmployeeService employees) : ProtonReadTool<PersonIdInput>
{
    public override string Name => "get_person";

    public override string Description => "A person's profile: role, domain, department, position, status, contact details, when they joined.";

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.Of<EmployeesController>(nameof(EmployeesController.Get));

    protected override ProtonShown ShownOf(PersonIdInput input, ProtonToolOutput output, ProtonToolContext context)
        => ProtonShown.On(ProtonResultPlace.Of(ProtonRefType.Person, input.UserId));

    protected override async Task<ProtonToolOutput> RunAsync(PersonIdInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var e = await employees.GetAsync(input.UserId, cancellationToken);
        var name = $"{e.FirstName} {e.LastName}".Trim();
        return ProtonToolOutput.Of(
            new PersonCard(e.Id, name, e.Email, e.Phone, e.Role, e.Domain, e.Team?.Name, e.Position, e.Status,
                e.JoinedOn, e.LeftOn, e.LastSeenAt, e.Online),
            new ProtonRef(ProtonRefType.Person, e.Id, name, e.Domain));
    }
}

public sealed record PersonWorkInput
{
    public required long UserId { get; init; }

    [Description("The period for the per-project breakdown. Default this_month.")]
    public ProtonPeriod? Period { get; init; }

    public DateOnly? From { get; init; }

    public DateOnly? To { get; init; }
}

public sealed record PersonProjectHours(long ProjectId, string Title, ProjectStatus Status, decimal Hours, decimal OvertimeHours, int Entries, DateTime LastWorkAt);

public sealed record PersonDay(DateOnly Day, decimal Hours);

public sealed record PersonWork(
    long UserId,
    string Name,
    DateOnly From,
    DateOnly To,
    IReadOnlyList<PersonProjectHours> ProjectsInPeriod,
    decimal TodayHours,
    IReadOnlyList<PersonDay> ThisWeekByDay,
    decimal ThisWeekHours,
    decimal LastWeekHours,
    decimal ThisMonthHours,
    decimal ThisQuarterHours,
    decimal AllTimeHours,
    DateOnly? FirstEntryDay,
    string Note);

/// <summary>One person's logged hours, as GET /api/employees/{id}/work-summary returns them. Design only.</summary>
public sealed class GetPersonWorkTool(IMyWorkService myWork) : ProtonReadTool<PersonWorkInput>
{
    public override string Name => "get_person_work";

    public override string Description =>
        "One person's hours: which projects they worked on in a period and how long, plus this week by day, last " +
        "week, this month and quarter. Design only.";

    public override string? OnlyInDomain => DomainCodes.Design;

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.Of<EmployeeWorkController>(nameof(EmployeeWorkController.Summary));

    protected override ProtonShown ShownOf(PersonWorkInput input, ProtonToolOutput output, ProtonToolContext context)
        => ProtonShown.On(ProtonResultPlace.ForDays(
            ProtonPage.Reports, output.Period, tab: ProtonPageTab.Overview, spot: ProtonSpot.ReportsBreakdown, personId: input.UserId));

    protected override async Task<ProtonToolOutput> RunAsync(PersonWorkInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var range = context.Period(input.Period, input.From, input.To, ProtonPeriod.ThisMonth);
        var query = new WorkSummaryQuery { From = range.From, To = range.To };
        await context.ValidateAsync(query, cancellationToken);
        var s = await myWork.SummaryForPersonAsync(input.UserId, query, cancellationToken);

        var projects = s.ByProject
            .Select(p => new PersonProjectHours(p.ProjectId, p.Title, p.Status, ProtonText.Hours(p.Minutes), ProtonText.Hours(p.OvertimeMinutes), p.Entries, p.LastStartedAt))
            .ToList();
        var work = new PersonWork(
            s.Person.Id, s.Person.Name, range.From, range.To, projects,
            ProtonText.Hours(s.TodayMinutes),
            s.Week.Select(d => new PersonDay(d.Day, ProtonText.Hours(d.Minutes))).ToList(),
            ProtonText.Hours(s.ThisWeekMinutes), ProtonText.Hours(s.LastWeekMinutes), ProtonText.Hours(s.ThisMonthMinutes),
            ProtonText.Hours(s.ThisQuarterMinutes), ProtonText.Hours(s.TotalMinutes), s.FirstEntryDay,
            "Admins and super admins don't log hours, so they have none.");
        return new ProtonToolOutput(
            work,
            [new ProtonRef(ProtonRefType.Person, s.Person.Id, s.Person.Name), .. projects.Select(p => new ProtonRef(ProtonRefType.Project, p.ProjectId, p.Title, DomainCodes.Design))],
            range)
        {
            Datasets = Datasets(s, projects, range),
        };
    }

    /// <summary>The person's hours as tables: the last weeks, the last twelve months, and by project in the period.</summary>
    private static IReadOnlyList<ProtonDataset> Datasets(WorkSummaryResponse s, IReadOnlyList<PersonProjectHours> projects, DayRange range)
    {
        var name = s.Person.Name;
        var weekly = s.Weekly.Count == 0 ? null : ProtonDatasets.Weeks(
            $"{name}: hours by week", s.Weekly.Select(w => (w.WeekStart, ProtonText.Hours(w.Minutes), w.Entries)).ToList(), s.Weekly[0].WeekStart, s.Today, s.Today);
        var monthly = ProtonDatasets.Months(
            $"{name}: hours by month", ProtonDatasets.ByMonth(s.Daily.Select(d => (d.Day, d.Minutes)), s.Today.AddDays(-MyWorkService.DailyDays + 1), s.Today), s.Today);
        var byProject = new ProtonDataset(
            $"{name}: hours by project",
            [ProtonDatasets.Label("project", "Project"), ProtonDatasets.Figure("hours", "Hours", ProtonUnit.Hours),
                ProtonDatasets.Figure("overtime", "Overtime hours", ProtonUnit.Hours), ProtonDatasets.Figure("entries", "Entries", ProtonUnit.Count)],
            projects.Take(ProtonDatasets.MaxRows).Select(p => ProtonDatasets.Row(
                new ProtonRef(ProtonRefType.Project, p.ProjectId, p.Title, DomainCodes.Design),
                ProtonCell.Of(p.Title), ProtonCell.Of(p.Hours), ProtonCell.Of(p.OvertimeHours), ProtonCell.Of(p.Entries))).ToList(),
            ProtonDatasets.Period(range),
            projects.Count,
            PartsOfWhole: true);
        return ProtonDatasets.WithRows(weekly, monthly, byProject);
    }
}

public enum PeopleSort
{
    MostThisWeek,
    MostLast30Days,
    LongestWithoutLogging,
    Name,
}

public sealed record PeopleActivityInput
{
    public long? TeamId { get; init; }

    [Description("Name, email or position words.")]
    public string? Search { get; init; }

    [Description("Only people who logged nothing in this many days (or never).")]
    public int? InactiveForDays { get; init; }

    public PeopleSort? Sort { get; init; }

    [Description("Rows to return, 1 to 40 (default 25).")]
    public int? Limit { get; init; }
}

public sealed record PersonActivityRow(
    long Id,
    string Name,
    string? Position,
    string? Team,
    string Role,
    UserStatus Status,
    decimal ThisWeekHours,
    decimal Last30DaysHours,
    decimal ThisQuarterHours,
    decimal OvertimeHoursThisMonth,
    DateTime? LastLoggedAt,
    ProtonNamed? FocusProject,
    bool Online,
    DateTime? LastSeenAt);

public sealed record PeopleActivity(int Total, int Shown, IReadOnlyList<PersonActivityRow> People);

/// <summary>Everyone's recent logging, as GET /api/work/people returns it, without rates or labour cost. Design only.</summary>
public sealed class ListPeopleActivityTool(IWorkInsightsService insights, IClock clock) : ProtonReadTool<PeopleActivityInput>
{
    public override string Name => "list_people_activity";

    public override string Description =>
        "Design people and their recent logging: hours this week, last 30 days and this quarter, when they last " +
        "logged, their main project of the last two weeks, and whether they are online now and when they were last " +
        "seen in the app. Use it for 'who hasn't logged recently' and workloads.";

    public override string? OnlyInDomain => DomainCodes.Design;

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.Of<WorkInsightsController>(nameof(WorkInsightsController.People));

    protected override ProtonShown ShownOf(PeopleActivityInput input, ProtonToolOutput output, ProtonToolContext context)
        => ProtonShown.On(ProtonResultPlace.OnPage(ProtonPage.People, DomainCodes.Design, spot: ProtonSpot.PeopleList))
            .NearWhen(input.Search is not null || input.TeamId is not null || input.InactiveForDays is not null, ProtonShown.WithoutFilter);

    protected override async Task<ProtonToolOutput> RunAsync(PeopleActivityInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        if (input.InactiveForDays is < 1 or > 365)
        {
            throw new ProtonToolInputException("inactive_for_days must be between 1 and 365.");
        }

        var query = new PeopleWorkQuery { TeamId = input.TeamId, Search = input.Search };
        await context.ValidateAsync(query, cancellationToken);
        var people = await insights.PeopleAsync(query, cancellationToken);

        var cutoff = context.Today.AddDays(-(input.InactiveForDays ?? 0));
        var matching = people
            .Where(p => p.Status != UserStatus.Deactivated)
            .Where(p => input.InactiveForDays is null || p.LastStartedAt is null || clock.ToCompanyDate(p.LastStartedAt.Value) < cutoff)
            .ToList();
        IEnumerable<DTO.Response.WorkEntries.PersonWorkResponse> sorted = (input.Sort ?? PeopleSort.MostThisWeek) switch
        {
            PeopleSort.MostLast30Days => matching.OrderByDescending(p => p.MinutesLast30Days),
            PeopleSort.LongestWithoutLogging => matching.OrderBy(p => p.LastStartedAt ?? DateTime.MinValue),
            PeopleSort.Name => matching.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase),
            _ => matching.OrderByDescending(p => p.WeekMinutes),
        };

        var rows = sorted.Take(ProtonText.Limit(input.Limit, 25, 40))
            .Select(p => new PersonActivityRow(
                p.Id, p.Name, p.Position, p.TeamName, p.Role, p.Status,
                ProtonText.Hours(p.WeekMinutes), ProtonText.Hours(p.MinutesLast30Days), ProtonText.Hours(p.QuarterMinutes),
                ProtonText.Hours(p.OvertimeMinutesThisMonth), p.LastStartedAt,
                p.Focus is { } f ? new ProtonNamed(f.ProjectId, f.Title) : null, p.Online, p.LastSeenAt))
            .ToList();
        return new ProtonToolOutput(
            new PeopleActivity(matching.Count, rows.Count, rows),
            rows.Select(r => new ProtonRef(ProtonRefType.Person, r.Id, r.Name, DomainCodes.Design)).ToList());
    }
}

public sealed record NoTeamsInput;

public sealed record TeamRow(long Id, string Name, string Domain, int Members);

/// <summary>The teams (departments) of the user's domains, as GET /api/teams returns them.</summary>
public sealed class ListTeamsTool(ITeamService teams) : ProtonReadTool<NoTeamsInput>
{
    public override string Name => "list_teams";

    public override string Description => "The departments of each business the user can see, with how many people are in each. A Design employee belongs to one.";

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.OfRuleBased<TeamsController>(nameof(TeamsController.List));

    protected override ProtonShown ShownOf(NoTeamsInput input, ProtonToolOutput output, ProtonToolContext context)
        => ProtonShown.On(ProtonResultPlace.OnCompanyTab(ProtonCompanyTab.Teams), ProtonResultPlace.InSettings(ProtonSettingsSection.Teams));

    protected override async Task<ProtonToolOutput> RunAsync(NoTeamsInput input, ProtonToolContext context, CancellationToken cancellationToken)
        => ProtonToolOutput.Of((await teams.ListAsync(cancellationToken)).Select(t => new TeamRow(t.Id, t.Name, t.Domain, t.MemberCount)).ToList());
}

public sealed record ListPeopleInput
{
    [Description("Name, email or position words; every word must match.")]
    public string? Search { get; init; }

    [Description("invited (not signed up yet), active or deactivated (left). Leave out for invited and active people.")]
    public UserStatus? Status { get; init; }

    [Description("super_admin, admin, employee or staff (support staff, who have no account).")]
    public string? Role { get; init; }

    [Description("Their home business: design, execution, website, social, talent or lead_search.")]
    public string? Domain { get; init; }

    [Description("A department's id, from list_teams.")]
    public long? TeamId { get; init; }

    [Description("The page of 50, from 1. Default 1.")]
    public int? Page { get; init; }
}

/// <param name="SignInEnded">A super admin ended their sessions; they can't sign in until it is restored.</param>
public sealed record PersonListRow(
    long Id,
    string Name,
    string Role,
    string? Domain,
    string? Team,
    string? Position,
    UserStatus Status,
    DateOnly? JoinedOn,
    DateOnly? LeftOn,
    bool Online,
    DateTime? LastSeenAt,
    bool SignInEnded);

/// <summary>
/// The people of the user's businesses, as GET /api/employees returns them (employee:view): filtered by status, role,
/// business or department, never with their pay.
/// </summary>
public sealed class ListPeopleTool(IEmployeeService employees) : ProtonReadTool<ListPeopleInput>
{
    public const int PageSize = 50;

    public override string Name => "list_people";

    public override string Description =>
        "The people of the businesses the user sees, 50 a page: name, role, business, department, position, status " +
        "(invited, active, deactivated), when they joined or left, whether they are online and when they were last " +
        "seen. Filter by status (deactivated for who left), role (staff for support staff), business, department or " +
        "name. Never their pay.";

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.Of<EmployeesController>(nameof(EmployeesController.List));

    protected override ProtonShown ShownOf(ListPeopleInput input, ProtonToolOutput output, ProtonToolContext context)
        => ProtonShown.On(input.Domain?.Trim().ToLowerInvariant() switch
        {
            DomainCodes.Design => ProtonResultPlace.OnPage(ProtonPage.People, DomainCodes.Design, spot: ProtonSpot.PeopleList),
            DomainCodes.Website => ProtonResultPlace.OnPage(ProtonPage.WebsiteStaff),
            DomainCodes.Social => ProtonResultPlace.OnPage(ProtonPage.SocialStaff),
            DomainCodes.Talent => ProtonResultPlace.OnPage(ProtonPage.TalentStaff),
            _ => ProtonResultPlace.OnCompanyTab(ProtonCompanyTab.People),
        }).NearWhen(input is not { Search: null, Status: null, Role: null, TeamId: null }, ProtonShown.WithoutFilter);

    protected override async Task<ProtonToolOutput> RunAsync(ListPeopleInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var query = new EmployeeListQuery
        {
            Search = string.IsNullOrWhiteSpace(input.Search) ? null : input.Search.Trim(),
            Status = input.Status,
            Role = string.IsNullOrWhiteSpace(input.Role) ? null : input.Role.Trim().ToLowerInvariant(),
            Domain = string.IsNullOrWhiteSpace(input.Domain) ? null : input.Domain.Trim().ToLowerInvariant(),
            TeamId = input.TeamId,
            Page = input.Page ?? 1,
            PageSize = PageSize,
        };
        await context.ValidateAsync(query, cancellationToken);
        var page = await employees.ListAsync(query, cancellationToken);
        var rows = page.Items.Select(p => new PersonListRow(
                p.Id, $"{p.FirstName} {p.LastName}".Trim() is { Length: > 0 } name ? name : p.Email, p.Role, p.Domain, p.Team?.Name, p.Position, p.Status, p.JoinedOn, p.LeftOn, p.Online, p.LastSeenAt,
                p.SessionsRevokedAt is not null))
            .ToList();
        return new ProtonToolOutput(
            new { page = query.Page, total = page.TotalCount, more = query.Page * PageSize < page.TotalCount, people = rows },
            rows.Select(r => new ProtonRef(ProtonRefType.Person, r.Id, r.Name, r.Domain)).ToList());
    }
}

public sealed record PersonOvertimeInput
{
    public required long UserId { get; init; }

    [Description("The month, YYYY-MM. Leave out for this month.")]
    public string? Month { get; init; }
}

public sealed record OvertimeDayRow(DateOnly Day, bool DayOff, int OvertimeMinutes, int Entries);

/// <param name="InProgress">The month isn't over yet.</param>
public sealed record PersonOvertimeRow(long UserId, DateOnly Month, bool InProgress, int OvertimeMinutes, int Entries, IReadOnlyList<OvertimeDayRow> Days);

/// <summary>
/// One person's overtime in a month, day by day, as GET /api/employees/{id}/overtime returns it (work_entry:view_all):
/// the minutes only, never which of it is paid. Design only.
/// </summary>
public sealed class GetPersonOvertimeTool(IMyTimeService myTime) : ProtonReadTool<PersonOvertimeInput>
{
    public override string Name => "get_person_overtime";

    public override string Description =>
        "One person's overtime in a month (this month by default), day by day: the minutes of overtime, whether the day " +
        "was a day off, and how many entries. It is everything logged outside their schedule, some of which may have made " +
        "up missing hours: which part, and what is paid, is pay information this never gives. Design only.";

    public override string? OnlyInDomain => DomainCodes.Design;

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.Of<EmployeeWorkController>(nameof(EmployeeWorkController.Overtime));

    protected override ProtonShown ShownOf(PersonOvertimeInput input, ProtonToolOutput output, ProtonToolContext context)
        => ProtonShown.On(ProtonResultPlace.Of(ProtonRefType.Person, input.UserId, spot: ProtonSpot.PersonOvertime))
            .NearWhen(output.Data is PersonOvertimeRow { InProgress: false }, "their page opens on this month");

    protected override async Task<ProtonToolOutput> RunAsync(PersonOvertimeInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var query = new SalaryMonthQuery { Month = string.IsNullOrWhiteSpace(input.Month) ? null : input.Month.Trim() };
        await context.ValidateAsync(query, cancellationToken);
        var o = await myTime.OvertimeForPersonAsync(input.UserId, query, cancellationToken);
        return ProtonToolOutput.Of(new PersonOvertimeRow(
            input.UserId, o.Month, o.InProgress, o.OvertimeMinutes, o.Entries,
            o.Days.Select(d => new OvertimeDayRow(d.Date, d.DayOff, d.OvertimeMinutes, d.Entries.Count)).ToList()));
    }
}
