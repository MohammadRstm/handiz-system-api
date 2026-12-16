namespace ID_Indetails.api.Enums;

/// <summary>What kind of thing went out on an account.</summary>
public enum SocialItemFormat
{
    Picture,
    Carousel,
    Video,
    Reel,
    Story,
    Text,
    Link,
}

/// <summary>An account figure the platforms split.</summary>
public enum SocialBreakdownMetric
{
    Reach,
    Views,
    Interactions,
}

/// <summary>The way an account's figure of a day is split.</summary>
public enum SocialBreakdownDimension
{
    /// <summary>Posts, reels, stories and the rest.</summary>
    ContentType,

    /// <summary>Followers or not.</summary>
    FollowType,

    /// <summary>Which of the profile's buttons was tapped.</summary>
    ContactButton,
}

/// <summary>Which people an audience snapshot counts.</summary>
public enum SocialAudience
{
    Followers,
    Engaged,
    Reached,
}

public enum SocialAudienceDimension
{
    Country,
    City,
    Age,
    Gender,
    AgeGender,
}

/// <summary>The way a campaign's day is split.</summary>
public enum SocialAdDimension
{
    Platform,
    Position,
    AgeGender,
    Country,
}

/// <summary>How far a comparison can be trusted, from how many posts stand behind it.</summary>
public enum SocialConfidence
{
    /// <summary>Too few posts to say anything.</summary>
    NotEnough,
    EarlySignal,
    Reliable,
}

/// <summary>How a post did against what posts like it usually had at its age.</summary>
public enum SocialStanding
{
    /// <summary>Out less than two days: its figures are still moving.</summary>
    Settling,
    /// <summary>Too few posts like it, or no reach to compare.</summary>
    Unknown,
    Below,
    Usual,
    Above,
}

/// <summary>What an account's reach over a span is.</summary>
public enum SocialReachKind
{
    /// <summary>The platform's own count of people over exactly this span.</summary>
    Period,
    /// <summary>The average of the days read: people overlap between days, so they are never added up.</summary>
    DailyAverage,
}

/// <summary>What an ad campaign's goal counts as its result.</summary>
public enum SocialPaidResult
{
    /// <summary>Times shown; its cost is for a thousand of them.</summary>
    Impressions,
    Messages,
    Leads,
}

/// <summary>What a finding of the Overview is about.</summary>
public enum SocialFindingKind
{
    Trend,
    Strategy,
    Underperformance,
    Boost,
    Schedule,
}

/// <summary>How a finding reads at a glance: good news, something to try, or something to look at.</summary>
public enum SocialFindingTone
{
    Good,
    Try,
    Look,
}

/// <summary>Where a finding sends its reader.</summary>
public enum SocialFindingAction
{
    OpenContent,
    OpenPublishing,
    PlanPosts,
    OpenPost,
    BoostPost,
}
