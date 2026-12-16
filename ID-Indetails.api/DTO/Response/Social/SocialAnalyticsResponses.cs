using ID_Indetails.api.Enums;

namespace ID_Indetails.api.DTO.Response.Social;

/// <summary>A post's figures as the platform reported them. A figure it didn't give is null.</summary>
/// <param name="Reach">How many different accounts saw it.</param>
/// <param name="Views">How many times it was shown or played.</param>
/// <param name="Interactions">Likes, comments, shares and saves together.</param>
public sealed record SocialFiguresResponse(long? Reach, long? Views, long? Likes, long? Comments, long? Shares, long? Saves, long Interactions);

public sealed record SocialFollowersPointResponse(DateOnly Day, long Followers);

/// <summary>An account over the span: its followers at the end, how they moved, and a point for each day read.</summary>
/// <param name="FollowersChange">The last reading less the first; null with fewer than two readings in the span.</param>
/// <param name="Reach">The account's daily reach added up over the span, when the platform gives it.</param>
public sealed record SocialAccountAnalyticsResponse(
    long AccountId,
    SocialPlatform Platform,
    string Name,
    long? Followers,
    long? FollowersChange,
    long? Reach,
    long? Views,
    IReadOnlyList<SocialFollowersPointResponse> Series);

/// <summary>One place of a post that went out in the span, with its latest figures.</summary>
/// <param name="Day">The company day it went out.</param>
/// <param name="Figures">Null until the figures have been read once.</param>
public sealed record SocialPostAnalyticsRowResponse(
    long PostId,
    long TargetId,
    SocialPlatform Platform,
    SocialPlacement Placement,
    DateTime PublishedAt,
    DateOnly Day,
    string Caption,
    string? Pillar,
    string? ThumbnailUrl,
    string? Permalink,
    SocialFiguresResponse? Figures);

/// <summary>A platform over the span: how many posts went out on it, and their figures added up.</summary>
public sealed record SocialPlatformTotalsResponse(SocialPlatform Platform, int Posts, long Reach, long Views, long Interactions);

/// <summary>How the company's social media did over a span of company days.</summary>
/// <param name="Configured">False until Meta is set up on the server: there are no figures to read.</param>
/// <param name="LastReadAt">When the figures were last read from the platforms; null before the first reading.</param>
/// <param name="Top">The posts people did most with, best first.</param>
public sealed record SocialAnalyticsResponse(
    DateOnly From,
    DateOnly To,
    bool Configured,
    DateTime? LastReadAt,
    IReadOnlyList<SocialAccountAnalyticsResponse> Accounts,
    IReadOnlyList<SocialPlatformTotalsResponse> Totals,
    IReadOnlyList<SocialPostAnalyticsRowResponse> Posts,
    IReadOnlyList<SocialPostAnalyticsRowResponse> Top,
    DateTime LinksExpireAt);

public sealed record SocialFiguresDayResponse(DateOnly Day, SocialFiguresResponse Figures);

/// <summary>One place of a post: where it stands now, and each day's reading since it went out.</summary>
/// <param name="Detail">What its kind adds, from the latest reading.</param>
/// <param name="Curve">Its reach at days 1, 3, 7 and 28 beside the usual of its format.</param>
public sealed record SocialTargetAnalyticsResponse(
    long TargetId,
    SocialPlatform Platform,
    SocialPlacement Placement,
    string? Permalink,
    DateTime? PublishedAt,
    SocialFiguresResponse? Latest,
    IReadOnlyList<SocialFiguresDayResponse> History,
    SocialItemFormat? Format = null,
    bool Boosted = false,
    int? AgeDays = null,
    decimal? InteractionRate = null,
    SocialStanding Standing = SocialStanding.Unknown,
    decimal? AgainstUsual = null,
    SocialFiguresDetailResponse? Detail = null,
    IReadOnlyList<SocialCurvePointResponse>? Curve = null);

public sealed record SocialPostAnalyticsResponse(long PostId, IReadOnlyList<SocialTargetAnalyticsResponse> Targets, DateTime? LastReadAt);

