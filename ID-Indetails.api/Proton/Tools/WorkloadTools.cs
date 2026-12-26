using System.ComponentModel;
using ID_Indetails.api.Business.Proton;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Controllers;
using ID_Indetails.api.DTO.Request.Reports;
using ID_Indetails.api.DTO.Response.Reports;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Proton.Actions;
using ID_Indetails.api.Proton.Ui;
using ID_Indetails.api.Services.Reports.Abstraction;

namespace ID_Indetails.api.Proton.Tools;

public sealed record WorkloadInput
{
    [Description("design or execution. May be left out only when the user sees one of them.")]
    public ProtonDomain? Domain { get; init; }

    [Description("Only this department's people (its id from list_teams or get_person).")]
    public long? DepartmentId { get; init; }

    [Description("Only this person (their id from find): for \"is Rami stretched?\". Nobody comes back for someone workload doesn't cover.")]
    public long? PersonId { get; init; }
}

/// <param name="Hard">Makes them overloaded on its own.</param>
/// <param name="Fact">What was measured: quote it.</param>
/// <param name="Rule">The rule that fired: say it with the fact.</param>
public sealed record WorkloadSign(WorkloadSignKind Kind, bool Hard, string Fact, string Rule);

/// <summary>A Design employee's last 4 weeks, to yesterday. Hours only, never pay.</summary>
/// <param name="HoursToLog">Expected hours less excused days and time off: what there was to log.</param>
/// <param name="PacePct">Logged ÷ hours to log, a whole percentage; empty with under 40 hours to log.</param>
public sealed record WorkloadHours(decimal LoggedHours, decimal HoursToLog, decimal OvertimeHours, int? PacePct);

/// <param name="Due">Its target date is in the next 2 weeks or already past.</param>
/// <param name="HoursLast2Weeks">Their hours on it in the last 2 weeks (Design); empty for a site.</param>
public sealed record WorkloadProjectRow(long ProjectId, string Title, ProjectStatus Status, DateOnly? TargetDate, bool Due, decimal? HoursLast2Weeks);

/// <param name="WorkingDays">How many of the days off are their working days.</param>
public sealed record WorkloadAwayRow(DateOnly FirstDay, DateOnly LastDay, int WorkingDays, bool OffToday);

/// <summary>One person's workload. Hours only for Design employees; never pay or money.</summary>
/// <param name="RoomRank">1 is the most room, by the order in the note.</param>
/// <param name="Projects">Design: the open projects they worked on in the last 2 weeks (at most 5). Execution: the sites they oversee.</param>
/// <param name="MoreProjects">How many more projects there are than are listed.</param>
/// <param name="RequirementsDueSoon">Their open requirements due today or in the 13 days after.</param>
/// <param name="MeetingsNext7Days">Meetings they are in (invited or attending) from today to 6 days ahead: shown, never a sign.</param>
/// <param name="Signs">Signs of load, hard ones first.</param>
/// <param name="Room">What shows room; empty unless the level is has_room.</param>
/// <param name="Caveats">What holds room back, or keeps their hours from saying anything.</param>
public sealed record WorkloadPersonRow(
    long UserId,
    string Name,
    string? Department,
    WorkloadLevel Level,
    int RoomRank,
    WorkloadHours? Hours,
    IReadOnlyList<WorkloadProjectRow> Projects,
    int MoreProjects,
    int OverdueRequirements,
    int RequirementsDueSoon,
    DateOnly? NextDeadline,
    int MeetingsNext7Days,
    decimal MeetingHoursNext7Days,
    WorkloadAwayRow? Away,
    IReadOnlyList<WorkloadSign> Signs,
    IReadOnlyList<WorkloadSign> Room,
    IReadOnlyList<WorkloadSign> Caveats);

/// <summary>A business's workload, as GET /api/reports/workload/{domain} returns it.</summary>
/// <param name="HoursFrom">Design: the first of the 4 weeks hours are read over; empty for Execution.</param>
/// <param name="HoursTo">Design: their last day, yesterday; empty for Execution.</param>
/// <param name="AheadTo">The last day looked ahead to.</param>
/// <param name="People">Most loaded first.</param>
public sealed record TeamWorkload(
    string Domain,
    DateOnly Today,
    DateOnly? HoursFrom,
    DateOnly? HoursTo,
    DateOnly AheadTo,
    int Overloaded,
    int Busy,
    int Steady,
    int HasRoom,
    IReadOnlyList<WorkloadPersonRow> People,
    string Note);

