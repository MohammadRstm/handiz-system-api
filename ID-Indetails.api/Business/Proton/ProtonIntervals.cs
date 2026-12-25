using ID_Indetails.api.Business.Common;
using ID_Indetails.api.Business.WorkEntries;
using ID_Indetails.api.Constants;

namespace ID_Indetails.api.Business.Proton;

/// <summary>How a period is cut up to follow a figure over time.</summary>
public enum ProtonInterval
{
    None,
    Week,
    Month,
    Quarter,
    Year,
}

/// <summary>One week, month, quarter or year of a period.</summary>
/// <param name="Whole">All its days are in the period: a cut one (the first, or the one still running) isn't comparable with the rest.</param>
public sealed record ProtonSlice(string Label, DateOnly From, DateOnly To, bool Whole);

public static class ProtonIntervals
{
    /// <summary>Five years of months, or a year of weeks.</summary>
    public const int MaxSlices = 60;

    /// <summary>The slices of a period, oldest first; the first and last are cut to its days.</summary>
    public static (IReadOnlyList<ProtonSlice> Slices, RuleDenial? Denial) Cut(DayRange range, ProtonInterval interval, DayOfWeek firstDayOfWeek)
    {
        if (interval == ProtonInterval.None)
        {
            return ([], null);
        }

        var slices = new List<ProtonSlice>();
        for (var start = StartOf(range.From, interval, firstDayOfWeek); start <= range.To; start = NextOf(start, interval))
        {
            if (slices.Count == MaxSlices)
            {
                return ([], RuleDenial.Invalid(ErrorCodes.ValidationFailed, "interval",
                    $"That is more than {MaxSlices} {interval.ToString().ToLowerInvariant()}s: use a longer interval or a shorter period."));
            }

            var end = NextOf(start, interval).AddDays(-1);
            var from = start < range.From ? range.From : start;
            var to = end > range.To ? range.To : end;
            slices.Add(new ProtonSlice(LabelOf(start, interval), from, to, from == start && to == end));
        }

        return (slices, null);
    }

    private static DateOnly StartOf(DateOnly day, ProtonInterval interval, DayOfWeek firstDayOfWeek) => interval switch
    {
        ProtonInterval.Week => WorkStats.WeekStartOf(day, firstDayOfWeek),
        ProtonInterval.Month => WorkStats.MonthStartOf(day),
        ProtonInterval.Quarter => WorkStats.QuarterStartOf(day),
        _ => new DateOnly(day.Year, 1, 1),
    };

    private static DateOnly NextOf(DateOnly start, ProtonInterval interval) => interval switch
    {
        ProtonInterval.Week => start.AddDays(7),
        ProtonInterval.Month => start.AddMonths(1),
        ProtonInterval.Quarter => start.AddMonths(3),
        _ => start.AddYears(1),
    };

    private static string LabelOf(DateOnly start, ProtonInterval interval) => interval switch
    {
        ProtonInterval.Week => $"week of {start:yyyy-MM-dd}",
        ProtonInterval.Month => $"{start:yyyy-MM}",
        ProtonInterval.Quarter => $"{start.Year} Q{(start.Month + 2) / 3}",
        _ => $"{start.Year}",
    };
}
