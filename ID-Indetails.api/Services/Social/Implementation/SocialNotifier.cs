using System.Globalization;
using ID_Indetails.api.Business.Social;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Data;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Models;
using ID_Indetails.api.Services.Common.Abstraction;
using ID_Indetails.api.Services.Notifications.Abstraction;
using ID_Indetails.api.Services.Realtime.Abstraction;

namespace ID_Indetails.api.Services.Social.Implementation;

/// <summary>
/// Who hears about a social media post, and the signal that reloads the area's open pages
/// (docs/social-media.md, "Notifications"). Everything is staged: the caller saves.
/// </summary>
public sealed class SocialNotifier(INotificationSender sender, ILiveUpdates live, IClock clock)
{
    private const int CaptionLength = 80;

    private static readonly string[] AreaPermissions = [PermissionCodes.SocialView, PermissionCodes.SocialManage, PermissionCodes.SocialPublish];

    /// <summary>Posts changed: everyone who can open the area gets the <c>social</c> signal.</summary>
    public async Task ChangedAsync(CancellationToken cancellationToken)
    {
        var everyone = new HashSet<long>();
        foreach (var permission in AreaPermissions)
        {
            everyone.UnionWith(await sender.HoldersAsync(DomainCodes.Social, permission, cancellationToken));
        }

        live.SocialChanged(everyone);
    }

    /// <summary>A post waits for approval: whoever publishes is told.</summary>
    /// <param name="changed">A scheduled post was changed by someone who doesn't publish.</param>
    public async Task SubmittedAsync(SocialPost post, long actorId, bool changed, CancellationToken cancellationToken)
        => await sender.SendAsync(
            Draft(NotificationKinds.SocialPostSubmitted, actorId, post, new { caption = Start(post), where = Where(post.Targets), changed, scheduledAt = post.ScheduledAt, day = Day(post), time = Time(post) }),
            await sender.HoldersAsync(DomainCodes.Social, PermissionCodes.SocialPublish, cancellationToken),
            cancellationToken);

    /// <summary>A post that waited was approved: whoever wrote and submitted it is told.</summary>
    /// <param name="now">It is going out now, not at a set time.</param>
    public Task ApprovedAsync(SocialPost post, long actorId, bool now, CancellationToken cancellationToken)
        => sender.SendAsync(
            Draft(NotificationKinds.SocialPostApproved, actorId, post, now
                ? new { caption = Start(post), scheduledAt = (DateTime?)null, day = (DateOnly?)null, time = (string?)null }
                : new { caption = Start(post), scheduledAt = post.ScheduledAt, day = Day(post), time = Time(post) }),
            Authors(post),
            cancellationToken);

    public Task ReturnedAsync(SocialPost post, long actorId, string? note, CancellationToken cancellationToken)
        => sender.SendAsync(
            Draft(NotificationKinds.SocialPostReturned, actorId, post, new { caption = Start(post), note }),
            Authors(post),
            cancellationToken);

    /// <summary>
    /// A post's last target finished: its people hear whether it is out. Whoever sent it out "now" is watching it go and
    /// isn't told it worked; a failure is told to everyone.
    /// </summary>
    public Task FinishedAsync(SocialPost post, CancellationToken cancellationToken)
    {
        if (post.Status == SocialPostStatus.Published)
        {
            var sentNow = post.ApprovedAt is { } approved && approved == post.ScheduledAt;
            return sender.SendAsync(
                Draft(NotificationKinds.SocialPostPublished, sentNow ? post.ApprovedById : null, post,
                    new { caption = Start(post), where = Where(post.Targets), platforms = Platforms(post.Targets) }),
                People(post),
                cancellationToken);
        }

        var notOut = post.Targets.Where(t => t.Status != SocialTargetStatus.Published).ToList();
        return sender.SendAsync(
            Draft(NotificationKinds.SocialPostFailed, null, post, new
            {
                caption = Start(post),
                where = Where(notOut),
                partly = post.Status == SocialPostStatus.PartlyPublished,
                unsure = notOut.Any(t => t.Status == SocialTargetStatus.Unknown),
            }),
            People(post),
            cancellationToken);
    }