/// <summary>
/// Who of a business is overloaded and who has room, each from stated rules with its facts: Design employees by their
/// hours over the last 4 weeks and what is ahead of them, site staff by the sites they oversee. It reads everyone's
/// hours ledger, so it is heavy. Hours only: never pay, a rate or cost.
/// </summary>
public sealed class AnalyzeTeamWorkloadTool(IWorkloadService workload) : ProtonReadTool<WorkloadInput>
{
    public const int MaxProjectsPerPerson = 5;

    public override string Name => "analyze_team_workload";

    public override string Description =>
        "Who is overloaded and who has room, in Design or Execution, worked out by rules: each person's level (overloaded, busy, " +
        "steady, has_room), the signs that fired with their facts and rules, what shows room, and a room rank (1 = most room). " +
        "Design employees: their hours over the last 4 weeks (logged, hours to log, overtime, pace), the open projects they " +
        "worked on in the last 2 weeks with target dates, their requirements overdue and due in the next 2 weeks, meetings in " +
        "the next 7 days and time off ahead. Site staff: the sites they oversee and what is due. Optionally one department or " +
        "one person. Hours only, never pay. Admins and super admins aren't read. Use it for \"who is overloaded\", \"who has " +
        "room for a new project\", \"is Rami stretched\", \"who should take this on\".";

    public override bool Heavy => true;

    public override bool Analyzes => true;

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.Of<ReportsController>(nameof(ReportsController.Workload));

    protected override ProtonShown ShownOf(WorkloadInput input, ProtonToolOutput output, ProtonToolContext context)
        => ProtonShown.On(ProtonResultPlace.OnPage(
            ProtonPage.Workload, context.DomainOf(input.Domain), spot: ProtonSpot.WorkloadPeople, rowId: input.PersonId))
            .NearWhen(input.DepartmentId is not null, ProtonShown.WithoutFilter);

    protected override async Task<ProtonToolOutput> RunAsync(WorkloadInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var domain = context.DomainOf(input.Domain);
        var query = new WorkloadQuery { TeamId = input.DepartmentId, UserId = input.PersonId };
        await context.ValidateAsync(query, cancellationToken);
        var w = await workload.ReadAsync(domain, query, cancellationToken);
        var design = w.Domain == DomainCodes.Design;
        var result = new TeamWorkload(
            w.Domain,
            w.Today,
            w.HoursFrom,
            w.HoursTo,
            w.AheadTo,
            w.Counts.Overloaded,
            w.Counts.Busy,
            w.Counts.Steady,
            w.Counts.HasRoom,
            w.People.Select(RowOf).ToList(),
            "Each level comes from rules, never a score: overloaded is a hard sign or two signs, busy one sign, has_room no sign " +
            "with room shown, steady the rest. Say a level with its signs' facts and rules, in the tool's words. Room rank 1 is " +
            "the most room: has room, steady, busy, overloaded; then fewer signs, not away soon, the lowest pace, the fewest " +
            "things due, the fewest projects or sites. Asked who should take new work, recommend one person from the rank (in " +
            "the department asked about), with why, the trade-off and what would change your mind. Logging under the hours " +
            "there were may mean room or hours not logged: say both. Someone away soon is never said to have room. Meetings " +
            "are shown, never a sign. It says how much is on someone's plate, never how well they work: never call anyone " +
            "lazy, slow or unproductive, never rank people as better or worse, never link it to pay, and never advise on " +
            "anyone's employment or pay." +
            (design ? " This is Design employees' hours to yesterday; admins and super admins log no hours and aren't read."
                : " Site staff log no hours: their load is their sites and what is due; admins aren't read."));

        var period = new DayRange(w.HoursFrom ?? w.Today, w.AheadTo);
        var refs = w.People.Select(p => new ProtonRef(ProtonRefType.Person, p.UserId, p.Name, w.Domain))
            .Concat(w.People.SelectMany(p => p.Projects.Take(MaxProjectsPerPerson))
                .Select(x => new ProtonRef(ProtonRefType.Project, x.ProjectId, x.Title, w.Domain)))
            .Distinct()
            .ToList();
        var name = ProtonInsights.DomainName(w.Domain);
        return new ProtonToolOutput(result, refs, period)
        {
            Basis = ProtonInsights.Basis(
                $"{name} workload", period, false,
                design ? "Design employees: hours over the 4 weeks to yesterday, and the next 2 weeks" : "Execution site staff: their sites and the next 2 weeks",
                w.Basis,
                w.People.SelectMany(p => p.Signs.Concat(p.Room).Concat(p.Caveats)).Select(s => s.Rule)),
            Datasets = Datasets(w, period),
        };
    }

