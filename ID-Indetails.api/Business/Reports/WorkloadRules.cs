using System.Globalization;
using ID_Indetails.api.Enums;

namespace ID_Indetails.api.Business.Reports;

/// <summary>
/// Who is overloaded and who has room (owner decisions, 15 Dec 2026), each from stated rules: never a score, never pay.
/// A Design employee is read from their hours over the last 4 weeks and what is ahead of them in the next 2; a site
/// staff member from the sites they oversee and what is ahead. A level comes only from the signs that fired, each with
/// its fact and its rule, and it says how much is on someone's plate, never how well they work.
/// </summary>
public static class WorkloadRules
{
    /// <summary>Hours are read over the 28 days to yesterday: 4 whole weeks, without a day still being logged.</summary>
    public const int LookBackDays = 28;

    /// <summary>The projects someone worked on: the 14 days to today.</summary>
    public const int SpreadDays = 14;

    /// <summary>Deadlines and time off ahead: today and the 13 days after.</summary>
    public const int AheadDays = 14;

    /// <summary>Meetings ahead: today and the 6 days after.</summary>
    public const int MeetingDays = 7;

    /// <summary>Below this many hours to log in the 4 weeks (about a week of work), the pace says nothing.</summary>
    public const int MinimumHoursToRead = 40;

    /// <param name="OvertimeHours">Overtime in the last 4 weeks that is a hard sign on its own.</param>
    /// <param name="DueRequirements">Requirements due in the next 2 weeks that make a sign.</param>
    /// <param name="DueProjects">Their projects (or sites) due in the next 2 weeks, or overdue, that make a sign.</param>
    /// <param name="SpreadProjects">Projects worked on in the last 2 weeks that make a sign.</param>
    /// <param name="ManySites">Active sites that are a hard sign on their own.</param>
    /// <param name="Sites">Active sites that make a sign.</param>
    /// <param name="RoomPacePct">Logged under this share of the hours there were to log shows room.</param>
    /// <param name="AwayWorkingDays">Off this many working days or more in the next 2 weeks holds room back.</param>
    public sealed record Thresholds(
        int OvertimeHours,
        int DueRequirements,
        int DueProjects,
        int SpreadProjects,
        int ManySites,
        int Sites,
        int RoomPacePct,
        int AwayWorkingDays);

    /// <summary>The time off in the next 2 weeks: its first and last day off, and how many of them are working days.</summary>
    public sealed record Away(DateOnly FirstDay, DateOnly LastDay, int WorkingDays);

    /// <summary>A Design employee's facts, all in minutes or counts.</summary>
    /// <param name="Logged">Minutes logged in the last 4 weeks, with the break taken, as the hours ledger counts them.</param>
    /// <param name="Available">What there was to log in them: expected hours less excused days and time off.</param>
    /// <param name="Overtime">Minutes of overtime in them, as employees see it.</param>
    /// <param name="ProjectsWorked">Open projects they logged on in the last 2 weeks.</param>
    /// <param name="ProjectsDue">Of those, the ones whose target date is in the next 2 weeks or already past.</param>
    public sealed record DesignFacts(
        int Logged,
        int Available,
        int Overtime,
        int ProjectsWorked,
        int OverdueRequirements,
        int DueRequirements,
        int ProjectsDue,
        Away? Away);

    /// <summary>A site staff member's facts.</summary>
    /// <param name="ActiveSites">Active sites they oversee (on hold ones don't count: no work runs on them).</param>
    /// <param name="SitesDue">Of those, the ones whose target date is in the next 2 weeks or already past.</param>
    public sealed record SiteFacts(int ActiveSites, int OverdueRequirements, int DueRequirements, int SitesDue, Away? Away);

    /// <param name="Hard">A sign that makes someone overloaded on its own.</param>
    /// <param name="Fact">What was measured, in words.</param>
    /// <param name="Rule">The rule that fired, in words, with its threshold.</param>
    public sealed record Sign(WorkloadSignKind Kind, bool Hard, string Fact, string Rule);

    /// <param name="Pace">Logged ÷ available in the last 4 weeks, a fraction (0.92 is 92%); null for site staff and with too few hours to read.</param>
    /// <param name="Signs">Signs of load, hard ones first.</param>
    /// <param name="Room">What shows room; empty unless the level is <see cref="WorkloadLevel.HasRoom"/>.</param>
    /// <param name="Caveats">What holds room back or keeps the hours from saying anything.</param>
    /// <param name="Due">Requirements and projects or sites due in the next 2 weeks, overdue ones included: for the ranking.</param>
    /// <param name="Projects">Projects worked on, or active sites: for the ranking.</param>
    public sealed record Reading(
        WorkloadLevel Level,
        decimal? Pace,
        IReadOnlyList<Sign> Signs,
        IReadOnlyList<Sign> Room,
        IReadOnlyList<Sign> Caveats,
        int Due,
        int Projects)
    {
        /// <summary>Away long enough soon that they can't be said to have room.</summary>
        public bool AwayHoldsRoom => Caveats.Any(c => c.Kind == WorkloadSignKind.Away);
    }

