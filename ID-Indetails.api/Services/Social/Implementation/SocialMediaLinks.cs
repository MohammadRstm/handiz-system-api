using ID_Indetails.api.Configuration.Options;
using ID_Indetails.api.Services.ContentStore.Abstraction;
using Microsoft.Extensions.Options;

namespace ID_Indetails.api.Services.Social.Implementation;

/// <summary>
/// Links that a service outside Hourline downloads a library file from: Meta when a post goes out, Higgsfield when it
/// makes something from a picture.
/// </summary>
public sealed class SocialMediaLinks(IContentStore store, IOptions<SocialPublishingOptions> options)
{
    public const string NoPublicAddress =
        "Services outside Hourline can't download pictures from this server's file storage. Set a public address for it (Social:Publishing:PublicBaseUrl).";

    /// <summary>
    /// The store's link to a file, made whole when the store's start with "/" (the local store); null when they do and
    /// the server has no public address to put before them.
    /// </summary>
    public async Task<string?> PublicLinkAsync(string key, string fileName, string contentType, DateTime expiresAt, CancellationToken cancellationToken)
    {
        var url = await store.GetDownloadUrlAsync(key, fileName, contentType, inline: true, expiresAt, cancellationToken);
        if (!url.StartsWith('/'))
        {
            return url;
        }

        return options.Value.PublicBaseUrl is { Length: > 0 } publicBase ? publicBase.TrimEnd('/') + url : null;
    }
}
