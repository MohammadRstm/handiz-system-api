using ID_Indetails.api.Business.Finance;

namespace ID_Indetails.api.Business.Projects;

/// <summary>What two projects can be told to be alike by. Only what is recorded on both is compared.</summary>
public enum ProjectAttribute
{
    Type,
    Area,
    Price,
    Duration,
}

/// <summary>
/// Comparing projects like for like:
/// <list type="bullet">
/// <item>a running project's hours and cost are only part of what it will take, so they are set beside a finished
/// one's where it is heading: so far ÷ progress, the same straight line the app projects cost by
/// (<see cref="ProjectFinance"/>), and only once it is 5% along;</item>
/// <item>similar projects are those with something recorded in common: the same type, or a size, price or planned duration from
/// half to twice. Type and size say more than the rest. What isn't recorded is said, never
/// guessed from a title.</item>
/// </list>
/// </summary>
public static class ProjectComparison
{
    /// <summary>From half to twice is near enough to compare.</summary>
    public const decimal Nearness = 2m;

    public const int MaxPeers = 5;

    /// <summary>A figure projected from less progress than this is rough.</summary>
    public const int FirmProgress = 50;

    /// <param name="Months">From its start to its target date; null without one.</param>
    public sealed record Profile(long ProjectId, string? Type, decimal? AreaM2, decimal? Price, decimal? Months);

    /// <param name="AlikeBy">What the two have in common, by the rules above.</param>
    public sealed record Peer(long ProjectId, IReadOnlyList<ProjectAttribute> AlikeBy);

    /// <summary>What it will have taken when done: as recorded once it is, so far ÷ progress before; null too early to say.</summary>
    public static decimal? AtCompletion(decimal soFar, int progressPct, bool done)
        => done ? soFar : progressPct >= ProjectFinance.MinProgressForMargin ? soFar * 100m / progressPct : null;

    /// <summary>
    /// The projects most like one, best first. One with a type is compared with its type where others have it;
    /// otherwise a project needs its size or price near the other's. A like duration alone doesn't make two projects
    /// alike, it only ranks them.
    /// </summary>
    public static IReadOnlyList<Peer> PeersOf(Profile subject, IEnumerable<Profile> others)
    {
        var candidates = others
            .Where(o => o.ProjectId != subject.ProjectId)
            .Select(o => (Other: o, Alike: AlikeBy(subject, o)))
            .ToList();
        var sameType = candidates.Where(c => c.Alike.Contains(ProjectAttribute.Type)).ToList();
        return (sameType.Count > 0 ? sameType : candidates.Where(c => c.Alike.Contains(ProjectAttribute.Area) || c.Alike.Contains(ProjectAttribute.Price)))
            .OrderByDescending(c => c.Alike.Contains(ProjectAttribute.Area))
            .ThenByDescending(c => c.Alike.Count)
            .ThenBy(c => Distance(subject.Price, c.Other.Price))
            .ThenBy(c => c.Other.ProjectId)
            .Take(MaxPeers)
            .Select(c => new Peer(c.Other.ProjectId, c.Alike))
            .ToList();
    }

    /// <summary>What isn't recorded on a project, so nothing could be compared by it.</summary>
    public static IReadOnlyList<ProjectAttribute> NotRecorded(Profile p)
        => new (ProjectAttribute Attribute, bool Known)[]
            {
                (ProjectAttribute.Type, p.Type is not null),
                (ProjectAttribute.Area, p.AreaM2 is > 0),
                (ProjectAttribute.Price, p.Price is > 0),
                (ProjectAttribute.Duration, p.Months is > 0),
            }
            .Where(a => !a.Known)
            .Select(a => a.Attribute)
            .ToList();

    /// <summary>The middle value; the mean of the two middle ones for an even count; null for none.</summary>
    public static decimal? Median(IEnumerable<decimal?> values)
    {
        var known = values.OfType<decimal>().Order().ToList();
        return known.Count == 0 ? null
            : known.Count % 2 == 1 ? known[known.Count / 2]
            : (known[known.Count / 2 - 1] + known[known.Count / 2]) / 2;
    }

    private static List<ProjectAttribute> AlikeBy(Profile a, Profile b)
    {
        var alike = new List<ProjectAttribute>();
        if (a.Type is not null && string.Equals(a.Type, b.Type, StringComparison.OrdinalIgnoreCase))
        {
            alike.Add(ProjectAttribute.Type);
        }

        if (Near(a.AreaM2, b.AreaM2))
        {
            alike.Add(ProjectAttribute.Area);
        }

        if (Near(a.Price, b.Price))
        {
            alike.Add(ProjectAttribute.Price);
        }

        if (Near(a.Months, b.Months))
        {
            alike.Add(ProjectAttribute.Duration);
        }

        return alike;
    }

    private static bool Near(decimal? a, decimal? b) => a is > 0 && b is > 0 && Ratio(a.Value, b.Value) <= Nearness;

    private static decimal Distance(decimal? a, decimal? b) => a is > 0 && b is > 0 ? Ratio(a.Value, b.Value) : decimal.MaxValue;

    private static decimal Ratio(decimal a, decimal b) => a > b ? a / b : b / a;
}