    public static string OvertimeRule(Thresholds t) => $"{t.OvertimeHours}h or more of overtime in the last 4 weeks (a hard sign: overloaded on its own)";

    public const string OverdueRule = "a requirement assigned to them past its deadline";

    public static string DueRule(Thresholds t, string projects)
        => $"{t.DueRequirements} or more of their requirements due in the next 2 weeks, or {t.DueProjects} or more of their {projects} due in the next 2 weeks or overdue";

    public static string SpreadRule(Thresholds t) => $"{t.SpreadProjects} or more open projects worked on in the last 2 weeks";

    public static string ManySitesRule(Thresholds t) => $"{t.ManySites} or more active sites (a hard sign: overloaded on its own)";

    public static string SitesRule(Thresholds t) => $"{t.Sites} or more active sites";

    public static string UnderHoursRule(Thresholds t)
        => $"no sign of load, and under {t.RoomPacePct}% of the hours there were to log in the last 4 weeks logged (it may mean room, or hours not logged)";

    public const string FewProjectsRule = "no sign of load, at most one open project worked on in the last 2 weeks and nothing due in the next 2";

    public const string FewSitesRule = "no sign of load, at most one active site and nothing due in the next 2 weeks";

    public static string AwayRule(Thresholds t) => $"off {t.AwayWorkingDays} or more working days in the next 2 weeks: never said to have room";

    public static string LimitedHistoryRule { get; } =
        $"under {MinimumHoursToRead}h to log in the last 4 weeks (new, away or excused): their pace says nothing";

    /// <summary>The level, signs and room of a Design employee.</summary>
    public static Reading Design(DesignFacts f, Thresholds t)
    {
        var signs = new List<Sign>();
        if (f.Overtime >= t.OvertimeHours * 60)
        {
            signs.Add(new Sign(WorkloadSignKind.Overtime, true, $"{Hours(f.Overtime)} of overtime in the last 4 weeks.", OvertimeRule(t)));
        }

        AddDeadlines(signs, f.OverdueRequirements, f.DueRequirements, f.ProjectsDue, "projects", t);
        if (f.ProjectsWorked >= t.SpreadProjects)
        {
            signs.Add(new Sign(WorkloadSignKind.Spread, false, $"Worked on {f.ProjectsWorked} open projects in the last 2 weeks.", SpreadRule(t)));
        }

        var caveats = new List<Sign>();
        decimal? pace = null;
        if (f.Available >= MinimumHoursToRead * 60)
        {
            pace = Math.Round((decimal)f.Logged / f.Available, 4, MidpointRounding.AwayFromZero);
        }
        else
        {
            caveats.Add(new Sign(WorkloadSignKind.LimitedHistory, false,
                $"Only {Hours(f.Available)} to log in the last 4 weeks.", LimitedHistoryRule));
        }

        AddAway(caveats, f.Away, t);
        var room = new List<Sign>();
        if (signs.Count == 0 && caveats.All(c => c.Kind != WorkloadSignKind.Away))
        {
            if (pace is { } p && p * 100 < t.RoomPacePct)
            {
                room.Add(new Sign(WorkloadSignKind.UnderHours, false,
                    $"Logged {Hours(f.Logged)} of the {Hours(f.Available)} there were to log in the last 4 weeks ({Pct(p)}).", UnderHoursRule(t)));
            }

            if (f.ProjectsWorked <= 1 && f.DueRequirements == 0 && f.ProjectsDue == 0)
            {
                var projects = f.ProjectsWorked == 0 ? "No open project" : "One open project";
                room.Add(new Sign(WorkloadSignKind.FewCommitments, false,
                    $"{projects} worked on in the last 2 weeks, and nothing due in the next 2.", FewProjectsRule));
            }
        }

        return new Reading(LevelOf(signs, room), pace, Ordered(signs), room, caveats,
            f.OverdueRequirements + f.DueRequirements + f.ProjectsDue, f.ProjectsWorked);
    }