    private static WorkloadPersonRow RowOf(WorkloadPersonResponse p)
        => new(
            p.UserId,
            p.Name,
            p.Department,
            p.Level,
            p.RoomRank,
            p.Hours is { } h
                ? new WorkloadHours(ProtonText.Hours(h.LoggedMinutes), ProtonText.Hours(h.AvailableMinutes), ProtonText.Hours(h.OvertimeMinutes), ProtonAnalysis.Pct(h.Pace))
                : null,
            p.Projects.Take(MaxProjectsPerPerson)
                .Select(x => new WorkloadProjectRow(x.ProjectId, x.Title, x.Status, x.TargetDate, x.Due, x.Minutes is { } m ? ProtonText.Hours(m) : null))
                .ToList(),
            Math.Max(0, p.Projects.Count - MaxProjectsPerPerson),
            p.Requirements.Overdue,
            p.Requirements.DueSoon,
            p.Requirements.NextDeadline,
            p.Meetings.Count,
            ProtonText.Hours(p.Meetings.Minutes),
            p.Away is { } a ? new WorkloadAwayRow(a.FirstDay, a.LastDay, a.WorkingDays, a.OffToday) : null,
            p.Signs.Select(SignOf).ToList(),
            p.Room.Select(SignOf).ToList(),
            p.Caveats.Select(SignOf).ToList());

    private static WorkloadSign SignOf(WorkloadSignResponse s) => new(s.Kind, s.Hard, s.Fact, s.Rule);

    /// <summary>Each person's level and the figures behind it, as a table. Hours only.</summary>
    private static IReadOnlyList<ProtonDataset> Datasets(WorkloadResponse w, DayRange period)
    {
        var design = w.Domain == DomainCodes.Design;
        var name = ProtonInsights.DomainName(w.Domain);
        var columns = new List<ProtonColumn>
        {
            ProtonDatasets.Label("person", "Person"),
            ProtonDatasets.Label("department", "Department"),
            ProtonDatasets.Label("level", "Level"),
        };
        if (design)
        {
            columns.Add(ProtonDatasets.Figure("overtime", "Overtime, 4 weeks", ProtonUnit.Hours));
            columns.Add(ProtonDatasets.Figure("pace", "Pace", ProtonUnit.Percent));
        }
        else
        {
            columns.Add(ProtonDatasets.Figure("sites", "Active sites", ProtonUnit.Count));
        }

        columns.Add(ProtonDatasets.Figure("due", "Due in 2 weeks", ProtonUnit.Count));
        columns.Add(ProtonDatasets.Figure("room_rank", "Room rank", ProtonUnit.Count));

        var rows = w.People.Take(ProtonDatasets.MaxRows).Select(p =>
        {
            var cells = new List<ProtonCell>
            {
                ProtonCell.Of(p.Name),
                ProtonCell.Of(p.Department ?? "No department"),
                ProtonCell.Of(LevelName(p.Level)),
            };
            if (design)
            {
                cells.Add(ProtonCell.Of(p.Hours is { } h ? ProtonText.Hours(h.OvertimeMinutes) : null));
                cells.Add(ProtonCell.Of(ProtonAnalysis.Pct(p.Hours?.Pace)));
            }
            else
            {
                cells.Add(ProtonCell.Of(p.Projects.Count(x => x.Status == ProjectStatus.Active)));
            }

            cells.Add(ProtonCell.Of(p.Requirements.DueSoon + p.Projects.Count(x => x.Due)));
            cells.Add(ProtonCell.Of(p.RoomRank));
            return ProtonDatasets.Row(new ProtonRef(ProtonRefType.Person, p.UserId, p.Name, w.Domain), [.. cells]);
        }).ToList();

        var notes = new List<string> { "Most loaded first. Levels come from rules; room rank 1 is the most room. Hours only, never pay." };
        if (design)
        {
            notes.Add("Overtime and pace are over the 4 weeks to yesterday; pace is logged ÷ the hours there were to log.");
        }

        return ProtonDatasets.WithRows(new ProtonDataset(
            $"{name}: workload by person", columns, rows, ProtonDatasets.Period(period), w.People.Count, Notes: notes));
    }

    private static string LevelName(WorkloadLevel level) => level switch
    {
        WorkloadLevel.Overloaded => "Overloaded",
        WorkloadLevel.Busy => "Busy",
        WorkloadLevel.Steady => "Steady",
        _ => "Has room",
    };
}
