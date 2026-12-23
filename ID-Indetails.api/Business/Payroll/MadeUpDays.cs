namespace ID_Indetails.api.Business.Payroll;

/// <summary>
/// Which short days a month's overtime made up. Which overtime makes up hours, and how much, is the ledger's
/// (<see cref="HoursLedger.Result.MadeUpByWork"/>), so pay never depends on this: it only says which days it covered.
/// <list type="bullet">
/// <item>The oldest short day is always filled first, however little it is short, with the month's earliest overtime,
/// worked before or after it. Overtime of another month never counts.</item>
/// <item>Excused minutes name no day, and work approved as normal hours on a day off belongs to no short day. What they
/// cover of the month fills the oldest short days before any overtime does, so the days add up to the ledger.</item>
/// </list>
/// </summary>
public static class MadeUpDays
{
    /// <summary>The part of a work entry's overtime that went to a short day.</summary>
    public sealed record Cover(long WorkId, int Minutes);

    /// <param name="Short">The day as it was short, before anything covered it.</param>
    /// <param name="Excused">Covered by excused minutes or normal hours on a day off.</param>
    /// <param name="MadeUp">Covered by overtime.</param>
    /// <param name="Missing">Still short.</param>
    /// <param name="By">The overtime that made it up, earliest first.</param>
    public sealed record Day(HoursLedger.ShortDay Short, int Excused, int MadeUp, int Missing, IReadOnlyList<Cover> By);

    /// <param name="shortDays">The month's short days, oldest first.</param>
    /// <param name="work">The work <paramref name="ledger"/> was built from, in date order.</param>
    public static IReadOnlyList<Day> Of(
        IReadOnlyList<HoursLedger.ShortDay> shortDays,
        HoursLedger.Result ledger,
        IReadOnlyList<Overtime.Split> work)
    {
        var excusedLeft = Math.Max(0, shortDays.Sum(d => d.Short) - ledger.MadeUp - ledger.Short);
        // each entry's made-up minutes not yet given to a day; the first ones are used up first
        var overtime = work
            .Select(w => new Cover(w.Id, ledger.MadeUpByWork.GetValueOrDefault(w.Id)))
            .Where(c => c.Minutes > 0)
            .ToList();
        var next = 0;

        var days = new List<Day>();
        foreach (var day in shortDays)
        {
            var excused = Math.Min(excusedLeft, day.Short);
            excusedLeft -= excused;

            var missing = day.Short - excused;
            var by = new List<Cover>();
            while (missing > 0 && next < overtime.Count)
            {
                var entry = overtime[next];
                var used = Math.Min(missing, entry.Minutes);
                by.Add(entry with { Minutes = used });
                missing -= used;
                if (used == entry.Minutes)
                {
                    next++;
                }
                else
                {
                    overtime[next] = entry with { Minutes = entry.Minutes - used };
                }
            }

            days.Add(new Day(day, excused, by.Sum(c => c.Minutes), missing, by));
        }

        return days;
    }
}
