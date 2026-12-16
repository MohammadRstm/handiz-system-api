using System.ComponentModel.DataAnnotations;

namespace ID_Indetails.api.Configuration.Options;

/// <summary>
/// Higgsfield, which makes videos and pictures from library pictures (docs/social-media.md, "Made with Higgsfield").
/// Off unless switched on with a key. The key comes from user secrets locally and from <c>Social__Higgsfield__KeyId</c>
/// and <c>Social__Higgsfield__KeySecret</c> in production; it is never stored in the database or logged.
/// </summary>
public sealed class HiggsfieldOptions
{
    public const string SectionName = "Social:Higgsfield";

    public bool Enabled { get; init; }

    /// <summary>The API key's id (Higgsfield Console).</summary>
    public string KeyId { get; init; } = string.Empty;

    /// <summary>**Secret.** The API key's secret.</summary>
    public string KeySecret { get; init; } = string.Empty;

    [Url]
    public string BaseUrl { get; init; } = "https://api.higgsfield.ai";

    /// <summary>How long one call to Higgsfield may take.</summary>
    [Range(1, 120)]
    public int TimeoutSeconds { get; init; } = 30;

    /// <summary>The most the company spends with Higgsfield in a calendar month (company time), in USD.</summary>
    [Range(0, 10_000)]
    public decimal MonthlyCapUsd { get; init; } = 50;

    /// <summary>The job that sends what was asked for and brings back what was made. The integration tests switch it off and run it by hand.</summary>
    public bool WorkerEnabled { get; init; } = true;

    /// <summary>The model that makes a video from a picture, or from one picture to another.</summary>
    public string VideoModel { get; init; } = "kling-video/v3.0/std/image-to-video";

    /// <summary>The model that changes a picture's light or furnishes a room.</summary>
    public string EditModel { get; init; } = "alibaba/qwen-image-3/edit";

    /// <summary>
    /// The hosts a made file may be downloaded from, over https. A host here also allows its sub-domains. Nothing else
    /// is ever fetched, whatever Higgsfield's answer says.
    /// </summary>
    public string[] ResultHosts { get; init; } = ["higgsfield.ai"];

    /// <summary>How long Higgsfield keeps a request's files unless Hourline deletes them first, in seconds (at least an hour).</summary>
    [Range(3600, 604_800)]
    public int ExpiresAfterSeconds { get; init; } = 86_400;

    /// <summary>How long Higgsfield has to download a picture from its link.</summary>
    [Range(5, 1440)]
    public int PictureLinkMinutes { get; init; } = 60;

    /// <summary>What is missing while <see cref="Enabled"/> is on; null when it can be used.</summary>
    public string? Problem()
        => !Enabled ? null
            : string.IsNullOrWhiteSpace(KeyId) ? "Social:Higgsfield:KeyId must be set when Social:Higgsfield is enabled."
            : string.IsNullOrWhiteSpace(KeySecret) ? "Social:Higgsfield:KeySecret must be set when Social:Higgsfield is enabled."
            : string.IsNullOrWhiteSpace(VideoModel) || string.IsNullOrWhiteSpace(EditModel) ? "Social:Higgsfield needs its two models."
            : ResultHosts.Length == 0 ? "Social:Higgsfield:ResultHosts needs at least one host."
            : null;
}
