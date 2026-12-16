using ID_Indetails.api.Enums;

namespace ID_Indetails.api.Business.Social;

/// <summary>What Meta says about Hourline's access token.</summary>
/// <param name="ExpiresAt">Null when it never expires.</param>
public sealed record MetaToken(bool IsValid, IReadOnlyList<string> Scopes, DateTime? ExpiresAt);

/// <summary>The company's Facebook Page as Meta returns it.</summary>
/// <param name="CanPublish">Whether the token could get the Page's own token, which publishing needs.</param>
/// <param name="Instagram">The Instagram professional account linked to the Page, if any.</param>
public sealed record MetaPage(string Id, string Name, bool CanPublish, MetaInstagramAccount? Instagram);

public sealed record MetaInstagramAccount(string Id, string? Username);

/// <summary>How many posts Instagram has taken from the API in the last 24 hours, and how many it allows.</summary>
public sealed record MetaQuota(int Used, int Total);

/// <summary>A picture for the Page, downloaded by Meta from <paramref name="Url"/>.</summary>
/// <param name="Published">True makes it a post of its own. False holds it for a day, to attach to a post or a story.</param>
public sealed record MetaPagePhotoRequest(string Url, string? Caption, string? AltText, bool Published);

/// <param name="PostId">The post it made, when it was published on its own.</param>
public sealed record MetaPagePhoto(string Id, string? PostId);

/// <summary>
/// What Instagram is asked to prepare: one picture (a post, a story, or an item of a carousel), a carousel of
/// <paramref name="Children"/> prepared before, or one video (a reel, or a story).
/// </summary>
/// <param name="VideoUrl">Where Instagram downloads the video from, for a reel or a video story.</param>
/// <param name="ThumbOffsetMs">The moment of a reel used as its cover, in milliseconds.</param>
public sealed record MetaContainerRequest(
    string? ImageUrl, string? Caption = null, string? AltText = null, bool CarouselItem = false, bool Story = false, IReadOnlyList<string>? Children = null,
    string? VideoUrl = null, bool Reel = false, int? ThumbOffsetMs = null, bool AiGenerated = false);

/// <summary>How one platform account stands after a check.</summary>
public sealed record AccountFinding(
    SocialPlatform Platform, string ExternalId, string Name, string? Username, SocialAccountStatus Status, string? Note);

/// <summary>A connection check's result: what to fix, and each account found.</summary>
public sealed record ConnectionFindings(IReadOnlyList<string> Problems, IReadOnlyList<AccountFinding> Accounts);

/// <summary>
/// The rules of the Social media area's settings and of its connection to Meta (docs/social-media.md). Pure: the
/// service asks Meta and hands the answers here.
/// </summary>
public static class SocialRules
{
    public const int MinRetentionDays = 30;

    public const int MaxRetentionDays = 730;

    public const int MaxSignOffLength = 500;

    /// <summary>A token that ends within this many days is reported, so it is replaced in time.</summary>
    public const int ExpiryWarningDays = 14;

    /// <summary>What publishing to the Page needs the token to hold.</summary>
    public static readonly IReadOnlyList<string> FacebookPermissions = ["pages_manage_posts", "pages_read_engagement"];

    /// <summary>What publishing to the linked Instagram account needs on top.</summary>
    public static readonly IReadOnlyList<string> InstagramPermissions = ["instagram_basic", "instagram_content_publish"];

    /// <summary>What reading the Page's figures needs on top of publishing.</summary>
    public const string FacebookInsightsPermission = "read_insights";

    /// <summary>What reading the Instagram account's figures needs on top of publishing.</summary>
    public const string InstagramInsightsPermission = "instagram_manage_insights";

    /// <summary>Meta's error code when it has shut the app, or the token's user, out of its API.</summary>
    public const int AccessBlockedCode = 200;

    public const string NotConfiguredMessage =
        "Social media isn't connected yet. Meta's app, access token and Page are set on the server.";

    public const string UnavailableMessage = "Meta couldn't be reached right now. Please try again in a moment.";

