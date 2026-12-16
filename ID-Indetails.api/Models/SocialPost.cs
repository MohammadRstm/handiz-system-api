using ID_Indetails.api.Enums;

namespace ID_Indetails.api.Models;

/// <summary>
/// A social media post: one caption and set of pictures, sent to one or more platform placements
/// (<see cref="SocialPostTarget"/>). Its status is worked out from its targets once it starts going out.
/// </summary>
public class SocialPost
{
    public long Id { get; set; }

    public SocialPostStatus Status { get; set; }

    /// <summary>The text every target carries unless it has its own.</summary>
    public string Caption { get; set; } = string.Empty;

    /// <summary>What kind of content it is (a project, the process, the studio...), for planning a mix. Free text.</summary>
    public string? Pillar { get; set; }

    /// <summary>When it goes out, in UTC. Null while it is a draft.</summary>
    public DateTime? ScheduledAt { get; set; }

    public long CreatedById { get; set; }

    public DateTime CreatedAt { get; set; }

    public long UpdatedById { get; set; }

    public DateTime UpdatedAt { get; set; }

    /// <summary>Who sent it for approval, and when.</summary>
    public long? SubmittedById { get; set; }

    public DateTime? SubmittedAt { get; set; }

    /// <summary>Who approved it to go out, and when.</summary>
    public long? ApprovedById { get; set; }

    public DateTime? ApprovedAt { get; set; }

    /// <summary>Whether Proton drafted it.</summary>
    public bool ByProton { get; set; }

    /// <summary>
    /// Whether Instagram is told it was made with AI: null leaves it to Hourline (on while any of its media was made with
    /// Higgsfield), true or false is a person's choice (docs/social-media.md, "The AI label").
    /// </summary>
    public bool? AiLabel { get; set; }

    /// <summary>Who last chose the AI label, and when.</summary>
    public long? AiLabelSetById { get; set; }

    public DateTime? AiLabelSetAt { get; set; }

    /// <summary>The campaign it belongs to, if any.</summary>
    public long? CampaignId { get; set; }

    /// <summary>When its last target finished.</summary>
    public DateTime? PublishedAt { get; set; }

    public DateTime? DeletedAt { get; set; }

    public List<SocialPostMedia> Media { get; set; } = [];

    public List<SocialPostTarget> Targets { get; set; } = [];
}

/// <summary>A library item used in a post, in order.</summary>
public class SocialPostMedia
{
    public long Id { get; set; }

    public long PostId { get; set; }

    public long AssetId { get; set; }

    public int Position { get; set; }

    /// <summary>What the picture shows, for people who can't see it.</summary>
    public string? AltText { get; set; }

    public SocialAsset Asset { get; set; } = null!;

    public List<SocialRender> Renders { get; set; } = [];
}

/// <summary>One platform's copy of a post: an account and where on it the post goes.</summary>
public class SocialPostTarget
{
    public long Id { get; set; }

    public long PostId { get; set; }

    public long AccountId { get; set; }

    public SocialPlacement Placement { get; set; }

    /// <summary>This target's own text; null takes the post's.</summary>
    public string? Caption { get; set; }

    public SocialTargetStatus Status { get; set; }

    /// <summary>
    /// What the platform has answered so far, as JSON (uploaded photo ids, a container id): each step is saved as it
    /// completes, so a restart carries on instead of repeating it.
    /// </summary>
    public string? Progress { get; set; }

    /// <summary>The platform's id of the published post.</summary>
    public string? ExternalId { get; set; }

    public string? Permalink { get; set; }

    public int Attempts { get; set; }

    /// <summary>Not before this, after a failure that may pass.</summary>
    public DateTime? NextAttemptAt { get; set; }

    /// <summary>Why it failed or needs a look, in words safe to show.</summary>
    public string? ErrorMessage { get; set; }

    public DateTime? PublishingStartedAt { get; set; }

    public DateTime? PublishedAt { get; set; }

    public SocialPost Post { get; set; } = null!;

    public SocialAccount Account { get; set; } = null!;
}

/// <summary>A post's picture or video made ready for one shape: a JPEG or an MP4 in the content store that the platform downloads.</summary>
public class SocialRender
{
    public long Id { get; set; }

    public long PostMediaId { get; set; }

    public SocialShape Shape { get; set; }

    public string StorageKey { get; set; } = string.Empty;

    public int Width { get; set; }

    public int Height { get; set; }

    /// <summary>The file's size. For a video, 0 while its file is still being made and -1 when it couldn't be made (<c>SocialVideoRules</c>).</summary>
    public long SizeBytes { get; set; }

    /// <summary>
    /// The editor's saved state, to keep editing later; for a video, how it is cut (<c>VideoCut</c>). Null for one
    /// fitted automatically.
    /// </summary>
    public string? DesignState { get; set; }

    public DateTime CreatedAt { get; set; }
}