    public Task MissedAsync(SocialPost post, CancellationToken cancellationToken)
        => sender.SendAsync(
            Draft(NotificationKinds.SocialPostMissed, null, post, new { caption = Start(post), scheduledAt = post.ScheduledAt, day = Day(post), time = Time(post) }),
            People(post),
            cancellationToken);

    /// <summary>
    /// Posts were given their time without an approval, through Proton: the area's own admins and the super admins are
    /// told, once for the lot, so any of them can move the posts back to drafts. Whoever asked isn't told.
    /// </summary>
    public async Task ScheduledWithNoticeAsync(
        IReadOnlyList<SocialPost> posts, long actorId, long? campaignId, string? campaignName, CancellationToken cancellationToken)
    {
        var first = posts.OrderBy(p => p.ScheduledAt).First();
        var told = new HashSet<long>();
        foreach (var permission in new[] { PermissionCodes.SocialManage, PermissionCodes.SocialPublish })
        {
            told.UnionWith(await sender.HoldersAsync(DomainCodes.Social, permission, cancellationToken));
        }

        told.Remove(actorId);
        await sender.SendAsync(
            new NotificationDraft(
                NotificationKinds.SocialPostsScheduledByProton, actorId, DomainCodes.Social, null,
                campaignId is null ? "social_post" : "social_campaign", campaignId ?? first.Id,
                new
                {
                    count = posts.Count, campaign = campaignName, caption = Start(first),
                    postIds = posts.OrderBy(p => p.ScheduledAt).Select(p => p.Id).ToList(),
                    scheduledAt = first.ScheduledAt, day = Day(first), time = Time(first),
                }),
            told,
            cancellationToken);
    }

    /// <summary>
    /// A "Plan with Proton" run ended: whoever started it is told how it went, unless they stopped it themselves
    /// (<paramref name="actorId"/>). Never its cost.
    /// </summary>
    public Task PlanRunEndedAsync(SocialPlanRun run, long? actorId, CancellationToken cancellationToken)
        => sender.SendAsync(
            new NotificationDraft(
                NotificationKinds.SocialPlanDone, actorId, DomainCodes.Social, null, "social_plan_run", run.Id,
                new
                {
                    status = SnakeCaseEnum.ToDb(run.Status),
                    postsScheduled = run.Campaigns.Sum(c => c.PostsScheduled),
                    campaigns = run.Campaigns.Count,
                    failed = run.Campaigns.Count(c => c.Status == SocialPlanCampaignStatus.Failed),
                }),
            [run.StartedById],
            cancellationToken);

    /// <summary>Something asked of Higgsfield ended: whoever asked is told how, never what it cost.</summary>
    public Task GenerationEndedAsync(SocialGeneration generation, string sourceName, CancellationToken cancellationToken)
        => sender.SendAsync(
            new NotificationDraft(
                NotificationKinds.SocialGenerationDone, null, DomainCodes.Social, null, "social_generation", generation.Id,
                new { status = SnakeCaseEnum.ToDb(generation.Status), kind = SnakeCaseEnum.ToDb(generation.Kind), name = sourceName }),
            [generation.RequestedById],
            cancellationToken);

    /// <summary>The connection to Meta needs attention: whoever publishes is told, once per <paramref name="key"/>.</summary>
    public async Task ConnectionAsync(int problems, string key, CancellationToken cancellationToken)
        => await sender.SendOnceAsync(
            new NotificationDraft(NotificationKinds.SocialConnectionProblem, null, DomainCodes.Social, null, null, null, new { problems }),
            key,
            await sender.HoldersAsync(DomainCodes.Social, PermissionCodes.SocialPublish, cancellationToken),
            cancellationToken);

