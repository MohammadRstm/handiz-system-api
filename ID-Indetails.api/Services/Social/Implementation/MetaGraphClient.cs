using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ID_Indetails.api.Business.Social;
using ID_Indetails.api.Configuration.Options;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Exceptions.Base;
using ID_Indetails.api.Services.Social.Abstraction;
using Microsoft.Extensions.Options;

namespace ID_Indetails.api.Services.Social.Implementation;

/// <summary>
/// Calls Meta's Graph API with the server's access token. The token travels in the Authorization header and every call
/// carries an <c>appsecret_proof</c>, so a leaked token alone is refused by Meta once the app requires the proof. Only
/// the status and Meta's own error are logged, never a token, a secret or an address with one in it.
/// </summary>
public sealed partial class MetaGraphClient(HttpClient http, IOptions<MetaOptions> options, ILogger<MetaGraphClient> logger) : IMetaClient
{
    private const string Host = "https://graph.facebook.com";

    /// <summary>Where Facebook takes a video's file. Written here, never read from an answer: the Page's token is sent to it.</summary>
    private const string UploadHost = "https://rupload.facebook.com";

    /// <summary>Meta's codes for "too many calls": the app's, the user's, the Page's and a custom limit.</summary>
    private static readonly int[] LimitCodes = [4, 17, 32, 613];

    /// <summary>Meta's code for a parameter it doesn't accept, an insight metric it doesn't know among them.</summary>
    private const int UnknownMetricCode = 100;

    // Facebook's names since its "impressions" figures were retired in 2025: viewers are its reach
    private const string PostViewers = "post_total_media_view_unique";
    private const string PostViews = "post_media_view";
    private const string PageViewers = "page_total_media_view_unique";
    private const string PageViews = "page_media_view";
    private const string InstagramDay = "&period=day&metric_type=total_value";

    private MetaOptions Settings => options.Value;

    public async Task<MetaToken> InspectTokenAsync(CancellationToken cancellationToken = default)
    {
        // asked as the app itself, which may inspect any token made for it
        using var json = await GetAsync(
            $"debug_token?input_token={Uri.EscapeDataString(Settings.AccessToken)}", $"{Settings.AppId}|{Settings.AppSecret}", cancellationToken);
        if (!json.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object)
        {
            return new MetaToken(false, [], null);
        }

        var valid = data.TryGetProperty("is_valid", out var isValid) && isValid.ValueKind == JsonValueKind.True;
        var scopes = data.TryGetProperty("scopes", out var list) && list.ValueKind == JsonValueKind.Array
            ? list.EnumerateArray().Where(s => s.ValueKind == JsonValueKind.String).Select(s => s.GetString()!).ToList()
            : [];
        // 0 means it never expires
        var expires = data.TryGetProperty("expires_at", out var at) && at.TryGetInt64(out var seconds) && seconds > 0
            ? DateTimeOffset.FromUnixTimeSeconds(seconds).UtcDateTime
            : (DateTime?)null;
        return new MetaToken(valid, scopes, expires);
    }

    public async Task<MetaPage> GetPageAsync(CancellationToken cancellationToken = default)
    {
        using var json = await GetAsync(
            $"{Settings.PageId}?fields=id,name,access_token,instagram_business_account{{id,username}}&appsecret_proof={Proof()}",
            Settings.AccessToken,
            cancellationToken);
        var root = json.RootElement;
        var instagram = root.TryGetProperty("instagram_business_account", out var linked) && Text(linked, "id") is { } instagramId
            ? new MetaInstagramAccount(instagramId, Text(linked, "username"))
            : null;
        // the Page's own token is only asked for to learn that it can be had; it is never kept
        return new MetaPage(Text(root, "id") ?? Settings.PageId, Text(root, "name") ?? "Facebook Page", Text(root, "access_token") is not null, instagram);
    }

    public async Task<MetaQuota> GetInstagramQuotaAsync(string instagramAccountId, CancellationToken cancellationToken = default)
    {
        using var json = await GetAsync(
            $"{Uri.EscapeDataString(instagramAccountId)}/content_publishing_limit?fields=quota_usage,config&appsecret_proof={Proof()}",
            Settings.AccessToken,
            cancellationToken);
        var first = json.RootElement.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array && data.GetArrayLength() > 0
            ? data[0]
            : default;
        var used = first.ValueKind == JsonValueKind.Object && first.TryGetProperty("quota_usage", out var usage) && usage.TryGetInt32(out var u) ? u : 0;
        var total = first.ValueKind == JsonValueKind.Object && first.TryGetProperty("config", out var config)
            && config.TryGetProperty("quota_total", out var quota) && quota.TryGetInt32(out var t) ? t : 0;
        return new MetaQuota(used, total);
    }