/// <param name="Read">How many accounts and posts were read from the platforms.</param>
public sealed record SocialAnalyticsRefreshResponse(int Read, DateTime? LastReadAt);

/// <summary>Whether a platform gives Hourline one figure, as of the last check.</summary>
/// <param name="Metric">The platform's own name of the figure.</param>
/// <param name="Note">The platform's reason when it refused, or why nothing was asked.</param>
public sealed record SocialMetricCheckResponse(SocialMetricLevel Level, SocialPlatform Platform, string Metric, SocialMetricStatus Status, string? Note);

/// <summary>What the platforms give Hourline, figure by figure.</summary>
/// <param name="CheckedAt">When the platforms were last asked; null before the first check.</param>
public sealed record SocialMetricChecksResponse(bool Configured, DateTime? CheckedAt, IReadOnlyList<SocialMetricCheckResponse> Metrics);

/// <summary>A figure over the span, beside the span of the same length before it.</summary>
/// <param name="Change">The figure less the one before; null when either is unknown.</param>
/// <param name="ChangePercent">The change in hundredths of the one before.</param>
public sealed record SocialKpiResponse(decimal? Value, decimal? Previous, decimal? Change, decimal? ChangePercent);

/// <summary>One company day of an account. A figure not read that day is null, never zero.</summary>
/// <param name="NetFollowers">Followers that day less the reading before it.</param>
/// <param name="Posts">How many of its posts went out that day.</param>
public sealed record SocialOverviewDayResponse(DateOnly Day, long? Followers, long? NetFollowers, long? Reach, long? Views, int Posts);

/// <summary>One account over the span. Platforms are never added together: their people overlap.</summary>
/// <param name="Reach">See <paramref name="ReachKind"/>: the platform's own count for the span, or the average day.</param>
/// <param name="Interactions">What people did with the posts that went out in the span.</param>
/// <param name="InteractionRate">The median, over those posts, of interactions for every hundred reached.</param>
/// <param name="RateSample">How many posts the rate stands on.</param>
public sealed record SocialPlatformOverviewResponse(
    long AccountId,
    SocialPlatform Platform,
    string Name,
    SocialKpiResponse Followers,
    SocialKpiResponse Reach,
    SocialReachKind ReachKind,
    SocialKpiResponse Views,
    SocialKpiResponse Interactions,
    SocialKpiResponse InteractionRate,
    int RateSample,
    SocialConfidence RateConfidence,
    SocialKpiResponse Posts,
    IReadOnlyList<SocialOverviewDayResponse> Days);

/// <summary>Something that went out, with where it stands and how that compares with posts like it at its age.</summary>
/// <param name="AgeDays">Whole company days since it went out.</param>
/// <param name="Figures">Null until the figures have been read once.</param>
/// <param name="InteractionRate">Interactions for every hundred reached; null without a reach.</param>
/// <param name="AgainstUsual">Its reach as a multiple of the usual reach; null when too few posts say what usual is.</param>
/// <param name="UsualReach">What posts of its format on its account reached at its age (the median).</param>
/// <param name="UsualSample">How many posts that is taken from.</param>
/// <param name="Boosted">It ran as an ad: its reach includes paid, and it is left out of every comparison.</param>
public sealed record SocialPostCardResponse(
    long PostId,
    long TargetId,
    SocialPlatform Platform,
    SocialPlacement Placement,
    SocialItemFormat Format,
    DateTime PublishedAt,
    DateOnly Day,
    int AgeDays,
    string Caption,
    string? Pillar,
    long? CampaignId,
    string? CampaignName,
    string? ThumbnailUrl,
    string? Permalink,
    bool Boosted,
    SocialFiguresResponse? Figures,
    decimal? InteractionRate,
    SocialStanding Standing,
    decimal? AgainstUsual,
    long? UsualReach,
    int UsualSample);

/// <summary>The Overview of a span of company days, beside the span before it.</summary>
/// <param name="Stale">The figures were last read more than two days ago.</param>
/// <param name="Best">The post that did best against its usual; null when none can be compared yet.</param>
public sealed record SocialOverviewResponse(
    DateOnly From,
    DateOnly To,
    DateOnly PreviousFrom,
    DateOnly PreviousTo,
    bool Configured,
    DateTime? LastReadAt,
    bool Stale,
    IReadOnlyList<SocialPlatformOverviewResponse> Platforms,
    SocialPostCardResponse? Best,
    SocialPostCardResponse? Weakest,
    DateTime LinksExpireAt);

