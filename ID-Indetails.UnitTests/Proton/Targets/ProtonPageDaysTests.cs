using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Proton.Ui;
using ID_Indetails.api.Proton.Ui.Targets;
using Shouldly;

namespace ID_Indetails.UnitTests.Proton.Targets;

/// <summary>The days a page's figures open on (26 December 2026): what counts as a period, and what the page can't show.</summary>
public class ProtonPageDaysTests
{
    private static readonly DateOnly Today = new(2026, 12, 26);
    private static readonly ProtonPageDays Any = new();

    private static DateOnly? Day(string? day) => day is null ? null : DateOnly.Parse(day, System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>A period still running ends today, as the pages end it; a finished one keeps its last day.</summary>
    [Theory]
    [InlineData(2026, 11, null, null, "2026-11-01", "2026-11-30")]
    [InlineData(2028, 2, null, null, null, null)]
    [InlineData(2024, 2, null, null, "2024-02-01", "2024-02-29")]
    [InlineData(2026, 12, null, null, "2026-12-01", "2026-12-26")]
    [InlineData(2025, null, null, null, "2025-01-01", "2025-12-31")]
    [InlineData(2026, null, null, null, "2026-01-01", "2026-12-26")]
    [InlineData(null, null, "2026-10-05", "2026-10-11", "2026-10-05", "2026-10-11")]
    [InlineData(null, null, "2026-12-20", null, "2026-12-20", "2026-12-26")]
    [InlineData(null, null, "2026-12-20", "2026-12-31", "2026-12-20", "2026-12-26")]
    [InlineData(null, null, "2026-12-26", "2026-12-26", "2026-12-26", "2026-12-26")]
    public void A_period_becomes_the_days_the_page_shows(int? year, int? month, string? from, string? to, string? start, string? end)
    {
        if (start is null)
        {
            Should.Throw<ProtonToolInputException>(() => Any.Resolve(year, month, Day(from), Day(to), Today)).Message.ShouldContain("hasn't started");
            return;
        }

        Any.Resolve(year, month, Day(from), Day(to), Today).ShouldBe((Day(start)!.Value, Day(end)!.Value));
    }

    [Fact]
    public void No_period_asked_for_is_none() => Any.Resolve(null, null, null, null, Today).ShouldBeNull();

    [Theory]
    [InlineData(null, 11, null, null, "month's year")]
    [InlineData(2026, 13, null, null, "isn't a year and month")]
    [InlineData(1999, 1, null, null, "isn't a year and month")]
    [InlineData(int.MaxValue, null, null, null, "isn't a year and month")]
    [InlineData(2026, 11, "2026-11-01", null, "not both")]
    [InlineData(null, null, null, "2026-11-30", "first day")]
    [InlineData(null, null, "2026-11-30", "2026-11-01", "ends before it starts")]
    [InlineData(null, null, "2026-12-27", null, "hasn't started")]
    [InlineData(null, null, "1999-12-31", "2026-11-01", "goes back to 2000-01-01")]
    public void What_isnt_a_period_is_refused_with_what_is_wrong(int? year, int? month, string? from, string? to, string says)
        => Should.Throw<ProtonToolInputException>(() => Any.Resolve(year, month, Day(from), Day(to), Today)).Message.ShouldContain(says);

    /// <summary>The page's own limits, both ends counted: a day more than it shows at once, or before its first, is refused.</summary>
    [Fact]
    public void A_pages_limits_are_its_endpoints()
    {
        var week = new ProtonPageDays(new DateOnly(2026, 1, 1), 7);
        week.Resolve(null, null, new DateOnly(2026, 3, 1), new DateOnly(2026, 3, 7), Today).ShouldNotBeNull();
        Should.Throw<ProtonToolInputException>(() => week.Resolve(null, null, new DateOnly(2026, 3, 1), new DateOnly(2026, 3, 8), Today))
            .Message.ShouldContain("at most 7 days");
        Should.Throw<ProtonToolInputException>(() => week.Resolve(null, null, new DateOnly(2025, 12, 31), new DateOnly(2026, 1, 2), Today))
            .Message.ShouldContain("2026-01-01");

        // what the website's and the social figures cover in one go is a leap year
        ProtonTargets.Pages[ProtonPage.WebsiteAnalytics].Days!.Resolve(2024, null, null, null, Today).ShouldBe((new DateOnly(2024, 1, 1), new DateOnly(2024, 12, 31)));
        ProtonTargets.Pages[ProtonPage.SocialAnalytics].Days!.Resolve(2024, null, null, null, Today).ShouldNotBeNull();
    }

    /// <summary>A tab named as an exception to its page's period is one the page has, and never both kinds at once.</summary>
    [Fact]
    public void The_tabs_that_dont_follow_a_pages_period_are_its_own()
    {
        foreach (var (page, spec) in ProtonTargets.Pages.Where(p => p.Value.Days is not null))
        {
            var days = spec.Days!;
            days.ByMonth.Concat(days.Standing).ShouldBeSubsetOf(spec.Tabs.Keys, page.ToString());
            days.ByMonth.ShouldAllBe(tab => !days.Standing.Contains(tab));
        }
    }

    [Fact]
    public void The_pages_with_figures_say_they_take_a_period()
    {
        var glossary = ProtonTargets.PageGlossary(ProtonReach.Everything);
        glossary.ShouldContain("project_id, person_id, a period (utilization: one year and month)");
        glossary.ShouldContain("a period (billing/insights: none)");
    }
}
