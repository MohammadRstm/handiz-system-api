using System.Text.RegularExpressions;
using ID_Indetails.api.Enums;

namespace ID_Indetails.api.Business.Social;

/// <summary>The part of a picture a shape keeps, and the size it is made ready at.</summary>
public sealed record PictureFit(int X, int Y, int CropWidth, int CropHeight, int Width, int Height);

/// <summary>What the checks need to know of one place a post goes.</summary>
public sealed record PostTargetFacts(SocialPlatform Platform, SocialPlacement Placement, string AccountName, SocialAccountStatus AccountStatus, string Caption);

/// <summary>What the checks need to know of one picture or video in a post.</summary>
/// <param name="Seconds">A video's length as it goes out (its cut's); null for a picture.</param>
/// <param name="VideoFailed">Whether the video's file for a reel or a story couldn't be made.</param>
/// <param name="Generated">Whether Higgsfield made it.</param>
public sealed record PostMediaFacts(
    string Name, SocialAssetStatus Status, bool HasFile, int? Width, int? Height, bool HasAltText,
    SocialAssetKind Kind = SocialAssetKind.Photo, double? Seconds = null, bool VideoFailed = false, bool Generated = false);

/// <summary>What stands in the way of a post going out, and what is only worth a look.</summary>
public sealed record PostChecks(IReadOnlyList<string> Problems, IReadOnlyList<string> Warnings);

/// <summary>
/// The rules of a social media post (docs/social-media.md, "Posts"): the shape each picture is made ready in, what
/// each platform takes, and the checks a post must pass before it can go out. Pure. The limits are Meta's, read from
/// its documentation; the ones its own pages disagree on (pictures in an Instagram post, a Facebook reel's length) are
/// passed in from the settings.
/// </summary>
public static partial class SocialPostRules
{
    public const int InstagramCaptionLength = 2200;
    public const int FacebookCaptionLength = 63_206;
    public const int InstagramHashtags = 30;
    public const int InstagramMentions = 20;
    public const int AltTextLength = 1000;
    public const int PillarLength = 40;

    /// <summary>The most pictures a post can hold, whatever the platform.</summary>
    public const int MaxMedia = 20;

    /// <summary>How a problem of a picture the library is still preparing ends.</summary>
    public const string StillPreparing = " is still being prepared.";

    /// <summary>
    /// The problems but those of pictures still being prepared. Scheduling through Proton (S11) lets those pass: such
    /// a post goes out only once someone who publishes approves it, and approving checks it in full.
    /// </summary>
    public static IReadOnlyList<string> BesidesPreparing(IReadOnlyList<string> problems)
        => problems.Where(p => !p.EndsWith(StillPreparing, StringComparison.Ordinal)).ToList();

    /// <summary>Instagram's feed takes shapes from 4:5 (tall) to 1.91:1 (wide).</summary>
    public const double TallestFeed = 4d / 5;
    public const double WidestFeed = 1.91;

    /// <summary>Instagram shows nothing wider than this, and takes nothing narrower than <see cref="MinWidth"/>.</summary>
    public const int FeedWidth = 1440;
    public const int MinWidth = 320;

    public const int VerticalWidth = 1080;
    public const double Vertical = 9d / 16;

    /// <summary>The largest picture Instagram downloads.</summary>
    public const long MaxPictureBytes = 8L * 1024 * 1024;

    /// <summary>The largest picture the editor may send back: more than a 4096 px working copy ever weighs.</summary>
    public const long MaxEditedBytes = 20L * 1024 * 1024;

    /// <summary>The longest saved state of the editor (its crop, adjustments, text and logo), in characters.</summary>
    public const int MaxDesignStateLength = 512_000;

    /// <summary>How far an edited picture's shape may be from its placement's, for the rounding of a crop to whole pixels.</summary>
    public const double ShapeTolerance = 0.01;