    public async Task<string> GetPageTokenAsync(CancellationToken cancellationToken = default)
    {
        using var json = await GetAsync($"{Settings.PageId}?fields=access_token&appsecret_proof={Proof()}", Settings.AccessToken, cancellationToken);
        return Text(json.RootElement, "access_token")
            ?? throw new MetaRefusedException(403, null, "The Page's own access token wasn't returned: the token's user can't create content on the Page.");
    }

    public async Task<MetaPagePhoto> AddPagePhotoAsync(string pageToken, MetaPagePhotoRequest request, CancellationToken cancellationToken = default)
    {
        var form = new Dictionary<string, string?>
        {
            ["url"] = request.Url,
            ["caption"] = request.Caption,
            ["alt_text_custom"] = request.AltText,
            ["published"] = request.Published ? "true" : "false",
            // held for a day, then dropped by Meta if nothing used it
            ["temporary"] = request.Published ? null : "true",
        };
        using var json = await PostAsync($"{Settings.PageId}/photos", pageToken, form, cancellationToken);
        return new MetaPagePhoto(Required(json.RootElement, "id"), Text(json.RootElement, "post_id"));
    }

    public async Task<string> AddPagePostAsync(string pageToken, string message, IReadOnlyList<string> photoIds, CancellationToken cancellationToken = default)
    {
        var form = new Dictionary<string, string?> { ["message"] = message.Length == 0 ? null : message };
        for (var i = 0; i < photoIds.Count; i++)
        {
            form[$"attached_media[{i}]"] = JsonSerializer.Serialize(new Dictionary<string, string> { ["media_fbid"] = photoIds[i] });
        }

        using var json = await PostAsync($"{Settings.PageId}/feed", pageToken, form, cancellationToken);
        return Required(json.RootElement, "id");
    }

    public async Task<string> AddPagePhotoStoryAsync(string pageToken, string photoId, CancellationToken cancellationToken = default)
    {
        using var json = await PostAsync(
            $"{Settings.PageId}/photo_stories", pageToken, new Dictionary<string, string?> { ["photo_id"] = photoId }, cancellationToken);
        return Required(json.RootElement, "post_id");
    }

    public async Task<string?> GetPagePostLinkAsync(string pageToken, string postId, CancellationToken cancellationToken = default)
    {
        using var json = await GetAsync($"{Uri.EscapeDataString(postId)}?fields=permalink_url&appsecret_proof={Proof(pageToken)}", pageToken, cancellationToken);
        return Text(json.RootElement, "permalink_url");
    }

    public async Task<string> StartPageVideoAsync(string pageToken, bool story, CancellationToken cancellationToken = default)
    {
        using var json = await PostAsync(
            $"{Settings.PageId}/{VideoEdge(story)}", pageToken, new Dictionary<string, string?> { ["upload_phase"] = "start" }, cancellationToken);
        return Required(json.RootElement, "video_id");
    }

    public async Task UploadPageVideoAsync(string pageToken, string videoId, string fileUrl, CancellationToken cancellationToken = default)
    {
        using var json = await SendAsync(
            () =>
            {
                var request = new HttpRequestMessage(HttpMethod.Post, $"{UploadHost}/video-upload/{Settings.GraphVersion}/{Uri.EscapeDataString(videoId)}");
                request.Headers.TryAddWithoutValidation("file_url", fileUrl);
                return request;
            },
            pageToken,
            cancellationToken,
            scheme: "OAuth",
            timeout: TimeSpan.FromSeconds(Settings.UploadTimeoutSeconds));
        if (!json.RootElement.TryGetProperty("success", out var taken) || taken.ValueKind != JsonValueKind.True)
        {
            throw new MetaRefusedException(200, null, "Facebook didn't take the video's file.");
        }
    }

