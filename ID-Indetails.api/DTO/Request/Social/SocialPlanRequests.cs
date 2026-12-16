namespace ID_Indetails.api.DTO.Request.Social;

/// <summary>What a "Plan with Proton" run would cost the caller, before they start it.</summary>
public sealed record SocialPlanEstimateQuery
{
    /// <summary><c>?campaignIds=1&amp;campaignIds=2</c>.</summary>
    public long[] CampaignIds { get; init; } = [];

    /// <summary>Whether the run would be given money for media: each campaign then takes two questions.</summary>
    public bool WithMedia { get; init; }
}

/// <summary>Starts a "Plan with Proton" run: Proton plans and schedules each campaign's posts across the period, in turn.</summary>
public sealed record StartSocialPlanRunRequest
{
    /// <summary>1 to 10 existing campaigns, planned in this order.</summary>
    public IReadOnlyList<long> CampaignIds { get; init; } = [];

    /// <summary>The first day, a company day: tomorrow at the earliest.</summary>
    public DateOnly From { get; init; }

    /// <summary>The last day: at most 31 days from the first, both counted.</summary>
    public DateOnly To { get; init; }

    /// <summary>
    /// What Proton may spend having Higgsfield make media for the campaigns, in USD: 0 (the default) for none, and at most
    /// what is left of the month's cap. Above 0, each campaign takes two questions: one to make the media, one to plan.
    /// </summary>
    public decimal MediaLimitUsd { get; init; }
}
