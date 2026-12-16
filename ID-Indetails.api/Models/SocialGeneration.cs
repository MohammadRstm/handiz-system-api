using ID_Indetails.api.Enums;

namespace ID_Indetails.api.Models;

/// <summary>
/// One thing Higgsfield is asked to make from library pictures: a short video, or the same picture in another light or
/// furnished. What it makes becomes a library item of its own (<see cref="SocialAssetSource.Generated"/>), and what it
/// cost counts against the month's cap (docs/social-media.md, "Made with Higgsfield").
/// </summary>
public class SocialGeneration
{
    public long Id { get; set; }

    /// <summary>Sent as Higgsfield's Idempotency-Key, so a job sent twice after a restart is made and charged once.</summary>
    public Guid SubmitKey { get; set; }

    public SocialGenerationKind Kind { get; set; }

    public SocialGenerationStatus Status { get; set; }

    /// <summary>The picture it is made from.</summary>
    public long SourceAssetId { get; set; }

    /// <summary>The picture a transition ends on.</summary>
    public long? SecondAssetId { get; set; }

    /// <summary>The camera move, the light or the style picked (<c>SocialGenerationRules</c>).</summary>
    public string Preset { get; set; } = string.Empty;

    /// <summary>A video's length; null for a picture.</summary>
    public int? DurationSeconds { get; set; }

    /// <summary>What the person asked for in their own words, added to the prompt.</summary>
    public string? Note { get; set; }

    /// <summary>
    /// The person's own prompt, when the preset is <c>own</c>: kept exactly as it was sent, even if a saved prompt it came
    /// from is changed or deleted later.
    /// </summary>
    public string? Prompt { get; set; }

    /// <summary>The Higgsfield model it was sent to.</summary>
    public string EndpointId { get; set; } = string.Empty;

    /// <summary>Higgsfield's id of the request, once sent.</summary>
    public string? ExternalRequestId { get; set; }

    /// <summary>What Higgsfield said it would cost, in USD, when it was asked for.</summary>
    public decimal EstimateUsd { get; set; }

    /// <summary>What it cost: the estimate once made, 0 when it failed or was refused.</summary>
    public decimal CostUsd { get; set; }

    /// <summary>The library item it made.</summary>
    public long? ResultAssetId { get; set; }

    /// <summary>Why it failed or was refused, in words safe to show.</summary>
    public string? Error { get; set; }

    public long RequestedById { get; set; }

    /// <summary>Whether Proton asked for it.</summary>
    public bool ByProton { get; set; }

    /// <summary>The "Plan with Proton" run it was made for, which counts it against its media limit.</summary>
    public long? PlanRunId { get; set; }

    public DateTime CreatedAt { get; set; }

    /// <summary>When Higgsfield took it.</summary>
    public DateTime? SubmittedAt { get; set; }

    public DateTime? FinishedAt { get; set; }
}
