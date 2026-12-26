using System.ComponentModel;
using ID_Indetails.api.Business.Proton;
using ID_Indetails.api.Business.WorkEntries;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Controllers;
using ID_Indetails.api.DTO.Request.Reports;
using ID_Indetails.api.DTO.Response.Reports;
using ID_Indetails.api.Proton.Actions;
using ID_Indetails.api.Proton.Analysis;
using ID_Indetails.api.Proton.Ui;
using ID_Indetails.api.Services.Reports.Abstraction;

namespace ID_Indetails.api.Proton.Tools;

public enum HoursGrouping
{
    None,
    Project,
    Person,
    Client,
    Department,
}

public sealed record AnalyzeHoursInput
{
    [Description("Default this_year. A custom period can be up to 3 years; all_time has everything.")]
    public ProtonPeriod? Period { get; init; }

    public DateOnly? From { get; init; }

    public DateOnly? To { get; init; }

    [Description("Everything ever logged; leave the period out.")]
    public bool AllTime { get; init; }

    [Description("What each row is. Default project.")]
    public HoursGrouping? GroupBy { get; init; }

    [Description("Splits each row again: e.g. group_by department, split_by project says which projects a department's hours went to. Default none.")]
    public HoursGrouping? SplitBy { get; init; }

    [Description("Follows the hours over time, in total and on each row. Default none.")]
    public ProtonInterval? Interval { get; init; }

    public long? ProjectId { get; init; }

    public long? PersonId { get; init; }

    public long? ClientId { get; init; }

    [Description("A department's id, from list_teams.")]
    public long? DepartmentId { get; init; }

    [Description("Rows to return, most hours first, 1 to 30 (default 15).")]
    public int? Limit { get; init; }
}

/// <param name="Whole">False when the period cuts it, or it is still running: not comparable with a whole one.</param>
public sealed record HoursSliceRow(string Interval, DateOnly From, DateOnly To, bool Whole, decimal Hours, int People, int Projects);

public sealed record HoursPart(long? Id, string Name, decimal Hours, int SharePct);

/// <param name="SharePct">Of all the hours read.</param>
/// <param name="ByInterval">The row's hours in each of <c>intervals</c>, in the same order.</param>
/// <param name="Split">Its hours by <c>split_by</c>, most first, at most 8.</param>
/// <param name="MoreParts">How many more parts there are than are listed.</param>
public sealed record HoursGroupRow(
    long? Id,
    string Name,
    decimal Hours,
    int SharePct,
    int People,
    int Projects,
    decimal OutsideScopeHours,
    DateOnly LastLogged,
    IReadOnlyList<decimal>? ByInterval,
    IReadOnlyList<HoursPart>? Split,
    int? MoreParts);

/// <param name="SplitTotals">Each <c>split_by</c> over all the rows together, most first, at most 12: use it for a total, never add the parts up.</param>
/// <param name="Total">How many rows there are; <paramref name="Rows"/> holds the first ones.</param>
/// <param name="OutsideScopeHours">Part of <paramref name="Hours"/> marked as outside the agreed scope.</param>
public sealed record HoursAnalysis(
    decimal Hours,
    int Entries,
    int People,
    int Projects,
    decimal OutsideScopeHours,
    HoursGrouping GroupedBy,
    IReadOnlyList<HoursSliceRow>? Intervals,
    IReadOnlyList<HoursPart>? SplitTotals,
    int Total,
    IReadOnlyList<HoursGroupRow> Rows,
    bool Truncated,
    string Note);

/// <summary>
/// Design's logged hours cut any way they are recorded, for any period: one read for questions no fixed report answers.
/// Hours only, never money. It adds up the same entries as the work report.
/// </summary>
public sealed class AnalyzeHoursTool(IWorkAnalysisService work) : ProtonReadTool<AnalyzeHoursInput>
{
    private const int MaxDays = 3 * 366;
    private const int MaxParts = 8;
    private const int MaxSplitTotals = 12;

