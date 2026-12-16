using ID_Indetails.api.DTO.Response.Common;
using ID_Indetails.api.Enums;

namespace ID_Indetails.api.DTO.Response.Social;

/// <summary>The part of a picture a shape keeps (in the picture's own pixels) and the size it is made ready at.</summary>
public sealed record SocialPictureFitResponse(int X, int Y, int CropWidth, int CropHeight, int Width, int Height);

/// <summary>A post picture made ready for a shape: what the platforms download.</summary>
/// <param name="Edited">Whether someone made it in the editor; false for one fitted automatically.</param>
/// <param name="Url">A short-lived link to it.</param>
public sealed record SocialRenderResponse(int Width, int Height, long SizeBytes, bool Edited, string? Url);

/// <summary>A ready picture with the editor's saved state, to carry on editing it.</summary>
/// <param name="DesignState">What the editor saved (its crop, adjustments, text and logo), as it sent it; null for one fitted automatically.</param>
public sealed record SocialRenderDetailResponse(
    SocialShape Shape, int Width, int Height, bool Edited, string? Url, string? DesignState, DateTime LinksExpireAt);

/// <summary>A post that wasn't scheduled, and why, in words to show.</summary>
public sealed record SocialNotScheduledResponse(long PostId, string Reason);

/// <summary>What became of posts scheduled with a notice: the ones that have their time, and the ones that don't.</summary>
public sealed record SocialNoticeScheduleResponse(IReadOnlyList<long> Scheduled, IReadOnlyList<SocialNotScheduledResponse> NotScheduled);

/// <summary>A campaign made with its posts scheduled at once.</summary>
public sealed record SocialScheduledCampaignResponse(
    long CampaignId, string Name, IReadOnlyList<long> Scheduled, IReadOnlyList<SocialNotScheduledResponse> NotScheduled);

/// <param name="Moved">How many scheduled posts went back to drafts.</param>
public sealed record SocialWithdrawnResponse(int Moved);

/// <summary>How a post's video is cut for a reel or a story. Times are in seconds.</summary>
/// <param name="Start">Where the kept part starts.</param>
/// <param name="End">Where it ends; null keeps it to the end.</param>
/// <param name="Fill">True fills the 9:16 frame, cropping what doesn't fit; false keeps the whole picture on a black ground.</param>
/// <param name="CoverAt">The moment of the cut used as its cover on Instagram, counted from the cut's start.</param>
/// <param name="Title">Words shown over the first seconds.</param>
/// <param name="Logo">Whether the company's logo sits in the corner.</param>
public sealed record SocialVideoCutResponse(double Start, double? End, bool Fill, double? CoverAt, string? Title, bool Logo);

/// <summary>A post's video as it will go out.</summary>
/// <param name="State">
/// <c>as_is</c> (the library's copy goes out), <c>to_fit</c> (it isn't 9:16 and nobody cut it: it is set whole on a black
/// ground when the post is sent), <c>processing</c> (its file is being made), <c>ready</c> or <c>failed</c>.
/// </param>
/// <param name="Seconds">How long it plays as it goes out.</param>
/// <param name="Cut">The cut saved for it; null when nobody cut it.</param>
/// <param name="Url">A short-lived link to the ready file, once there is one.</param>
public sealed record SocialPostVideoResponse(SocialVideoState State, double Seconds, SocialVideoCutResponse? Cut, string? Url);

/// <summary>A picture or a video of a post.</summary>
/// <param name="DurationSeconds">A video's whole length; null for a picture.</param>
/// <param name="Video">How a video will go out; null for a picture.</param>
/// <param name="Available">False once its files have left storage: it still shows, but can't go out again.</param>
/// <param name="WorkingUrl">A short-lived link to the picture as the library keeps it, for the preview.</param>
/// <param name="Feed">How it is fitted for a feed post when nobody edited it; null until its size is known.</param>
/// <param name="Vertical">How it is fitted for a story.</param>
/// <param name="FeedRender">The picture made ready for a feed post, once there is one: edited by hand, or made when it went out.</param>
/// <param name="VerticalRender">The same for a story.</param>
/// <param name="MadeFrom">What Higgsfield made it from, for an item it made: shown beside it when the post is approved.</param>
public sealed record SocialPostMediaResponse(
    long Id,
    long AssetId,
    SocialAssetKind Kind,
    string Name,
    int? Width,
    int? Height,
    string? AltText,
    bool Available,
    string? ThumbnailUrl,
    string? WorkingUrl,
    SocialPictureFitResponse? Feed,
    SocialPictureFitResponse? Vertical,
    SocialRenderResponse? FeedRender,
    SocialRenderResponse? VerticalRender,
    double? DurationSeconds,
    SocialPostVideoResponse? Video,
    SocialAssetOriginResponse? MadeFrom = null);

/// <summary>Whether Instagram is told a post was made with AI.</summary>
/// <param name="On">Whether it is told.</param>
/// <param name="Automatic">True while Hourline decides (on whenever a picture was made with Higgsfield); false once a person chose.</param>
/// <param name="SetBy">Who chose, while it isn't automatic.</param>
public sealed record SocialPostAiLabelResponse(bool On, bool Automatic, PersonRefResponse? SetBy, DateTime? SetAt);