/// <summary>How one kind of post did on one platform over the span. Boosted posts are left out.</summary>
/// <param name="Posts">How many went out, boosted or not.</param>
/// <param name="MedianReach">The middle reach of those compared; never a sum.</param>
/// <param name="InteractionRate">The middle interaction rate of those compared.</param>
/// <param name="Sample">How many posts the medians stand on.</param>
public sealed record SocialFormatPerformanceResponse(
    SocialPlatform Platform, SocialItemFormat Format, int Posts, long? MedianReach, long? MedianViews, decimal? InteractionRate, int Sample,
    SocialConfidence Confidence);

/// <param name="Pillar">Null for posts given no pillar.</param>
public sealed record SocialPillarPerformanceResponse(
    SocialPlatform Platform, string? Pillar, int Posts, long? MedianReach, long? MedianViews, decimal? InteractionRate, int Sample,
    SocialConfidence Confidence);

/// <summary>What kind of content works: formats and pillars compared, and each post against its usual.</summary>
public sealed record SocialContentResponse(
    DateOnly From,
    DateOnly To,
    bool Configured,
    DateTime? LastReadAt,
    bool Stale,
    IReadOnlyList<SocialFormatPerformanceResponse> Formats,
    IReadOnlyList<SocialPillarPerformanceResponse> Pillars,
    IReadOnlyList<SocialPostCardResponse> Posts,
    DateTime LinksExpireAt);

/// <summary>What a post's kind adds to its figures. Each is null where the platform doesn't give it.</summary>
/// <param name="WatchMsAvg">A video's average watch time, in milliseconds.</param>
/// <param name="SkipRate">The share of a reel's plays skipped in its first seconds, in hundredths.</param>
public sealed record SocialFiguresDetailResponse(
    long? Reposts, long? ProfileVisits, long? Follows, long? LinkClicks, long? Clicks, long? Replies,
    long? NavForward, long? NavBack, long? NavExit, long? NavNext,
    long? WatchMsAvg, long? WatchMsTotal, decimal? SkipRate, long? Plays);

/// <summary>Where a post stood at an age, beside what posts like it had reached by then.</summary>
/// <param name="Reach">Null when it wasn't read at that age, or hasn't reached it.</param>
public sealed record SocialCurvePointResponse(int AgeDays, long? Reach, long? Interactions, long? UsualReach, int UsualSample);

/// <summary>One part of an audience (a country code, a city, a kind of content) with its share of the parts listed.</summary>
/// <param name="Share">In hundredths, of the parts the platform listed: its top places, never everyone.</param>
public sealed record SocialShareResponse(string Key, long Value, decimal Share);

public sealed record SocialAgeBandResponse(string Band, long Women, long Men, long Unknown, decimal Share);

/// <summary>One audience (followers, the people reached, the people who engaged) as of the snapshot.</summary>
public sealed record SocialAudienceGroupResponse(
    SocialAudience Audience,
    IReadOnlyList<SocialShareResponse> Countries,
    IReadOnlyList<SocialShareResponse> Cities,
    IReadOnlyList<SocialAgeBandResponse> Ages);

public sealed record SocialFollowSplitResponse(long? Followers, long? NonFollowers, decimal? NonFollowerShare);

public sealed record SocialDiscoveryDayResponse(DateOnly Day, long? ReachFollowers, long? ReachNonFollowers, long? ViewsFollowers, long? ViewsNonFollowers);

/// <summary>Followers against everyone else over the span.</summary>
/// <param name="Reach">The average day: reach is never added up.</param>
/// <param name="Views">Added up over the days read.</param>
/// <param name="ViewsByType">Views by kind of content (the platform's own names), added up.</param>
public sealed record SocialDiscoveryResponse(
    int DaysRead,
    SocialFollowSplitResponse Reach,
    SocialFollowSplitResponse Views,
    IReadOnlyList<SocialShareResponse> ViewsByType,
    IReadOnlyList<SocialDiscoveryDayResponse> Days);

