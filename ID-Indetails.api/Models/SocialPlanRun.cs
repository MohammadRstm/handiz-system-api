using ID_Indetails.api.Enums;

namespace ID_Indetails.api.Models;

/// <summary>
/// A "Plan with Proton" run: one person asks Proton to plan and schedule the posts of one or more campaigns across a
/// period, and the background worker does it campaign by campaign (docs/social-media.md, "Planning with Proton").
/// </summary>
public class SocialPlanRun
{
    public long Id { get; set; }

    /// <summary>Who started it: Proton runs as them, and their allowance pays for it.</summary>
    public long StartedById { get; set; }

    /// <summary>The first day of the period, a company day.</summary>
    public DateOnly DateFrom { get; set; }

    /// <summary>The last day of the period, a company day.</summary>
    public DateOnly DateTo { get; set; }

    public SocialPlanRunStatus Status { get; set; }

    /// <summary>
    /// What Proton may spend on Higgsfield media for this run, in USD; 0 for none. Set when it starts, within what is left
    /// of the month's cap, and never more than that (docs/social-media.md, "Planning with Proton").
    /// </summary>
    public decimal MediaLimitUsd { get; set; }

    /// <summary>What its campaigns cost so far, estimated like every Proton question. Shown only to super admins.</summary>
    public decimal CostUsd { get; set; }

    public DateTime CreatedAt { get; set; }

    /// <summary>When the worker took it up.</summary>
    public DateTime? StartedAt { get; set; }

    public DateTime? FinishedAt { get; set; }

    public List<SocialPlanRunCampaign> Campaigns { get; set; } = [];
}

/// <summary>One campaign of a run, planned in turn.</summary>
public class SocialPlanRunCampaign
{
    public long Id { get; set; }

    public long RunId { get; set; }

    public long CampaignId { get; set; }

    /// <summary>Its turn in the run, from 0.</summary>
    public int Position { get; set; }

    public SocialPlanCampaignStatus Status { get; set; }

    /// <summary>The posts of the campaign Proton scheduled while planning it.</summary>
    public int PostsScheduled { get; set; }

    public decimal CostUsd { get; set; }

    /// <summary>Why it failed or was skipped, in words safe to show.</summary>
    public string? Error { get; set; }

    /// <summary>What Proton said it planned, trimmed.</summary>
    public string? Summary { get; set; }

    public DateTime? StartedAt { get; set; }

    public DateTime? FinishedAt { get; set; }
}
