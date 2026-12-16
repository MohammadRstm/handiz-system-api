using ID_Indetails.api.Enums;

namespace ID_Indetails.api.Business.Social;

/// <summary>One Higgsfield job, as its month's spending counts it.</summary>
/// <param name="Month">The company-time-zone month it was asked for in: the month whose cap it counts against.</param>
public sealed record SocialGenerationSpend(
    long Id,
    SocialGenerationKind Kind,
    SocialGenerationStatus Status,
    long RequestedById,
    string RequesterName,
    bool ByProton,
    long? PlanRunId,
    DateOnly Month,
    decimal EstimateUsd,
    decimal CostUsd);

/// <summary>A cap someone set, from its month on.</summary>
public sealed record SocialGenerationCapSetting(long Id, DateOnly Month, decimal AmountUsd);

/// <summary>Jobs and what they took.</summary>
public sealed record SpendTotal(int Jobs, decimal UsedUsd);

/// <summary>
/// Higgsfield's money (docs/social-media.md, "Spending and the cap"). A job takes from the month it was asked for in:
/// what it was charged once it ended, and its estimate while it is queued or being made, so the cap counts what is being
/// made too. A month's cap is the newest setting starting on or before it, else the configured one.
/// </summary>
public static class SocialGenerationSpending
{
    public static bool IsOpen(SocialGenerationStatus status) => status is SocialGenerationStatus.Queued or SocialGenerationStatus.Running;

    /// <summary>What a job takes of its month: charged once it ended, estimated while it is open.</summary>
    public static decimal Used(SocialGenerationSpend job) => IsOpen(job.Status) ? job.EstimateUsd : job.CostUsd;

    /// <summary>Who asked for it: a person by hand, Proton in a chat, or a "Plan with Proton" run.</summary>
    public static SocialGenerationSource SourceOf(SocialGenerationSpend job) => SourceOf(job.ByProton, job.PlanRunId);

    public static SocialGenerationSource SourceOf(bool byProton, long? planRunId)
        => planRunId is not null ? SocialGenerationSource.PlanRun
            : byProton ? SocialGenerationSource.Proton
            : SocialGenerationSource.ByHand;

    /// <summary>The cap in force in <paramref name="month"/>: the newest setting from that month or before, else <paramref name="configuredUsd"/>.</summary>
    public static decimal CapOf(DateOnly month, IEnumerable<SocialGenerationCapSetting> settings, decimal configuredUsd)
        => settings.Where(s => s.Month <= month).OrderByDescending(s => s.Month).ThenByDescending(s => s.Id).FirstOrDefault()?.AmountUsd
           ?? configuredUsd;

    /// <summary>How much of the cap is used, 0 to 100. A cap of 0 is full as soon as anything is used.</summary>
    public static int UsedPct(decimal usedUsd, decimal capUsd)
        => capUsd <= 0 ? (usedUsd > 0 ? 100 : 0) : (int)Math.Min(100, Math.Floor(usedUsd / capUsd * 100));

    public static decimal Remaining(decimal usedUsd, decimal capUsd) => Math.Max(0, capUsd - usedUsd);

    public static SpendTotal Total(IEnumerable<SocialGenerationSpend> jobs)
    {
        var list = jobs.ToList();
        return new SpendTotal(list.Count, list.Sum(Used));
    }

    /// <summary>Each kind's jobs and what they took, the costliest first.</summary>
    public static IReadOnlyList<(SocialGenerationKind Kind, SpendTotal Total)> ByKind(IEnumerable<SocialGenerationSpend> jobs)
        => jobs.GroupBy(j => j.Kind)
            .Select(g => (g.Key, Total(g)))
            .OrderByDescending(k => k.Item2.UsedUsd).ThenBy(k => k.Key)
            .ToList();

    /// <summary>By hand, by Proton in a chat, by "Plan with Proton" runs: always all three, in that order.</summary>
    public static IReadOnlyList<(SocialGenerationSource Source, SpendTotal Total)> BySource(IEnumerable<SocialGenerationSpend> jobs)
    {
        var list = jobs.ToList();
        return Enum.GetValues<SocialGenerationSource>().Select(s => (s, Total(list.Where(j => SourceOf(j) == s)))).ToList();
    }

    /// <summary>Who asked: each person's jobs (those Proton asked for on their behalf among them), the costliest first.</summary>
    public static IReadOnlyList<(long UserId, string Name, SpendTotal Total, int ByProton)> ByPerson(IEnumerable<SocialGenerationSpend> jobs)
        => jobs.GroupBy(j => j.RequestedById)
            .Select(g => (g.Key, g.First().RequesterName, Total(g), g.Count(j => j.ByProton)))
            .OrderByDescending(p => p.Item3.UsedUsd).ThenBy(p => p.Item2, StringComparer.Ordinal)
            .ToList();

    /// <summary>Each "Plan with Proton" run's jobs and what they took, the newest run first.</summary>
    public static IReadOnlyList<(long RunId, SpendTotal Total)> ByPlanRun(IEnumerable<SocialGenerationSpend> jobs)
        => jobs.Where(j => j.PlanRunId is not null)
            .GroupBy(j => j.PlanRunId!.Value)
            .Select(g => (g.Key, Total(g)))
            .OrderByDescending(r => r.Key)
            .ToList();

    /// <summary>Each of <paramref name="months"/> with its cap and what its jobs took, in the order given.</summary>
    public static IReadOnlyList<(DateOnly Month, decimal CapUsd, SpendTotal Total)> ByMonth(
        IReadOnlyList<DateOnly> months, IEnumerable<SocialGenerationSpend> jobs, IReadOnlyList<SocialGenerationCapSetting> settings, decimal configuredUsd)
    {
        var byMonth = jobs.ToLookup(j => j.Month);
        return months.Select(m => (m, CapOf(m, settings, configuredUsd), Total(byMonth[m]))).ToList();
    }
}