    [GeneratedRegex(@"(?<![\w&])#[\p{L}\p{N}_]+")]
    private static partial Regex Hashtag();

    [GeneratedRegex(@"(?<![\w.])@[A-Za-z0-9_.]+")]
    private static partial Regex Mention();

    public static int Hashtags(string text) => Hashtag().Count(text);

    public static int Mentions(string text) => Mention().Count(text);

    /// <summary>The shape a placement's pictures are made ready in.</summary>
    public static SocialShape ShapeOf(SocialPlacement placement) => placement == SocialPlacement.Feed ? SocialShape.Feed : SocialShape.Vertical;

    /// <summary>Where a platform can be posted to.</summary>
    public static IReadOnlyList<SocialPlacement> PlacementsOf(SocialPlatform platform) => [SocialPlacement.Feed, SocialPlacement.Story, SocialPlacement.Reel];

    /// <summary>The text a target carries: its own, or the post's.</summary>
    public static string CaptionOf(string postCaption, string? targetCaption)
        => string.IsNullOrWhiteSpace(targetCaption) ? postCaption.Trim() : targetCaption.Trim();

    /// <summary>
    /// How a picture is fitted to a shape when nobody edited it: kept whole when it already fits, otherwise cropped
    /// evenly from both sides (or top and bottom) to the nearest shape allowed, then made no wider than the platform shows.
    /// </summary>
    public static PictureFit Fit(int width, int height, SocialShape shape)
    {
        var (cropWidth, cropHeight) = (width, height);
        var aspect = (double)width / height;
        var (tallest, widest) = shape == SocialShape.Feed ? (TallestFeed, WidestFeed) : (Vertical, Vertical);
        if (aspect < tallest)
        {
            cropHeight = Math.Min(height, (int)Math.Round(width / tallest));
        }
        else if (aspect > widest)
        {
            cropWidth = Math.Min(width, (int)Math.Round(height * widest));
        }

        var most = shape == SocialShape.Feed ? FeedWidth : VerticalWidth;
        var scale = cropWidth > most ? (double)most / cropWidth : 1;
        return new PictureFit(
            (width - cropWidth) / 2,
            (height - cropHeight) / 2,
            cropWidth,
            cropHeight,
            Math.Max(1, (int)Math.Round(cropWidth * scale)),
            Math.Max(1, (int)Math.Round(cropHeight * scale)));
    }

    /// <summary>
    /// Why a picture edited by hand can't be used for a shape; null when it can. An edit decides the crop, so a picture
    /// of another shape is refused rather than cropped again behind the editor's back.
    /// </summary>
    public static string? CheckEdited(int width, int height, SocialShape shape)
    {
        if (width < MinWidth)
        {
            return $"The picture is too small: it has to be at least {MinWidth} pixels wide.";
        }

        var aspect = (double)width / height;
        return shape == SocialShape.Feed
            ? aspect < TallestFeed - ShapeTolerance || aspect > WidestFeed + ShapeTolerance
                ? "A feed picture's shape has to be between 4:5 (tall) and 1.91:1 (wide)."
                : null
            : Math.Abs(aspect - Vertical) > ShapeTolerance
                ? "A story's picture has to be 9:16."
                : null;
    }

    /// <summary>A post's status once its targets have started going out.</summary>
    public static SocialPostStatus StatusOf(IReadOnlyCollection<SocialTargetStatus> targets)
        => targets.Any(t => t is SocialTargetStatus.Pending or SocialTargetStatus.Publishing) ? SocialPostStatus.Publishing
            : targets.All(t => t == SocialTargetStatus.Published) ? SocialPostStatus.Published
            : targets.Any(t => t is SocialTargetStatus.Published or SocialTargetStatus.Unknown) ? SocialPostStatus.PartlyPublished
            : SocialPostStatus.Failed;

