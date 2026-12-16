using ID_Indetails.api.DTO.Request.Social;
using ID_Indetails.api.DTO.Response.Social;

namespace ID_Indetails.api.Services.Social.Abstraction;

/// <summary>The social media library's items (docs/social-media.md, "The library").</summary>
public interface ISocialAssetService
{
    Task<SocialAssetsResponse> ListAsync(SocialAssetsQuery query, CancellationToken cancellationToken = default);

    Task<SocialAssetDetailResponse> GetAsync(long id, CancellationToken cancellationToken = default);

    /// <summary>A ready picture's working copy, whole, for Proton to look at; null when the item has no file to read.</summary>
    Task<SocialPictureBytes?> ReadWorkingCopyAsync(long id, CancellationToken cancellationToken = default);

    /// <summary>
    /// A ready video's working copy, for Proton to take pictures through; null when the item has no video to read. A file
    /// larger than <paramref name="maxBytes"/> is not downloaded: only its size comes back.
    /// </summary>
    Task<SocialWorkingVideo?> ReadWorkingVideoAsync(long id, long maxBytes, CancellationToken cancellationToken = default);

    /// <summary>A link that downloads the working copy, or the original while it is kept.</summary>
    Task<SocialAssetLinkResponse> LinkAsync(long id, bool original, CancellationToken cancellationToken = default);

    Task<SocialAssetResponse> UpdateAsync(long id, UpdateSocialAssetRequest request, CancellationToken cancellationToken = default);

    /// <summary>Removes the item and deletes its files from storage.</summary>
    Task DeleteAsync(long id, CancellationToken cancellationToken = default);

    /// <summary>The pictures of the published website projects, saying which the library already has.</summary>
    Task<IReadOnlyList<WebsitePicturesProjectResponse>> WebsitePicturesAsync(CancellationToken cancellationToken = default);

    /// <summary>Copies website pictures into the library. One it already has is left alone.</summary>
    Task<IReadOnlyList<SocialAssetResponse>> ImportWebsitePicturesAsync(ImportWebsitePicturesRequest request, CancellationToken cancellationToken = default);
}

/// <summary>Sending a file to the library: started here, sent by the browser straight to the content store in parts, completed here.</summary>
public interface ISocialUploadService
{
    Task<SocialUploadStartedResponse> StartAsync(StartSocialUploadRequest request, CancellationToken cancellationToken = default);

    Task<SocialPartLinksResponse> PartLinksAsync(long uploadId, SocialPartLinksRequest request, CancellationToken cancellationToken = default);

    /// <summary>Joins the parts, checks what arrived and adds it to the library, still to be prepared.</summary>
    Task<SocialAssetResponse> CompleteAsync(long uploadId, CancellationToken cancellationToken = default);

    Task CancelAsync(long uploadId, CancellationToken cancellationToken = default);
}

/// <summary>Makes each new item's working copy and thumbnail. Run by <c>SocialMediaWorker</c>, one item at a time.</summary>
public interface ISocialMediaProcessor
{
    /// <summary>Prepares the oldest waiting item. False when none waits.</summary>
    Task<bool> ProcessNextAsync(CancellationToken cancellationToken = default);
}

/// <summary>The library's upkeep, run hourly by <c>SocialMediaCleanupJob</c>.</summary>
public interface ISocialMediaMaintenance
{
    /// <summary>
    /// Clears abandoned and ended uploads, and removes items that have gone unused for the days media is kept, with
    /// their files. Returns how many it handled.
    /// </summary>
    Task<int> CleanUpAsync(CancellationToken cancellationToken = default);
}

/// <summary>A library picture as read whole.</summary>
public sealed record SocialPictureBytes(long Id, string Name, string ContentType, byte[] Data);

/// <param name="Data">The file; null when it is larger than asked for.</param>
public sealed record SocialWorkingVideo(long Id, string Name, long Bytes, byte[]? Data);
