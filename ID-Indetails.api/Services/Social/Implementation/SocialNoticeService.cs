using ID_Indetails.api.Business.Social;
using ID_Indetails.api.DTO.Request.Social;
using ID_Indetails.api.DTO.Response.Social;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Exceptions.Base;
using ID_Indetails.api.Repositories.Social.Abstraction;
using ID_Indetails.api.Services.Social.Abstraction;

namespace ID_Indetails.api.Services.Social.Implementation;

/// <summary>
/// Scheduling with a notice (docs/social-media.md, "Scheduling with a notice"): posts given their time by someone who
/// drafts, without an approval, as Proton does when it is asked to schedule. The area's own admins and the super
/// admins are told at once, and any of them can move the posts back to drafts until they go out.
/// </summary>
public sealed class SocialNoticeService(
    ISocialPostService posts,
    ISocialCampaignService campaigns,
    ISocialCampaignRepository campaignRows) : ISocialNoticeService
{
    private const string NoTime = "It was given no time, so it stays a draft.";

    /// <summary>As many of a campaign's posts as its own page shows.</summary>
    private const int MaxPosts = 200;

    public Task<SocialNoticeScheduleResponse> ScheduleAsync(ScheduleSocialPostsWithNoticeRequest request, CancellationToken cancellationToken = default)
        => posts.ScheduleWithNoticeAsync(request, null, null, cancellationToken);

    public async Task<SocialScheduledCampaignResponse> CreateCampaignAsync(
        SocialScheduledCampaignRequest request, bool byProton = false, CancellationToken cancellationToken = default)
    {
        var campaign = await campaigns.CreateAsync(request.Campaign, byProton, cancellationToken);
        return await AddAsync(campaign.Id, campaign.Name, request.Posts, byProton, isNew: true, cancellationToken);
    }

    public async Task<SocialScheduledCampaignResponse> AddToCampaignAsync(
        long campaignId, SocialScheduledPostsRequest request, bool byProton = false, CancellationToken cancellationToken = default)
    {
        // refuses a campaign that isn't there
        var campaign = await campaigns.GetAsync(campaignId, cancellationToken);
        return await AddAsync(campaign.Id, campaign.Name, request.Posts, byProton, isNew: false, cancellationToken);
    }

    /// <summary>
    /// Writes the posts into the campaign, then gives the ones that have a time that time, with one notice for the lot.
    /// Each is saved on its own, so a refusal on the way says what was saved before it.
    /// </summary>
    private async Task<SocialScheduledCampaignResponse> AddAsync(
        long campaignId, string campaignName, IReadOnlyList<SocialScheduledPostRequest> added, bool byProton, bool isNew, CancellationToken cancellationToken)
    {
        var timed = new List<SocialNoticeScheduleItem>();
        var untimed = new List<SocialNotScheduledResponse>();
        try
        {
            return await WriteAsync();
        }
        catch (AppException refused) when (isNew || timed.Count + untimed.Count > 0)
        {
            throw new PartlyDoneException(refused,
                $"{(isNew ? $"The campaign {campaignName} was saved with" : $"The campaign {campaignName} was given")} " +
                $"{timed.Count + untimed.Count} of the {added.Count} posts, as drafts with no time set.");
        }

        async Task<SocialScheduledCampaignResponse> WriteAsync()
        {
            foreach (var item in added)
            {
                var post = await posts.CreateAsync(item.Post with { CampaignId = campaignId }, byProton, item.ScheduledAt, cancellationToken);
                if (item.ScheduledAt is { } at)
                {
                    timed.Add(new SocialNoticeScheduleItem { PostId = post.Id, ScheduledAt = at });
                }
                else
                {
                    untimed.Add(new SocialNotScheduledResponse(post.Id, NoTime));
                }
            }

            var outcome = timed.Count == 0
                ? new SocialNoticeScheduleResponse([], [])
                : await posts.ScheduleWithNoticeAsync(
                    new ScheduleSocialPostsWithNoticeRequest { Posts = timed }, campaignId, campaignName, cancellationToken);
            return new SocialScheduledCampaignResponse(campaignId, campaignName, outcome.Scheduled, [.. outcome.NotScheduled, .. untimed]);
        }
    }

    public async Task<SocialWithdrawnResponse> WithdrawCampaignAsync(long campaignId, CancellationToken cancellationToken = default)
    {
        // refuses a campaign that isn't there
        await campaigns.GetAsync(campaignId, cancellationToken);
        var moved = 0;
        foreach (var post in await campaignRows.PostsAsync(campaignId, MaxPosts, cancellationToken))
        {
            if (post.Status != SocialPostStatus.Scheduled)
            {
                continue;
            }

            try
            {
                await posts.WithdrawAsync(post.Id, cancellationToken);
                moved++;
            }
            catch (AppException)
            {
                // it started going out, or was moved, a moment ago: the rest still move
            }
        }

        return new SocialWithdrawnResponse(moved);
    }
}