    public async Task<string> FinishPageVideoAsync(string pageToken, string videoId, bool story, string? description, CancellationToken cancellationToken = default)
    {
        var form = new Dictionary<string, string?>
        {
            ["upload_phase"] = "finish",
            ["video_id"] = videoId,
            ["video_state"] = story ? null : "PUBLISHED",
            ["description"] = story || string.IsNullOrEmpty(description) ? null : description,
        };
        using var json = await PostAsync($"{Settings.PageId}/{VideoEdge(story)}", pageToken, form, cancellationToken);
        return Text(json.RootElement, "post_id") ?? videoId;
    }

    public async Task<string?> GetPageVideoLinkAsync(string pageToken, string videoId, CancellationToken cancellationToken = default)
    {
        using var json = await GetAsync($"{Uri.EscapeDataString(videoId)}?fields=permalink_url&appsecret_proof={Proof(pageToken)}", pageToken, cancellationToken);
        // Facebook gives a video's address without its host
        return Text(json.RootElement, "permalink_url") is { } link ? link.StartsWith('/') ? "https://www.facebook.com" + link : link : null;
    }

    private static string VideoEdge(bool story) => story ? "video_stories" : "video_reels";

    public async Task<string> AddInstagramContainerAsync(string instagramAccountId, MetaContainerRequest request, CancellationToken cancellationToken = default)
    {
        var form = new Dictionary<string, string?>
        {
            ["image_url"] = request.ImageUrl,
            ["video_url"] = request.VideoUrl,
            ["caption"] = string.IsNullOrEmpty(request.Caption) ? null : request.Caption,
            ["alt_text"] = request.AltText,
            ["is_carousel_item"] = request.CarouselItem ? "true" : null,
            ["media_type"] = request.Reel ? "REELS" : request.Story ? "STORIES" : request.Children is null ? null : "CAROUSEL",
            ["children"] = request.Children is null ? null : string.Join(',', request.Children),
            ["thumb_offset"] = request.ThumbOffsetMs?.ToString(System.Globalization.CultureInfo.InvariantCulture),
            // a reel also shows among the account's posts, as one made in the app does
            ["share_to_feed"] = request.Reel ? "true" : null,
            // Instagram's "AI info" label; on a carousel it goes on the whole post, never on its items
            ["is_ai_generated"] = request.AiGenerated ? "true" : null,
        };
        using var json = await PostAsync($"{Uri.EscapeDataString(instagramAccountId)}/media", Settings.AccessToken, form, cancellationToken);
        return Required(json.RootElement, "id");
    }

    public async Task<string> GetInstagramContainerStatusAsync(string containerId, CancellationToken cancellationToken = default)
    {
        using var json = await GetAsync($"{Uri.EscapeDataString(containerId)}?fields=status_code&appsecret_proof={Proof()}", Settings.AccessToken, cancellationToken);
        return Text(json.RootElement, "status_code") ?? "ERROR";
    }

    public async Task<string> PublishInstagramContainerAsync(string instagramAccountId, string containerId, CancellationToken cancellationToken = default)
    {
        using var json = await PostAsync(
            $"{Uri.EscapeDataString(instagramAccountId)}/media_publish", Settings.AccessToken,
            new Dictionary<string, string?> { ["creation_id"] = containerId }, cancellationToken);
        return Required(json.RootElement, "id");
    }

    public async Task<string?> GetInstagramMediaLinkAsync(string mediaId, CancellationToken cancellationToken = default)
    {
        using var json = await GetAsync($"{Uri.EscapeDataString(mediaId)}?fields=permalink&appsecret_proof={Proof()}", Settings.AccessToken, cancellationToken);
        return Text(json.RootElement, "permalink");
    }

    public async Task<MetaPostFigures> GetPagePostFiguresAsync(string pageToken, string postId, SocialItemFormat format, CancellationToken cancellationToken = default)
    {
        var id = Uri.EscapeDataString(postId);
        using var json = await GetAsync(
            $"{id}?fields=shares,comments.summary(true).limit(0),reactions.summary(true).limit(0)&appsecret_proof={Proof(pageToken)}", pageToken, cancellationToken);
        var insights = await InsightsAsync(id, "insights", [PostViewers, PostViews, "post_clicks"], "", pageToken, cancellationToken);
        // a reel's plays and watch time are a video's figures, asked on their own edge
        var video = format == SocialItemFormat.Reel
            ? await InsightsAsync(id, "video_insights", ["fb_reels_total_plays", "post_video_avg_time_watched", "post_video_view_time"], "", pageToken, cancellationToken)
            : Nothing;
        return new MetaPostFigures(
            Of(insights, PostViewers), Of(insights, PostViews),
            Number(json.RootElement, "reactions", "summary", "total_count"), Number(json.RootElement, "comments", "summary", "total_count"),
            Number(json.RootElement, "shares", "count"), null)
        {
            Clicks = Of(insights, "post_clicks"),
            Plays = Of(video, "fb_reels_total_plays"),
            WatchMsAvg = Of(video, "post_video_avg_time_watched"),
            WatchMsTotal = Of(video, "post_video_view_time"),
        };
    }