/// <param name="FollowersNeeded">The platforms describe an audience only from this many followers.</param>
/// <param name="SnapshotDay">The day the audience shown was read; null before the first snapshot.</param>
/// <param name="Discovery">Null where the platform splits nothing by followers (Facebook) or nothing was read in the span.</param>
public sealed record SocialAccountAudienceResponse(
    long AccountId,
    SocialPlatform Platform,
    string Name,
    long? Followers,
    int FollowersNeeded,
    DateOnly? SnapshotDay,
    DateOnly? NextSnapshotDay,
    IReadOnlyList<SocialAudienceGroupResponse> Groups,
    SocialDiscoveryResponse? Discovery);

/// <summary>Who the accounts reach: the latest weekly snapshot of each, and followers against non-followers over the span.</summary>
public sealed record SocialAudienceResponse(
    DateOnly From, DateOnly To, bool Configured, DateTime? LastReadAt, bool Stale, IReadOnlyList<SocialAccountAudienceResponse> Accounts);

/// <summary>A block of hours on a weekday, company time, and how the posts that went out in it did against their usual.</summary>
public sealed record SocialSlotResponse(DayOfWeek Weekday, int Hour, int Posts, int Sample, decimal? MedianAgainstUsual, SocialConfidence Confidence);

/// <param name="NetFollowers">How followers moved over the week; null when they weren't read on both sides of it.</param>
public sealed record SocialWeekResponse(DateOnly WeekStart, int Posts, long? NetFollowers);

public sealed record SocialConsistencyResponse(int Posts, decimal PostsPerWeek, int? LongestGapDays, IReadOnlyList<SocialWeekResponse> Weeks);

/// <param name="Compared">How many of the year's posts could be set against their usual.</param>
/// <param name="Windows">The blocks worth recommending, best first; empty while too few posts stand behind any.</param>
public sealed record SocialAccountPublishingResponse(
    long AccountId,
    SocialPlatform Platform,
    string Name,
    int Compared,
    IReadOnlyList<SocialSlotResponse> Slots,
    IReadOnlyList<SocialSlotResponse> Windows,
    SocialConsistencyResponse Consistency);

/// <summary>When and how often to post. The blocks stand on a year of posts; the consistency on the span asked for.</summary>
public sealed record SocialPublishingResponse(
    DateOnly From, DateOnly To, DateOnly SlotsFrom, int SlotHours, bool Configured, DateTime? LastReadAt, bool Stale,
    IReadOnlyList<SocialAccountPublishingResponse> Accounts);

/// <summary>How one content campaign's posts did over the span. <c>CampaignId</c> null gathers the posts in no campaign.</summary>
/// <param name="Boosted">How many of its posts ran as ads; they are left out of the medians.</param>
/// <param name="Interactions">Added up over the posts read; null when none was.</param>
/// <param name="MedianAgainstUsual">The middle post's reach as a multiple of its usual; 1 is usual.</param>
/// <param name="Sample">The posts the medians stand on.</param>
public sealed record SocialCampaignPerformanceResponse(
    long? CampaignId,
    string? Name,
    int PostsOut,
    int Boosted,
    DateOnly? FirstDay,
    DateOnly? LastDay,
    long? MedianReach,
    long? Interactions,
    decimal? InteractionRate,
    decimal? MedianAgainstUsual,
    int Sample,
    SocialConfidence Confidence,
    SocialPostCardResponse? Best,
    IReadOnlyList<SocialPostCardResponse> Posts);

public sealed record SocialCampaignAnalyticsResponse(
    DateOnly From, DateOnly To, bool Configured, DateTime? LastReadAt, bool Stale,
    IReadOnlyList<SocialCampaignPerformanceResponse> Campaigns, DateTime LinksExpireAt);

