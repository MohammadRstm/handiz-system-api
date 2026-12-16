using ID_Indetails.api.DTO.Response.Common;
using ID_Indetails.api.Enums;

namespace ID_Indetails.api.DTO.Response.Social;

/// <summary>A library item as the list shows it.</summary>
/// <param name="FailureNote">Why it couldn't be read, while its status is <c>failed</c>.</param>
/// <param name="Width">The original's size in pixels, upright; null until it has been read.</param>
/// <param name="DurationSeconds">A video's length; null for a picture.</param>
/// <param name="OriginalBytes">The size of the file as it arrived.</param>
/// <param name="StoredBytes">What it holds in storage now.</param>
/// <param name="HasOriginal">Whether the file is still kept exactly as it arrived.</param>
/// <param name="InUse">Whether it is in a post that hasn't gone out yet: it stays, and can't be removed, until then.</param>
/// <param name="DeletesOn">The day its files leave storage unless it is used before then; null while it is in use, and once they have.</param>
/// <param name="ThumbnailUrl">A short-lived link to its thumbnail; null until it is ready.</param>
/// <param name="MadeFrom">What Higgsfield made it from, for an item it made; null for anything else.</param>
public sealed record SocialAssetResponse(
    long Id,
    SocialAssetKind Kind,
    SocialAssetStatus Status,
    string? FailureNote,
    SocialAssetSource Source,
    string Name,
    int? Width,
    int? Height,
    double? DurationSeconds,
    long OriginalBytes,
    long StoredBytes,
    bool HasOriginal,
    string? Note,
    string? Credit,
    PersonRefResponse? UploadedBy,
    DateTime CreatedAt,
    bool InUse,
    DateOnly? DeletesOn,
    string? ThumbnailUrl,
    SocialAssetOriginResponse? MadeFrom = null);

/// <summary>What Higgsfield made a library item from.</summary>
/// <param name="Preset">The camera move, the light or the style it was made with.</param>
/// <param name="Source">The picture it was made from; it may since have left the library.</param>
/// <param name="SourceThumbnailUrl">A short-lived link to that picture's thumbnail, while it is in the library.</param>
public sealed record SocialAssetOriginResponse(
    long GenerationId, SocialGenerationKind Kind, string Preset, SocialGenerationPictureResponse Source, string? SourceThumbnailUrl, bool ByProton);

/// <summary>One library item, with a link to its working copy.</summary>
/// <param name="WorkingUrl">A short-lived link to the working copy (a JPEG, or a PNG with transparency, at most 4096 px; for a video, an MP4 no larger than full HD); null until it is ready.</param>
/// <param name="LinksExpireAt">When the links stop working; ask again for new ones.</param>
public sealed record SocialAssetDetailResponse(SocialAssetResponse Asset, string? WorkingUrl, string? WorkingContentType, DateTime LinksExpireAt);

/// <param name="Items">How many items the library holds.</param>
/// <param name="Bytes">What they take in storage.</param>
public sealed record SocialUsageResponse(int Items, long Bytes);

/// <summary>A page of the library.</summary>
/// <param name="StorageReady">False while the server has no file storage set up: nothing can be added then.</param>
/// <param name="CanManage">Whether the caller may add, change and remove items.</param>
/// <param name="LinksExpireAt">When the thumbnail links stop working.</param>
/// <param name="MaxBytes">The largest picture the library takes.</param>
/// <param name="MaxVideoBytes">The largest video it takes; 0 while the server takes none.</param>
public sealed record SocialAssetsResponse(
    IReadOnlyList<SocialAssetResponse> Items,
    int Page,
    int PageSize,
    int TotalCount,
    SocialUsageResponse Usage,
    bool StorageReady,
    bool CanManage,
    int RetentionDays,
    IReadOnlyList<string> AcceptedExtensions,
    long MaxBytes,
    long MaxVideoBytes,
    DateTime LinksExpireAt);

/// <param name="PartSize">Every part is this many bytes, except the last, which may be smaller.</param>
public sealed record SocialUploadStartedResponse(long UploadId, long PartSize, int PartCount);

public sealed record SocialPartLinkResponse(int PartNumber, string Url);

public sealed record SocialPartLinksResponse(IReadOnlyList<SocialPartLinkResponse> Parts, DateTime ExpiresAt);

/// <summary>A link that downloads a library item's file.</summary>
public sealed record SocialAssetLinkResponse(string Url, DateTime ExpiresAt);

/// <summary>A picture of a published website project, to bring into the library.</summary>
/// <param name="Kind"><c>card</c>, <c>page</c>, <c>gallery</c> or <c>concept</c>: where the website shows it.</param>
/// <param name="Imported">Whether the library already has it.</param>
public sealed record WebsitePictureResponse(long FileId, string Kind, string? Alt, bool Imported);

public sealed record WebsitePicturesProjectResponse(long WebsiteProjectId, string Title, IReadOnlyList<WebsitePictureResponse> Pictures);
