using ID_Indetails.api.DTO.Request.Social;
using ID_Indetails.api.DTO.Response.Social;
using ID_Indetails.api.Enums;

namespace ID_Indetails.api.Services.Social.Abstraction;

/// <summary>Social media posts (docs/social-media.md, "Posts").</summary>
public interface ISocialPostService
{
    Task<SocialPostsResponse> ListAsync(SocialPostsQuery query, CancellationToken cancellationToken = default);

    Task<SocialPostResponse> GetAsync(long id, CancellationToken cancellationToken = default);

    /// <summary>The accounts a post can go to, the platforms' limits and the kinds of content in use.</summary>
    Task<SocialPostOptionsResponse> OptionsAsync(CancellationToken cancellationToken = default);

    Task<SocialPostResponse> CreateAsync(SocialPostRequest request, CancellationToken cancellationToken = default);

    /// <summary>A draft with where it came from: whether Proton wrote it, and the time it would like to go out, if any.</summary>
    Task<SocialPostResponse> CreateAsync(SocialPostRequest request, bool byProton, DateTime? askedFor, CancellationToken cancellationToken = default);

    /// <summary>
    /// Changes a post nothing of which is out. One that failed everywhere becomes a draft again; a scheduled one
    /// changed by someone who doesn't publish goes back to await approval.
    /// </summary>
    Task<SocialPostResponse> UpdateAsync(long id, SocialPostRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Sets whether Instagram is told the post was made with AI, while nothing of it is out. Changed by someone who
    /// doesn't publish, a scheduled post waits for approval again, as with any change.
    /// </summary>
    Task<SocialPostResponse> SetAiLabelAsync(long id, SetSocialAiLabelRequest request, CancellationToken cancellationToken = default);

    /// <summary>Removes a post that reached no platform.</summary>
    Task DeleteAsync(long id, CancellationToken cancellationToken = default);

    /// <summary>Sends a post for approval, with the time asked for, if any.</summary>
    Task<SocialPostResponse> SubmitAsync(long id, SubmitSocialPostRequest request, CancellationToken cancellationToken = default);

    /// <summary>Approves a post to go out at a time, or gives a scheduled one another time.</summary>
    Task<SocialPostResponse> ScheduleAsync(long id, ScheduleSocialPostRequest request, CancellationToken cancellationToken = default);

    /// <summary>Sends a post that waits for approval back to drafts, with a note for whoever wrote it.</summary>
    Task<SocialPostResponse> ReturnAsync(long id, ReturnSocialPostRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Gives posts their time without an approval, for someone who drafts, and tells the area's own admins and the
    /// super admins once for the lot. Each post stands on its own: one that can't be scheduled is named with why.
    /// </summary>
    /// <param name="campaignId">The campaign the posts were made for, when they were: the notice opens it.</param>
    Task<SocialNoticeScheduleResponse> ScheduleWithNoticeAsync(
        ScheduleSocialPostsWithNoticeRequest request, long? campaignId, string? campaignName, CancellationToken cancellationToken = default);

    /// <summary>Moves a post that waits for approval, or is scheduled, back to drafts.</summary>
    Task<SocialPostResponse> WithdrawAsync(long id, CancellationToken cancellationToken = default);

    /// <summary>Sends a post out now, once it passes the checks: the publishing job picks it up at once.</summary>
    Task<SocialPostResponse> PublishNowAsync(long id, CancellationToken cancellationToken = default);

    /// <summary>Sends again the places that failed.</summary>
    Task<SocialPostResponse> RetryAsync(long id, CancellationToken cancellationToken = default);

    /// <summary>Records what became of a place nobody could tell had gone out.</summary>
    Task<SocialPostResponse> ResolveTargetAsync(long id, long targetId, ResolveSocialTargetRequest request, CancellationToken cancellationToken = default);
}

/// <summary>A post's pictures as edited by hand (docs/social-media.md, "The image editor").</summary>
public interface ISocialPostPictureService
{
    /// <summary>A picture's ready file for a shape, with the editor's saved state.</summary>
    Task<SocialRenderDetailResponse> GetAsync(long postId, long mediaId, SocialShape shape, CancellationToken cancellationToken = default);

    /// <summary>Keeps what the editor made as the picture's ready file for a shape.</summary>
    Task SaveAsync(long postId, long mediaId, SocialShape shape, Stream picture, string? designState, CancellationToken cancellationToken = default);

    /// <summary>Drops a picture's ready file for a shape, so it is fitted automatically again.</summary>
    Task RemoveAsync(long postId, long mediaId, SocialShape shape, CancellationToken cancellationToken = default);
}

/// <summary>Scheduling with a notice, as Proton does when it is asked to schedule (docs/social-media.md, "Scheduling with a notice").</summary>
public interface ISocialNoticeService
{
    Task<SocialNoticeScheduleResponse> ScheduleAsync(ScheduleSocialPostsWithNoticeRequest request, CancellationToken cancellationToken = default);

    /// <summary>Makes a campaign and its posts, and gives each post that has a time that time, in one go.</summary>
    Task<SocialScheduledCampaignResponse> CreateCampaignAsync(
        SocialScheduledCampaignRequest request, bool byProton = false, CancellationToken cancellationToken = default);

    /// <summary>Adds posts to a campaign that exists, and gives each post that has a time that time.</summary>
    Task<SocialScheduledCampaignResponse> AddToCampaignAsync(
        long campaignId, SocialScheduledPostsRequest request, bool byProton = false, CancellationToken cancellationToken = default);

    /// <summary>Moves every scheduled post of a campaign back to drafts.</summary>
    Task<SocialWithdrawnResponse> WithdrawCampaignAsync(long campaignId, CancellationToken cancellationToken = default);
}

/// <summary>How a post's video is cut for a reel or a story (docs/social-media.md, "Video").</summary>
public interface ISocialPostVideoService
{
    /// <summary>Keeps the cut and asks for its file, which the library's worker makes.</summary>
    Task SaveAsync(long postId, long mediaId, SocialVideoCutRequest request, CancellationToken cancellationToken = default);

    /// <summary>Drops the cut, so the video goes out whole again.</summary>
    Task RemoveAsync(long postId, long mediaId, CancellationToken cancellationToken = default);
}

/// <summary>Campaigns: a named run of posts about one thing (docs/social-media.md, "Campaigns").</summary>
public interface ISocialCampaignService
{
    Task<SocialCampaignsResponse> ListAsync(CancellationToken cancellationToken = default);

    Task<SocialCampaignResponse> GetAsync(long id, CancellationToken cancellationToken = default);

    Task<SocialCampaignResponse> CreateAsync(SocialCampaignRequest request, bool byProton = false, CancellationToken cancellationToken = default);

    Task<SocialCampaignResponse> UpdateAsync(long id, SocialCampaignRequest request, CancellationToken cancellationToken = default);

    /// <summary>Removes a campaign; its posts stay, as posts of no campaign.</summary>
    Task DeleteAsync(long id, CancellationToken cancellationToken = default);

    Task<SocialPostResponse> SetPostCampaignAsync(long postId, SetSocialPostCampaignRequest request, CancellationToken cancellationToken = default);

    /// <summary>What could be posted about: website projects with no campaign yet, and the company holidays coming up.</summary>
    Task<SocialIdeasResponse> IdeasAsync(CancellationToken cancellationToken = default);
}

/// <summary>A Design project's pictures, for the library (docs/social-media.md, "Project pictures").</summary>
public interface ISocialProjectPicturesService
{
    /// <summary>The pictures among a project's files that the library can take, and which it already has.</summary>
    Task<ProjectPicturesResponse> ListAsync(long projectId, CancellationToken cancellationToken = default);

    /// <summary>Copies the chosen pictures into the library; ones already brought in are left alone.</summary>
    Task<IReadOnlyList<SocialAssetResponse>> ImportAsync(ImportProjectPicturesRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// The library item of each of these pictures, one for one, bringing in the ones the library doesn't have yet
    /// from the website or from <paramref name="projectId"/>'s files. Null for a picture that couldn't be brought in.
    /// </summary>
    Task<IReadOnlyList<long?>> EnsureInLibraryAsync(IReadOnlyList<SocialPictureSource> pictures, long? projectId, CancellationToken cancellationToken = default);
}

/// <summary>Where a picture comes from: exactly one of a library item, a published website picture, or a project file.</summary>
public sealed record SocialPictureSource(long? AssetId, long? WebsiteFileId, long? ProjectItemId);

/// <summary>The Social media calendar (docs/social-media.md, "The calendar").</summary>
public interface ISocialCalendarService
{
    Task<SocialCalendarResponse> GetAsync(SocialCalendarQuery query, CancellationToken cancellationToken = default);

    /// <summary>The Instagram profile as it will look: what is still to come, then what is out.</summary>
    Task<SocialGridResponse> GridAsync(CancellationToken cancellationToken = default);
}

/// <summary>The daily look at the connection to Meta. Run by <c>SocialConnectionJob</c>.</summary>
public interface ISocialConnectionWatch
{
    /// <summary>Checks the connection and tells whoever publishes when something needs attention. Returns how many things do.</summary>
    Task<int> CheckAsync(CancellationToken cancellationToken = default);
}

/// <summary>Sends due posts to their platforms. Run by <c>SocialPublishJob</c>.</summary>
public interface ISocialPublisher
{
    /// <summary>Starts the posts whose time has come and sends every target that is ready to go. Returns how many targets it handled.</summary>
    Task<int> RunAsync(CancellationToken cancellationToken = default);
}
