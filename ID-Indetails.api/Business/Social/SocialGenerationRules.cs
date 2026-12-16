using System.Globalization;
using System.Text.Json.Nodes;
using ID_Indetails.api.Business.Common;
using ID_Indetails.api.Business.Portal;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Enums;

namespace ID_Indetails.api.Business.Social;

/// <summary>What Higgsfield is asked, built from what the person picked, and the line every prompt carries.</summary>
public sealed record HiggsfieldRequest(string EndpointId, JsonObject Body);

/// <summary>
/// What can be made from library pictures with Higgsfield, the prompts it is sent, and the month's cap (docs/social-media.md,
/// "Made with Higgsfield"). Every prompt keeps the building as it is: only the camera, the light or the furniture change.
/// </summary>
public static class SocialGenerationRules
{
    public const int MaxNoteLength = 300;
    public const int MaxErrorLength = 300;

    /// <summary>The preset of a job made from the person's own prompt, in place of one of the kind's presets.</summary>
    public const string OwnPrompt = "own";

    /// <summary>A person's own prompt, and a saved one, at most this long.</summary>
    public const int MaxPromptLength = 1000;

    public const int MaxPromptNameLength = 80;

    /// <summary>A video's lengths, in seconds.</summary>
    public static readonly IReadOnlyList<int> Durations = [5, 10];

    /// <summary>
    /// Said in every edit of a building's picture. The edit model follows "keep" and "do not" lists well, so the picture's
    /// framing and every part not asked to change are named too.
    /// </summary>
    public const string KeepTheBuilding =
        "Keep the architecture exactly as it is in the picture: its proportions, openings, materials, colours and every line, " +
        "with every window in its place. Do not add, remove or reshape any part of the building. Keep the camera angle, " +
        "framing, crop and landscaping, and preserve every part of the picture not asked to change.";

    /// <summary>Said instead when a room is furnished: the picture is the source of truth, only what is put in it is new.</summary>
    public const string KeepTheRoom =
        "Treat the picture as the source of truth: keep the room's architecture exactly as it is, its walls, windows, doors, " +
        "ceiling, floor and built-in joinery, and the camera angle and framing. Do not repaint, change the flooring, alter " +
        "fixtures or move windows or doors.";

    /// <summary>
    /// Said in every video. Kling follows short prompts that say what is wanted, and its guide warns that "do not"
    /// sentences raise errors, so a video's keep line is short and positive.
    /// </summary>
    public const string KeepInMotion =
        "Match the architecture in the reference picture exactly: its proportions, openings, materials and colours stay rigid and unchanged.";

    /// <summary>How every video ends: the camera held steady and the lines kept straight, with nothing added.</summary>
    private const string SteadyAndClear = "Steady camera, level horizon, straight vertical lines. No people, no text, no logos.";

    private const string NoPeopleOrText = "No people, no text, no logos.";

    /// <summary>What a preset asks, and what alone may change when it isn't the recipe's usual.</summary>
    private sealed record Preset(string Ask, string? Only = null);