/// <summary>One place a post goes, and how that went.</summary>
/// <param name="Caption">This place's own text; null takes the post's.</param>
/// <param name="ErrorMessage">Why it failed or needs a look.</param>
public sealed record SocialPostTargetResponse(
    long Id,
    long AccountId,
    SocialPlatform Platform,
    string AccountName,
    SocialPlacement Placement,
    string? Caption,
    SocialTargetStatus Status,
    string? Permalink,
    string? ErrorMessage,
    DateTime? PublishedAt);

/// <summary>A post in full.</summary>
/// <param name="Problems">What stands in the way of it going out, in words to show. Empty when it can.</param>
/// <param name="Warnings">What is worth a look but stops nothing.</param>
/// <param name="ScheduledAt">When it goes out; on a draft or a post awaiting approval, the time asked for.</param>
/// <param name="CanEdit">Whether the caller may change it now.</param>
/// <param name="CanPublish">Whether the caller may send it out now.</param>
/// <param name="CanRetry">Whether the caller may send its failed places again.</param>
/// <param name="CanDelete">Whether the caller may remove it.</param>
/// <param name="CanSubmit">Whether the caller may send it for approval.</param>
/// <param name="CanSchedule">Whether the caller may set (or change) the time it goes out.</param>
/// <param name="CanReturn">Whether the caller may send it back to whoever wrote it.</param>
/// <param name="CanWithdraw">Whether the caller may move it back to drafts.</param>
/// <param name="ScheduledWithNotice">It has its time without anyone who publishes having approved it: it was scheduled through Proton by <c>SubmittedBy</c>.</param>
public sealed record SocialPostResponse(
    long Id,
    SocialPostStatus Status,
    string Caption,
    string? Pillar,
    DateTime? ScheduledAt,
    DateTime? PublishedAt,
    IReadOnlyList<SocialPostMediaResponse> Media,
    IReadOnlyList<SocialPostTargetResponse> Targets,
    IReadOnlyList<string> Problems,
    IReadOnlyList<string> Warnings,
    bool CanEdit,
    bool CanPublish,
    bool CanRetry,
    bool CanDelete,
    bool CanSubmit,
    bool CanSchedule,
    bool CanReturn,
    bool CanWithdraw,
    bool ByProton,
    bool ScheduledWithNotice,
    PersonRefResponse? CreatedBy,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    PersonRefResponse? SubmittedBy,
    DateTime? SubmittedAt,
    PersonRefResponse? ApprovedBy,
    DateTime? ApprovedAt,
    SocialPostCampaignResponse? Campaign,
    SocialPostAiLabelResponse AiLabel,
    DateTime LinksExpireAt);

/// <summary>The campaign a post belongs to.</summary>
public sealed record SocialPostCampaignResponse(long Id, string Name);

public sealed record SocialPostTargetSummaryResponse(SocialPlatform Platform, SocialPlacement Placement, SocialTargetStatus Status);

/// <summary>A post as a list shows it.</summary>
/// <param name="Caption">The start of its text.</param>
public sealed record SocialPostSummaryResponse(
    long Id,
    SocialPostStatus Status,
    string Caption,
    string? Pillar,
    DateTime? ScheduledAt,
    DateTime? PublishedAt,
    int Pictures,
    string? ThumbnailUrl,
    IReadOnlyList<SocialPostTargetSummaryResponse> Targets,
    bool ByProton,
    bool ScheduledWithNotice,
    PersonRefResponse? CreatedBy,
    DateTime UpdatedAt);

public sealed record SocialPostsResponse(
    IReadOnlyList<SocialPostSummaryResponse> Items, int Page, int PageSize, int TotalCount, bool CanManage, bool CanPublish, DateTime LinksExpireAt);

/// <summary>An account a post can go to, and where on it.</summary>
public sealed record SocialPostAccountResponse(
    long Id, SocialPlatform Platform, string Name, SocialAccountStatus Status, IReadOnlyList<SocialPlacement> Placements);

/// <summary>What the platforms take, so the composer can count as it is typed.</summary>
/// <param name="MinVideoSeconds">The shortest video either platform takes.</param>
/// <param name="VideoTitle">The longest title a video's cut can carry, in characters.</param>
public sealed record SocialPostLimitsResponse(
    int InstagramCaption, int FacebookCaption, int InstagramHashtags, int InstagramMentions, int AltText, int InstagramPictures, int Pictures, int Pillar,
    double MinVideoSeconds, int StorySeconds, int InstagramReelSeconds, int FacebookReelSeconds, int VideoTitle);

/// <summary>What the composer offers.</summary>
/// <param name="Configured">False until Meta is set up on the server: posts can be written but not sent.</param>
/// <param name="Pillars">The kinds of content posts already use, most used first.</param>
public sealed record SocialPostOptionsResponse(
    bool Configured, IReadOnlyList<SocialPostAccountResponse> Accounts, SocialPostLimitsResponse Limits, IReadOnlyList<string> Pillars);