    public override string Name => "analyze_hours";

    public override string Description =>
        "Design's logged hours cut any way: by project, person, client or department, split again by another of them, and followed " +
        "by week, month, quarter or year, over any period or all time, with shares, people, hours outside scope and the last day " +
        "logged already worked out. Filter by project, person, client or department. Use it for hours over time (\"how have our " +
        "hours moved this year\", \"ZS House by quarter\") and for who or what the hours went to (\"what did Architecture work on\"). " +
        "Two periods side by side with the biggest movers are compare_work; the entries themselves, search_work_logs. Hours only.";

    public override string? OnlyInDomain => DomainCodes.Design;

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.Of<ReportsController>(nameof(ReportsController.Work));

    protected override ProtonShown ShownOf(AnalyzeHoursInput input, ProtonToolOutput output, ProtonToolContext context)
    {
        var report = ProtonResultPlace.ForDays(
            ProtonPage.Reports, output.Period, tab: ProtonPageTab.Overview, spot: ProtonSpot.ReportsBreakdown, projectId: input.ProjectId, personId: input.PersonId);
        var asReported = input is { SplitBy: null or HoursGrouping.None, Interval: null, ClientId: null, DepartmentId: null, AllTime: false }
            && input.GroupBy != HoursGrouping.Department;
        return asReported
            ? ProtonShown.On(report)
            : ProtonShown.Sources("this split is worked out here; the report has the hours by project, client and employee", report);
    }

    protected override async Task<ProtonToolOutput> RunAsync(AnalyzeHoursInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var grouping = input.GroupBy ?? HoursGrouping.Project;
        var split = input.SplitBy ?? HoursGrouping.None;
        if (split != HoursGrouping.None && (split == grouping || grouping == HoursGrouping.None))
        {
            throw new ProtonToolInputException("split_by splits the rows of group_by, so it needs another grouping than group_by, and group_by can't be none.");
        }

        var asked = input.AllTime ? null : ProtonPivot.UpToToday(context.Period(input.Period, input.From, input.To, ProtonPeriod.ThisYear, MaxDays), context.Today);
        var query = new WorkReportQuery { From = asked?.From, To = asked?.To, ProjectId = input.ProjectId, UserId = input.PersonId, ClientId = input.ClientId };
        await context.ValidateAsync(query, cancellationToken);
        var facts = (await work.FactsAsync(query, cancellationToken))
            .Where(f => input.DepartmentId is null || f.TeamId == input.DepartmentId)
            .ToList();
        // all time starts where the work does
        var range = asked ?? new DayRange(facts.Count > 0 ? facts[0].Day : context.Today, context.Today);
        var slices = ProtonPivot.Slices(range, input.Interval, context.FirstDayOfWeek);

        var minutes = facts.Sum(f => f.Minutes);
        var rows = grouping == HoursGrouping.None ? [] : facts
            .GroupBy(f => KeyOf(f, grouping).Id)
            .Select(g => RowOf(g.ToList(), grouping, split, slices, minutes))
            .OrderByDescending(r => r.Hours)
            .ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var shown = rows.Take(ProtonText.Limit(input.Limit, 15, 30)).ToList();
        var analysis = new HoursAnalysis(
            ProtonText.Hours(minutes),
            facts.Count,
            facts.Select(f => f.UserId).Distinct().Count(),
            facts.Select(f => f.ProjectId).Distinct().Count(),
            ProtonText.Hours(facts.Where(f => f.OutsideScope).Sum(f => f.Minutes)),
            grouping,
            slices.Count == 0 ? null : slices.Select(s => SliceOf(s, facts, context.Today)).ToList(),
            split == HoursGrouping.None ? null : PartsOf(facts, split).Take(MaxSplitTotals).ToList(),
            rows.Count,
            shown,
            shown.Count < rows.Count,
            "Hours people recorded, by the day the work started. A department is the one the person was in when they logged the work. " +
            (slices.Any(s => !s.Whole) || slices.Any(s => s.To >= context.Today) ? "An interval with whole false is cut by the period or still running: don't compare it with a whole one. " : "") +
            (shown.Count < rows.Count ? $"The {shown.Count} biggest of {rows.Count} rows; the totals cover them all." : "Every row is listed."));

        var refType = RefOf(grouping);
        return new ProtonToolOutput(
            analysis,
            refType is { } type ? shown.Where(r => r.Id is not null).Select(r => new ProtonRef(type, r.Id!.Value, r.Name, type == ProtonRefType.Project ? DomainCodes.Design : null)).ToList() : [],
            range)
        {
            Basis = new ProtonBasis(
                "Hours analysed", range, null, range.To >= context.Today, null, Scope(input), [ProtonAnalysisService.HoursAreRecorded],
                context.Access.CanSee(DomainCodes.Execution) ? [ProtonAnalysisService.NoExecutionHours] : []),
            Datasets = Datasets(analysis, rows, slices, grouping, input.Interval, range, refType),
        };
    }