    /// <summary>
    /// The presets, worded from the prompts architecture and real-estate guides publish for these models (Higgsfield,
    /// Kling, Qwen and Nano Banana edits): one slow move or one change, kept close to the picture's own viewpoint.
    /// </summary>
    private static readonly IReadOnlyDictionary<SocialGenerationKind, IReadOnlyDictionary<string, Preset>> Presets =
        new Dictionary<SocialGenerationKind, IReadOnlyDictionary<string, Preset>>
        {
            [SocialGenerationKind.Animate] = new Dictionary<string, Preset>
            {
                ["push_in"] = new("A slow, steady push-in towards the centre of the picture, sharp focus."),
                // a full orbit or a tall rise shows space the picture never had, where buildings warp most
                ["orbit"] = new("A slow, steady arc around the building, a quarter turn at most, at a constant distance, the building staying centred."),
                ["pan"] = new("A slow, steady pan from left to right, the tripod fixed."),
                ["rise"] = new("A gentle, short crane up that keeps the whole building in frame and ends on the roofline against the sky."),
                ["gentle_life"] = new(
                    "A locked, static camera on a tripod. Only natural things move gently: leaves in a soft breeze, water rippling, clouds drifting, the light shifting.",
                    "The architecture does not move."),
            },
            [SocialGenerationKind.Transition] = new Dictionary<string, Preset>
            {
                ["smooth"] = new("Continue seamlessly from the first picture to the last, as one continuous shot, with one slow camera move."),
                ["day_to_night"] = new(
                    "A locked camera at the same viewpoint. A time-lapse from day to blue hour and night: the sky darkens, the building's lights turn on warm one by one, shadows deepen.",
                    "Only the light changes."),
                ["empty_to_furnished"] = new(
                    "A locked camera at the same viewpoint throughout. The empty room gradually becomes furnished: furniture, rugs and lamps appear piece by piece and settle into place.",
                    "Only the furnishing changes."),
            },
            [SocialGenerationKind.Relight] = new Dictionary<string, Preset>
            {
                ["golden_hour"] = new("The same picture at golden hour: low, warm sunlight raking across the facade from the side, long soft shadows."),
                ["dusk"] = new("The same picture at blue hour: a deep blue sky, every window glowing warm from inside, exterior lighting grazing the walls."),
                ["night"] = new("The same picture at night: a dark sky, lit only by the building's own lights, windows glowing warm, soft pools of light on the ground."),
                ["overcast"] = new("The same picture on a soft overcast day: continuous pale grey cloud cover and even, shadowless light."),
                ["rain"] = new("The same picture in light rain: wet paving and surfaces reflecting the building and the sky."),
            },
            [SocialGenerationKind.Stage] = new Dictionary<string, Preset>
            {
                ["contemporary"] = new("Stage this room, lightly furnished in a contemporary style: low-profile pieces in light grey, glass and black metal, with one large abstract artwork."),
                ["warm_minimal"] = new("Stage this room, lightly furnished in a warm, minimal style: oak furniture, linen in cream, a wool rug and one ceramic vase."),
                ["classic"] = new("Stage this room, lightly furnished in a classic style: tufted upholstery, dark wood, a patterned rug and brass lamps."),
                ["mediterranean"] = new("Stage this room, lightly furnished in a Mediterranean style: linen and rattan, terracotta pots, an olive tree and a woven rug."),
            },
        };

    /// <summary>The picks of one kind, in the order they are offered.</summary>
    public static IReadOnlyList<string> PresetsOf(SocialGenerationKind kind) => [.. Presets[kind].Keys];

    public static bool IsVideo(SocialGenerationKind kind) => kind is SocialGenerationKind.Animate or SocialGenerationKind.Transition;

    /// <summary>Whether the kind takes a second picture: a transition ends on one.</summary>
    public static bool TakesTwoPictures(SocialGenerationKind kind) => kind == SocialGenerationKind.Transition;

    public static bool IsPreset(SocialGenerationKind kind, string preset) => Presets[kind].ContainsKey(preset);

    /// <summary>
    /// What a request may ask for, before any picture is looked at; null when it is fine. The person's own prompt
    /// (<see cref="OwnPrompt"/>) takes the place of a preset and of the note, so it comes with neither.
    /// </summary>
    public static RuleDenial? CheckChoice(
        SocialGenerationKind kind, string preset, int? durationSeconds, bool hasSecondPicture, string? prompt = null, string? note = null)
    {
        var own = preset == OwnPrompt;
        if (!own && !IsPreset(kind, preset))
        {
            return RuleDenial.Invalid(
                ErrorCodes.ValidationFailed, "preset", $"Pick one of: {string.Join(", ", PresetsOf(kind))}, or {OwnPrompt} with your own prompt.");
        }

        if (own == string.IsNullOrWhiteSpace(prompt))
        {
            return RuleDenial.Invalid(
                ErrorCodes.ValidationFailed, "prompt", own ? "Write your prompt." : "A prompt of your own goes with the preset own.");
        }

        if (own && !string.IsNullOrWhiteSpace(note))
        {
            return RuleDenial.Invalid(ErrorCodes.ValidationFailed, "note", "Write it all in your prompt.");
        }

        if (IsVideo(kind) != durationSeconds.HasValue || (durationSeconds is { } seconds && !Durations.Contains(seconds)))
        {
            return RuleDenial.Invalid(
                ErrorCodes.ValidationFailed, "durationSeconds",
                IsVideo(kind) ? "A video is 5 or 10 seconds long." : "Only a video has a length.");
        }

        return TakesTwoPictures(kind) != hasSecondPicture
            ? RuleDenial.Invalid(
                ErrorCodes.ValidationFailed, "secondAssetId",
                hasSecondPicture ? "Only a transition takes a second picture." : "A transition needs the picture it ends on.")
            : null;
    }