    public async Task<MetaPostFigures> GetInstagramMediaFiguresAsync(string mediaId, SocialItemFormat format, CancellationToken cancellationToken = default)
    {
        var id = Uri.EscapeDataString(mediaId);
        using var json = await GetAsync($"{id}?fields=like_count,comments_count&appsecret_proof={Proof()}", Settings.AccessToken, cancellationToken);
        string[] metrics = format switch
        {
            SocialItemFormat.Story => ["reach", "views", "shares", "replies", "profile_visits", "follows", "link_clicks"],
            SocialItemFormat.Reel => ["reach", "views", "saved", "shares", "reposts", "ig_reels_avg_watch_time", "ig_reels_video_view_total_time", "reels_skip_rate"],
            _ => ["reach", "views", "saved", "shares", "reposts", "profile_visits", "follows"],
        };
        var insights = await InsightsAsync(id, "insights", metrics, "", Settings.AccessToken, cancellationToken);
        var moves = format == SocialItemFormat.Story
            ? (await PartsAsync(id, "navigation", "&breakdown=story_navigation_action_type", Settings.AccessToken, cancellationToken)).ToDictionary(p => p.Key, p => p.Value)
            : [];
        return new MetaPostFigures(
            Of(insights, "reach"), Of(insights, "views"), Number(json.RootElement, "like_count"), Number(json.RootElement, "comments_count"),
            Of(insights, "shares"), Of(insights, "saved"))
        {
            Reposts = Of(insights, "reposts"),
            ProfileVisits = Of(insights, "profile_visits"),
            Follows = Of(insights, "follows"),
            Replies = Of(insights, "replies"),
            LinkClicks = Of(insights, "link_clicks"),
            NavForward = Move(moves, "tap_forward"),
            NavBack = Move(moves, "tap_back"),
            NavExit = Move(moves, "tap_exit"),
            NavNext = Move(moves, "swipe_forward"),
            WatchMsAvg = Of(insights, "ig_reels_avg_watch_time"),
            WatchMsTotal = Of(insights, "ig_reels_video_view_total_time"),
            SkipRate = insights.TryGetValue("reels_skip_rate", out var skipped) ? skipped : null,
        };
    }

    public async Task<MetaAccountFigures> GetPageFiguresAsync(string pageToken, CancellationToken cancellationToken = default)
    {
        using var json = await GetAsync($"{Settings.PageId}?fields=followers_count,fan_count&appsecret_proof={Proof(pageToken)}", pageToken, cancellationToken);
        var insights = await InsightsAsync(
            Settings.PageId, "insights",
            [PageViewers, PageViews, "page_post_engagements", "page_daily_follows_unique", "page_daily_unfollows_unique", "page_views_total", "page_video_views"],
            "&period=day", pageToken, cancellationToken);
        var week = await InsightsAsync(Settings.PageId, "insights", [PageViewers], "&period=week", pageToken, cancellationToken);
        var month = await InsightsAsync(Settings.PageId, "insights", [PageViewers], "&period=days_28", pageToken, cancellationToken);
        return new MetaAccountFigures(
            Number(json.RootElement, "followers_count") ?? Number(json.RootElement, "fan_count"), Of(insights, PageViewers), Of(insights, PageViews))
        {
            Reach7d = Of(week, PageViewers),
            Reach28d = Of(month, PageViewers),
            Interactions = Of(insights, "page_post_engagements"),
            FollowsGained = Of(insights, "page_daily_follows_unique"),
            Unfollows = Of(insights, "page_daily_unfollows_unique"),
            PageViews = Of(insights, "page_views_total"),
            VideoViews = Of(insights, "page_video_views"),
        };
    }

