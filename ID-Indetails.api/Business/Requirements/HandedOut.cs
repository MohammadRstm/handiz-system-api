namespace ID_Indetails.api.Business.Requirements;

/// <summary>Where a piece of work someone handed out stands.</summary>
public enum HandedOutState
{
    /// <summary>Open, and its deadline has passed.</summary>
    Overdue,
    /// <summary>Open, due from today to <see cref="HandedOut.SoonDays"/> days ahead.</summary>
    DueSoon,
    /// <summary>Open, due later or with no deadline.</summary>
    Open,
    /// <summary>Done within the days asked for.</summary>
    Done,
}

/// <summary>
/// The work someone handed out (roadmap item 8): the requirements they added and assigned to others, so they can see
/// where each stands without opening every project. Late first (the longest late first), then due soon, then the rest
/// open (soonest deadline first, undated last, oldest first), then what was done lately (most recent first).
/// </summary>
public static class HandedOut
{
    public const int SoonDays = MyRequirements.SoonDays;

    public const int DefaultDays = 14;

    public const int MaxDays = 90;

    public sealed record Item(long Id, DateOnly? Deadline, bool IsDone, DateTime CreatedAt, DateTime? DoneAt);

    public sealed record Summary(IReadOnlyList<Item> Items, int Open, int Overdue, int DueSoon, int Done);

    public static HandedOutState StateOf(DateOnly? deadline, bool isDone, DateOnly today)
    {
        if (isDone)
        {
            return HandedOutState.Done;
        }

        if (RequirementRules.IsOverdue(deadline, false, today))
        {
            return HandedOutState.Overdue;
        }

        return deadline is { } d && d <= today.AddDays(SoonDays) ? HandedOutState.DueSoon : HandedOutState.Open;
    }

    public static Summary Summarise(IReadOnlyList<Item> items, DateOnly today)
    {
        var open = items.Where(i => !i.IsDone)
            .OrderBy(i => StateOf(i.Deadline, false, today))
            .ThenBy(i => i.Deadline is null)
            .ThenBy(i => i.Deadline)
            .ThenBy(i => i.CreatedAt)
            .ThenBy(i => i.Id)
            .ToList();
        var done = items.Where(i => i.IsDone).OrderByDescending(i => i.DoneAt).ThenByDescending(i => i.Id).ToList();
        return new Summary([.. open, .. done], open.Count,
            open.Count(i => StateOf(i.Deadline, false, today) == HandedOutState.Overdue),
            open.Count(i => StateOf(i.Deadline, false, today) == HandedOutState.DueSoon),
            done.Count);
    }
}
