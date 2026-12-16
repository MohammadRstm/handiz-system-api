namespace ID_Indetails.api.Business.Proton;

/// <summary>What a change confirmed for later is held to (Proton:FollowUps).</summary>
/// <param name="MinMinutesAhead">The nearest time a change can be scheduled for; nearer than that, it is simply done on its confirmation.</param>
/// <param name="MaxDaysAhead">The furthest.</param>
/// <param name="MaxWaiting">The most scheduled changes one person has waiting.</param>
/// <param name="MaxLateHours">A change found this long past its time (the server was down) is not run: its moment has passed.</param>
public sealed record ProtonScheduleLimits(int MinMinutesAhead, int MaxDaysAhead, int MaxWaiting, int MaxLateHours);

/// <summary>
/// A change the user confirms now and Proton carries out later (decided 15 December 2026). It runs with nobody
/// watching, so only the everyday changes that may run without a card can be scheduled (never one that emails outside
/// the company, moves money, deletes, or changes access or rules), the card still takes their yes, and at its time it
/// runs once, as them, if their access is what it was when they said yes.
/// </summary>
public static class ProtonScheduleRules
{
    /// <summary>Why a change can't be scheduled for <paramref name="runAt"/>, in words for the model; null when it can.</summary>
    /// <param name="waiting">How many scheduled changes the person already has waiting.</param>
    public static string? Problem(DateTime runAt, DateTime now, int waiting, ProtonScheduleLimits limits)
    {
        if (runAt <= now)
        {
            return "That time has already passed. Ask the user when they want it done, or leave the time out to do it now.";
        }

        if (runAt > now.AddDays(limits.MaxDaysAhead))
        {
            return $"A change can be scheduled at most {limits.MaxDaysAhead} days ahead. Offer to remind them nearer the time instead.";
        }

        return waiting >= limits.MaxWaiting
            ? $"{limits.MaxWaiting} scheduled changes are already waiting for the user, the most there can be. They can cancel one first."
            : null;
    }

    /// <summary>Near enough that it is carried out on its confirmation instead of waiting.</summary>
    public static bool RunsOnConfirm(DateTime? runAt, DateTime now, ProtonScheduleLimits limits)
        => runAt is not { } at || at <= now.AddMinutes(limits.MinMinutesAhead);

    /// <summary>A time as people read it, from the company's local time: "Thu 17 Dec 2026, 09:00".</summary>
    public static string When(DateTime companyTime) => companyTime.ToString("ddd d MMM yyyy, HH:mm", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Found too long after its time to still be what the user meant.</summary>
    public static bool Missed(DateTime runAt, DateTime now, ProtonScheduleLimits limits) => now - runAt > TimeSpan.FromHours(limits.MaxLateHours);
}