    private static HoursSliceRow SliceOf(ProtonSlice slice, IReadOnlyList<WorkFactResponse> facts, DateOnly today)
    {
        var inside = facts.Where(f => f.Day >= slice.From && f.Day <= slice.To).ToList();
        return new HoursSliceRow(
            slice.Label, slice.From, slice.To, slice.Whole && slice.To < today, ProtonText.Hours(inside.Sum(f => f.Minutes)),
            inside.Select(f => f.UserId).Distinct().Count(), inside.Select(f => f.ProjectId).Distinct().Count());
    }

    private static HoursGroupRow RowOf(
        IReadOnlyList<WorkFactResponse> facts, HoursGrouping grouping, HoursGrouping split, IReadOnlyList<ProtonSlice> slices, int all)
    {
        var (id, name) = KeyOf(facts[^1], grouping);
        var minutes = facts.Sum(f => f.Minutes);
        var parts = split == HoursGrouping.None ? null : PartsOf(facts, split);
        return new HoursGroupRow(
            id,
            name,
            ProtonText.Hours(minutes),
            ProtonTrends.SharePct(minutes, all),
            facts.Select(f => f.UserId).Distinct().Count(),
            facts.Select(f => f.ProjectId).Distinct().Count(),
            ProtonText.Hours(facts.Where(f => f.OutsideScope).Sum(f => f.Minutes)),
            facts.Max(f => f.Day),
            slices.Count == 0 ? null : slices.Select(s => ProtonText.Hours(facts.Where(f => f.Day >= s.From && f.Day <= s.To).Sum(f => f.Minutes))).ToList(),
            parts?.Take(MaxParts).ToList(),
            parts is { Count: > MaxParts } ? parts.Count - MaxParts : null);
    }

    private static List<HoursPart> PartsOf(IReadOnlyList<WorkFactResponse> facts, HoursGrouping split)
    {
        var minutes = facts.Sum(f => f.Minutes);
        return facts
            .GroupBy(f => KeyOf(f, split).Id)
            .Select(g => (Key: KeyOf(g.Last(), split), Minutes: g.Sum(f => f.Minutes)))
            .OrderByDescending(p => p.Minutes)
            .Select(p => new HoursPart(p.Key.Id, p.Key.Name, ProtonText.Hours(p.Minutes), ProtonTrends.SharePct(p.Minutes, minutes)))
            .ToList();
    }

    private static (long? Id, string Name) KeyOf(WorkFactResponse f, HoursGrouping grouping) => grouping switch
    {
        HoursGrouping.Person => (f.UserId, f.Person),
        HoursGrouping.Client => (f.ClientId, f.Client ?? "Internal work"),
        HoursGrouping.Department => (f.TeamId, f.Department ?? "No department"),
        _ => (f.ProjectId, f.Project),
    };

