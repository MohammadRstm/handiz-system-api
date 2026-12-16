using ID_Indetails.api.DTO.Response.Common;
using ID_Indetails.api.Enums;

namespace ID_Indetails.api.DTO.Response.Social;

/// <summary>The month's Higgsfield spending, for those who see what it costs.</summary>
/// <param name="UsedUsd">What was spent this calendar month, with the estimates of what is still being made.</param>
public sealed record SocialGenerationMonthResponse(decimal UsedUsd, decimal CapUsd);

/// <summary>What making something would cost, and whether it fits the month.</summary>
public sealed record SocialGenerationEstimateResponse(decimal Usd, SocialGenerationMonthResponse Month, bool Fits);

/// <summary>A library item named by a job.</summary>
public sealed record SocialGenerationPictureResponse(long Id, string Name);

/// <summary>Something Higgsfield is asked to make, is making or made.</summary>
/// <param name="Prompt">The person's own prompt, exactly as sent, when the preset is <c>own</c>.</param>
/// <param name="ResultAssetId">The library item it made, once done.</param>
/// <param name="Error">Why it failed or was refused, in words safe to show.</param>
/// <param name="EstimateUsd">What it was expected to cost; null for those who don't see prices.</param>
/// <param name="CostUsd">What it cost: 0 when it failed or was refused. Null for those who don't see prices.</param>
public sealed record SocialGenerationResponse(
    long Id,
    SocialGenerationKind Kind,
    SocialGenerationStatus Status,
    SocialGenerationPictureResponse Source,
    SocialGenerationPictureResponse? Second,
    string Preset,
    int? DurationSeconds,
    string? Note,
    string? Prompt,
    long? ResultAssetId,
    string? Error,
    PersonRefResponse RequestedBy,
    bool ByProton,
    DateTime CreatedAt,
    DateTime? FinishedAt,
    decimal? EstimateUsd,
    decimal? CostUsd);

/// <summary>A kind of thing Higgsfield makes, and its presets in the order they are offered.</summary>
public sealed record SocialGenerationKindResponse(SocialGenerationKind Kind, bool IsVideo, bool TakesTwoPictures, IReadOnlyList<string> Presets);

/// <summary>The newest jobs, and what can be made.</summary>
/// <param name="Available">Whether Higgsfield is set up on this server; nothing can be made while it isn't.</param>
/// <param name="CanMake">Whether the caller may make media.</param>
/// <param name="Month">The month's spending; null for those who don't see prices.</param>
/// <param name="Durations">A video's lengths, in seconds.</param>
public sealed record SocialGenerationsResponse(
    IReadOnlyList<SocialGenerationResponse> Items,
    bool Available,
    bool CanMake,
    SocialGenerationMonthResponse? Month,
    IReadOnlyList<SocialGenerationKindResponse> Kinds,
    IReadOnlyList<int> Durations);

/// <summary>A monthly cap someone set, from its month on.</summary>
public sealed record HiggsfieldCapResponse(long Id, DateOnly Month, decimal AmountUsd, string? Note, string SetBy, DateTime SetAt);

/// <summary>A job still waiting to be sent or being made, with what it is expected to cost.</summary>
/// <param name="PlanRunId">The "Plan with Proton" run it is made for.</param>
public sealed record HiggsfieldMakingResponse(
    long Id,
    SocialGenerationKind Kind,
    SocialGenerationStatus Status,
    string Preset,
    int? DurationSeconds,
    SocialGenerationPictureResponse Source,
    PersonRefResponse RequestedBy,
    SocialGenerationSource By,
    long? PlanRunId,
    DateTime CreatedAt,
    decimal EstimateUsd);

/// <param name="CapUsd">The cap in force that month.</param>
/// <param name="UsedUsd">What its jobs took: charged, or estimated while still being made.</param>
public sealed record HiggsfieldMonthResponse(DateOnly Month, decimal CapUsd, decimal UsedUsd, int Jobs);

public sealed record HiggsfieldKindSpendResponse(SocialGenerationKind Kind, int Jobs, decimal UsedUsd);

/// <param name="ByProton">How many of their jobs Proton asked for on their behalf, in a chat or a plan run.</param>
public sealed record HiggsfieldPersonSpendResponse(long UserId, string Name, int Jobs, int ByProton, decimal UsedUsd);

public sealed record HiggsfieldSourceSpendResponse(SocialGenerationSource By, int Jobs, decimal UsedUsd);

/// <param name="LimitUsd">What the run was given for media when it was started.</param>
/// <param name="UsedUsd">What its jobs took this month.</param>
public sealed record HiggsfieldPlanRunSpendResponse(
    long RunId, PersonRefResponse StartedBy, SocialPlanRunStatus Status, DateOnly From, DateOnly To, DateTime CreatedAt, decimal LimitUsd, decimal UsedUsd, int Jobs);

/// <summary>
/// Higgsfield's spending this month against its cap, and where it went (docs/social-media.md, "Spending and the cap"),
/// for holders of <c>higgsfield_budget:manage</c>. A job takes from the month it was asked for in: what it was charged,
/// or its estimate while it is queued or being made.
/// </summary>
/// <param name="Available">Whether Higgsfield is set up on this server; nothing can be made while it isn't.</param>
/// <param name="CapUsd">This month's cap: the newest one set from this month or before, else <paramref name="ConfiguredCapUsd"/>.</param>
/// <param name="ConfiguredCapUsd">The server's own cap (<c>Social:Higgsfield:MonthlyCapUsd</c>), in force until one is set here.</param>
/// <param name="Cap">The setting in force; null while the server's own cap is.</param>
/// <param name="SpentUsd">What this month's jobs that ended were charged (the company overview's AI media line).</param>
/// <param name="MakingUsd">The estimates of this month's jobs still waiting or being made.</param>
/// <param name="UsedUsd"><paramref name="SpentUsd"/> + <paramref name="MakingUsd"/>: what the cap counts.</param>
/// <param name="Unsuccessful">This month's jobs that failed or were refused: they cost nothing, unless Higgsfield took too long.</param>
/// <param name="Months">The last 12 months, this one first.</param>
/// <param name="BySource">By hand, by Proton in a chat, by "Plan with Proton" runs: always all three.</param>
/// <param name="Caps">Every cap set, the newest first.</param>
public sealed record HiggsfieldBudgetResponse(
    DateOnly Month,
    bool Available,
    decimal CapUsd,
    decimal ConfiguredCapUsd,
    HiggsfieldCapResponse? Cap,
    decimal SpentUsd,
    decimal MakingUsd,
    decimal UsedUsd,
    decimal RemainingUsd,
    int UsedPct,
    int Jobs,
    int Unsuccessful,
    IReadOnlyList<HiggsfieldMakingResponse> Making,
    IReadOnlyList<HiggsfieldMonthResponse> Months,
    IReadOnlyList<HiggsfieldKindSpendResponse> ByKind,
    IReadOnlyList<HiggsfieldPersonSpendResponse> ByPerson,
    IReadOnlyList<HiggsfieldSourceSpendResponse> BySource,
    IReadOnlyList<HiggsfieldPlanRunSpendResponse> PlanRuns,
    IReadOnlyList<HiggsfieldCapResponse> Caps);
