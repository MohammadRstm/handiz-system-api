using System.Text.Json;
using ID_Indetails.api.Enums;

namespace ID_Indetails.api.Business.Proton;

/// <summary>How often Proton may raise its hand, and for how long something it offered counts as told (Proton:Offers).</summary>
public sealed record ProtonOfferLimits(int MaxPerDay, int MinGapMinutes, int RememberDays, int OpenMinutes);

/// <summary>An offer Proton made a person before: what it covered and when.</summary>
public sealed record ProtonPastOffer(IReadOnlyCollection<string> Items, DateTime CreatedAt);

/// <summary>An offer to make now.</summary>
/// <param name="ProjectId">The one project it is about, when it is about one.</param>
/// <param name="Items">The item keys it covers: told from now on.</param>
/// <param name="Text">The question shown to the person.</param>
/// <param name="Ask">What is asked of Proton when they say yes.</param>
public sealed record ProtonOfferPlan(ProtonOfferMoment Moment, long? ProjectId, IReadOnlyList<string> Items, string Text, string Ask);

/// <summary>
/// When Proton asks a person whether it may tell them something (decided 15 December 2026: it never speaks first, it
/// asks first). It asks only about what the attention rules found for that person and they haven't been offered
/// lately; a few times a day at most, never twice in a row; and the question names a project at most, never a figure,
/// so nothing is shown before they say yes.
/// </summary>
public static class ProtonOfferRules
{
    public const int MaxTextLength = 300;

    /// <summary>The longest project name written out in an offer; a longer one is cut.</summary>
    private const int MaxNameLength = 80;

    /// <summary>What one fired rule on one record is called in an offer's items: <c>p12:overdue_invoice</c>, <c>d:design:not_logging</c>.</summary>
    public static string ItemKey(ProtonSignal signal)
    {
        var kind = JsonNamingPolicy.SnakeCaseLower.ConvertName(signal.Kind.ToString());
        return signal.ProjectId is { } id ? $"p{id}:{kind}" : $"d:{signal.Domain}:{kind}";
    }

    public static string Join(IEnumerable<string> items) => string.Join(',', items);

    public static IReadOnlyCollection<string> Split(string items) => items.Split(',', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>An offer nobody answered is still the one showing for this long; after that it counts as ignored.</summary>
    public static bool StillOpen(DateTime createdAt, DateTime now, ProtonOfferLimits limits) => now - createdAt < TimeSpan.FromMinutes(limits.OpenMinutes);

    /// <summary>
    /// The offer to make now, or none.
    /// </summary>
    /// <param name="groups">Everything the attention rules found for the person, most pressing first.</param>
    /// <param name="past">Their offers of the last <see cref="ProtonOfferLimits.RememberDays"/> days, whatever they answered.</param>
    /// <param name="pageProjectId">The project they have open, when they have one open.</param>
    /// <param name="dayStartUtc">When the company's day started.</param>
    public static ProtonOfferPlan? Decide(
        IReadOnlyList<ProtonSignalGroup> groups,
        IReadOnlyList<ProtonPastOffer> past,
        long? pageProjectId,
        DateTime now,
        DateTime dayStartUtc,
        ProtonOfferLimits limits)
    {
        var today = past.Count(o => o.CreatedAt >= dayStartUtc);
        if (today >= limits.MaxPerDay || past.Any(o => now - o.CreatedAt < TimeSpan.FromMinutes(limits.MinGapMinutes)))
        {
            return null;
        }

        var told = past
            .Where(o => now - o.CreatedAt < TimeSpan.FromDays(limits.RememberDays))
            .SelectMany(o => o.Items)
            .ToHashSet(StringComparer.Ordinal);
        bool Untold(ProtonSignalGroup g) => g.Signals.Any(s => !told.Contains(ItemKey(s)));

        // the project in front of them comes first: that is where the offer is most useful
        if (pageProjectId is { } open && groups.FirstOrDefault(g => g.ProjectId == open) is { } here && Untold(here))
        {
            return About(ProtonOfferMoment.Page, here, news: false);
        }

        var fresh = groups.Where(Untold).ToList();
        if (fresh.Count == 0)
        {
            return null;
        }

        if (today == 0)
        {
            var count = groups.Count;
            var some = fresh.Count < count ? $", {fresh.Count} of them new" : "";
            var text = count == 1
                ? "One thing could use a look today. Want me to go through it?"
                : $"{count} things could use a look today{some}. Want me to go through them?";
            return new ProtonOfferPlan(ProtonOfferMoment.DayStart, null, Keys(groups), text, "What needs my attention today?");
        }

        if (fresh is [{ ProjectId: not null } one])
        {
            return About(ProtonOfferMoment.News, one, news: true);
        }

        var news = fresh.Count == 1
            ? "Something new could use a look. Want me to go through it?"
            : $"{fresh.Count} new things could use a look. Want me to go through them?";
        return new ProtonOfferPlan(ProtonOfferMoment.News, null, Keys(fresh), news, "What needs my attention today?");
    }

    private static ProtonOfferPlan About(ProtonOfferMoment moment, ProtonSignalGroup group, bool news)
    {
        var name = Name(group);
        var what = group.Signals.Count == 1
            ? news ? "Something new" : "Something"
            : news ? $"{group.Signals.Count} new things" : $"{group.Signals.Count} things";
        return new ProtonOfferPlan(moment, group.ProjectId, Keys([group]),
            $"{what} on {name} could use a look. Want the details?", $"What needs attention on {name}?");
    }

    private static string Name(ProtonSignalGroup group)
    {
        var name = group.ProjectName is { Length: > 0 } n ? n : "this project";
        return name.Length <= MaxNameLength ? name : name[..MaxNameLength].TrimEnd() + "…";
    }

    private static List<string> Keys(IEnumerable<ProtonSignalGroup> groups)
        => groups.SelectMany(g => g.Signals).Select(ItemKey).Distinct(StringComparer.Ordinal).ToList();
}