    private static ProtonRefType? RefOf(HoursGrouping grouping) => grouping switch
    {
        HoursGrouping.Project => ProtonRefType.Project,
        HoursGrouping.Person => ProtonRefType.Person,
        HoursGrouping.Client => ProtonRefType.Client,
        _ => null,
    };

    private static string Scope(AnalyzeHoursInput input)
    {
        var filters = new[]
        {
            input.ProjectId is { } project ? $"project #{project}" : null,
            input.PersonId is { } person ? $"person #{person}" : null,
            input.ClientId is { } client ? $"client #{client}" : null,
            input.DepartmentId is { } department ? $"department #{department}" : null,
        }.OfType<string>().ToList();
        return filters.Count == 0 ? "all Design work" : "Design work of " + string.Join(", ", filters);
    }

    private static IReadOnlyList<ProtonDataset> Datasets(
        HoursAnalysis a, IReadOnlyList<HoursGroupRow> rows, IReadOnlyList<ProtonSlice> slices, HoursGrouping grouping, ProtonInterval? interval, DayRange range,
        ProtonRefType? refType)
    {
        var overTime = a.Intervals is null ? null : new ProtonDataset(
            $"Hours by {interval.ToString()!.ToLowerInvariant()}",
            [ProtonPivot.Column(interval!.Value), ProtonDatasets.Figure("hours", "Hours", ProtonUnit.Hours), ProtonDatasets.Figure("people", "People", ProtonUnit.Count)],
            a.Intervals.Select((s, i) => new ProtonDataRow(
                [ProtonPivot.Cell(slices[i], interval.Value), ProtonCell.Of(s.Hours), ProtonCell.Of(s.People)], Partial: !s.Whole)).ToList(),
            ProtonDatasets.Period(range));
        var groups = rows.Count == 0 ? null : new ProtonDataset(
            $"Hours by {grouping.ToString().ToLowerInvariant()}",
            [ProtonDatasets.Label(grouping.ToString().ToLowerInvariant(), grouping.ToString()), ProtonDatasets.Figure("hours", "Hours", ProtonUnit.Hours),
                ProtonDatasets.Figure("share", "Share", ProtonUnit.Percent)],
            rows.Take(ProtonDatasets.MaxRows).Select(r => ProtonDatasets.Row(
                refType is { } type && r.Id is { } id ? new ProtonRef(type, id, r.Name, type == ProtonRefType.Project ? DomainCodes.Design : null) : null,
                ProtonCell.Of(r.Name), ProtonCell.Of(r.Hours), ProtonCell.Of((decimal?)r.SharePct))).ToList(),
            ProtonDatasets.Period(range),
            rows.Count,
            PartsOfWhole: true);
        return ProtonDatasets.WithRows(overTime, groups);
    }
}

public sealed record FindUnusualHoursInput
{
    [Description("Default last_30_days; at most 92 days.")]
    public ProtonPeriod? Period { get; init; }

    public DateOnly? From { get; init; }

    public DateOnly? To { get; init; }
}

/// <param name="People">Who it is about, at most 12; empty for a project's week.</param>
/// <param name="MorePeople">How many more people it is about than are named.</param>
/// <param name="Fact">What was measured: quote it.</param>
/// <param name="Rule">The rule that calls it unusual: say it with the fact.</param>
public sealed record UnusualHoursRow(
    UnusualHoursKind Kind, IReadOnlyList<ProtonNamed> People, int? MorePeople, ProtonNamed? Project, DateOnly From, DateOnly To, int Days, decimal Hours,
    decimal? UsualHours, string Fact, string Rule);

/// <param name="PeopleRead">How many employees' days were read.</param>
/// <param name="Counts">How many of each kind there are, listed or not; a kind with none was looked for and not found.</param>
/// <param name="ShortBlanks">People with one or two working days in a row with nothing logged and no time off, at most 12: not unusual by the rule, so tell them only when asked about gaps.</param>
/// <param name="MoreShortBlanks">How many more people have some than are listed.</param>
/// <param name="NobodyLogged">Working days nobody logged on at all: about the day, not about anyone.</param>
public sealed record UnusualHours(
    DateOnly From, DateOnly To, int PeopleRead, DateOnly? LastDayLogged, IReadOnlyDictionary<string, int> Counts, IReadOnlyList<UnusualHoursRow> Items, bool Truncated,
    IReadOnlyList<ShortBlankRow>? ShortBlanks, int? MoreShortBlanks, IReadOnlyList<DateOnly>? NobodyLogged, string Note);

