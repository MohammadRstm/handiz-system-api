using System.Globalization;
using ID_Indetails.api.Enums;

namespace ID_Indetails.api.Business.Social;

/// <summary>
/// "Plan with Proton" runs (docs/social-media.md, "Planning with Proton"): the period a run may plan, what it is
/// expected to cost, how a run ends from its campaigns, and the request Proton is given for each campaign. Pure.
/// </summary>
public static class SocialPlanRules
{
    public const int MaxCampaigns = 10;

    /// <summary>The longest period one run plans, both ends counted.</summary>
    public const int MaxDays = 31;

    public const int MaxErrorLength = 500;

    public const int MaxSummaryLength = 2000;

    /// <summary>The most a run may be given for media, whatever the month's cap; the cap's rest is checked as well.</summary>
    public const decimal MaxMediaLimitUsd = 1000m;

    /// <summary>Proton questions a campaign takes: one to plan, and one before it to make media when the run has money for it.</summary>
    public static int QuestionsPerCampaign(bool withMedia) => withMedia ? 2 : 1;

    /// <summary>How long after it ended a run still shows as the Calendar's current one.</summary>
    public static readonly TimeSpan ShownAfterEnd = TimeSpan.FromHours(12);

    /// <summary>A run's expected cost in USD, and how many past campaigns it rests on (0 for the fallback).</summary>
    public sealed record Estimate(decimal Usd, int BasedOnRuns);

    /// <summary>
    /// Why a period can't be planned, or null when it can: it starts tomorrow at the earliest (company days), ends on or
    /// after its start, and spans at most <see cref="MaxDays"/> days.
    /// </summary>
    public static string? PeriodProblem(DateOnly from, DateOnly to, DateOnly today)
    {
        if (from <= today)
        {
            return "The period starts tomorrow at the earliest.";
        }

        if (to < from)
        {
            return "The last day comes before the first.";
        }

        return to.DayNumber - from.DayNumber + 1 > MaxDays ? $"A run plans at most {MaxDays} days." : null;
    }

    /// <summary>
    /// What a run of <paramref name="campaigns"/> campaigns is expected to cost: the median cost of one campaign in
    /// <paramref name="recentCosts"/> (the latest finished ones that cost something) times the campaigns. With fewer than
    /// <paramref name="minRuns"/> of them, <paramref name="fallbackPerCampaign"/> stands in, based on none.
    /// </summary>
    public static Estimate EstimateOf(IReadOnlyList<decimal> recentCosts, int campaigns, int minRuns, decimal fallbackPerCampaign)
    {
        var costs = recentCosts.Where(c => c > 0).ToList();
        return costs.Count < minRuns
            ? new Estimate(Math.Round(fallbackPerCampaign * campaigns, 4), 0)
            : new Estimate(Math.Round(Median(costs) * campaigns, 4), costs.Count);
    }

    public static decimal Median(IReadOnlyList<decimal> values)
    {
        if (values.Count == 0)
        {
            return 0;
        }

        var sorted = values.Order().ToList();
        var middle = sorted.Count / 2;
        return sorted.Count % 2 == 1 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2;
    }

    /// <summary>
    /// How a run that went to its end finishes: done when every campaign was planned, failed otherwise. A stopped run
    /// stays stopped whatever its campaigns.
    /// </summary>
    public static SocialPlanRunStatus Outcome(IReadOnlyCollection<SocialPlanCampaignStatus> campaigns)
        => campaigns.Count > 0 && campaigns.All(c => c == SocialPlanCampaignStatus.Done) ? SocialPlanRunStatus.Done : SocialPlanRunStatus.Failed;

    /// <summary>Whether a run still holds the company's one place: it is waiting or being planned.</summary>
    public static bool IsGoingOn(SocialPlanRunStatus status) => status is SocialPlanRunStatus.Queued or SocialPlanRunStatus.Running;

    /// <summary>Whether the Calendar shows the run as its current one: going on, or ended within <see cref="ShownAfterEnd"/>.</summary>
    public static bool IsCurrent(SocialPlanRunStatus status, DateTime? finishedAt, DateTime now)
        => IsGoingOn(status) || finishedAt is null || now - finishedAt.Value <= ShownAfterEnd;