    /// <summary>Meta refused a boost's ad: whoever manages ads is told.</summary>
    public async Task AdRejectedAsync(SocialAdCampaign campaign, CancellationToken cancellationToken)
        => await sender.SendAsync(
            new NotificationDraft(NotificationKinds.SocialAdRejected, null, DomainCodes.Social, null, "social_ad", campaign.Id, new { name = campaign.Name }),
            await sender.HoldersAsync(DomainCodes.Social, PermissionCodes.SocialAdsManage, cancellationToken),
            cancellationToken);

    /// <summary>A boost reached its end date: whoever manages ads is told.</summary>
    public async Task AdFinishedAsync(SocialAdCampaign campaign, CancellationToken cancellationToken)
        => await sender.SendAsync(
            new NotificationDraft(NotificationKinds.SocialAdFinished, null, DomainCodes.Social, null, "social_ad", campaign.Id, new { name = campaign.Name }),
            await sender.HoldersAsync(DomainCodes.Social, PermissionCodes.SocialAdsManage, cancellationToken),
            cancellationToken);

    /// <summary>The month's spend reached its cap: whoever manages ads is told, once that month.</summary>
    public async Task AdCapReachedAsync(DateOnly month, decimal spent, decimal cap, string currency, CancellationToken cancellationToken)
        => await sender.SendOnceAsync(
            new NotificationDraft(NotificationKinds.SocialAdCapReached, null, DomainCodes.Social, null, null, null, new { spent, cap, currency, month }),
            $"social-ad-cap:{month:yyyy-MM}",
            await sender.HoldersAsync(DomainCodes.Social, PermissionCodes.SocialAdsManage, cancellationToken),
            cancellationToken);

    /// <summary>New leads arrived: whoever sees leads is told how many, and from which campaign; never who.</summary>
    public async Task LeadsReceivedAsync(int count, long? campaignId, string? campaignName, CancellationToken cancellationToken)
        => await sender.SendAsync(
            new NotificationDraft(
                NotificationKinds.SocialLeadReceived, null, DomainCodes.Social, null, campaignId is null ? null : "social_ad", campaignId,
                new { count, campaign = campaignName }),
            await sender.HoldersAsync(DomainCodes.Social, PermissionCodes.SocialLeadsView, cancellationToken),
            cancellationToken);

    private static NotificationDraft Draft(string kind, long? actorId, SocialPost post, object payload)
        => new(kind, actorId, DomainCodes.Social, null, "social_post", post.Id, payload);

    private static IEnumerable<long> Authors(SocialPost post)
        => new[] { post.CreatedById, post.SubmittedById ?? post.CreatedById }.Distinct();

    private static IEnumerable<long> People(SocialPost post)
        => new[] { post.CreatedById, post.SubmittedById ?? post.CreatedById, post.ApprovedById ?? post.CreatedById }.Distinct();

    private static string Start(SocialPost post)
        => post.Caption.Length <= CaptionLength ? post.Caption : post.Caption[..CaptionLength].TrimEnd() + "…";

    /// <summary>"Facebook post, Instagram story".</summary>
    private static string Where(IEnumerable<SocialPostTarget> targets)
        => string.Join(", ", targets.OrderBy(t => t.Id).Select(t => SocialPostRules.Where(t.Account.Platform, t.Placement)));

    /// <summary>"Facebook and Instagram".</summary>
    private static string Platforms(IEnumerable<SocialPostTarget> targets)
        => string.Join(" and ", targets.Select(t => t.Account.Platform).Distinct().Order().Select(p => p == SocialPlatform.Facebook ? "Facebook" : "Instagram"));

    private DateOnly? Day(SocialPost post) => post.ScheduledAt is { } at ? clock.ToCompanyDate(at) : null;

    private string? Time(SocialPost post)
        => post.ScheduledAt is { } at ? clock.ToCompanyTime(at).ToString("HH:mm", CultureInfo.InvariantCulture) : null;
}