/// <param name="Days">The days, at most 10.</param>
public sealed record ShortBlankRow(ProtonNamed Person, int Count, IReadOnlyList<DateOnly> Days);

/// <summary>What stated rules call unusual in the logged hours: long days, work on days off, days with nothing logged, weeks far from their average.</summary>
public sealed class FindUnusualHoursTool(IWorkAnalysisService work) : ProtonReadTool<FindUnusualHoursInput>
{
    private const int MaxDays = 92;
    private const int MaxItems = 25;
    private const int MaxPeople = 12;
    private const int MaxBlankDays = 10;

    public override string Name => "find_unusual_hours";

    public override string Description =>
        "What stands out in Design's logged hours over a period, each found by a stated rule with its fact: days of 10 hours or more, " +
        "work on weekends, holidays or time off, 3 or more working days in a row with nothing logged and no time off, and weeks of a " +
        "person or a project far from their average; and apart, shorter blanks and days nobody logged. Checked against each " +
        "person's own schedule. Use it for \"anything odd in the " +
        "hours\", \"is anyone working too much\", \"are there gaps in the timesheets\". It never says why, and it is no judgement of " +
        "anyone. Unusual spending is analyze_expense_trends.";

    public override string? OnlyInDomain => DomainCodes.Design;

    public override bool Heavy => true;

    public override bool Analyzes => true;

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.Of<ReportsController>(nameof(ReportsController.Work));

    protected override ProtonShown ShownOf(FindUnusualHoursInput input, ProtonToolOutput output, ProtonToolContext context)
        => ProtonShown.Sources(
            "found here by rules; the report lists the entries behind it",
            ProtonResultPlace.ForDays(ProtonPage.Reports, output.Period, tab: ProtonPageTab.Entries),
            ProtonResultPlace.ForDays(ProtonPage.Reports, output.Period, tab: ProtonPageTab.Overview, spot: ProtonSpot.ReportsHoursPerWeek));

