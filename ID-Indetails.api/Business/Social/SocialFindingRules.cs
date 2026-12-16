using System.Globalization;
using ID_Indetails.api.DTO.Response.Social;
using ID_Indetails.api.Enums;

namespace ID_Indetails.api.Business.Social;

/// <summary>One figure a finding stands on, already in words.</summary>
public sealed record SocialFindingFigure(string Label, string Value);

/// <summary>One side of a finding's comparison, to draw as a bar: the first of a pair is the finding's own figure.</summary>
public sealed record SocialFindingBar(string Label, decimal Value, string Text);

/// <summary>What happened, why it matters and what to do, with what it stands on. Written here, never by a model.</summary>
/// <param name="Code">Which rule found it (<c>reach_down</c>, <c>format_leads</c>...), for whoever reads it by program.</param>
/// <param name="Sample">The posts behind it; null for a finding that stands on the account's days, not on posts.</param>
/// <param name="Bars">The finding's figure against what it is compared with, or empty when it compares nothing.</param>
public sealed record SocialFinding(
    SocialFindingKind Kind, string Code, SocialPlatform Platform, string What, string Why, string Do, IReadOnlyList<SocialFindingFigure> Figures,
    int? Sample, SocialConfidence? Confidence, SocialFindingAction Action, long? PostId = null, long? TargetId = null,
    IReadOnlyList<SocialFindingBar>? Bars = null)
{
    public SocialFindingTone Tone => SocialFindingRules.ToneOf(Code);
}

/// <summary>
/// The findings of the Overview (docs/social-media.md, "Findings"): plain rules over figures the other tabs already
/// worked out, so they cost no model call and Proton reads the same ones. A rule speaks only when its figures can carry
/// it: a comparison of posts needs at least an early signal, and nothing here names a cause.
/// </summary>
public static class SocialFindingRules
{
    /// <summary>How many findings the Overview shows.</summary>
    public const int Most = 5;

    /// <summary>A reach that moved less than this against the span before isn't a trend, in hundredths.</summary>
    public const decimal TrendPercent = 20m;

    /// <summary>One format leads another when its middle post reaches this many times the other's.</summary>
    public const decimal LeadRatio = 1.25m;

    /// <summary>A post this far under its usual is worth a look; one this far over is worth a boost.</summary>
    public const decimal BelowRatio = 0.8m;
    public const decimal AboveRatio = 1.25m;

    /// <summary>A post older than this is past boosting.</summary>
    public const int BoostWithinDays = 30;

    /// <summary>This many days without a post is a gap worth naming.</summary>
    public const int GapDays = 10;

    /// <summary>A reach that grew to this many times its span before is said in times, not as a percentage.</summary>
    public const decimal TimesFrom = 2m;

    /// <summary>Good news, something to try, or something to look at, by the rule that found it.</summary>
    public static SocialFindingTone ToneOf(string code) => code switch
    {
        "reach_up" or "format_leads" => SocialFindingTone.Good,
        "worth_boosting" or "best_window" => SocialFindingTone.Try,
        _ => SocialFindingTone.Look,
    };

    public static IReadOnlyList<SocialFinding> Of(SocialOverviewResponse overview, SocialContentResponse content, SocialPublishingResponse publishing)
    {
        var found = new List<SocialFinding>();
        foreach (var platform in overview.Platforms)
        {
            if (Trend(platform) is { } trend)
            {
                found.Add(trend);
            }
        }

        foreach (var formats in content.Formats.GroupBy(f => f.Platform))
        {
            if (Strategy(formats.Key, formats.ToList()) is { } strategy)
            {
                found.Add(strategy);
            }
        }

        if (overview.Weakest is { } weakest && Underperformance(weakest) is { } under)
        {
            found.Add(under);
        }

        if (overview.Best is { } best && Boost(best, overview.To) is { } boost)
        {
            found.Add(boost);
        }

        foreach (var account in publishing.Accounts)
        {
            if (Schedule(account, publishing.SlotHours) is { } schedule)
            {
                found.Add(schedule);
            }
        }

        // one of each kind before a second of any, so two platforms' trends don't crowd out the rest
        return found
            .GroupBy(f => f.Kind)
            .SelectMany(g => g.Select((finding, index) => (finding, index)))
            .OrderBy(x => x.index).ThenBy(x => x.finding.Kind)
            .Select(x => x.finding)
            .Take(Most)
            .ToList();
    }

