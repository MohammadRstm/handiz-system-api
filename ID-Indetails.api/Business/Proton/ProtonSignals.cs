using ID_Indetails.api.Business.Finance;
using ID_Indetails.api.Enums;

namespace ID_Indetails.api.Business.Proton;

/// <summary>
/// The approved thresholds (Proton:Insights), only these let Proton call a change notable or unusual, and the existing
/// Design report rules for idle and close-out projects.
/// </summary>
public sealed record ProtonThresholds(
    int NotablePct,
    decimal NotableHours,
    decimal NotableUsd,
    decimal UnusualHigh,
    decimal UnusualLow,
    int BaselinePeriods,
    int TargetSoonDays,
    int IdleDays,
    int CloseoutProgress);

/// <summary>What an attention signal is about, most pressing first: the order is the ranking.</summary>
public enum ProtonSignalKind
{
    OverdueInvoice,
    FinishedOwed,
    ProjectOverdue,
    OverdueRequirements,
    CostHigh,
    NoPayment,
    TargetSoon,
    HoursUnusual,
    HoursChange,
    CostChange,
    Idle,
    Closeout,
    OnHold,
    NotLogging,
}

/// <param name="ProjectId">Null for signals about a whole domain (people not logging).</param>
/// <param name="Weight">Orders signals of one kind: days, an amount, or both for an overdue invoice, bigger first.</param>
/// <param name="Fact">The measured facts, in words.</param>
/// <param name="Rule">The rule that fired, in words.</param>
/// <param name="Count">How many things it is about: a project's overdue requirements, the people not logging; otherwise 1.</param>
/// <param name="Amount">The USD owed, for what is owed (an overdue invoice, a finished project's balance): these add up.</param>
/// <param name="Days">How many days late, for what is late.</param>
public sealed record ProtonSignal(
    ProtonSignalKind Kind, long? ProjectId, string? ProjectName, string? Domain, decimal Weight, string Fact, string Rule,
    int Count = 1, decimal? Amount = null, int? Days = null);

/// <summary>Everything that fired for one project (or one domain-wide signal), in ranking order.</summary>
public sealed record ProtonSignalGroup(long? ProjectId, string? ProjectName, string? Domain, IReadOnlyList<ProtonSignal> Signals);

/// <summary>Every signal of one kind in one business, added up, whatever part of the list was shown.</summary>
/// <param name="Count">How many invoices, projects, requirements or people.</param>
/// <param name="Projects">On how many projects; 0 for a signal about the business.</param>
/// <param name="Usd">What is owed on them in all, where the kind is about money owed.</param>
/// <param name="LargestUsd">The biggest of those.</param>
/// <param name="LongestDays">The longest one is late, where the kind is about lateness.</param>
/// <param name="LargestOn">The projects <paramref name="LargestUsd"/> is owed on: more than one when they are level.</param>
/// <param name="LongestOn">The projects <paramref name="LongestDays"/> is of.</param>
public sealed record ProtonSignalTotal(
    ProtonSignalKind Kind, string? Domain, int Count, int Projects, decimal? Usd, decimal? LargestUsd, int? LongestDays,
    string? LargestOn = null, string? LongestOn = null);

/// <summary>
/// The rules behind "what should I look at?". Each reuses an existing business rule where there is one (idle, close-out,
/// cost warning, overdue) and the approved thresholds otherwise; nothing here judges a person.
/// </summary>
public static class ProtonSignals
{
    public static string IdleRule(ProtonThresholds t) => $"an active Design project with no work logged for {t.IdleDays} days or more";

    public static string CloseoutRule(ProtonThresholds t) => $"an active project at {t.CloseoutProgress}% progress or more";

    public static string CostHighRule => $"cost past {MoneyAttention.CostWarning * 100:0}% of the agreed revenue";

    public const string OverdueRule = "an active or on-hold project whose target date has passed";

    public const string RankingRule =
        "ranked by what is most pressing first (overdue invoices, then finished projects still owed, target dates passed, overdue " +
        "requirements, and the rest); overdue invoices among themselves by the amount × the days late, a project's added together";

    public static string TargetSoonRule(ProtonThresholds t) => $"an active project with its target date within {t.TargetSoonDays} days";

    public static string NotableHoursRule(ProtonThresholds t) => $"a change of {t.NotablePct}% or more and at least {t.NotableHours:0.#} h";

    public static string NotableMoneyRule(ProtonThresholds t) => $"a change of {t.NotablePct}% or more and at least {t.NotableUsd:0} USD";