    protected override async Task<ProtonToolOutput> RunAsync(FindUnusualHoursInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var range = ProtonPivot.UpToToday(context.Period(input.Period, input.From, input.To, ProtonPeriod.Last30Days, MaxDays), context.Today);
        var found = await work.UnusualAsync(range.From, range.To, cancellationToken);
        // each kind gets a place before any fills the list
        var items = found.Items
            .GroupBy(i => i.Kind)
            .SelectMany(g => g.Select((item, i) => (Item: item, Rank: i)))
            .OrderBy(x => x.Rank)
            .Take(MaxItems)
            .Select(x => x.Item)
            .OrderBy(i => i.Kind)
            .ToList();
        var result = new UnusualHours(
            found.From,
            found.To,
            found.People,
            found.LastDayLogged,
            Enum.GetValues<UnusualHoursKind>().ToDictionary(k => System.Text.Json.JsonNamingPolicy.SnakeCaseLower.ConvertName(k.ToString()), k => found.Items.Count(i => i.Kind == k)),
            items.Select(RowOf).ToList(),
            items.Count < found.Items.Count,
            found.ShortBlanks.Count == 0 ? null : found.ShortBlanks.Take(MaxPeople)
                .Select(b => new ShortBlankRow(new ProtonNamed(b.Person.Id, b.Person.Name), b.Days.Count, b.Days.Take(MaxBlankDays).ToList())).ToList(),
            found.ShortBlanks.Count > MaxPeople ? found.ShortBlanks.Count - MaxPeople : null,
            found.NobodyLogged.Count == 0 ? null : found.NobodyLogged,
            "Hours people recorded, which isn't all the work done: nothing logged can be work not written down yet. Say the fact and its rule, never a reason or a judgement." +
            (found.ShortBlanks.Count + found.NobodyLogged.Count > 0
                ? " No rule calls short_blanks (a working day or two with nothing logged) or nobody_logged unusual: tell them when asked about gaps." : "") +
            (items.Count < found.Items.Count ? $" {items.Count} of {found.Items.Count} are listed; counts covers them all." : ""));

        return new ProtonToolOutput(
            result,
            items.SelectMany(i => i.People.Take(MaxPeople).Select(p => new ProtonRef(ProtonRefType.Person, p.Id, p.Name)))
                .Concat(items.Where(i => i.ProjectId is not null).Select(i => new ProtonRef(ProtonRefType.Project, i.ProjectId!.Value, i.ProjectTitle!, DomainCodes.Design)))
                .Distinct()
                .ToList(),
            range)
        {
            Basis = new ProtonBasis(
                "Unusual hours", range, null, range.To >= context.Today, null, $"{found.People} Design employees' logged hours", found.Basis.Assumptions, found.Basis.LeftOut),
            Datasets = ProtonDatasets.WithRows(new ProtonDataset(
                "Unusual hours",
                [ProtonDatasets.Label("what", "What"), ProtonDatasets.Label("from", "From", ProtonColumnKind.Date), ProtonDatasets.Label("to", "To", ProtonColumnKind.Date),
                    ProtonDatasets.Figure("days", "Days", ProtonUnit.Days), ProtonDatasets.Figure("hours", "Hours", ProtonUnit.Hours)],
                found.Items.Take(ProtonDatasets.MaxRows).Select(i => ProtonDatasets.Row(
                    null, ProtonCell.Of(i.Fact), ProtonCell.Of((DateOnly?)i.From), ProtonCell.Of((DateOnly?)i.To), ProtonCell.Of((decimal?)i.Days),
                    ProtonCell.Of((decimal?)ProtonText.Hours(i.Minutes)))).ToList(),
                ProtonDatasets.Period(range),
                found.Items.Count)),
        };
    }

    private static UnusualHoursRow RowOf(UnusualHoursItemResponse i)
        => new(
            i.Kind,
            i.People.Take(MaxPeople).Select(p => new ProtonNamed(p.Id, p.Name)).ToList(),
            i.People.Count > MaxPeople ? i.People.Count - MaxPeople : null,
            i.ProjectId is { } id ? new ProtonNamed(id, i.ProjectTitle!) : null,
            i.From, i.To, i.Days, ProtonText.Hours(i.Minutes), i.UsualMinutes is { } usual ? ProtonText.Hours(usual) : null, i.Fact, i.Rule);
}

public sealed record TeamCapacityInput
{
    [Description("Whole months to look at, from next month on, 1 to 6 (default 1).")]
    public int? Months { get; init; }

    [Description("Only this department's people (its id from list_teams).")]
    public long? DepartmentId { get; init; }
}

/// <param name="HoursToLog">Hours there are to log: working days less company holidays and approved time off.</param>
/// <param name="PendingTimeOffHours">What time off still waiting for an answer would take off; empty when the user doesn't decide on it.</param>
/// <param name="WithPaidBreak">The same days with their paid break, as Salaries and Utilization count them.</param>
/// <param name="UsualHours">What the people here that month logged in an average month lately.</param>
/// <param name="MoreToLogThanUsualPct">The same people's hours to log against their usual_hours: 5 is 5% more to log than usual, -13 is 13% less.</param>
/// <param name="PeopleWithoutUsual">New people: in hours_to_log, in neither of the two before. Empty when there are none.</param>
public sealed record CapacityMonthRow(
    string Month, decimal HoursToLog, decimal WithPaidBreak, decimal HolidayHours, decimal TimeOffHours, decimal? PendingTimeOffHours, decimal UsualHours,
    int? MoreToLogThanUsualPct, int? PeopleWithoutUsual);