    /// <summary>Reach against the span before, when both were read and it moved enough to say so.</summary>
    public static SocialFinding? Trend(SocialPlatformOverviewResponse p)
    {
        if (p.Reach is not { Value: { } now, Previous: { } before, ChangePercent: { } percent } || Math.Abs(percent) < TrendPercent)
        {
            return null;
        }

        var (name, up) = (Name(p.Platform), percent > 0);
        var daily = p.ReachKind != SocialReachKind.Period;
        var reach = daily ? "average daily reach" : "reach";
        string PerDay(decimal value) => daily ? $"{Whole(value)} a day" : Whole(value);
        // "up 1500%" from a small start reads like a mistake; "16 times what it was" doesn't
        var moved = up && before > 0 && now / before >= TimesFrom
            ? $"is {Times(now / before)} what it was the span before"
            : $"is {(up ? "up" : "down")} {Percent(Math.Abs(percent))} against the span before";
        var figures = new List<SocialFindingFigure> { new(Sentence(reach), Whole(now)), new("The span before", Whole(before)), new("Change", Percent(percent)) };
        if (p.Posts is { Value: { } posts, Previous: { } postsBefore })
        {
            figures.Add(new("Posts out", $"{Whole(posts)} (was {Whole(postsBefore)})"));
        }

        return new SocialFinding(
            SocialFindingKind.Trend, up ? "reach_up" : "reach_down", p.Platform,
            $"{name}'s {reach} {moved}.",
            up ? "More people are seeing the company's posts than before." : "Fewer people are seeing the company's posts than before.",
            up ? "See which posts carried it on the Content tab, and plan more like them."
                : "See on the Content tab which formats still reach their usual, and check how many posts went out.",
            figures, null, null, SocialFindingAction.OpenContent,
            Bars: [new("This span", now, PerDay(now)), new("The span before", before, PerDay(before))]);
    }

    /// <summary>The format whose middle post reaches the most against the one that reaches the least, both with enough posts to say.</summary>
    public static SocialFinding? Strategy(SocialPlatform platform, IReadOnlyList<SocialFormatPerformanceResponse> formats)
    {
        var compared = formats.Where(f => f.Confidence != SocialConfidence.NotEnough && f.MedianReach is > 0).OrderByDescending(f => f.MedianReach).ToList();
        if (compared.Count < 2)
        {
            return null;
        }

        var (lead, last) = (compared[0], compared[^1]);
        var ratio = (decimal)lead.MedianReach!.Value / last.MedianReach!.Value;
        if (ratio < LeadRatio)
        {
            return null;
        }

        var (leads, trails) = (Plural(lead.Format), Plural(last.Format));
        return new SocialFinding(
            SocialFindingKind.Strategy, "format_leads", platform,
            $"On {Name(platform)}, {leads} reach {Times(ratio)} what {trails} do.",
            "The format decides how far a post travels more than most things the company controls.",
            $"Plan more {leads} for what matters most, and keep {trails} for what needs them.",
            [
                new($"{Sentence(leads)}: median reach", $"{Whole(lead.MedianReach.Value)} ({Posts(lead.Sample)})"),
                new($"{Sentence(trails)}: median reach", $"{Whole(last.MedianReach.Value)} ({Posts(last.Sample)})"),
            ],
            Math.Min(lead.Sample, last.Sample),
            lead.Confidence < last.Confidence ? lead.Confidence : last.Confidence,
            SocialFindingAction.PlanPosts,
            Bars: [new(Sentence(leads), lead.MedianReach.Value, Whole(lead.MedianReach.Value)), new(Sentence(trails), last.MedianReach.Value, Whole(last.MedianReach.Value))]);
    }

    /// <summary>The span's weakest post, when it fell well under what its format usually reaches at its age.</summary>
    public static SocialFinding? Underperformance(SocialPostCardResponse post)
    {
        if (post.AgainstUsual is not { } ratio || ratio > BelowRatio || post.Figures?.Reach is not { } reach || post.UsualReach is not { } usual)
        {
            return null;
        }

        var kind = Singular(post.Format);
        return new SocialFinding(
            SocialFindingKind.Underperformance, "post_below", post.Platform,
            $"A {kind} from {Day(post.Day)} on {Name(post.Platform)} reached {Whole(reach)}, where {Plural(post.Format)} usually reach {Whole(usual)} by the same age.",
            "It is the post of this span furthest under its usual.",
            "Open it and look at its first picture and first line beside a post that did well. One post is not a pattern.",
            [new("Reach", Whole(reach)), new("Usual at the same age", Whole(usual)), new("Against its usual", Times(ratio))],
            post.UsualSample, SocialInsightRules.Confidence(post.UsualSample), SocialFindingAction.OpenPost, post.PostId, post.TargetId, PostBars(reach, usual));
    }

