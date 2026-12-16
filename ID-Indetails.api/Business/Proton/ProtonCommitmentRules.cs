using System.Globalization;
using ID_Indetails.api.Enums;

namespace ID_Indetails.api.Business.Proton;

/// <summary>How Proton brings a person's commitments back to them (Proton:FollowUps).</summary>
/// <param name="MaxOpen">The most open commitments one person has at a time.</param>
/// <param name="MaxDaysAhead">How far ahead something can be due.</param>
/// <param name="RaiseAgainHours">While a promise or something waited for stays open past its time, how often its owner is told again.</param>
/// <param name="RaiseForDays">For how many days past its time they are told again; after that it is only listed.</param>
public sealed record ProtonCommitmentLimits(int MaxOpen, int MaxDaysAhead, int RaiseAgainHours, int RaiseForDays);

/// <summary>
/// What a person may ask Proton to keep track of (decided 15 December 2026), and when it tells them: a promise of
/// theirs, something they wait for from someone, or a reminder. It is their own note in their own words, so it holds no
/// secret and nobody's pay, and it is never an order to Proton. A reminder is told once, at its time, and is then done;
/// a promise or something waited for is told at its time and again each day for a while, until they close it.
/// </summary>
public static class ProtonCommitmentRules
{
    public const int MaxTextLength = 300;

    /// <summary>Commitments made while one question is answered, so one message can't fill the list.</summary>
    public const int MaxPerQuestion = 5;

    /// <summary>The hour a day given without a time means, in company time.</summary>
    public const int DefaultHour = 9;

    private static readonly string[] Formats = ["yyyy-MM-dd'T'HH:mm", "yyyy-MM-dd HH:mm", "yyyy-MM-dd'T'HH:mm:ss", "yyyy-MM-dd"];

    /// <summary>What it is, as it is kept: one line, single spaces.</summary>
    public static string Tidy(string text) => ProtonMemoryFileRules.Tidy(text);

    /// <summary>Why <paramref name="text"/> (already tidied) can't be kept, in words for the model; null when it can.</summary>
    public static string? Problem(string text)
    {
        if (text.Length == 0 || text.Length > MaxTextLength)
        {
            return $"What to keep track of is 1 to {MaxTextLength} characters: one thing, said shortly.";
        }

        if (ProtonMemoryFileRules.HoldsSecret(text))
        {
            return "Passwords, codes, keys and bank or card details are never kept, in a reminder either.";
        }

        return ProtonMemoryFileRules.HoldsPay(text) ? "Nobody's pay is kept in what I track: say it without the pay." : null;
    }

    /// <summary>
    /// A day, or a day and a time, as the model writes it in company time (<c>2026-12-17</c>, <c>2026-12-17T09:30</c>);
    /// a day alone means <see cref="DefaultHour"/> o'clock. Null when it isn't one.
    /// </summary>
    public static (DateOnly Day, int Minutes)? ParseLocal(string? text)
    {
        if (!DateTime.TryParseExact(text?.Trim(), Formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var local))
        {
            return null;
        }

        var hasTime = text!.Trim().Length > 10;
        return (DateOnly.FromDateTime(local), hasTime ? (local.Hour * 60) + local.Minute : DefaultHour * 60);
    }

    /// <summary>Why something can't be due at <paramref name="dueAt"/>; null when it can.</summary>
    public static string? DueProblem(ProtonCommitmentKind kind, DateTime dueAt, DateTime now, ProtonCommitmentLimits limits)
    {
        if (dueAt > now.AddDays(limits.MaxDaysAhead))
        {
            return $"That is more than {limits.MaxDaysAhead} days ahead: keep it nearer, or without a time.";
        }

        // a promise can already be late when it is written down; a reminder for a time that has passed tells nobody anything
        return kind == ProtonCommitmentKind.Reminder && dueAt <= now ? "That time has already passed. Ask the user when they want to be reminded." : null;
    }

    /// <summary>Why one more can't be kept; null when it can.</summary>
    public static string? Full(int open, ProtonCommitmentLimits limits)
        => open >= limits.MaxOpen ? $"{limits.MaxOpen} things are already being tracked for the user, the most there can be. Close some first." : null;

    /// <summary>Open and past its time.</summary>
    public static bool Overdue(ProtonCommitmentStatus status, DateTime? dueAt, DateTime now) => status == ProtonCommitmentStatus.Open && dueAt <= now;

    /// <summary>
    /// Whether its owner is told now: at its time, and for a promise or something waited for again every
    /// <see cref="ProtonCommitmentLimits.RaiseAgainHours"/> for <see cref="ProtonCommitmentLimits.RaiseForDays"/> days.
    /// </summary>
    public static bool ShouldRaise(
        ProtonCommitmentKind kind, ProtonCommitmentStatus status, DateTime? dueAt, DateTime? lastRaisedAt, DateTime now, ProtonCommitmentLimits limits)
    {
        if (!Overdue(status, dueAt, now))
        {
            return false;
        }

        if (lastRaisedAt is not { } last || last < dueAt)
        {
            return true;
        }

        return kind != ProtonCommitmentKind.Reminder
               && now - last >= TimeSpan.FromHours(limits.RaiseAgainHours)
               && now - dueAt!.Value <= TimeSpan.FromDays(limits.RaiseForDays);
    }

    /// <summary>A reminder has done its work once its owner was told; the others stay open until they close them.</summary>
    public static bool DoneOnceRaised(ProtonCommitmentKind kind) => kind == ProtonCommitmentKind.Reminder;

    /// <summary>
    /// Whether a commitment's own words may show on a phone's lock screen. They are the owner's note to themselves, but
    /// a lock screen is read by whoever is near, so one that holds a figure (an amount, a phone or account number) or a
    /// currency is told there as "something you asked me to keep track of", and read in full in the app.
    /// </summary>
    public static bool SafeOnLockScreen(string text) => !Figures.IsMatch(text);

    private static readonly System.Text.RegularExpressions.Regex Figures = new(
        @"\d{3,}|\d[.,]\d|[$€£]|\b(usd|lbp|eur|dollars?|euros?|pounds?|liras?)\b",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant,
        TimeSpan.FromMilliseconds(100));
}