/// <param name="PeopleWithoutUsual">New people: in hours_to_log, not in usual_hours_a_month. Empty when there are none.</param>
public sealed record CapacityDepartmentRow(string Department, int People, decimal HoursToLog, decimal UsualHoursAMonth, int? PeopleWithoutUsual);

public sealed record CapacityPersonRow(
    long UserId, string Name, string? Department, int WorkingDays, decimal HoursToLog, int TimeOffDays, int? PendingTimeOffDays, decimal? UsualHoursAMonth);

/// <param name="Usual">The full months usual hours are averaged over.</param>
public sealed record TeamCapacity(
    IReadOnlyList<CapacityMonthRow> Months, IReadOnlyList<CapacityDepartmentRow> Departments, IReadOnlyList<CapacityPersonRow> People, DayRange Usual, string Note);

/// <summary>The hours Design's people have to log in months to come, against what they usually log. It never says who is free for what: no plan of that is recorded.</summary>
public sealed class ForecastTeamCapacityTool(IWorkAnalysisService work) : ProtonReadTool<TeamCapacityInput>
{
    private const int MaxMonths = 6;

    public override string Name => "forecast_team_capacity";

    public override string Description =>
        "Design's capacity in the months ahead: the hours each person and department has to log, by their own schedules, less company " +
        "holidays and approved time off (time off still waiting apart), beside what they usually log in a month. Use it for \"how many " +
        "hours do we have next month\", \"how much working time is there in February and March\", " +
        "\"can we take on 300 hours in February\". The hours open projects still need aren't recorded: " +
        "compare_projects projects them from progress. Who is overloaded now is analyze_team_workload. Hours only, never pay.";

    public override string? OnlyInDomain => DomainCodes.Design;

    public override bool Heavy => true;

    public override bool Analyzes => true;

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.Of<ReportsController>(nameof(ReportsController.Workload));

    protected override ProtonShown ShownOf(TeamCapacityInput input, ProtonToolOutput output, ProtonToolContext context)
        => ProtonShown.Nowhere("a forecast worked out here");