    /// <summary>
    /// The prompt Higgsfield is sent: what the preset asks, the line that keeps the building, what alone may change, then
    /// the person's own words. A video ends on a steady camera and straight lines; an edit on no people or text.
    /// A person's own prompt takes the preset's place and says itself what changes, but the line that keeps the
    /// building and the closing line are always added (decided 15 December 2026).
    /// </summary>
    public static string Prompt(SocialGenerationKind kind, string preset, string? note, string? ownPrompt = null)
    {
        if (preset == OwnPrompt)
        {
            var own = ownPrompt?.Trim() ?? string.Empty;
            return IsVideo(kind)
                ? $"{own} {KeepInMotion} {SteadyAndClear}"
                : $"{own} {(kind == SocialGenerationKind.Stage ? KeepTheRoom : KeepTheBuilding)} {NoPeopleOrText}";
        }

        var asked = Presets[kind][preset];
        var only = asked.Only ?? kind switch
        {
            SocialGenerationKind.Animate or SocialGenerationKind.Transition => "Only the camera moves.",
            SocialGenerationKind.Relight => "Change only the light, the sky and the weather.",
            _ => "Add only furniture, rugs, lighting, plants and objects, each sized to the room, with contact shadows under it and clear walkways; nothing floats.",
        };
        var prompt = IsVideo(kind)
            ? $"{asked.Ask} {KeepInMotion} {only} {SteadyAndClear}"
            : $"{asked.Ask} {(kind == SocialGenerationKind.Stage ? KeepTheRoom : KeepTheBuilding)} {only} {NoPeopleOrText}";
        return string.IsNullOrWhiteSpace(note) ? prompt : $"{prompt} Also: {note.Trim()}";
    }

    /// <summary>
    /// What Higgsfield is sent. A video starts on the picture (and a transition ends on the second); a picture is edited
    /// in the shape nearest its own, so nothing of it is cropped away.
    /// </summary>
    public static HiggsfieldRequest Request(
        SocialGenerationKind kind, string preset, int? durationSeconds, string? note,
        string pictureUrl, string? secondPictureUrl, int width, int height, string endpointId, string? ownPrompt = null)
    {
        var prompt = Prompt(kind, preset, note, ownPrompt);
        if (IsVideo(kind))
        {
            var body = new JsonObject
            {
                ["image_url"] = pictureUrl,
                ["prompt"] = prompt,
                ["duration"] = durationSeconds ?? Durations[0],
                // Higgsfield adds sound unless told not to; a post's sound is chosen on the platform
                ["sound"] = "off",
            };
            if (secondPictureUrl is not null)
            {
                body["last_image_url"] = secondPictureUrl;
            }

            return new HiggsfieldRequest(endpointId, body);
        }

        return new HiggsfieldRequest(endpointId, new JsonObject
        {
            ["prompt"] = prompt,
            ["image_urls"] = new JsonArray(pictureUrl),
            ["aspect_ratio"] = NearestShape(width, height),
            ["resolution"] = "2k",
        });
    }

    /// <summary>The Higgsfield model a kind is sent to.</summary>
    public static string ModelFor(SocialGenerationKind kind, string videoModel, string editModel) => IsVideo(kind) ? videoModel : editModel;

    /// <summary>The shapes the picture model makes, wide to tall.</summary>
    public static readonly IReadOnlyList<(string Name, double Ratio)> Shapes =
    [
        ("21:9", 21d / 9), ("16:9", 16d / 9), ("3:2", 3d / 2), ("4:3", 4d / 3), ("9:7", 9d / 7), ("1:1", 1),
        ("7:9", 7d / 9), ("3:4", 3d / 4), ("2:3", 2d / 3), ("9:16", 9d / 16),
    ];