    /// <summary>Said while a post made with AI goes to Instagram without its label.</summary>
    public const string AiLabelOffWarning =
        "The AI label is off, though a picture was made with AI. Instagram may stop recommending this post, and the whole profile if it happens often.";

    /// <summary>
    /// Whether Instagram is told a post was made with AI: a person's choice when there is one, otherwise whenever any of
    /// its media was made with Higgsfield (decided 15 December 2026, business-rules-review S20).
    /// </summary>
    public static bool AiLabelOn(bool? choice, bool anyGenerated) => choice ?? anyGenerated;

    /// <param name="aiLabel">The post's AI label as a person set it; null leaves it to <see cref="AiLabelOn"/>.</param>
    public static PostChecks Check(
        IReadOnlyList<PostTargetFacts> targets, IReadOnlyList<PostMediaFacts> media, int instagramPictures, int facebookReelSeconds = 90,
        bool? aiLabel = null)
    {
        var problems = new List<string>();
        var warnings = new List<string>();
        if (targets.Count == 0)
        {
            problems.Add("Choose at least one place to post to.");
        }

        if (media.Count > MaxMedia)
        {
            problems.Add($"A post holds at most {MaxMedia} pictures.");
        }

        foreach (var item in media)
        {
            if (item.Status == SocialAssetStatus.Processing)
            {
                problems.Add($"{item.Name}{StillPreparing}");
            }
            else if (item.Status == SocialAssetStatus.Failed || !item.HasFile)
            {
                problems.Add($"{item.Name} is no longer in storage. Take it out of the post, or add it to the library again.");
            }
            else if (item.VideoFailed)
            {
                problems.Add($"{item.Name} couldn't be made ready for a reel or a story. Open its cut and save it again, or take the video out of the post.");
            }
        }

        var video = media.FirstOrDefault(m => m.Kind == SocialAssetKind.Video);
        if (video is not null && media.Count > 1)
        {
            problems.Add("A video goes out on its own: take the pictures out of the post, or the video.");
        }

        foreach (var target in targets)
        {
            var where = Where(target);
            if (target.AccountStatus != SocialAccountStatus.Ok)
            {
                problems.Add(target.AccountStatus == SocialAccountStatus.Disconnected
                    ? $"{target.AccountName} is no longer connected."
                    : $"{target.AccountName} needs attention before anything can be published to it (Accounts says what).");
            }

            if (target.Placement == SocialPlacement.Reel)
            {
                CheckReel(target, where, media, video, facebookReelSeconds, problems);
                continue;
            }

            if (video is not null && target.Placement == SocialPlacement.Feed)
            {
                problems.Add($"{where}: a video goes out as a reel or a story.");
                continue;
            }

            if (target.Placement == SocialPlacement.Story)
            {
                if (media.Count != 1)
                {
                    problems.Add($"{where} takes exactly one picture or video.");
                }
                else if (video?.Seconds is { } seconds)
                {
                    CheckLength(where, seconds, SocialVideoRules.StorySeconds, problems);
                }
            }

            if (target.Platform == SocialPlatform.Instagram)
            {
                CheckInstagram(target, where, media, instagramPictures, problems);
            }
            else if (target.Placement == SocialPlacement.Feed)
            {
                if (media.Count == 0 && target.Caption.Length == 0)
                {
                    problems.Add($"{where} needs a picture or some text.");
                }

                CheckFacebookCaption(target, where, problems);
            }
        }

        var undescribed = media.Count(m => m.Kind == SocialAssetKind.Photo && !m.HasAltText);
        if (undescribed > 0)
        {
            warnings.Add(undescribed == 1
                ? "One picture has no description for people who can't see it."
                : $"{undescribed} pictures have no description for people who can't see them.");
        }

        // a person took the label off a post with media Higgsfield made: allowed, with a warning while it goes to Instagram
        if (aiLabel == false && media.Any(m => m.Generated) && targets.Any(t => t.Platform == SocialPlatform.Instagram))
        {
            warnings.Add(AiLabelOffWarning);
        }

        return new PostChecks(problems.Distinct().ToList(), warnings);
    }

