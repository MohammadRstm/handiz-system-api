using ID_Indetails.api.Authorization;
using ID_Indetails.api.Business.Social;
using ID_Indetails.api.Configuration.Options;
using ID_Indetails.api.Constants;
using ID_Indetails.api.DTO.Response.Common;
using ID_Indetails.api.DTO.Response.Social;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Models;
using ID_Indetails.api.Repositories.Social.Abstraction;
using ID_Indetails.api.Services.Auth.Abstraction;
using Microsoft.Extensions.Options;

namespace ID_Indetails.api.Services.Social.Implementation;

/// <summary>Turns posts into what the API answers: their checks, what the caller may do, and links to their pictures.</summary>
public sealed class SocialPostViews(
    ISocialPostRepository posts,
    ISocialCampaignRepository campaigns,
    SocialAssetViews assets,
    ICurrentUser currentUser,
    IPermissionService permissions,
    IOptions<SocialPublishingOptions> publishing)
{
    private const int SummaryLength = 160;

    public PostChecks Check(SocialPost post)
        => SocialPostRules.Check(
            post.Targets.Select(t => new PostTargetFacts(
                t.Account.Platform, t.Placement, t.Account.Name, t.Account.Status, SocialPostRules.CaptionOf(post.Caption, t.Caption))).ToList(),
            post.Media.Select(m => new PostMediaFacts(
                m.Asset.Name, m.Asset.Status, m.Asset.WorkingKey is not null, m.Asset.Width, m.Asset.Height, !string.IsNullOrWhiteSpace(m.AltText),
                m.Asset.Kind, SecondsOf(m), StateOf(m) == SocialVideoState.Failed, m.Asset.Source == SocialAssetSource.Generated)).ToList(),
            publishing.Value.InstagramPictures,
            publishing.Value.FacebookReelSeconds,
            post.AiLabel);

    /// <summary>Whether Instagram is told this post was made with AI.</summary>
    public static bool AiLabelOn(SocialPost post)
        => SocialPostRules.AiLabelOn(post.AiLabel, post.Media.Any(m => m.Asset.Source == SocialAssetSource.Generated));

    /// <summary>Whether a post has its time without anyone who publishes having approved it.</summary>
    public static bool WithNotice(SocialPost post) => post is { Status: SocialPostStatus.Scheduled, ApprovedById: null };

    /// <summary>The file a video's reel or story is made from, once one was asked for.</summary>
    public static SocialRender? VideoFile(SocialPostMedia media) => media.Renders.FirstOrDefault(r => r.Shape == SocialShape.Vertical);

    /// <summary>How a post's video stands for a reel or a story; null for a picture.</summary>
    public static SocialVideoState? StateOf(SocialPostMedia media)
    {
        if (media.Asset.Kind != SocialAssetKind.Video)
        {
            return null;
        }

        return VideoFile(media) switch
        {
            { SizeBytes: > 0 } => SocialVideoState.Ready,
            { SizeBytes: SocialVideoRules.BeingMade } => SocialVideoState.Processing,
            { } => SocialVideoState.Failed,
            null => media.Asset is { Width: > 0, Height: > 0 } && SocialVideoRules.NeedsFitting(media.Asset.Width.Value, media.Asset.Height.Value)
                ? SocialVideoState.ToFit
                : SocialVideoState.AsIs,
        };
    }

    /// <summary>How long a post's video plays as it goes out; null for a picture, and until the video has been read.</summary>
    public static double? SecondsOf(SocialPostMedia media)
        => media.Asset is { Kind: SocialAssetKind.Video, DurationMs: { } milliseconds }
            ? SocialVideoRules.LengthOf(SocialVideoRules.Read(VideoFile(media)?.DesignState), milliseconds / 1000d)
            : null;

    public async Task<(bool Manage, bool Publish)> AccessAsync(CancellationToken cancellationToken)
    {
        var access = await permissions.GetAccessAsync(currentUser.Id, cancellationToken);
        return (access.Has(PermissionCodes.SocialManage), access.Has(PermissionCodes.SocialPublish));
    }

    public async Task<SocialPostResponse> ToResponseAsync(SocialPost post, CancellationToken cancellationToken)
    {
        var (manage, publish) = await AccessAsync(cancellationToken);
        var expiresAt = assets.PreviewLinksExpireAt();
        var names = await posts.NamesAsync(
            new[] { post.CreatedById, post.SubmittedById ?? post.CreatedById, post.ApprovedById ?? post.CreatedById, post.AiLabelSetById ?? post.CreatedById }
                .Distinct().ToList(),
            cancellationToken);
        PersonRefResponse? Person(long? id) => id is { } known && names.TryGetValue(known, out var name) ? new PersonRefResponse(known, name) : null;
        var checks = Check(post);
        var media = new List<SocialPostMediaResponse>(post.Media.Count);
        var origins = await assets.OriginsAsync(post.Media.Select(m => m.Asset).ToList(), expiresAt, cancellationToken);
        foreach (var item in post.Media.OrderBy(m => m.Position))
        {
            var asset = item.Asset;
            var photo = asset.Kind == SocialAssetKind.Photo;
            var sized = photo && asset is { Width: > 0, Height: > 0 };
            media.Add(new SocialPostMediaResponse(
                item.Id,
                asset.Id,
                asset.Kind,
                asset.Name,
                asset.Width,
                asset.Height,
                item.AltText,
                asset.WorkingKey is not null,
                await assets.PreviewUrlAsync(asset.ThumbKey, $"{asset.Name}.webp", "image/webp", expiresAt, cancellationToken),
                await assets.PreviewUrlAsync(asset.WorkingKey, asset.Name, asset.WorkingContentType ?? "image/jpeg", expiresAt, cancellationToken),
                sized ? Fit(asset, SocialShape.Feed) : null,
                sized ? Fit(asset, SocialShape.Vertical) : null,
                photo ? await RenderAsync(item, SocialShape.Feed, expiresAt, cancellationToken) : null,
                photo ? await RenderAsync(item, SocialShape.Vertical, expiresAt, cancellationToken) : null,
                asset.DurationMs / 1000d,
                await VideoAsync(item, expiresAt, cancellationToken),
                origins.GetValueOrDefault(asset.Id)));
        }

        return new SocialPostResponse(
            post.Id,
            post.Status,
            post.Caption,
            post.Pillar,
            post.ScheduledAt,
            post.PublishedAt,
            media,
            post.Targets.OrderBy(t => t.Id).Select(t => new SocialPostTargetResponse(
                t.Id, t.AccountId, t.Account.Platform, t.Account.Name, t.Placement, t.Caption, t.Status, t.Permalink, t.ErrorMessage, t.PublishedAt)).ToList(),
            checks.Problems,
            checks.Warnings,
            manage && SocialPostFlow.Allows(post.Status, SocialPostAction.Change),
            publish && SocialPostFlow.Allows(post.Status, SocialPostAction.PublishNow),
            publish && post.Status is SocialPostStatus.PartlyPublished or SocialPostStatus.Failed
                && post.Targets.Any(t => t.Status is SocialTargetStatus.Failed or SocialTargetStatus.Missed),
            manage && SocialPostFlow.Allows(post.Status, SocialPostAction.Remove),
            manage && post.Status is SocialPostStatus.Draft or SocialPostStatus.Failed,
            publish && SocialPostFlow.Allows(post.Status, SocialPostAction.Schedule),
            publish && SocialPostFlow.Allows(post.Status, SocialPostAction.Return),
            manage && SocialPostFlow.Allows(post.Status, SocialPostAction.Withdraw),
            post.ByProton,
            WithNotice(post),
            Person(post.CreatedById),
            post.CreatedAt,
            post.UpdatedAt,
            Person(post.SubmittedById),
            post.SubmittedAt,
            Person(post.ApprovedById),
            post.ApprovedAt,
            post.CampaignId is { } campaignId && (await campaigns.NamesAsync([campaignId], cancellationToken)).TryGetValue(campaignId, out var campaign)
                ? new SocialPostCampaignResponse(campaignId, campaign)
                : null,
            new SocialPostAiLabelResponse(AiLabelOn(post), post.AiLabel is null, Person(post.AiLabelSetById), post.AiLabelSetAt),
            expiresAt);
    }

    public async Task<SocialPostsResponse> ToResponseAsync(
        IReadOnlyList<SocialPost> items, int page, int pageSize, int total, CancellationToken cancellationToken)
    {
        var (manage, publish) = await AccessAsync(cancellationToken);
        var expiresAt = assets.PreviewLinksExpireAt();
        var names = await posts.NamesAsync(items.Select(p => p.CreatedById).Distinct().ToList(), cancellationToken);
        var summaries = new List<SocialPostSummaryResponse>(items.Count);
        foreach (var post in items)
        {
            var first = post.Media.OrderBy(m => m.Position).FirstOrDefault()?.Asset;
            summaries.Add(new SocialPostSummaryResponse(
                post.Id,
                post.Status,
                post.Caption.Length <= SummaryLength ? post.Caption : post.Caption[..SummaryLength],
                post.Pillar,
                post.ScheduledAt,
                post.PublishedAt,
                post.Media.Count,
                first is null ? null : await assets.PreviewUrlAsync(first.ThumbKey, $"{first.Name}.webp", "image/webp", expiresAt, cancellationToken),
                post.Targets.OrderBy(t => t.Id).Select(t => new SocialPostTargetSummaryResponse(t.Account.Platform, t.Placement, t.Status)).ToList(),
                post.ByProton,
                WithNotice(post),
                names.TryGetValue(post.CreatedById, out var name) ? new PersonRefResponse(post.CreatedById, name) : null,
                post.UpdatedAt));
        }

        return new SocialPostsResponse(summaries, page, pageSize, total, manage, publish, expiresAt);
    }

    public Task<string?> RenderUrlAsync(SocialRender render, DateTime expiresAt, CancellationToken cancellationToken)
        => assets.PreviewUrlAsync(render.StorageKey, "picture.jpg", SocialRenderer.ContentType, expiresAt, cancellationToken);

    public DateTime LinksExpireAt() => assets.PreviewLinksExpireAt();

    private async Task<SocialRenderResponse?> RenderAsync(SocialPostMedia media, SocialShape shape, DateTime expiresAt, CancellationToken cancellationToken)
        => media.Renders.FirstOrDefault(r => r.Shape == shape) is { } render
            ? new SocialRenderResponse(
                render.Width, render.Height, render.SizeBytes, render.DesignState is not null, await RenderUrlAsync(render, expiresAt, cancellationToken))
            : null;

    private async Task<SocialPostVideoResponse?> VideoAsync(SocialPostMedia media, DateTime expiresAt, CancellationToken cancellationToken)
    {
        if (StateOf(media) is not { } state)
        {
            return null;
        }

        var file = VideoFile(media);
        var cut = SocialVideoRules.Read(file?.DesignState);
        return new SocialPostVideoResponse(
            state,
            SecondsOf(media) ?? 0,
            cut is null ? null : new SocialVideoCutResponse(cut.Start, cut.End, cut.Fill, cut.CoverAt, cut.Title, cut.Logo),
            state == SocialVideoState.Ready
                ? await assets.PreviewUrlAsync(file!.StorageKey, "video.mp4", SocialMediaRules.VideoContentType, expiresAt, cancellationToken)
                : null);
    }

    private static SocialPictureFitResponse Fit(SocialAsset asset, SocialShape shape)
    {
        var fit = SocialPostRules.Fit(asset.Width!.Value, asset.Height!.Value, shape);
        return new SocialPictureFitResponse(fit.X, fit.Y, fit.CropWidth, fit.CropHeight, fit.Width, fit.Height);
    }
}