    public const string TokenRefusedMessage =
        "Meta no longer accepts Hourline's access token. A new one has to be generated and set on the server.";

    public const string AppRefusedMessage = "Meta refused the app ID or app secret set on the server.";

    public const string AppBlockedMessage =
        "Meta has blocked the app's access to its API, so nothing can be published or read. Look at the app's alerts and required actions at developers.facebook.com.";

    public const string PageRefusedMessage =
        "Meta couldn't open the Facebook Page set on the server. Check the Page ID, and that the token's system user was given the Page.";

    public const string NoInstagramMessage =
        "No Instagram professional account is linked to the Facebook Page, so nothing can be published to Instagram.";

    public const string DisconnectedNote = "The server's settings no longer name this account.";

    /// <summary>
    /// What stands in the way of publishing, and how each account stands. <paramref name="page"/> is null when Meta
    /// couldn't open it.
    /// </summary>
    public static ConnectionFindings Check(MetaToken token, MetaPage? page, DateTime now)
    {
        if (!token.IsValid)
        {
            return new ConnectionFindings([TokenRefusedMessage], []);
        }

        var problems = new List<string>();
        if (token.ExpiresAt is { } expires && expires <= now.AddDays(ExpiryWarningDays))
        {
            problems.Add($"Hourline's access token ends on {expires:MMM d, yyyy}. Generate a new one and set it on the server before then.");
        }

        if (page is null)
        {
            problems.Add(PageRefusedMessage);
            return new ConnectionFindings(problems, []);
        }

        var facebookNote = Missing(token, FacebookPermissions)
            ?? (page.CanPublish ? null : "The access token can't publish to this Page. Give its system user the Page with permission to create content.");
        var accounts = new List<AccountFinding> { Finding(SocialPlatform.Facebook, page.Id, page.Name, null, facebookNote) };

        if (page.Instagram is null)
        {
            problems.Add(NoInstagramMessage);
        }
        else
        {
            var name = page.Instagram.Username is { Length: > 0 } username ? $"@{username}" : page.Name;
            // Instagram is published through the Page, so whatever stops the Page stops it too
            var note = Missing(token, InstagramPermissions) ?? facebookNote;
            accounts.Add(Finding(SocialPlatform.Instagram, page.Instagram.Id, name, page.Instagram.Username, note));
        }

        if (Figures(token, page.Instagram is not null) is { } figures)
        {
            problems.Add(figures);
        }

        return new ConnectionFindings(problems, accounts);
    }

    /// <summary>What to show when Meta refuses the app's own question about the token.</summary>
    public static string AppRefused(int? metaCode) => metaCode == AccessBlockedCode ? AppBlockedMessage : AppRefusedMessage;

    /// <summary>What stops the figures being read, though publishing works; null when nothing does.</summary>
    private static string? Figures(MetaToken token, bool instagram)
    {
        var needed = instagram ? new[] { FacebookInsightsPermission, InstagramInsightsPermission } : [FacebookInsightsPermission];
        var missing = needed.Except(token.Scopes, StringComparer.Ordinal).ToList();
        return missing.Count == 0
            ? null
            : $"Posts can go out, but the figures can't be read: the access token is missing {(missing.Count == 1 ? "the permission" : "the permissions")} {string.Join(" and ", missing)}.";
    }

    private static AccountFinding Finding(SocialPlatform platform, string id, string name, string? username, string? note)
        => new(platform, id, name, username, note is null ? SocialAccountStatus.Ok : SocialAccountStatus.NeedsAttention, note);

    private static string? Missing(MetaToken token, IReadOnlyList<string> needed)
    {
        var missing = needed.Except(token.Scopes, StringComparer.Ordinal).ToList();
        return missing.Count == 0
            ? null
            : $"The access token is missing {(missing.Count == 1 ? "the permission" : "the permissions")} {string.Join(", ", missing)}. Generate a new token with {(missing.Count == 1 ? "it" : "them")}.";
    }
}