    /// <summary>The span's best post, when it is well over its usual, recent and not boosted yet.</summary>
    public static SocialFinding? Boost(SocialPostCardResponse post, DateOnly today)
    {
        if (post.Boosted || post.AgainstUsual is not { } ratio || ratio < AboveRatio || post.Figures?.Reach is not { } reach || post.UsualReach is not { } usual
            || today.DayNumber - post.Day.DayNumber > BoostWithinDays || post.Format == SocialItemFormat.Story)
        {
            return null;
        }

        return new SocialFinding(
            SocialFindingKind.Boost, "worth_boosting", post.Platform,
            $"A {Singular(post.Format)} from {Day(post.Day)} on {Name(post.Platform)} reached {Times(ratio)} its usual without being paid for.",
            "A post people already respond to is the safest one to put money behind.",
            "Whoever runs the ads can boost it from its page while it is still recent.",
            [new("Reach", Whole(reach)), new("Usual at the same age", Whole(usual)), new("Against its usual", Times(ratio))],
            post.UsualSample, SocialInsightRules.Confidence(post.UsualSample), SocialFindingAction.BoostPost, post.PostId, post.TargetId, PostBars(reach, usual));
    }

    /// <summary>The best window to post in; failing one, a long gap or a span with nothing out.</summary>
    public static SocialFinding? Schedule(SocialAccountPublishingResponse account, int slotHours)
    {
        var name = Name(account.Platform);
        if (account.Windows.FirstOrDefault() is { MedianAgainstUsual: { } ratio } window)
        {
            var when = $"{window.Weekday}s, {window.Hour:00}:00 to {window.Hour + slotHours:00}:00";
            return new SocialFinding(
                SocialFindingKind.Schedule, "best_window", account.Platform,
                $"On {name}, posts that went out on {when} reached {Times(ratio)} their usual.",
                "It is the block of hours where the company's own posts have done best over the last year.",
                "Put the posts that matter most in that window, and keep posting outside it too so other hours can be judged.",
                [new("Window", when), new("Against the usual", Times(ratio)), new("Posts behind it", Posts(window.Sample))],
                window.Sample, window.Confidence, SocialFindingAction.OpenPublishing,
                Bars: [new("That window", ratio, Times(ratio)), new("The usual", 1m, "the usual")]);
        }

        if (account.Consistency.Posts == 0)
        {
            return new SocialFinding(
                SocialFindingKind.Schedule, "nothing_out", account.Platform,
                $"Nothing went out on {name} in this span.",
                "An account that goes quiet is shown to fewer people when it posts again.",
                "Plan the next posts on the Calendar.",
                [new("Posts out", "0")], null, null, SocialFindingAction.PlanPosts);
        }

        if (account.Consistency.LongestGapDays is { } gap && gap >= GapDays)
        {
            return new SocialFinding(
                SocialFindingKind.Schedule, "long_gap", account.Platform,
                $"{name} went {gap} days without a post in this span.",
                "Steady posting is what gives the other comparisons enough posts to stand on.",
                "Fill the coming weeks on the Calendar so no gap is that long.",
                [new("Longest gap", $"{gap} days"), new("Posts a week", account.Consistency.PostsPerWeek.ToString("0.0", CultureInfo.InvariantCulture))],
                null, null, SocialFindingAction.PlanPosts);
        }

        return null;
    }

    private static IReadOnlyList<SocialFindingBar> PostBars(decimal reach, decimal usual)
        => [new("This post", reach, Whole(reach)), new("Usual at its age", usual, Whole(usual))];

    private static string Name(SocialPlatform platform) => platform == SocialPlatform.Facebook ? "Facebook" : "Instagram";

    private static string Singular(SocialItemFormat format) => format switch
    {
        SocialItemFormat.Picture => "picture",
        SocialItemFormat.Carousel => "carousel",
        SocialItemFormat.Video => "video",
        SocialItemFormat.Reel => "reel",
        SocialItemFormat.Story => "story",
        SocialItemFormat.Text => "text post",
        _ => "link post",
    };

    private static string Plural(SocialItemFormat format) => format == SocialItemFormat.Story ? "stories" : Singular(format) + "s";

    private static string Sentence(string words) => char.ToUpperInvariant(words[0]) + words[1..];

    private static string Whole(decimal value) => Math.Round(value).ToString("N0", CultureInfo.InvariantCulture);

    private static string Percent(decimal value) => Math.Round(value).ToString("0", CultureInfo.InvariantCulture) + "%";

    private static string Times(decimal ratio) => ratio.ToString(ratio >= 10 ? "0" : "0.0", CultureInfo.InvariantCulture) + " times";

    private static string Posts(int count) => count == 1 ? "1 post" : $"{count} posts";

    private static string Day(DateOnly day) => day.ToString("d MMMM", CultureInfo.InvariantCulture);
}