    public async Task<MetaAccountFigures> GetInstagramAccountFiguresAsync(string instagramAccountId, CancellationToken cancellationToken = default)
    {
        var id = Uri.EscapeDataString(instagramAccountId);
        using var json = await GetAsync($"{id}?fields=followers_count&appsecret_proof={Proof()}", Settings.AccessToken, cancellationToken);
        var insights = await InsightsAsync(
            id, "insights", ["reach", "views", "accounts_engaged", "total_interactions", "profile_links_taps"], InstagramDay, Settings.AccessToken, cancellationToken);
        var follows = (await PartsAsync(id, "follows_and_unfollows", $"{InstagramDay}&breakdown=follow_type", Settings.AccessToken, cancellationToken))
            .ToDictionary(p => p.Key, p => p.Value, StringComparer.OrdinalIgnoreCase);
        return new MetaAccountFigures(Number(json.RootElement, "followers_count"), Of(insights, "reach"), Of(insights, "views"))
        {
            Interactions = Of(insights, "total_interactions"),
            AccountsEngaged = Of(insights, "accounts_engaged"),
            ProfileLinkTaps = Of(insights, "profile_links_taps"),
            // Instagram's own words: who became a follower that day, and who stopped being one
            FollowsGained = Move(follows, "FOLLOWER"),
            Unfollows = Move(follows, "NON_FOLLOWER"),
        };
    }

    public Task<IReadOnlyList<MetaPart>> GetInstagramPartsAsync(
        string instagramAccountId, string metric, string breakdown, string query, CancellationToken cancellationToken = default)
        => PartsAsync(Uri.EscapeDataString(instagramAccountId), metric, $"&{query}&breakdown={breakdown}", Settings.AccessToken, cancellationToken);

    public async Task<IReadOnlyList<MetaPart>> GetPagePartsAsync(string pageToken, string metric, CancellationToken cancellationToken = default)
    {
        try
        {
            using var json = await GetAsync($"{Settings.PageId}/insights?metric={metric}&period=day&appsecret_proof={Proof(pageToken)}", pageToken, cancellationToken);
            // the latest day's value is an object: one count for each country or city
            if (!json.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array || data.GetArrayLength() == 0
                || !data[0].TryGetProperty("values", out var values) || values.ValueKind != JsonValueKind.Array || values.GetArrayLength() == 0
                || !values[values.GetArrayLength() - 1].TryGetProperty("value", out var latest) || latest.ValueKind != JsonValueKind.Object)
            {
                return [];
            }

            return latest.EnumerateObject()
                .Where(p => p.Value.ValueKind == JsonValueKind.Number && p.Value.TryGetInt64(out _))
                .Select(p => new MetaPart(p.Name, p.Value.GetInt64()))
                .ToList();
        }
        catch (MetaRefusedException refused)
        {
            logger.LogInformation("Meta gave no {Metric} ({Status}, code {Code}).", metric, refused.Status, refused.Code);
            return [];
        }
    }

    public async Task<SocialMetricAnswer> AskMetricAsync(string objectId, SocialMetricProbe probe, string? pageToken = null, CancellationToken cancellationToken = default)
    {
        var bearer = pageToken ?? Settings.AccessToken;
        var query = probe.Query.Length == 0 ? "" : $"&{probe.Query}";
        try
        {
            using var json = await GetAsync(
                $"{Uri.EscapeDataString(objectId)}/{probe.Edge}?metric={probe.Metric}{query}&appsecret_proof={Proof(bearer)}", bearer, cancellationToken);
            var answered = json.RootElement.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array && data.GetArrayLength() > 0;
            return new SocialMetricAnswer(answered ? SocialMetricStatus.Answers : SocialMetricStatus.Empty);
        }
        catch (MetaRefusedException refused)
        {
            return new SocialMetricAnswer(SocialMetricStatus.Refused, SocialMetricCatalog.Note(refused.Code is { } code ? $"{refused.Message} (Meta's code {code})" : refused.Message));
        }
    }