    protected override async Task<ProtonToolOutput> RunAsync(TeamCapacityInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var first = WorkStats.MonthStartOf(context.Today).AddMonths(1);
        var c = await work.CapacityAsync(first, ProtonText.Limit(input.Months, 1, MaxMonths), input.DepartmentId, cancellationToken);
        var result = new TeamCapacity(
            c.Months.Select(m => new CapacityMonthRow(
                $"{m.Month:yyyy-MM}", ProtonText.Hours(m.HoursToLog), ProtonText.Hours(m.ExpectedMinutes), ProtonText.Hours(m.HolidayMinutes), ProtonText.Hours(m.TimeOffMinutes),
                m.PendingMinutes is { } pending ? ProtonText.Hours(pending) : null, ProtonText.Hours(m.UsualMinutes),
                m.UsualMinutes > 0 ? (int)Math.Round((m.ComparableMinutes - m.UsualMinutes) * 100m / m.UsualMinutes, MidpointRounding.AwayFromZero) : null,
                m.WithoutUsual > 0 ? m.WithoutUsual : null)).ToList(),
            c.Departments.Select(d => new CapacityDepartmentRow(
                d.Name, d.People, ProtonText.Hours(d.HoursToLog), ProtonText.Hours(d.UsualMinutes), d.WithoutUsual > 0 ? d.WithoutUsual : null)).ToList(),
            c.People.Select(p => new CapacityPersonRow(
                p.UserId, p.Name, p.Department, p.WorkingDays, ProtonText.Hours(p.HoursToLog), p.TimeOffDays, p.PendingDays,
                p.UsualMinutes is { } usual ? ProtonText.Hours(usual) : null)).ToList(),
            new DayRange(c.UsualFrom, c.UsualTo),
            "hours_to_log is all there is to log, not what is free: open projects already use much of it, and nobody's next project is recorded. " +
            "People and departments are over all the months asked for. The paid break isn't logged, so hours_to_log leaves it out; with_paid_break has it.");
        var last = first.AddMonths(c.Months.Count).AddDays(-1);
        var period = new DayRange(first, last);
        return new ProtonToolOutput(result, c.People.Select(p => new ProtonRef(ProtonRefType.Person, p.UserId, p.Name)).ToList(), period)
        {
            Basis = new ProtonBasis(
                "Team capacity ahead", period, new DayRange(c.UsualFrom, c.UsualTo), false, "the last 3 full months, averaged",
                $"{c.People.Count} Design employees{(input.DepartmentId is null ? "" : " of one department")}", [c.Basis.Method, .. c.Basis.Assumptions], c.Basis.LeftOut),
            Datasets = ProtonDatasets.WithRows(
                new ProtonDataset(
                    "Hours to log ahead",
                    [ProtonDatasets.Label("month", "Month", ProtonColumnKind.Month), ProtonDatasets.Figure("to_log", "Hours to log", ProtonUnit.Hours),
                        ProtonDatasets.Figure("usual", "Usually logged", ProtonUnit.Hours)],
                    c.Months.Select((m, i) => ProtonDatasets.Row(
                        null, ProtonCell.Of((DateOnly?)m.Month), ProtonCell.Of((decimal?)result.Months[i].HoursToLog), ProtonCell.Of((decimal?)result.Months[i].UsualHours))).ToList(),
                    ProtonDatasets.Period(period)),
                new ProtonDataset(
                    "Hours to log by person",
                    [ProtonDatasets.Label("person", "Person"), ProtonDatasets.Figure("days", "Working days", ProtonUnit.Days), ProtonDatasets.Figure("to_log", "Hours to log", ProtonUnit.Hours),
                        ProtonDatasets.Figure("usual", "Usually logged a month", ProtonUnit.Hours)],
                    result.People.Take(ProtonDatasets.MaxRows).Select(p => ProtonDatasets.Row(
                        new ProtonRef(ProtonRefType.Person, p.UserId, p.Name), ProtonCell.Of(p.Name), ProtonCell.Of((decimal?)p.WorkingDays), ProtonCell.Of((decimal?)p.HoursToLog),
                        ProtonCell.Of(p.UsualHoursAMonth))).ToList(),
                    ProtonDatasets.Period(period),
                    result.People.Count)),
        };
    }
}

/// <summary>What the tools that follow figures over time share.</summary>
internal static class ProtonPivot
{
    /// <summary>A period that runs past today ends today: nothing is recorded after it.</summary>
    public static DayRange UpToToday(DayRange range, DateOnly today)
        => range.From > today ? throw new ProtonToolInputException("The period starts after today: nothing is recorded in it yet.")
            : range.To > today ? range with { To = today } : range;

    public static IReadOnlyList<ProtonSlice> Slices(DayRange range, ProtonInterval? interval, DayOfWeek firstDayOfWeek)
    {
        var (slices, denial) = ProtonIntervals.Cut(range, interval ?? ProtonInterval.None, firstDayOfWeek);
        return denial is null ? slices : throw new ProtonToolInputException(denial.Message);
    }

    public static ProtonColumn Column(ProtonInterval interval) => interval switch
    {
        ProtonInterval.Week => ProtonDatasets.Label("week", "Week", ProtonColumnKind.Week),
        ProtonInterval.Month => ProtonDatasets.Label("month", "Month", ProtonColumnKind.Month),
        _ => ProtonDatasets.Label(interval.ToString().ToLowerInvariant(), interval.ToString()),
    };

    public static ProtonCell Cell(ProtonSlice slice, ProtonInterval interval)
        => interval is ProtonInterval.Week or ProtonInterval.Month ? ProtonCell.Of((DateOnly?)slice.From) : ProtonCell.Of(slice.Label);
}