    /// <summary>The shape nearest a picture's, compared on a log scale so wide and tall are treated alike.</summary>
    public static string NearestShape(int width, int height)
    {
        if (width <= 0 || height <= 0)
        {
            return "1:1";
        }

        var ratio = Math.Log((double)width / height);
        return Shapes.MinBy(s => Math.Abs(Math.Log(s.Ratio) - ratio)).Name;
    }

    /// <summary>What a kind makes, in words: "a short video".</summary>
    public static string Words(SocialGenerationKind kind) => kind switch
    {
        SocialGenerationKind.Animate => "a short video",
        SocialGenerationKind.Transition => "a move from one picture to another",
        SocialGenerationKind.Relight => "the picture in another light",
        _ => "the room furnished",
    };

    /// <summary>The name the made item takes in the library: its source's, saying what was done.</summary>
    public static string ResultName(SocialGenerationKind kind, string preset, string sourceName)
    {
        var what = kind switch
        {
            SocialGenerationKind.Animate => "animated",
            SocialGenerationKind.Transition => preset is "smooth" or OwnPrompt ? "transition" : preset.Replace('_', ' '),
            SocialGenerationKind.Relight => preset == OwnPrompt ? "relit" : preset.Replace('_', ' '),
            _ => "staged",
        };
        var suffix = $" ({what})";
        var room = SocialMediaRules.MaxNameLength - suffix.Length;
        return (sourceName.Length > room ? sourceName[..room].TrimEnd() : sourceName) + suffix;
    }

    /// <summary>
    /// Whether a new job fits the month: what was made this month, the estimates of what is still being made, and
    /// this one together stay within the cap.
    /// </summary>
    public static bool Fits(decimal monthUsedUsd, decimal estimateUsd, decimal capUsd) => monthUsedUsd + estimateUsd <= capUsd;

    public static RuleDenial? CheckCap(decimal monthUsedUsd, decimal estimateUsd, decimal capUsd)
        => Fits(monthUsedUsd, estimateUsd, capUsd)
            ? null
            : RuleDenial.BusinessRule(
                ErrorCodes.SocialGenerationCapExceeded,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"This would take this month's Higgsfield spending to {monthUsedUsd + estimateUsd:0.00} USD, past its cap of {capUsd:0.00} USD."));

    /// <summary>
    /// A job for a "Plan with Proton" run fits what the run was given for media: what its jobs took so far (charged, or
    /// estimated while open) plus this one's estimate.
    /// </summary>
    public static RuleDenial? CheckRunLimit(decimal runUsedUsd, decimal estimateUsd, decimal limitUsd)
        => runUsedUsd + estimateUsd <= limitUsd
            ? null
            : RuleDenial.BusinessRule(
                ErrorCodes.SocialGenerationRunLimit,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"This would take this plan's media to {runUsedUsd + estimateUsd:0.00} USD, past the {limitUsd:0.00} USD it was given."));

    /// <summary>A job Higgsfield has been making this long is given up on: its estimate stays as its cost, since it may still be charged.</summary>
    public static readonly TimeSpan GiveUpAfter = TimeSpan.FromMinutes(30);

    public static string Trim(string text, int max) => text.Length <= max ? text : text[..max];

    /// <summary>
    /// What a made file is, read from its first bytes, never from what Higgsfield says it is: an MP4 for a video, a JPEG,
    /// PNG or WebP for a picture. Null when it is none of them.
    /// </summary>
    public static PortalContentRules.FileType? ResultTypeOf(bool video, byte[] header)
        => (video ? ["result.mp4"] : new[] { "result.jpg", "result.png", "result.webp" })
            .Select(PortalContentRules.TypeOf)
            .FirstOrDefault(type => type is not null && PortalContentRules.MatchesContent(type, header));

    /// <summary>Whether a made file may be fetched from <paramref name="url"/>: https, on an allowed host or one of its sub-domains.</summary>
    public static bool IsAllowedResult(string url, IReadOnlyList<string> hosts)
        => Uri.TryCreate(url, UriKind.Absolute, out var uri)
            && uri.Scheme == Uri.UriSchemeHttps
            && string.IsNullOrEmpty(uri.UserInfo)
            && hosts.Any(host => uri.Host.Equals(host, StringComparison.OrdinalIgnoreCase)
                || uri.Host.EndsWith("." + host, StringComparison.OrdinalIgnoreCase));
}
