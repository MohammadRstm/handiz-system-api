using ID_Indetails.api.Authorization;
using ID_Indetails.api.Business.Social;
using ID_Indetails.api.Business.WorkEntries;
using ID_Indetails.api.Configuration.Options;
using ID_Indetails.api.Constants;
using ID_Indetails.api.DTO.Request.Social;
using ID_Indetails.api.DTO.Response.Social;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Exceptions.Base;
using ID_Indetails.api.Models;
using ID_Indetails.api.Repositories.Common.Abstraction;
using ID_Indetails.api.Repositories.Social.Abstraction;
using ID_Indetails.api.Services.Common.Abstraction;
using ID_Indetails.api.Services.ContentStore.Abstraction;
using ID_Indetails.api.Services.Social.Abstraction;
using Microsoft.Extensions.Options;

namespace ID_Indetails.api.Services.Social.Implementation;

/// <summary>
/// Social media posts and the steps they take on their way out (docs/social-media.md, "Posts" and "Approval and
/// scheduling"). Every change to a post runs in a transaction that locks the post's row first, so two people never
/// change it at once and the publishing job never starts a post that is being changed.
/// </summary>
public sealed class SocialPostService(
    ISocialPostRepository posts,
    ISocialRepository social,
    ISocialCampaignRepository campaigns,
    IContentStore store,
    SocialPostViews views,
    SocialNotifier notifier,
    SocialPostChanges changes,
    SocialPublishSignal signal,
    ICurrentUser currentUser,
    IUnitOfWork unitOfWork,
    IClock clock,
    IOptions<MetaOptions> meta,
    IOptions<SocialPublishingOptions> publishing) : ISocialPostService
{
    private const string NotFound = SocialPostChanges.NotFound;

    public async Task<SocialPostsResponse> ListAsync(SocialPostsQuery query, CancellationToken cancellationToken = default)
    {
        var from = query.From is { } first ? clock.CompanyDayStartUtc(first) : (DateTime?)null;
        var to = query.To is { } last ? clock.CompanyDayStartUtc(last.AddDays(1)) : (DateTime?)null;
        var (items, total) = await posts.ListAsync(
            new SocialPostFilter(query.Status, from, to, query.Page, query.PageSize, query.CampaignId, query.Search, query.Platform), cancellationToken);
        return await views.ToResponseAsync(items, query.Page, query.PageSize, total, cancellationToken);
    }

    public async Task<SocialPostResponse> GetAsync(long id, CancellationToken cancellationToken = default)
        => await views.ToResponseAsync(await posts.GetAsync(id, cancellationToken: cancellationToken) ?? throw new NotFoundException(NotFound), cancellationToken);

    public async Task<SocialPostOptionsResponse> OptionsAsync(CancellationToken cancellationToken = default)
    {
        var accounts = await social.ListAccountsAsync(cancellationToken: cancellationToken);
        return new SocialPostOptionsResponse(
            meta.Value.Enabled,
            accounts.Where(a => a.Status != SocialAccountStatus.Disconnected)
                .Select(a => new SocialPostAccountResponse(a.Id, a.Platform, a.Name, a.Status, SocialPostRules.PlacementsOf(a.Platform)))
                .ToList(),
            new SocialPostLimitsResponse(
                SocialPostRules.InstagramCaptionLength,
                SocialPostRules.FacebookCaptionLength,
                SocialPostRules.InstagramHashtags,
                SocialPostRules.InstagramMentions,
                SocialPostRules.AltTextLength,
                publishing.Value.InstagramPictures,
                SocialPostRules.MaxMedia,
                SocialPostRules.PillarLength,
                SocialVideoRules.MinSeconds,
                SocialVideoRules.StorySeconds,
                SocialVideoRules.InstagramReelSeconds,
                publishing.Value.FacebookReelSeconds,
                SocialVideoRules.TitleLength),
            await posts.PillarsAsync(cancellationToken));
    }

    public Task<SocialPostResponse> CreateAsync(SocialPostRequest request, CancellationToken cancellationToken = default)
        => CreateAsync(request, byProton: false, askedFor: null, cancellationToken);

    public async Task<SocialPostResponse> CreateAsync(SocialPostRequest request, bool byProton, DateTime? askedFor, CancellationToken cancellationToken = default)
    {
        var now = clock.UtcNow;
        var post = new SocialPost { Status = SocialPostStatus.Draft, CreatedById = currentUser.Id, CreatedAt = now, ByProton = byProton, ScheduledAt = askedFor };
        if (request.CampaignId is { } campaignId)
        {
            post.CampaignId = await campaigns.GetAsync(campaignId, cancellationToken: cancellationToken) is not null
                ? campaignId
                : throw new RequestValidationException(ErrorCodes.ValidationFailed, "campaignId", "That campaign no longer exists.");
        }

        await ApplyAsync(post, request, now, cancellationToken);
        posts.Add(post);
        await notifier.ChangedAsync(cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return await GetAsync(post.Id, cancellationToken);
    }

    public async Task<SocialPostResponse> UpdateAsync(long id, SocialPostRequest request, CancellationToken cancellationToken = default)
    {
        var publishes = (await views.AccessAsync(cancellationToken)).Publish;
        IReadOnlyList<string> gone = [];
        await using (var transaction = await unitOfWork.BeginTransactionAsync(cancellationToken))
        {
            var post = await changes.LockedAsync(id, SocialPostAction.Change, cancellationToken);
            var before = post.Status;
            var now = clock.UtcNow;
            gone = await ApplyAsync(post, request, now, cancellationToken);
            await changes.SaveAsync(post, before, changes.Changed(post, publishes, now), mustStayReady: true, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        await SocialAssetService.DeleteObjectsAsync(store, gone, cancellationToken);
        return await GetAsync(id, cancellationToken);
    }

    public async Task<SocialPostResponse> SetAiLabelAsync(long id, SetSocialAiLabelRequest request, CancellationToken cancellationToken = default)
    {
        var publishes = (await views.AccessAsync(cancellationToken)).Publish;
        await using (var transaction = await unitOfWork.BeginTransactionAsync(cancellationToken))
        {
            var post = await changes.LockedAsync(id, SocialPostAction.Change, cancellationToken);
            var before = post.Status;
            var now = clock.UtcNow;
            post.AiLabel = request.On;
            post.AiLabelSetById = request.On is null ? null : currentUser.Id;
            post.AiLabelSetAt = request.On is null ? null : now;
            await changes.SaveAsync(post, before, changes.Changed(post, publishes, now), mustStayReady: false, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        return await GetAsync(id, cancellationToken);
    }

    public async Task DeleteAsync(long id, CancellationToken cancellationToken = default)
    {
        List<string> gone;
        await using (var transaction = await unitOfWork.BeginTransactionAsync(cancellationToken))
        {
            var post = await changes.LockedAsync(id, SocialPostAction.Remove, cancellationToken);
            gone = post.Media.SelectMany(m => m.Renders).Select(r => r.StorageKey).ToList();
            foreach (var render in post.Media.SelectMany(m => m.Renders).ToList())
            {
                posts.Remove(render);
            }

            post.DeletedAt = clock.UtcNow;
            await notifier.ChangedAsync(cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        await SocialAssetService.DeleteObjectsAsync(store, gone, cancellationToken);
    }

    public Task<SocialPostResponse> SubmitAsync(long id, SubmitSocialPostRequest request, CancellationToken cancellationToken = default)
        => ChangeAsync(id, SocialPostAction.Submit, async (post, now) =>
        {
            var at = request.ScheduledAt is { } asked ? WorkEntryRules.AsUtc(asked) : (DateTime?)null;
            if (at is { } time)
            {
                SocialPostFlow.CheckTime(time, now).ThrowIfDenied();
            }

            RequireReady(post, "This post can't be sent for approval yet.");
            post.Status = SocialPostStatus.AwaitingApproval;
            post.ScheduledAt = at;
            post.PublishedAt = null;
            post.SubmittedById = currentUser.Id;
            post.SubmittedAt = now;
            post.ApprovedById = null;
            post.ApprovedAt = null;
            ResetTargets(post);
            await notifier.SubmittedAsync(post, currentUser.Id, changed: false, cancellationToken);
        }, cancellationToken);

    public Task<SocialPostResponse> ScheduleAsync(long id, ScheduleSocialPostRequest request, CancellationToken cancellationToken = default)
        => ChangeAsync(id, SocialPostAction.Schedule, async (post, now) =>
        {
            RequireConnected();
            var at = WorkEntryRules.AsUtc(request.ScheduledAt);
            SocialPostFlow.CheckTime(at, now).ThrowIfDenied();
            RequireReady(post, "This post can't go out yet.");
            var waited = post.Status == SocialPostStatus.AwaitingApproval;
            Approve(post, at, now);
            if (waited)
            {
                await notifier.ApprovedAsync(post, currentUser.Id, now: false, cancellationToken);
            }
        }, cancellationToken);

    public async Task<SocialNoticeScheduleResponse> ScheduleWithNoticeAsync(
        ScheduleSocialPostsWithNoticeRequest request, long? campaignId, string? campaignName, CancellationToken cancellationToken = default)
    {
        RequireConnected();
        var settings = publishing.Value;
        var today = await posts.CountScheduledWithNoticeSinceAsync(currentUser.Id, clock.CompanyDayStartUtc(clock.CompanyToday), cancellationToken);
        if (today + request.Posts.Count > settings.NoticePostsPerDay)
        {
            throw new BusinessRuleException(
                ErrorCodes.SocialNoticeLimit,
                $"One person can schedule {settings.NoticePostsPerDay} posts a day this way, and you have scheduled {today} today. Send the rest for approval.");
        }

        var scheduled = new List<SocialPost>();
        var refused = new List<SocialNotScheduledResponse>();
        foreach (var item in request.Posts)
        {
            try
            {
                SocialPost? changed = null;
                await ChangeAsync(item.PostId, SocialPostAction.Schedule, (post, now) =>
                {
                    SocialPostFlow.CheckNotice(post.Status, post.ApprovedById is not null).ThrowIfDenied();
                    var at = WorkEntryRules.AsUtc(item.ScheduledAt);
                    SocialPostFlow.CheckNoticeTime(at, now, settings.NoticeLeadMinutes).ThrowIfDenied();
                    // pictures still being prepared don't hold it back: it waits for approval, which checks it in full
                    changes.RequireReadyBesidesPreparing(post, "This post can't go out yet.");
                    // it has its time, and nobody who publishes stands behind it: whoever asked is named instead
                    post.Status = SocialPostStatus.Scheduled;
                    post.ScheduledAt = at;
                    post.PublishedAt = null;
                    post.SubmittedById = currentUser.Id;
                    post.SubmittedAt = now;
                    post.ApprovedById = null;
                    post.ApprovedAt = null;
                    ResetTargets(post);
                    changed = post;
                    return Task.CompletedTask;
                }, cancellationToken);
                scheduled.Add(changed!);
            }
            catch (AppException refusal) when (refusal is not ServiceUnavailableException)
            {
                // each post stands on its own: this one keeps where it stood, and the rest go on
                refused.Add(new SocialNotScheduledResponse(item.PostId, refusal.Message));
            }
        }

        if (scheduled.Count > 0)
        {
            await notifier.ScheduledWithNoticeAsync(scheduled, currentUser.Id, campaignId, campaignName, cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return new SocialNoticeScheduleResponse(scheduled.Select(p => p.Id).ToList(), refused);
    }

    public async Task<SocialPostResponse> PublishNowAsync(long id, CancellationToken cancellationToken = default)
    {
        var response = await ChangeAsync(id, SocialPostAction.PublishNow, async (post, now) =>
        {
            RequireConnected();
            RequireReady(post, "This post can't go out yet.");
            var waited = post.Status == SocialPostStatus.AwaitingApproval;
            Approve(post, now, now);
            if (waited)
            {
                await notifier.ApprovedAsync(post, currentUser.Id, now: true, cancellationToken);
            }
        }, cancellationToken);
        signal.Wake();
        return response;
    }

    public Task<SocialPostResponse> ReturnAsync(long id, ReturnSocialPostRequest request, CancellationToken cancellationToken = default)
        => ChangeAsync(id, SocialPostAction.Return, async (post, _) =>
        {
            post.Status = SocialPostStatus.Draft;
            await notifier.ReturnedAsync(post, currentUser.Id, string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim(), cancellationToken);
        }, cancellationToken);

    public Task<SocialPostResponse> WithdrawAsync(long id, CancellationToken cancellationToken = default)
        => ChangeAsync(id, SocialPostAction.Withdraw, async (post, _) =>
        {
            // scheduled through Proton by someone else: they hear that it went back to drafts
            if (SocialPostViews.WithNotice(post) && post.SubmittedById is { } asker && asker != currentUser.Id)
            {
                await notifier.ReturnedAsync(post, currentUser.Id, null, cancellationToken);
            }

            // the time it had stays, as the time asked for
            post.Status = SocialPostStatus.Draft;
            post.ApprovedById = null;
            post.ApprovedAt = null;
        }, cancellationToken);

    public async Task<SocialPostResponse> RetryAsync(long id, CancellationToken cancellationToken = default)
    {
        await using (var transaction = await unitOfWork.BeginTransactionAsync(cancellationToken))
        {
            await posts.LockAsync(id, cancellationToken);
            var post = await posts.GetAsync(id, forUpdate: true, cancellationToken) ?? throw new NotFoundException(NotFound);
            var failed = post.Targets.Where(t => t.Status is SocialTargetStatus.Failed or SocialTargetStatus.Missed).ToList();
            if (post.Status is not (SocialPostStatus.PartlyPublished or SocialPostStatus.Failed) || failed.Count == 0)
            {
                throw new BusinessRuleException(ErrorCodes.SocialPostLocked, "Nothing of this post is waiting to be sent again.");
            }

            RequireConnected();
            foreach (var target in failed)
            {
                Reset(target);
            }

            post.Status = SocialPostStatus.Publishing;
            post.PublishedAt = null;
            await notifier.ChangedAsync(cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        signal.Wake();
        return await GetAsync(id, cancellationToken);
    }

    public async Task<SocialPostResponse> ResolveTargetAsync(
        long id, long targetId, ResolveSocialTargetRequest request, CancellationToken cancellationToken = default)
    {
        await using (var transaction = await unitOfWork.BeginTransactionAsync(cancellationToken))
        {
            await posts.LockAsync(id, cancellationToken);
            var post = await posts.GetAsync(id, forUpdate: true, cancellationToken) ?? throw new NotFoundException(NotFound);
            var target = post.Targets.SingleOrDefault(t => t.Id == targetId) ?? throw new NotFoundException(NotFound);
            if (target.Status != SocialTargetStatus.Unknown)
            {
                throw new BusinessRuleException(ErrorCodes.SocialPostLocked, "Hourline already knows what became of this one.");
            }

            if (post.Status == SocialPostStatus.Publishing)
            {
                throw new BusinessRuleException(ErrorCodes.SocialPostLocked, "The rest of this post is still going out. Try again in a moment.");
            }

            var now = clock.UtcNow;
            if (request.Published)
            {
                target.Status = SocialTargetStatus.Published;
                target.PublishedAt = now;
                target.ErrorMessage = null;
            }
            else
            {
                target.Status = SocialTargetStatus.Failed;
                target.ErrorMessage = "It didn't reach the platform. It can be sent again.";
            }

            // its last step is settled either way, so a retry starts that step afresh
            target.Progress = null;
            post.Status = SocialPostRules.StatusOf(post.Targets.Select(t => t.Status).ToList());
            post.PublishedAt ??= now;
            await notifier.ChangedAsync(cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        return await GetAsync(id, cancellationToken);
    }

    /// <summary>One step of a post's way out: locked, checked against its status, changed and saved together.</summary>
    private async Task<SocialPostResponse> ChangeAsync(
        long id, SocialPostAction action, Func<SocialPost, DateTime, Task> change, CancellationToken cancellationToken)
    {
        await using (var transaction = await unitOfWork.BeginTransactionAsync(cancellationToken))
        {
            var post = await changes.LockedAsync(id, action, cancellationToken);
            await change(post, clock.UtcNow);
            await notifier.ChangedAsync(cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        return await GetAsync(id, cancellationToken);
    }

    /// <summary>Approved by the caller to go out at <paramref name="at"/>, every place still to send.</summary>
    private void Approve(SocialPost post, DateTime at, DateTime now)
    {
        post.Status = SocialPostStatus.Scheduled;
        post.ScheduledAt = at;
        post.PublishedAt = null;
        post.ApprovedById = currentUser.Id;
        post.ApprovedAt = now;
        ResetTargets(post);
    }

    private void RequireReady(SocialPost post, string lead) => changes.RequireReady(post, lead);

    private void RequireConnected()
    {
        if (!meta.Value.Enabled)
        {
            throw new ServiceUnavailableException(ErrorCodes.SocialNotConfigured, SocialRules.NotConfiguredMessage);
        }
    }

    /// <summary>
    /// Writes the request into the post, keeping the pictures and places it already had (and what was made ready for
    /// them). Returns the storage keys of what was made ready for pictures taken out, to delete once this is saved.
    /// </summary>
    private async Task<IReadOnlyList<string>> ApplyAsync(SocialPost post, SocialPostRequest request, DateTime now, CancellationToken cancellationToken)
    {
        var assets = (await social.GetAssetsAsync(request.Media.Select(m => m.AssetId).ToList(), cancellationToken))
            .Where(a => a.DeletedAt is null).ToDictionary(a => a.Id);
        if (request.Media.FirstOrDefault(m => !assets.ContainsKey(m.AssetId)) is not null)
        {
            throw new RequestValidationException(ErrorCodes.ValidationFailed, "media", "One of the pictures is no longer in the library.");
        }

        var accounts = (await social.ListAccountsAsync(cancellationToken: cancellationToken)).ToDictionary(a => a.Id);
        foreach (var target in request.Targets)
        {
            if (!accounts.TryGetValue(target.AccountId, out var account) || !SocialPostRules.PlacementsOf(account.Platform).Contains(target.Placement))
            {
                throw new RequestValidationException(ErrorCodes.ValidationFailed, "targets", "One of the places to post to isn't available.");
            }
        }

        post.Caption = request.Caption.Trim();
        post.Pillar = string.IsNullOrWhiteSpace(request.Pillar) ? null : request.Pillar.Trim();
        post.UpdatedAt = now;
        post.UpdatedById = currentUser.Id;

        var gone = new List<string>();
        foreach (var media in post.Media.Where(m => request.Media.All(r => r.AssetId != m.AssetId)).ToList())
        {
            gone.AddRange(media.Renders.Select(r => r.StorageKey));
            post.Media.Remove(media);
            posts.Remove(media);
        }

        for (var position = 0; position < request.Media.Count; position++)
        {
            var wanted = request.Media[position];
            var media = post.Media.SingleOrDefault(m => m.AssetId == wanted.AssetId);
            if (media is null)
            {
                media = new SocialPostMedia { AssetId = wanted.AssetId };
                post.Media.Add(media);
            }

            media.Position = position;
            media.AltText = string.IsNullOrWhiteSpace(wanted.AltText) ? null : wanted.AltText.Trim();
        }

        foreach (var target in post.Targets.Where(t => !request.Targets.Any(r => r.AccountId == t.AccountId && r.Placement == t.Placement)).ToList())
        {
            post.Targets.Remove(target);
            posts.Remove(target);
        }

        foreach (var wanted in request.Targets)
        {
            var target = post.Targets.SingleOrDefault(t => t.AccountId == wanted.AccountId && t.Placement == wanted.Placement);
            if (target is null)
            {
                target = new SocialPostTarget { AccountId = wanted.AccountId, Placement = wanted.Placement, Status = SocialTargetStatus.Pending };
                post.Targets.Add(target);
            }

            target.Caption = string.IsNullOrWhiteSpace(wanted.Caption) ? null : wanted.Caption.Trim();
        }

        return gone;
    }

    private static void ResetTargets(SocialPost post) => SocialPostChanges.ResetTargets(post);

    private static void Reset(SocialPostTarget target) => SocialPostChanges.Reset(target);
}
