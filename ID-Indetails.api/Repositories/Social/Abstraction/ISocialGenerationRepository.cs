using ID_Indetails.api.Models;

namespace ID_Indetails.api.Repositories.Social.Abstraction;

/// <summary>A Higgsfield job with the names it is shown with.</summary>
public sealed record SocialGenerationRow(SocialGeneration Generation, string SourceName, string? SecondName, string? RequesterName);

/// <summary>What a library item was made from: the job that made it and the picture it started from.</summary>
/// <param name="SourceThumbKey">The source's thumbnail, while it is in the library.</param>
public sealed record SocialGenerationOrigin(
    long GenerationId, Enums.SocialGenerationKind Kind, string Preset, long SourceAssetId, string SourceName, string? SourceThumbKey, bool ByProton);

/// <summary>A job's money and who asked for it, as its month's spending counts it.</summary>
public sealed record SocialGenerationSpendRow(
    long Id,
    Enums.SocialGenerationKind Kind,
    Enums.SocialGenerationStatus Status,
    long RequestedById,
    string RequesterName,
    bool ByProton,
    long? PlanRunId,
    DateTime CreatedAt,
    decimal EstimateUsd,
    decimal CostUsd);

/// <summary>What a job was charged, on the day it was asked for: a company expense (the company overview's AI media line).</summary>
public sealed record SocialGenerationCharge(DateTime CreatedAt, decimal CostUsd);

/// <summary>A cap someone set, with their name.</summary>
public sealed record SocialGenerationCapRow(long Id, DateOnly Month, decimal AmountUsd, string? Note, string SetBy, DateTime SetAt);

/// <summary>A "Plan with Proton" run, as Higgsfield's spending names it.</summary>
public sealed record SocialPlanRunSummary(
    long Id, Enums.SocialPlanRunStatus Status, long StartedById, string StartedBy, DateOnly From, DateOnly To, decimal MediaLimitUsd, DateTime CreatedAt);

/// <summary>The Higgsfield jobs of the Social media area (docs/social-media.md, "Made with Higgsfield").</summary>
public interface ISocialGenerationRepository
{
    void Add(SocialGeneration generation);

    /// <summary>A job, tracked, to change it.</summary>
    Task<SocialGeneration?> GetAsync(long id, CancellationToken cancellationToken = default);

    Task<SocialGenerationRow?> GetRowAsync(long id, CancellationToken cancellationToken = default);

    /// <summary>The newest jobs first.</summary>
    Task<IReadOnlyList<SocialGenerationRow>> ListAsync(int take, CancellationToken cancellationToken = default);

    /// <summary>
    /// What the jobs asked for since <paramref name="since"/> take of the month: what was charged for those that ended,
    /// and the estimate of those still queued or being made.
    /// </summary>
    Task<decimal> UsedSinceAsync(DateTime since, CancellationToken cancellationToken = default);

    /// <summary>What a "Plan with Proton" run's jobs took: charged for those that ended, estimated for those still open.</summary>
    Task<decimal> UsedByPlanRunAsync(long runId, CancellationToken cancellationToken = default);

    /// <summary>A run's jobs asked for since <paramref name="since"/>, oldest first, untracked.</summary>
    Task<IReadOnlyList<SocialGeneration>> OfPlanRunAsync(long runId, DateTime since, CancellationToken cancellationToken = default);

    /// <summary>The oldest job waiting to be sent, tracked.</summary>
    Task<SocialGeneration?> NextQueuedAsync(CancellationToken cancellationToken = default);

    /// <summary>The jobs Higgsfield is making, tracked, oldest first.</summary>
    Task<IReadOnlyList<SocialGeneration>> RunningAsync(CancellationToken cancellationToken = default);

    /// <summary>Whether any job is waiting to be sent or being made.</summary>
    Task<bool> AnyOpenAsync(CancellationToken cancellationToken = default);

    /// <summary>The jobs asked for since <paramref name="since"/>, with their money and who asked, oldest first.</summary>
    Task<IReadOnlyList<SocialGenerationSpendRow>> SpendSinceAsync(DateTime since, CancellationToken cancellationToken = default);

    /// <summary>The jobs waiting to be sent or being made, oldest first.</summary>
    Task<IReadOnlyList<SocialGenerationRow>> OpenAsync(CancellationToken cancellationToken = default);

    /// <summary>What the jobs asked for from <paramref name="from"/> up to <paramref name="to"/> were charged, those charged anything.</summary>
    Task<IReadOnlyList<SocialGenerationCharge>> ChargedAsync(DateTime from, DateTime to, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SocialPlanRunSummary>> PlanRunsAsync(IReadOnlyCollection<long> ids, CancellationToken cancellationToken = default);

    void AddCap(SocialGenerationCap cap);

    /// <summary>The cap set for <paramref name="month"/>: the newest setting from that month or before; null when none was ever set.</summary>
    Task<decimal?> CapOfAsync(DateOnly month, CancellationToken cancellationToken = default);

    /// <summary>Every cap set, the newest first.</summary>
    Task<IReadOnlyList<SocialGenerationCapRow>> CapsAsync(CancellationToken cancellationToken = default);

    /// <summary>What each of these jobs made its item from, by job id.</summary>
    Task<IReadOnlyDictionary<long, SocialGenerationOrigin>> OriginsAsync(IReadOnlyCollection<long> generationIds, CancellationToken cancellationToken = default);
}