    private static void CheckReel(
        PostTargetFacts target, string where, IReadOnlyList<PostMediaFacts> media, PostMediaFacts? video, int facebookReelSeconds, List<string> problems)
    {
        if (video is null || media.Count != 1)
        {
            problems.Add($"{where} takes exactly one video.");
            return;
        }

        if (video.Seconds is { } seconds)
        {
            CheckLength(where, seconds, SocialVideoRules.ReelSeconds(target.Platform, facebookReelSeconds), problems);
        }

        if (target.Platform == SocialPlatform.Instagram)
        {
            CheckInstagramCaption(target, where, problems);
        }
        else
        {
            CheckFacebookCaption(target, where, problems);
        }
    }

    private static void CheckLength(string where, double seconds, int longest, List<string> problems)
    {
        if (seconds < SocialVideoRules.MinSeconds - 0.05)
        {
            problems.Add($"{where}: the video is shorter than 3 seconds.");
        }
        else if (seconds > longest + 0.5)
        {
            problems.Add($"{where}: the video is {SocialVideoRules.Clock(seconds)} long, and at most {SocialVideoRules.Clock(longest)} is taken. Cut it shorter.");
        }
    }

    private static void CheckInstagram(
        PostTargetFacts target, string where, IReadOnlyList<PostMediaFacts> media, int instagramPictures, List<string> problems)
    {
        if (media.Count == 0)
        {
            problems.Add($"{where} needs at least one picture.");
        }

        if (target.Placement == SocialPlacement.Feed && media.Count > instagramPictures)
        {
            problems.Add($"{where} takes at most {instagramPictures} pictures in one post.");
        }

        var shape = ShapeOf(target.Placement);
        foreach (var picture in media.Where(m => m is { Kind: SocialAssetKind.Photo, Width: not null, Height: not null }))
        {
            if (Fit(picture.Width!.Value, picture.Height!.Value, shape).Width < MinWidth)
            {
                problems.Add($"{picture.Name} is too small for Instagram, which takes pictures at least {MinWidth} pixels wide.");
            }
        }

        if (target.Placement == SocialPlacement.Feed)
        {
            CheckInstagramCaption(target, where, problems);
        }
    }

    private static void CheckInstagramCaption(PostTargetFacts target, string where, List<string> problems)
    {
        if (target.Caption.Length > InstagramCaptionLength)
        {
            problems.Add($"{where}: the caption is {target.Caption.Length:N0} characters; Instagram takes {InstagramCaptionLength:N0}.");
        }

        if (Hashtags(target.Caption) is var hashtags && hashtags > InstagramHashtags)
        {
            problems.Add($"{where}: the caption has {hashtags} hashtags; Instagram takes {InstagramHashtags}.");
        }

        if (Mentions(target.Caption) is var mentions && mentions > InstagramMentions)
        {
            problems.Add($"{where}: the caption mentions {mentions} accounts; Instagram takes {InstagramMentions}.");
        }
    }

    private static void CheckFacebookCaption(PostTargetFacts target, string where, List<string> problems)
    {
        if (target.Caption.Length > FacebookCaptionLength)
        {
            problems.Add($"{where}: the text is {target.Caption.Length:N0} characters; Facebook takes {FacebookCaptionLength:N0}.");
        }
    }

    /// <summary>"Instagram story", "Facebook post": how a target is named in a message.</summary>
    public static string Where(PostTargetFacts target) => Where(target.Platform, target.Placement);

    public static string Where(SocialPlatform platform, SocialPlacement placement)
        => $"{(platform == SocialPlatform.Facebook ? "Facebook" : "Instagram")} {placement switch
        {
            SocialPlacement.Story => "story",
            SocialPlacement.Reel => "reel",
            _ => "post",
        }}";
}
