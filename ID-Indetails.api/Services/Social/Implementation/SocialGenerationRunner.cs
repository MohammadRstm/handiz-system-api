using ID_Indetails.api.Business.Social;
using ID_Indetails.api.Configuration.Options;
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
/// Sends the Higgsfield jobs and brings back what they made (docs/social-media.md, "Made with Higgsfield"):
/// <list type="bullet">
/// <item>a job is sent with its own key, so sending it again after a restart is the same job, made and charged once;</item>
/// <item>what Higgsfield made is downloaded only over https from its own hosts, checked by its first bytes, stored, and
/// only then becomes a library item, which the library's worker prepares like any other;</item>
/// <item>Higgsfield's copies of the pictures and of the result are deleted once it has ended;</item>
/// <item>a job that failed or was refused costs nothing; one given up on keeps its estimate as its cost, since Higgsfield
/// may still charge it.</item>
/// </list>
/// </summary>
public sealed class SocialGenerationRunner(
    ISocialGenerationRepository generations,
    ISocialRepository social,
    IHiggsfieldClient higgsfield,
    IContentStore store,
    SocialMediaLinks links,
    SocialGenerationSignal signal,
    SocialMediaSignal library,
    SocialNotifier notifier,
    IUnitOfWork unitOfWork,
    IClock clock,
    IOptions<HiggsfieldOptions> options,
    IOptions<SocialMediaOptions> mediaOptions,
    IOptions<DemoOptions> demo,
    ILogger<SocialGenerationRunner> logger) : ISocialGenerationRunner
{
    /// <summary>How long to leave Higgsfield alone after it couldn't be reached.</summary>
    private static readonly TimeSpan UnreachablePause = TimeSpan.FromMinutes(1);

    private const string PictureGone = "A picture was removed from the library, or its file left storage, before it could be sent. Nothing was charged.";

    public async Task<bool> ProcessNextAsync(CancellationToken cancellationToken = default)
    {
        if (!options.Value.Enabled || demo.Value.Enabled || !store.IsAvailable)
        {
            return false;
        }

        foreach (var job in await generations.RunningAsync(cancellationToken))
        {
            if (await CheckAsync(job, cancellationToken))
            {
                return true;
            }
        }

        if (clock.UtcNow < signal.SendAfter)
        {
            return false;
        }

        return await generations.NextQueuedAsync(cancellationToken) is { } next && await SendAsync(next, cancellationToken);
    }

    public Task<bool> AnyOpenAsync(CancellationToken cancellationToken = default) => generations.AnyOpenAsync(cancellationToken);

    private async Task<bool> SendAsync(SocialGeneration job, CancellationToken cancellationToken)
    {
        var source = await social.GetAssetAsync(job.SourceAssetId, cancellationToken: cancellationToken);
        var second = job.SecondAssetId is { } secondId ? await social.GetAssetAsync(secondId, cancellationToken: cancellationToken) : null;
        if (!Sendable(source) || (job.SecondAssetId is not null && !Sendable(second)))
        {
            return await EndAsync(job, SocialGenerationStatus.Failed, PictureGone, 0, cancellationToken);
        }

        var link = await LinkAsync(source!, cancellationToken);
        var secondLink = second is null ? null : await LinkAsync(second, cancellationToken);
        if (link is null || (second is not null && secondLink is null))
        {
            return await EndAsync(job, SocialGenerationStatus.Failed, SocialMediaLinks.NoPublicAddress, 0, cancellationToken);
        }

        var request = SocialGenerationRules.Request(
            job.Kind, job.Preset, job.DurationSeconds, job.Note, link, secondLink, source!.Width ?? 0, source.Height ?? 0, job.EndpointId, job.Prompt);
        try
        {
            job.ExternalRequestId = await higgsfield.SubmitAsync(request, job.SubmitKey, cancellationToken);
        }
        catch (HiggsfieldBusyException busy)
        {
            signal.SendAfter = clock.UtcNow + busy.RetryAfter;
            return false;
        }
        catch (ServiceUnavailableException)
        {
            signal.SendAfter = clock.UtcNow + UnreachablePause;
            return false;
        }
        catch (HiggsfieldRefusedException refused)
        {
            return await EndAsync(job, SocialGenerationStatus.Failed, refused.Message, 0, cancellationToken);
        }

        job.Status = SocialGenerationStatus.Running;
        job.SubmittedAt = clock.UtcNow;
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return true;
    }

    /// <summary>Asks Higgsfield how a job is going, and ends it when Higgsfield has.</summary>
    private async Task<bool> CheckAsync(SocialGeneration job, CancellationToken cancellationToken)
    {
        HiggsfieldJob state;
        try
        {
            state = await higgsfield.StatusAsync(job.ExternalRequestId!, cancellationToken);
        }
        catch (Exception exception) when (exception is ServiceUnavailableException or HiggsfieldBusyException or HiggsfieldRefusedException)
        {
            return await GiveUpIfLateAsync(job, cancellationToken);
        }

        return state.Status switch
        {
            "completed" => await FinishAsync(job, state, cancellationToken),
            "nsfw" => await EndAsync(
                job, SocialGenerationStatus.Refused, "Higgsfield's moderation refused the pictures or what it made. Nothing was charged.", 0, cancellationToken),
            "failed" or "canceled" => await EndAsync(
                job, SocialGenerationStatus.Failed,
                $"Higgsfield couldn't make it{(state.Error is { Length: > 0 } error ? $": {error.TrimEnd('.')}." : ".")} Nothing was charged.", 0, cancellationToken),
            _ => await GiveUpIfLateAsync(job, cancellationToken),
        };
    }

    private async Task<bool> GiveUpIfLateAsync(SocialGeneration job, CancellationToken cancellationToken)
        => clock.UtcNow - (job.SubmittedAt ?? job.CreatedAt) > SocialGenerationRules.GiveUpAfter
            && await EndAsync(
                job, SocialGenerationStatus.Failed,
                "Higgsfield took too long, so it was given up on. Its price is counted, since Higgsfield may still charge it.",
                job.EstimateUsd, cancellationToken);

    /// <summary>Downloads what Higgsfield made, stores it and adds it to the library, made by whoever asked for it.</summary>
    private async Task<bool> FinishAsync(SocialGeneration job, HiggsfieldJob state, CancellationToken cancellationToken)
    {
        if (state.OutputUrl is null)
        {
            return await EndAsync(job, SocialGenerationStatus.Failed, "Higgsfield said it was done but gave no file.", job.EstimateUsd, cancellationToken);
        }

        var video = SocialGenerationRules.IsVideo(job.Kind);
        var maxBytes = video ? mediaOptions.Value.MaxVideoMegabytes * 1024L * 1024 : SocialMediaRules.MaxPhotoBytes;
        var temp = Path.Combine(Path.GetTempPath(), $"hourline-generation-{Guid.NewGuid():N}");
        try
        {
            await using var file = new FileStream(temp, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81_920, FileOptions.Asynchronous);
            try
            {
                await higgsfield.DownloadAsync(state.OutputUrl, file, maxBytes, cancellationToken);
            }
            catch (ServiceUnavailableException)
            {
                // tried again on the next look, until the job is given up on
                return await GiveUpIfLateAsync(job, cancellationToken);
            }
            catch (HiggsfieldRefusedException refused)
            {
                return await EndAsync(job, SocialGenerationStatus.Failed, refused.Message, job.EstimateUsd, cancellationToken);
            }

            file.Position = 0;
            var header = new byte[64];
            var read = await file.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false, cancellationToken);
            var type = SocialGenerationRules.ResultTypeOf(video, header[..read]);
            if (type is null)
            {
                return await EndAsync(job, SocialGenerationStatus.Failed, "What Higgsfield made isn't a file the library takes.", job.EstimateUsd, cancellationToken);
            }

            var size = file.Length;
            file.Position = 0;
            var key = SocialMediaRules.NewOriginalKey();
            await store.PutAsync(key, file, type.ContentType, cancellationToken);

            var source = await social.GetAssetAsync(job.SourceAssetId, cancellationToken: cancellationToken);
            var asset = new SocialAsset
            {
                Kind = video ? SocialAssetKind.Video : SocialAssetKind.Photo,
                Status = SocialAssetStatus.Processing,
                Source = SocialAssetSource.Generated,
                SourceRef = job.Id,
                ProjectId = source?.ProjectId,
                Name = SocialGenerationRules.ResultName(job.Kind, job.Preset, source?.Name ?? "Library picture"),
                ContentType = type.ContentType,
                OriginalBytes = size,
                StoredBytes = size,
                OriginalKey = key,
                Credit = source?.Credit,
                UploadedById = job.RequestedById,
                CreatedAt = clock.UtcNow,
            };
            social.AddAsset(asset);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            job.ResultAssetId = asset.Id;
        }
        finally
        {
            TryDelete(temp);
        }

        await EndAsync(job, SocialGenerationStatus.Done, null, job.EstimateUsd, cancellationToken);
        library.Wake();
        return true;
    }

    /// <summary>Ends a job, tells whoever asked for it, and deletes Higgsfield's copies.</summary>
    private async Task<bool> EndAsync(SocialGeneration job, SocialGenerationStatus status, string? error, decimal costUsd, CancellationToken cancellationToken)
    {
        job.Status = status;
        job.Error = error is null ? null : SocialGenerationRules.Trim(error, SocialGenerationRules.MaxErrorLength);
        job.CostUsd = costUsd;
        job.FinishedAt = clock.UtcNow;
        var source = await social.GetAssetAsync(job.SourceAssetId, cancellationToken: cancellationToken);
        await notifier.GenerationEndedAsync(job, source?.Name ?? "a library picture", cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        if (job.ExternalRequestId is { } requestId)
        {
            try
            {
                await higgsfield.DeleteAsync(requestId, cancellationToken);
            }
            catch (Exception exception) when (exception is ServiceUnavailableException or HiggsfieldBusyException)
            {
                // Higgsfield deletes it itself when its time is up (Social:Higgsfield:ExpiresAfterSeconds)
                logger.LogWarning("A Higgsfield request's files couldn't be deleted: {Reason}.", exception.GetType().Name);
            }
        }

        return true;
    }

    private static bool Sendable(SocialAsset? asset)
        => asset is { Kind: SocialAssetKind.Photo, Status: SocialAssetStatus.Ready, WorkingKey: not null, FilesDeletedAt: null };

    private Task<string?> LinkAsync(SocialAsset asset, CancellationToken cancellationToken)
    {
        var contentType = asset.WorkingContentType ?? "image/jpeg";
        var extension = contentType == "image/png" ? "png" : "jpg";
        return links.PublicLinkAsync(
            asset.WorkingKey!, $"picture.{extension}", contentType, clock.UtcNow.AddMinutes(options.Value.PictureLinkMinutes), cancellationToken);
    }

    private void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException exception)
        {
            logger.LogWarning("A downloaded file couldn't be deleted: {Reason}.", exception.GetType().Name);
        }
    }
}
