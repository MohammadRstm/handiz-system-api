using ID_Indetails.api.Enums;

namespace ID_Indetails.api.DTO.Request.Social;

/// <summary>What making something with Higgsfield would cost: <c>?kind=animate&amp;durationSeconds=5</c>.</summary>
public sealed record SocialGenerationEstimateQuery
{
    public SocialGenerationKind? Kind { get; init; }

    /// <summary>A video's length, 5 or 10 seconds; left out for a picture.</summary>
    public int? DurationSeconds { get; init; }
}

/// <summary>Asks Higgsfield to make a video or a picture from library pictures. It is made in the background.</summary>
public sealed record CreateSocialGenerationRequest
{
    public SocialGenerationKind? Kind { get; init; }

    /// <summary>The library picture it is made from.</summary>
    public long SourceAssetId { get; init; }

    /// <summary>The picture a transition ends on; left out for anything else.</summary>
    public long? SecondAssetId { get; init; }

    /// <summary>The camera move, the light or the style: one of the kind's presets, or <c>own</c> with <see cref="Prompt"/>.</summary>
    public string Preset { get; init; } = string.Empty;

    /// <summary>A video's length, 5 or 10 seconds; left out for a picture.</summary>
    public int? DurationSeconds { get; init; }

    /// <summary>Anything else to ask for, in the person's own words; at most 300 characters. Not with <c>own</c>.</summary>
    public string? Note { get; init; }

    /// <summary>
    /// With the preset <c>own</c>: what to make, in the person's own words, at most 1,000 characters. The line that keeps
    /// the building is still added.
    /// </summary>
    public string? Prompt { get; init; }
}

/// <summary>Higgsfield's monthly cap from this month on (docs/social-media.md, "Spending and the cap").</summary>
public sealed record SetHiggsfieldCapRequest
{
    /// <summary>The most Higgsfield may spend in a month, in USD, from 0 (nothing new is made) to 10,000.</summary>
    public decimal AmountUsd { get; init; }

    /// <summary>Why, kept with it; at most 200 characters.</summary>
    public string? Note { get; init; }
}