/// <summary>One goal's campaigns over the span beside the span before.</summary>
/// <param name="CostPerResult">For a chat or a lead; for a thousand times shown when the result is impressions.</param>
public sealed record SocialPaidGoalResponse(
    SocialAdGoal Goal, SocialPaidResult ResultKind, int Campaigns, SocialKpiResponse Spend, SocialKpiResponse Results, SocialKpiResponse CostPerResult);

public sealed record SocialPaidCampaignResponse(
    long Id, string Name, SocialAdGoal Goal, SocialAdStatus Status, bool FromHourline, decimal Spend, long? Impressions, long? Clicks,
    SocialPaidResult ResultKind, long? Results, decimal? CostPerResult);

/// <param name="Key">The platform's own value: "instagram", "instagram.feed", "25-34.female", "LB".</param>
/// <param name="SpendShare">Its share of the split's spend, in hundredths.</param>
/// <param name="Results">Chats and leads; null for campaigns that count being seen.</param>
public sealed record SocialPaidPartResponse(string Key, decimal Spend, decimal? SpendShare, long? Impressions, long? Clicks, long? Results);

public sealed record SocialPaidSplitResponse(SocialAdDimension Dimension, IReadOnlyList<SocialPaidPartResponse> Parts);

/// <summary>A post that ran as an ad: where it stood before the boost, where it stands now, and what the ad itself did.</summary>
/// <param name="ReachBefore">Its last reading before the boost began; null when it wasn't read by then.</param>
/// <param name="ReachNow">Its latest reading, which includes the people the ad reached.</param>
public sealed record SocialBoostedPostResponse(
    long CampaignId, string CampaignName, SocialAdGoal Goal, SocialAdStatus Status, long PostId, long TargetId, SocialPlatform Platform,
    SocialPlacement Placement, DateOnly? BoostStart, long? ReachBefore, long? InteractionsBefore, long? ReachNow, long? InteractionsNow,
    decimal Spend, long? PaidImpressions, SocialPaidResult ResultKind, long? Results, decimal? CostPerResult);

/// <summary>What the ad money bought over a span, beside the span before. Money is in the ad account's currency.</summary>
/// <param name="CapPerMonth">The company's own monthly limit; null when none is set.</param>
public sealed record SocialPaidResponse(
    DateOnly From,
    DateOnly To,
    DateOnly PreviousFrom,
    DateOnly PreviousTo,
    bool Connected,
    DateTime? LastReadAt,
    string? Currency,
    SocialKpiResponse Spend,
    SocialKpiResponse Impressions,
    SocialKpiResponse Clicks,
    decimal? CapPerMonth,
    decimal SpentThisMonth,
    IReadOnlyList<SocialPaidGoalResponse> Goals,
    IReadOnlyList<SocialPaidCampaignResponse> Campaigns,
    IReadOnlyList<SocialPaidSplitResponse> Splits,
    IReadOnlyList<SocialBoostedPostResponse> Boosted);

public sealed record SocialFindingFigureResponse(string Label, string Value);

/// <summary>One side of a finding's comparison: the first of a pair is the finding's own figure, the second what it is compared with.</summary>
public sealed record SocialFindingBarResponse(string Label, decimal Value, string Text);

/// <summary>One finding: what happened, why it matters and what to do, in the server's words, with what it stands on.</summary>
/// <param name="Tone">Good news, something to try, or something to look at.</param>
/// <param name="Sample">The posts behind it; null when it stands on the account's days, not on posts.</param>
/// <param name="Bars">Its figure against what it is compared with, to draw as two bars; empty when it compares nothing.</param>
public sealed record SocialFindingResponse(
    SocialFindingKind Kind, SocialFindingTone Tone, string Code, SocialPlatform Platform, string What, string Why, string Do,
    IReadOnlyList<SocialFindingFigureResponse> Figures, IReadOnlyList<SocialFindingBarResponse> Bars, int? Sample, SocialConfidence? Confidence,
    SocialFindingAction Action, long? PostId, long? TargetId);

/// <summary>Up to five findings over a span, worked out by rules from the figures the other tabs show.</summary>
public sealed record SocialFindingsResponse(
    DateOnly From, DateOnly To, bool Configured, DateTime? LastReadAt, bool Stale, IReadOnlyList<SocialFindingResponse> Findings);