    /// <summary>Text kept on a campaign's row: trimmed, cut to <paramref name="max"/> characters, null when empty.</summary>
    public static string? Cut(string? text, int max)
    {
        var trimmed = text?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return null;
        }

        return trimmed.Length <= max ? trimmed : trimmed[..(max - 1)].TrimEnd() + "…";
    }

    /// <summary>
    /// The request Proton is given for one campaign, written by the server: never text a client sent. The campaign's
    /// name is quoted as the data it is.
    /// </summary>
    public static string Request(string campaignName, long campaignId, DateOnly from, DateOnly to, string? media = null)
    {
        var made = media is null ? "" : $" {media}";
        return $"Plan the social media campaign \"{campaignName}\" (campaign_id {campaignId}) for the period from {Day(from)} to {Day(to)}, "
            + "following your instructions for planning a span of posts. First read the campaign (get_social_campaign), its project's "
            + "website material and pictures (get_social_material), the project's files if you can read them, and the posts and "
            + "analytics of the last two months, starting with the findings (get_social_findings) if you can read them. Then schedule the campaign's posts across that period, on days inside it only, with "
            + $"schedule_social_campaign and campaign_id {campaignId}. Nobody is reading along: don't ask questions or offer options. "
            + "Then summarise in a few lines what you scheduled, and which finding each choice rests on when one did." + made;
    }

    /// <summary>
    /// The first question for a campaign when the run was given money for media: decide what its posts need and have
    /// Higgsfield make it, within <paramref name="leftUsd"/>, without scheduling anything yet. Written by the server.
    /// </summary>
    public static string MediaRequest(string campaignName, long campaignId, DateOnly from, DateOnly to, decimal leftUsd)
        => $"You are about to plan the social media campaign \"{campaignName}\" (campaign_id {campaignId}) for the period from {Day(from)} "
           + $"to {Day(to)}. This first step only makes media for it; the posts are planned in the next. Read the campaign "
           + "(get_social_campaign), its project's material and pictures (get_social_material), and the library (get_social_library). "
           + "Decide which posts would need a video or a picture the library lacks, and have Higgsfield make only those with "
           + "make_social_media, from the project's own pictures: animate or relight real pictures before imagining a furnished room. "
           + string.Create(CultureInfo.InvariantCulture, $"This run has {leftUsd:0.00} USD left for media; the tool refuses what would pass it. ")
           + "When the pictures there are already suffice, make nothing. Don't schedule or draft posts in this step. "
           + "Nobody is reading along: don't ask questions. End with a line saying what you asked for and why.";

    /// <summary>
    /// What the plan question is told about the media made for its campaign: ready items it may use, and jobs it must
    /// not, as the server saw them when the wait ended. Null when nothing was asked for.
    /// </summary>
    public static string? MediaNote(IReadOnlyList<MadeMedia> made)
    {
        if (made.Count == 0)
        {
            return null;
        }

        var ready = made.Where(m => m.ResultAssetId is not null).ToList();
        var parts = new List<string>();
        if (ready.Count > 0)
        {
            parts.Add("Made with Higgsfield for this campaign, now in the library and marked as made with AI: "
                      + string.Join("; ", ready.Select(m => $"library item {m.ResultAssetId} ({m.What}, from library picture {m.SourceAssetId})"))
                      + ". Use them in the posts where they fit; look at a video first (look_at_social_pictures). A furnished room is "
                      + "never captioned as built work.");
        }

        var notReady = made.Where(m => m.ResultAssetId is null).ToList();
        if (notReady.Count > 0)
        {
            parts.Add($"Not ready, so not to be used: {string.Join("; ", notReady.Select(m => $"{m.What} from library picture {m.SourceAssetId} ({m.State})"))}.");
        }

        return string.Join(" ", parts);
    }

    /// <summary>One thing asked of Higgsfield for a campaign, as the plan question is told of it.</summary>
    /// <param name="What">"a short video", in words.</param>
    /// <param name="State">Why it isn't ready: "still being made", "failed".</param>
    public sealed record MadeMedia(string What, long SourceAssetId, long? ResultAssetId, string State);

    private static string Day(DateOnly day) => day.ToString("dddd d MMMM yyyy", CultureInfo.InvariantCulture);
}
