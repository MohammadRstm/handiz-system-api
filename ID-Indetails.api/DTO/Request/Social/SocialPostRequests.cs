using ID_Indetails.api.Enums;

namespace ID_Indetails.api.DTO.Request.Social;

/// <summary>One post and the time it is to go out.</summary>
public sealed record SocialNoticeScheduleItem
{
    public long PostId { get; init; }

    public DateTime ScheduledAt { get; init; }
}

/// <summary>
/// Gives up to 12 posts their time without an approval. The area's own admins and the super admins are told, and any
/// of them can move the posts back to drafts.
/// </summary>
public sealed record ScheduleSocialPostsWithNoticeRequest
{
    public IReadOnlyList<SocialNoticeScheduleItem> Posts { get; init; } = [];
}

/// <summary>A post of a campaign made and scheduled in one go. Without a time it stays a draft.</summary>
public sealed record SocialScheduledPostRequest
{
    public SocialPostRequest Post { get; init; } = new();

    public DateTime? ScheduledAt { get; init; }
}

/// <summary>Up to 12 posts added to a campaign that exists, each given its time at once, with a notice.</summary>
public sealed record SocialScheduledPostsRequest
{
    public IReadOnlyList<SocialScheduledPostRequest> Posts { get; init; } = [];
}

/// <summary>A campaign with up to 12 posts, each given its time at once, with a notice.</summary>
public sealed record SocialScheduledCampaignRequest
{
    public SocialCampaignRequest Campaign { get; init; } = new();

    public IReadOnlyList<SocialScheduledPostRequest> Posts { get; init; } = [];
}

/// <summary>How a post's video is cut for a reel or a story. Whole each time; times are in seconds.</summary>
public sealed record SocialVideoCutRequest
{
    /// <summary>Where the kept part starts.</summary>
    public double Start { get; init; }

    /// <summary>Where it ends; null keeps it to the end.</summary>
    public double? End { get; init; }

    /// <summary>True fills the 9:16 frame, cropping what doesn't fit; false keeps the whole picture on a black ground.</summary>
    public bool Fill { get; init; }

    /// <summary>The moment of the cut used as its cover on Instagram, counted from the cut's start.</summary>
    public double? CoverAt { get; init; }

    /// <summary>Words shown over the first seconds. Up to 60 characters.</summary>
    public string? Title { get; init; }

    /// <summary>Puts the company's logo in the corner.</summary>
    public bool Logo { get; init; }
}

/// <summary>A post, whole each time: its text, its pictures in order and where it goes.</summary>
public sealed record SocialPostRequest
{
    public string Caption { get; init; } = string.Empty;

    /// <summary>What kind of content it is; free text, up to 40 characters.</summary>
    public string? Pillar { get; init; }

    public IReadOnlyList<SocialPostMediaRequest> Media { get; init; } = [];

    public IReadOnlyList<SocialPostTargetRequest> Targets { get; init; } = [];

    /// <summary>
    /// The campaign a new post belongs to. Read only when the post is created: a saved post is moved between
    /// campaigns with <c>PUT …/posts/{id}/campaign</c>, so saving its text never takes it out of one.
    /// </summary>
    public long? CampaignId { get; init; }
}

public sealed record SocialPostMediaRequest
{
    public long AssetId { get; init; }

    /// <summary>What the picture shows, for people who can't see it.</summary>
    public string? AltText { get; init; }
}

public sealed record SocialPostTargetRequest
{
    public long AccountId { get; init; }

    public SocialPlacement Placement { get; init; }

    /// <summary>This place's own text; empty takes the post's.</summary>
    public string? Caption { get; init; }
}

/// <summary>The posts list: a page, most recently changed first. The days bound when a post goes or went out (company time).</summary>
public sealed record SocialPostsQuery
{
    public SocialPostStatus? Status { get; init; }

    public long? CampaignId { get; init; }

    /// <summary>Words in the post's text, or in the text one of its places has of its own.</summary>
    public string? Search { get; init; }

    /// <summary>Only posts that go to this platform.</summary>
    public SocialPlatform? Platform { get; init; }

    public DateOnly? From { get; init; }

    public DateOnly? To { get; init; }

    public int Page { get; init; } = 1;

    public int PageSize { get; init; } = 30;
}

/// <summary>Says what became of a target nobody could tell had gone out.</summary>
public sealed record ResolveSocialTargetRequest
{
    /// <summary>True when it is on the platform; false when it isn't, so it can be sent again.</summary>
    public bool Published { get; init; }
}

/// <summary>Whether Instagram is told a post was made with AI.</summary>
public sealed record SetSocialAiLabelRequest
{
    /// <summary>True or false is the person's choice; null leaves it to Hourline again (on whenever a picture was made with Higgsfield).</summary>
    public bool? On { get; init; }
}

/// <summary>Sends a post for approval, with the time its writer would like it to go out, if any.</summary>
public sealed record SubmitSocialPostRequest
{
    /// <summary>The time asked for; null leaves it to whoever approves.</summary>
    public DateTime? ScheduledAt { get; init; }
}

/// <summary>Sets a post to go out at a time.</summary>
public sealed record ScheduleSocialPostRequest
{
    public DateTime ScheduledAt { get; init; }
}

/// <summary>Sends a post that waits for approval back to drafts.</summary>
public sealed record ReturnSocialPostRequest
{
    /// <summary>What to change, for whoever wrote it. Up to 500 characters.</summary>
    public string? Note { get; init; }
}

/// <summary>The calendar: every post that goes or went out from one day to another (company time), both included.</summary>
public sealed record SocialCalendarQuery
{
    public DateOnly From { get; init; }

    public DateOnly To { get; init; }
}

/// <summary>A campaign: its name, what its posts are to say, and the project it is about. All of it each time.</summary>
public sealed record SocialCampaignRequest
{
    public string Name { get; init; } = string.Empty;

    /// <summary>Up to 4,000 characters; empty clears it.</summary>
    public string? Brief { get; init; }

    /// <summary>The website project it is about, if any.</summary>
    public long? WebsiteProjectId { get; init; }

    /// <summary>The system project it is about, if any: one the caller can open.</summary>
    public long? ProjectId { get; init; }
}

/// <summary>Puts a post in a campaign, or takes it out.</summary>
public sealed record SetSocialPostCampaignRequest
{
    public long? CampaignId { get; init; }
}

/// <summary>The figures of a span of company days, both included; the last thirty days when left out.</summary>
public sealed record SocialAnalyticsQuery
{
    public DateOnly? From { get; init; }

    public DateOnly? To { get; init; }

    /// <summary>One platform only; both when left out. The Overview and Content read it.</summary>
    public SocialPlatform? Platform { get; init; }
}