    /// <summary>The level, signs and room of a site staff member.</summary>
    public static Reading Site(SiteFacts f, Thresholds t)
    {
        var signs = new List<Sign>();
        if (f.ActiveSites >= t.ManySites)
        {
            signs.Add(new Sign(WorkloadSignKind.ManySites, true, $"Oversees {f.ActiveSites} active sites.", ManySitesRule(t)));
        }
        else if (f.ActiveSites >= t.Sites)
        {
            signs.Add(new Sign(WorkloadSignKind.Sites, false, $"Oversees {f.ActiveSites} active sites.", SitesRule(t)));
        }

        AddDeadlines(signs, f.OverdueRequirements, f.DueRequirements, f.SitesDue, "sites", t);
        var caveats = new List<Sign>();
        AddAway(caveats, f.Away, t);
        var room = new List<Sign>();
        if (signs.Count == 0 && caveats.Count == 0 && f.ActiveSites <= 1 && f.DueRequirements == 0 && f.SitesDue == 0)
        {
            var sites = f.ActiveSites == 0 ? "No active site" : "One active site";
            room.Add(new Sign(WorkloadSignKind.FewCommitments, false, $"{sites}, and nothing due in the next 2 weeks.", FewSitesRule));
        }

        return new Reading(LevelOf(signs, room), null, Ordered(signs), room, caveats,
            f.OverdueRequirements + f.DueRequirements + f.SitesDue, f.ActiveSites);
    }

    /// <summary>
    /// The people from most room to least: by level (has room, steady, busy, overloaded), then fewer signs, then not
    /// away for long soon, then the lowest pace (none last), then the fewest things due, then the fewest projects or
    /// sites, then name. Returns each id with its place, 1 being the most room.
    /// </summary>
    public static IReadOnlyDictionary<long, int> RoomRanks(IEnumerable<(long Id, string Name, Reading Reading)> people)
        => people
            .OrderByDescending(p => p.Reading.Level)
            .ThenBy(p => p.Reading.Signs.Count)
            .ThenBy(p => p.Reading.AwayHoldsRoom)
            .ThenBy(p => p.Reading.Pace is null)
            .ThenBy(p => p.Reading.Pace ?? 0)
            .ThenBy(p => p.Reading.Due)
            .ThenBy(p => p.Reading.Projects)
            .ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(p => p.Id)
            .Select((p, i) => (p.Id, Rank: i + 1))
            .ToDictionary(p => p.Id, p => p.Rank);

    /// <summary>A hard sign, or two signs or more, is overloaded; one sign is busy; none is room or steady.</summary>
    private static WorkloadLevel LevelOf(IReadOnlyList<Sign> signs, IReadOnlyList<Sign> room)
        => signs.Any(s => s.Hard) || signs.Count >= 2 ? WorkloadLevel.Overloaded
            : signs.Count == 1 ? WorkloadLevel.Busy
            : room.Count > 0 ? WorkloadLevel.HasRoom
            : WorkloadLevel.Steady;

    private static IReadOnlyList<Sign> Ordered(List<Sign> signs) => signs.OrderByDescending(s => s.Hard).ToList();

    private static void AddDeadlines(List<Sign> signs, int overdue, int dueRequirements, int dueProjects, string projects, Thresholds t)
    {
        if (overdue > 0)
        {
            signs.Add(new Sign(WorkloadSignKind.Overdue, false,
                overdue == 1 ? "One requirement assigned to them is past its deadline." : $"{overdue} requirements assigned to them are past their deadline.",
                OverdueRule));
        }

        if (dueRequirements >= t.DueRequirements || dueProjects >= t.DueProjects)
        {
            var parts = new List<string>();
            if (dueRequirements > 0)
            {
                parts.Add(dueRequirements == 1 ? "1 requirement" : $"{dueRequirements} requirements");
            }

            if (dueProjects > 0)
            {
                parts.Add($"{dueProjects} of their {projects}");
            }

            signs.Add(new Sign(WorkloadSignKind.DueSoon, false, $"{string.Join(" and ", parts)} due in the next 2 weeks or overdue.", DueRule(t, projects)));
        }
    }

    private static void AddAway(List<Sign> caveats, Away? away, Thresholds t)
    {
        if (away is { } a && a.WorkingDays >= t.AwayWorkingDays)
        {
            caveats.Add(new Sign(WorkloadSignKind.Away, false,
                $"Off {a.WorkingDays} working days in the next 2 weeks ({Day(a.FirstDay)} to {Day(a.LastDay)}).", AwayRule(t)));
        }
    }

    /// <summary>Minutes as hours: whole hours plainly, otherwise to one decimal ("18h", "7.5h").</summary>
    public static string Hours(int minutes)
        => $"{Math.Round(minutes / 60m, 1, MidpointRounding.AwayFromZero).ToString("0.#", CultureInfo.InvariantCulture)}h";

    private static string Pct(decimal fraction) => $"{Math.Round(fraction * 100, 0, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.InvariantCulture)}%";

    private static string Day(DateOnly day) => day.ToString("d MMM", CultureInfo.InvariantCulture);
}
