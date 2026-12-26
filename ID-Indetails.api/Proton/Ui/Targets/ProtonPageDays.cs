using ID_Indetails.api.Proton.Tools;

namespace ID_Indetails.api.Proton.Ui.Targets;

/// <summary>
/// The days a page's figures can open on (26 December 2026), as its own period picker and endpoint take them, so a page
/// opened beside an answer shows the same days as the answer.
/// </summary>
/// <param name="First">The earliest day the page holds figures for; null for the first day the app goes back to.</param>
/// <param name="MaxDays">The most days it shows at once, both ends counted, as its endpoint allows; null for no limit.</param>
public sealed record ProtonPageDays(DateOnly? First = null, int? MaxDays = null)
{
    /// <summary>The tabs that show one calendar month of their own: they open on a year and month, and on nothing else.</summary>
    public IReadOnlySet<ProtonPageTab> ByMonth { get; init; } = new HashSet<ProtonPageTab>();

    /// <summary>The tabs that show how things stand, whatever the page's period: they open without one.</summary>
    public IReadOnlySet<ProtonPageTab> Standing { get; init; } = new HashSet<ProtonPageTab>();

    /// <summary>The first day the app's figures go back to: "all time" on the Financials page starts here.</summary>
    public static readonly DateOnly Earliest = new(2000, 1, 1);

    /// <summary>
    /// The days asked for, checked: a year, a month of a year, or the days themselves (<paramref name="to"/> left out
    /// means today). A period still running ends today, as the pages end it. Null when no period was asked for.
    /// </summary>
    /// <exception cref="ProtonToolInputException">The days don't make a period this page can show; the message says what does.</exception>
    public (DateOnly From, DateOnly To)? Resolve(int? year, int? month, DateOnly? from, DateOnly? to, DateOnly today)
    {
        if (year is null && month is null && from is null && to is null)
        {
            return null;
        }

        var (start, end) = from is not null || to is not null ? Days(year, month, from, to, today) : Calendar(year, month);
        if (start > today)
        {
            throw new ProtonToolInputException("That period hasn't started: the page has no figures for it yet.");
        }

        end = end > today ? today : end;
        var first = First ?? Earliest;
        if (start < first)
        {
            throw new ProtonToolInputException($"The page goes back to {first:yyyy-MM-dd} at the earliest.");
        }

        return MaxDays is { } most && end.DayNumber - start.DayNumber >= most
            ? throw new ProtonToolInputException($"The page shows at most {most} days at a time.")
            : (start, end);
    }

    private static (DateOnly Start, DateOnly End) Days(int? year, int? month, DateOnly? from, DateOnly? to, DateOnly today)
    {
        if (year is not null || month is not null)
        {
            throw new ProtonToolInputException("Give a year (and month), or from and to, not both.");
        }

        if (from is not { } start)
        {
            throw new ProtonToolInputException("Give the period's first day too (from).");
        }

        var end = to ?? today;
        return to is not null && end < start
            ? throw new ProtonToolInputException("The period ends before it starts.")
            : (start, end);
    }

    private static (DateOnly Start, DateOnly End) Calendar(int? year, int? month)
    {
        if (year is not { } ofYear)
        {
            throw new ProtonToolInputException("Give the month's year too.");
        }

        if (ofYear < Earliest.Year || ofYear > DateOnly.MaxValue.Year - 1 || month is < 1 or > 12)
        {
            throw new ProtonToolInputException("That isn't a year and month the page has.");
        }

        var start = new DateOnly(ofYear, month ?? 1, 1);
        return (start, (month is null ? start.AddYears(1) : start.AddMonths(1)).AddDays(-1));
    }
}
