using ID_Indetails.api.Business.Proton;

namespace ID_Indetails.api.Business.WorkEntries;

/// <summary>What can be unusual about logged hours, in the order they are told.</summary>
public enum UnusualHoursKind
{
    LongDays,
    WorkOnDaysOff,
    NothingLogged,
    PersonWeek,
    ProjectWeek,
}

/// <summary>
/// The rules that call logged hours unusual. Each measures what was recorded and says so; none says why, and none is a
/// judgement of a person.
/// <list type="bullet">
/// <item>Long days: 10 hours or more logged by one person on a day, and more than their own schedule for it.</item>
/// <item>Work on days off: hours logged on a day someone's schedule doesn't have, a company holiday, or a day they were off.</item>
/// <item>Nothing logged: 3 or more of someone's working days in a row, up to yesterday, with no hours and no time off.</item>
/// <item>A week far from its average: Proton's approved rule (<see cref="ProtonSignals.IsUnusual"/>), for a person only when it is far above.</item>
/// </list>
/// </summary>
public static class HourAnomalyRules
{
    public const int LongDayMinutes = 10 * 60;
    public const int SilentDays = 3;

    public static string LongDaysRule => $"{LongDayMinutes / 60} hours or more logged on one day, and more than the person's own schedule that day";

    public const string DaysOffRule = "hours logged on a day off: outside their working days, on a company holiday or on time off";

    public static string SilentRule => $"{SilentDays} or more working days in a row, up to yesterday, with nothing logged and no time off or excuse";

    /// <param name="Expected">The minutes their schedule has for the day; 0 on a day they don't work.</param>
    /// <param name="Off">A company holiday, time off or an excused day.</param>
    /// <param name="Due">False when nothing was due of them, outside their recorded employment or in a month excused whole: hours logged on it are no work on a day off.</param>
    public sealed record Day(DateOnly Date, int Logged, int Expected, bool Off, bool Due = true);

    public static IReadOnlyList<Day> LongDays(IEnumerable<Day> days)
        => days.Where(d => d.Logged >= LongDayMinutes && d.Logged > d.Expected).ToList();

    public static IReadOnlyList<Day> DaysOffWorked(IEnumerable<Day> days)
        => days.Where(d => d.Logged > 0 && (d.Off || d.Expected == 0)).ToList();

    /// <summary>The runs of working days with nothing logged long enough to be unusual (<see cref="SilentRule"/>).</summary>
    /// <param name="days">Oldest first, up to yesterday: today isn't over.</param>
    public static IReadOnlyList<(DateOnly From, DateOnly To, int Days)> Silent(IEnumerable<Day> days)
        => Blanks(days).Where(r => r.Days >= SilentDays).ToList();

    /// <summary>
    /// The working days with nothing logged in runs too short to be unusual. Days nobody logged on are left out: that
    /// is something about the day, not about each of them.
    /// </summary>
    public static IReadOnlyList<DateOnly> ShortBlanks(IEnumerable<Day> days, IReadOnlySet<DateOnly> nobodyLogged)
    {
        var read = days.ToList();
        var runs = Blanks(read).Where(r => r.Days < SilentDays).ToList();
        return read
            .Where(d => IsBlank(d) && !nobodyLogged.Contains(d.Date) && runs.Any(r => d.Date >= r.From && d.Date <= r.To))
            .Select(d => d.Date)
            .ToList();
    }

    private static bool IsBlank(Day day) => day is { Logged: 0, Expected: > 0, Off: false, Due: true };

    /// <summary>Runs of working days with nothing logged. Days off, and days nothing was due on, neither count nor break a run.</summary>
    private static IReadOnlyList<(DateOnly From, DateOnly To, int Days)> Blanks(IEnumerable<Day> days)
    {
        var runs = new List<(DateOnly, DateOnly, int)>();
        DateOnly? from = null;
        DateOnly to = default;
        var count = 0;

        void Close()
        {
            if (from is { } start)
            {
                runs.Add((start, to, count));
            }

            from = null;
            count = 0;
        }

        foreach (var day in days)
        {
            if (day.Logged > 0)
            {
                Close();
            }
            else if (IsBlank(day))
            {
                from ??= day.Date;
                to = day.Date;
                count++;
            }
        }

        Close();
        return runs;
    }

    /// <summary>
    /// The whole weeks far from the average of the ones before them. The weeks are in order, with the ones before the
    /// first to judge in front, so each has its baseline.
    /// </summary>
    public static IReadOnlyList<(int Week, decimal Hours, decimal Average)> FarFromAverage(
        IReadOnlyList<decimal> weeks, int firstToJudge, bool onlyAbove, ProtonThresholds t)
    {
        var found = new List<(int, decimal, decimal)>();
        for (var i = Math.Max(firstToJudge, t.BaselinePeriods); i < weeks.Count; i++)
        {
            if (ProtonTrends.Baseline(weeks.Take(i).ToList(), t.BaselinePeriods) is { } average
                && ProtonSignals.IsUnusual(weeks[i], average, t.NotableHours, t)
                && (!onlyAbove || weeks[i] > average))
            {
                found.Add((i, weeks[i], average));
            }
        }

        return found;
    }
}