    /// <summary>
    /// An object's figures by metric: each metric's total, or its latest value. Meta renames and retires metrics between
    /// versions, so a refusal here means "no such figure", not a failure: what else was read still counts. When Meta
    /// refuses several asked together because it doesn't know one of them, each is asked alone, so one retired name
    /// never costs the others.
    /// </summary>
    private async Task<IReadOnlyDictionary<string, decimal>> InsightsAsync(
        string objectId, string edge, IReadOnlyList<string> metrics, string query, string bearer, CancellationToken cancellationToken)
    {
        var figures = new Dictionary<string, decimal>(StringComparer.Ordinal);
        try
        {
            await ReadInsightsAsync(objectId, edge, metrics, query, bearer, figures, cancellationToken);
        }
        catch (MetaRefusedException refused) when (refused.Code == UnknownMetricCode && metrics.Count > 1)
        {
            foreach (var metric in metrics)
            {
                try
                {
                    await ReadInsightsAsync(objectId, edge, [metric], query, bearer, figures, cancellationToken);
                }
                catch (MetaRefusedException alone)
                {
                    logger.LogInformation("Meta gave no {Metric} ({Status}, code {Code}).", metric, alone.Status, alone.Code);
                }
            }
        }
        catch (MetaRefusedException refused)
        {
            logger.LogInformation("Meta gave no insights ({Status}, code {Code}).", refused.Status, refused.Code);
        }

        return figures;
    }

    private async Task ReadInsightsAsync(
        string objectId, string edge, IReadOnlyList<string> metrics, string query, string bearer, Dictionary<string, decimal> figures,
        CancellationToken cancellationToken)
    {
        using var json = await GetAsync($"{objectId}/{edge}?metric={string.Join(',', metrics)}{query}&appsecret_proof={Proof(bearer)}", bearer, cancellationToken);
        if (!json.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        foreach (var metric in data.EnumerateArray())
        {
            var value = Amount(metric, "total_value", "value")
                ?? (metric.TryGetProperty("values", out var values) && values.ValueKind == JsonValueKind.Array && values.GetArrayLength() > 0
                    ? Amount(values[values.GetArrayLength() - 1], "value")
                    : null);
            if (Text(metric, "name") is { } name && value is { } known)
            {
                figures[name] = known;
            }
        }
    }

    /// <summary>
    /// One figure split one way: each part under the platform's own key (two keys joined by a dot when it is split two
    /// ways at once). A refusal means the figure isn't given: no parts, not a failure.
    /// </summary>
    private async Task<IReadOnlyList<MetaPart>> PartsAsync(string objectId, string metric, string query, string bearer, CancellationToken cancellationToken)
    {
        try
        {
            using var json = await GetAsync($"{objectId}/insights?metric={metric}{query}&appsecret_proof={Proof(bearer)}", bearer, cancellationToken);
            if (!json.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array || data.GetArrayLength() == 0
                || !data[0].TryGetProperty("total_value", out var total) || total.ValueKind != JsonValueKind.Object
                || !total.TryGetProperty("breakdowns", out var breakdowns) || breakdowns.ValueKind != JsonValueKind.Array || breakdowns.GetArrayLength() == 0
                || !breakdowns[0].TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array)
            {
                return [];
            }

            var parts = new List<MetaPart>();
            foreach (var result in results.EnumerateArray())
            {
                if (Number(result, "value") is { } value
                    && result.TryGetProperty("dimension_values", out var keys) && keys.ValueKind == JsonValueKind.Array && keys.GetArrayLength() > 0)
                {
                    parts.Add(new MetaPart(string.Join('.', keys.EnumerateArray().Select(k => k.GetString())), value));
                }
            }

            return parts;
        }
        catch (MetaRefusedException refused)
        {
            logger.LogInformation("Meta gave no {Metric} ({Status}, code {Code}).", metric, refused.Status, refused.Code);
            return [];
        }
    }

    private static readonly IReadOnlyDictionary<string, decimal> Nothing = new Dictionary<string, decimal>();

    private static long? Of(IReadOnlyDictionary<string, decimal> figures, string metric)
        => figures.TryGetValue(metric, out var value) ? (long)Math.Round(value) : null;

    private static long? Move(IReadOnlyDictionary<string, long> parts, string key) => parts.TryGetValue(key, out var value) ? value : null;

    /// <summary>A number at the end of a path of properties, whole or not; null when any step is missing or it isn't one.</summary>
    private static decimal? Amount(JsonElement element, params string[] path)
    {
        foreach (var name in path)
        {
            if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out element))
            {
                return null;
            }
        }