    public static string UnusualRule(ProtonThresholds t)
        => $"{t.UnusualHigh:0.##}× or more, or {t.UnusualLow:0.##}× or less, of the average of the {t.BaselinePeriods} periods before, and at least {t.NotableHours:0.#} h from it";

    /// <summary>
    /// A change big enough to call notable: at least <see cref="ProtonThresholds.NotablePct"/> and
    /// <paramref name="floor"/>. From nothing, the floor alone decides.
    /// </summary>
    public static bool IsNotable(ProtonChange change, decimal floor, ProtonThresholds t)
        => Math.Abs(change.Diff) >= floor && (change.Pct is not { } pct || Math.Abs(pct) >= t.NotablePct);

    /// <summary>Far enough from a <see cref="ProtonTrends.Baseline"/> to call unusual; never without a baseline.</summary>
    public static bool IsUnusual(decimal current, decimal? baseline, decimal floor, ProtonThresholds t)
        => baseline is { } b && Math.Abs(current - b) >= floor && (current >= b * t.UnusualHigh || current <= b * t.UnusualLow);

    public static bool IsTargetSoon(DateOnly? targetDate, ProjectStatus status, DateOnly today, ProtonThresholds t)
        => status == ProjectStatus.Active && targetDate is { } target && target >= today && target.DayNumber - today.DayNumber <= t.TargetSoonDays;

    public static bool IsIdle(int daysSinceWork, ProtonThresholds t) => daysSinceWork >= t.IdleDays;

    public static bool IsCloseout(ProjectStatus status, int progressPct, ProtonThresholds t) => status == ProjectStatus.Active && progressPct >= t.CloseoutProgress;

    /// <summary>
    /// One entry per project with all of its signals, ranked by its most pressing kind and then by the weight of its
    /// signals of that kind together (two overdue invoices press more than either); at most <paramref name="limit"/>
    /// after the first <paramref name="offset"/>, and how many more come after them.
    /// </summary>
    public static (IReadOnlyList<ProtonSignalGroup> Groups, int More) Rank(IEnumerable<ProtonSignal> signals, int limit, int offset = 0)
    {
        var groups = signals
            .GroupBy(s => s.ProjectId is { } id ? $"p{id}" : $"{s.Kind}:{s.Domain}")
            .Select(g =>
            {
                var ordered = g.OrderBy(s => s.Kind).ThenByDescending(s => s.Weight).ToList();
                return new ProtonSignalGroup(ordered[0].ProjectId, ordered[0].ProjectName, ordered[0].Domain, ordered);
            })
            .OrderBy(g => g.Signals[0].Kind)
            .ThenByDescending(g => g.Signals.TakeWhile(s => s.Kind == g.Signals[0].Kind).Sum(s => s.Weight))
            .ThenBy(g => g.ProjectId ?? long.MaxValue)
            .ToList();
        var shown = groups.Skip(offset).Take(limit).ToList();
        return (shown, Math.Max(0, groups.Count - offset - shown.Count));
    }

    /// <summary>What fired in all, by kind and business, most pressing kind first: every signal counts, listed or not.</summary>
    public static IReadOnlyList<ProtonSignalTotal> Totals(IEnumerable<ProtonSignal> signals)
        => signals
            .GroupBy(s => (s.Kind, s.Domain))
            .OrderBy(g => g.Key.Kind)
            .ThenBy(g => g.Key.Domain, StringComparer.Ordinal)
            .Select(g => new ProtonSignalTotal(
                g.Key.Kind,
                g.Key.Domain,
                g.Sum(s => s.Count),
                g.Where(s => s.ProjectId is not null).Select(s => s.ProjectId).Distinct().Count(),
                g.Any(s => s.Amount is not null) ? g.Sum(s => s.Amount ?? 0) : null,
                g.Max(s => s.Amount),
                g.Max(s => s.Days),
                Of(g, s => s.Amount),
                Of(g, s => s.Days)))
            .ToList();

    /// <summary>Whose the biggest figure of a kind is, or the model picks one from the part of the list it was given.</summary>
    private static string? Of(IEnumerable<ProtonSignal> signals, Func<ProtonSignal, decimal?> figure)
    {
        var most = signals.Max(figure);
        var names = most is null ? [] : signals.Where(s => figure(s) == most).Select(s => s.ProjectName).OfType<string>().Distinct().ToList();
        return names.Count is > 0 and <= 3 ? string.Join(", ", names) : null;
    }
}
