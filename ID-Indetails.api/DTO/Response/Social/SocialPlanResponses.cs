using ID_Indetails.api.DTO.Response.Common;
using ID_Indetails.api.Enums;

namespace ID_Indetails.api.DTO.Response.Social;

/// <summary>What a run would take: one Proton question per campaign, two when it is given money for media.</summary>
/// <param name="QuestionsLeft">The caller's Proton questions left this month.</param>
/// <param name="Usd">The expected cost of Proton's questions; null unless the caller sees Proton's money (<c>proton_budget:manage</c>).</param>
/// <param name="BasedOnRuns">How many planned campaigns the estimate rests on; 0 for the fallback figure.</param>
/// <param name="MediaLeftUsd">What is left of this month's Higgsfield cap, the most a run may be given for media; null while Higgsfield can't be used.</param>
public sealed record SocialPlanEstimateResponse(int Campaigns, int Questions, int QuestionsLeft, decimal? Usd, int BasedOnRuns, decimal? MediaLeftUsd);

/// <summary>A "Plan with Proton" run and its campaigns.</summary>
/// <param name="From">The period's first day.</param>
/// <param name="To">The period's last day.</param>
/// <param name="PostsScheduled">Every campaign's together.</param>
/// <param name="Usd">What it cost so far; null unless the caller sees Proton's money (<c>proton_budget:manage</c>).</param>
/// <param name="MediaLimitUsd">What it was given for Higgsfield media; 0 for none.</param>
/// <param name="MediaSpentUsd">What its media took so far: charged, or estimated while being made.</param>
public sealed record SocialPlanRunResponse(
    long Id,
    SocialPlanRunStatus Status,
    DateOnly From,
    DateOnly To,
    PersonRefResponse StartedBy,
    DateTime CreatedAt,
    DateTime? StartedAt,
    DateTime? FinishedAt,
    int PostsScheduled,
    decimal? Usd,
    decimal MediaLimitUsd,
    decimal MediaSpentUsd,
    IReadOnlyList<SocialPlanRunCampaignResponse> Campaigns);

/// <param name="Error">Why it failed or was skipped.</param>
/// <param name="Summary">What Proton said it planned.</param>
public sealed record SocialPlanRunCampaignResponse(
    long CampaignId,
    string Name,
    SocialPlanCampaignStatus Status,
    int PostsScheduled,
    string? Error,
    string? Summary);