        return element.ValueKind == JsonValueKind.Number && element.TryGetDecimal(out var number) ? number : null;
    }


    /// <summary>A whole number at the end of a path of properties; null when any step is missing or it isn't one.</summary>
    private static long? Number(JsonElement element, params string[] path)
    {
        foreach (var name in path)
        {
            if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out element))
            {
                return null;
            }
        }

        return element.ValueKind == JsonValueKind.Number && element.TryGetInt64(out var number) ? number : null;
    }

    /// <summary>HMAC-SHA256 of an access token under the app secret, as Meta's "app secret proof" asks: the configured token's unless another is given.</summary>
    private string Proof(string? token = null)
        => Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(Settings.AppSecret), Encoding.UTF8.GetBytes(token ?? Settings.AccessToken)));

    private static string Required(JsonElement answer, string name)
        => Text(answer, name) ?? throw new MetaRefusedException(200, null, $"Meta's answer had no {name}.");

    private Task<JsonDocument> GetAsync(string pathAndQuery, string bearer, CancellationToken cancellationToken)
        => SendAsync(() => new HttpRequestMessage(HttpMethod.Get, $"{Host}/{Settings.GraphVersion}/{pathAndQuery}"), bearer, cancellationToken);

    /// <summary>A form post made with <paramref name="token"/>; fields left null aren't sent.</summary>
    private Task<JsonDocument> PostAsync(string path, string token, IReadOnlyDictionary<string, string?> form, CancellationToken cancellationToken)
        => SendAsync(
            () => new HttpRequestMessage(HttpMethod.Post, $"{Host}/{Settings.GraphVersion}/{path}")
            {
                Content = new FormUrlEncodedContent(form
                    .Where(field => field.Value is not null)
                    .Select(field => new KeyValuePair<string, string>(field.Key, field.Value!))
                    .Append(new("appsecret_proof", Proof(token)))),
            },
            token,
            cancellationToken);

    /// <summary>
    /// One call, held to <paramref name="timeout"/> (the usual limit unless one is given: handing over a video takes longer).
    /// One that changes something and gets no clear answer may still have changed it, and its error says so inside
    /// (<see cref="OutcomeUnknownException"/>). It is never sent again here.
    /// </summary>
    private async Task<JsonDocument> SendAsync(
        Func<HttpRequestMessage> build, string bearer, CancellationToken cancellationToken, string scheme = "Bearer", TimeSpan? timeout = null)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(timeout ?? TimeSpan.FromSeconds(Settings.TimeoutSeconds));
        var changes = false;
        try
        {
            using var request = build();
            changes = request.Method != HttpMethod.Get;
            request.Headers.Authorization = new AuthenticationHeaderValue(scheme, bearer);
            using var response = await http.SendAsync(request, limit.Token);
            var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(limit.Token), cancellationToken: limit.Token);
            if (response.IsSuccessStatusCode)
            {
                return json;
            }

            using (json)
            {
                throw Refused((int)response.StatusCode, json.RootElement, changes);
            }
        }
        catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException or JsonException && !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("Meta couldn't be reached or gave an answer that isn't JSON: {Reason}.", exception.GetType().Name);
            throw new ServiceUnavailableException(ErrorCodes.SocialUnavailable, SocialRules.UnavailableMessage, changes ? Unanswered(exception) : exception);
        }
    }

    private static OutcomeUnknownException Unanswered(Exception? exception = null)
        => new("Meta was asked to change something and gave no clear answer.", exception);

    /// <summary>A failing or limiting Meta is "unavailable"; anything else is a refusal for the caller to explain.</summary>
    /// <param name="changes">The call was to change something: one Meta failed half way (a 5xx) may have done it.</param>
    private Exception Refused(int status, JsonElement body, bool changes)
    {
        var error = body.ValueKind == JsonValueKind.Object && body.TryGetProperty("error", out var found) ? found : default;
        var code = error.ValueKind == JsonValueKind.Object && error.TryGetProperty("code", out var number) && number.TryGetInt32(out var value) ? value : (int?)null;
        var message = Text(error, "message") ?? "No message.";
        logger.LogWarning(
            "Meta answered {Status} (code {Code}, type {Type}, trace {Trace}): {Message}",
            status, code, Text(error, "type"), Text(error, "fbtrace_id"), message);
        return status >= 500 || status == 429 || (code is { } known && LimitCodes.Contains(known))
            ? new ServiceUnavailableException(ErrorCodes.SocialUnavailable, SocialRules.UnavailableMessage, changes && status >= 500 ? Unanswered() : null)
            : new MetaRefusedException(status, code, message, Text(error, "error_user_msg"));
    }

    private static string? Text(JsonElement element, string name)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
}
