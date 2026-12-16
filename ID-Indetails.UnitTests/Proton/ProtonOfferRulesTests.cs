using ID_Indetails.api.Business.Proton;
using ID_Indetails.api.Enums;
using Shouldly;

namespace ID_Indetails.UnitTests.Proton;

/// <summary>
/// When Proton asks whether it may tell someone something: only about what they haven't been offered lately, a few
/// times a day and never twice in a row, the open project first, and with no figure in the question.
/// </summary>
public class ProtonOfferRulesTests
{
    private static readonly DateTime DayStart = new(2026, 12, 15, 22, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Now = DayStart.AddHours(9);
    private static readonly ProtonOfferLimits Limits = new(MaxPerDay: 3, MinGapMinutes: 30, RememberDays: 7, OpenMinutes: 10);

    private static ProtonSignal Signal(ProtonSignalKind kind, long? project, string? name = null)
        => new(kind, project, name, "design", 1, "Invoice HL-1 for 3,000 USD is 30 days overdue", "rule");

    private static ProtonSignalGroup Group(long project, string name, params ProtonSignalKind[] kinds)
        => new(project, name, "design", kinds.Select(k => Signal(k, project, name)).ToList());

    private static readonly ProtonSignalGroup Villa = Group(1, "Villa Mounir", ProtonSignalKind.OverdueInvoice, ProtonSignalKind.HoursChange);
    private static readonly ProtonSignalGroup Library = Group(2, "Library fit-out", ProtonSignalKind.ProjectOverdue);
    private static readonly ProtonSignalGroup Cafe = Group(3, "Cafe Rawda", ProtonSignalKind.OverdueInvoice);

    private static ProtonPastOffer Past(DateTime at, params string[] items) => new(items, at);

    private static ProtonOfferPlan? Decide(IReadOnlyList<ProtonSignalGroup> groups, IReadOnlyList<ProtonPastOffer> past, long? page = null)
        => ProtonOfferRules.Decide(groups, past, page, Now, DayStart, Limits);

    [Fact]
    public void The_first_offer_of_the_day_covers_everything_and_shows_no_figure()
    {
        var plan = Decide([Villa, Library, Cafe], [])!;
        plan.Moment.ShouldBe(ProtonOfferMoment.DayStart);
        plan.Text.ShouldBe("3 things could use a look today. Want me to go through them?");
        plan.Ask.ShouldBe("What needs my attention today?");
        plan.ProjectId.ShouldBeNull();
        plan.Items.ShouldBe(["p1:overdue_invoice", "p1:hours_change", "p2:project_overdue", "p3:overdue_invoice"]);
        plan.Text.ShouldNotContain("3,000");
    }

    [Fact]
    public void One_thing_is_offered_in_the_singular()
        => Decide([Library], [])!.Text.ShouldBe("One thing could use a look today. Want me to go through it?");

    [Fact]
    public void Nothing_found_means_nothing_offered() => Decide([], []).ShouldBeNull();

    [Fact]
    public void What_was_offered_lately_is_not_offered_again_whatever_the_answer_was()
    {
        var yesterday = Past(Now.AddDays(-1), "p1:overdue_invoice", "p1:hours_change", "p2:project_overdue", "p3:overdue_invoice");
        Decide([Villa, Library, Cafe], [yesterday]).ShouldBeNull();
    }

    [Fact]
    public void The_days_first_offer_says_how_many_are_new()
    {
        var yesterday = Past(Now.AddDays(-1), "p1:overdue_invoice", "p1:hours_change", "p2:project_overdue");
        var plan = Decide([Villa, Library, Cafe], [yesterday])!;
        plan.Moment.ShouldBe(ProtonOfferMoment.DayStart);
        plan.Text.ShouldBe("3 things could use a look today, 1 of them new. Want me to go through them?");
    }

    [Fact]
    public void What_was_offered_is_offered_again_once_it_is_forgotten()
    {
        var longAgo = Past(Now.AddDays(-8), "p2:project_overdue");
        Decide([Library], [longAgo])!.Moment.ShouldBe(ProtonOfferMoment.DayStart);
    }

    [Fact]
    public void A_new_rule_on_a_project_already_offered_is_news()
    {
        var earlier = Past(Now.AddHours(-3), "p1:overdue_invoice", "p2:project_overdue");
        var plan = Decide([Villa, Library], [earlier])!;
        plan.Moment.ShouldBe(ProtonOfferMoment.News);
        plan.ProjectId.ShouldBe(1);
        plan.Text.ShouldBe("2 new things on Villa Mounir could use a look. Want the details?");
        plan.Ask.ShouldBe("What needs attention on Villa Mounir?");
        // the whole project is told, so its older item doesn't come back tomorrow as news
        plan.Items.ShouldBe(["p1:overdue_invoice", "p1:hours_change"]);
    }

    [Fact]
    public void Several_new_things_later_in_the_day_are_offered_together()
    {
        var earlier = Past(Now.AddHours(-3), "p2:project_overdue");
        var plan = Decide([Villa, Library, Cafe], [earlier])!;
        plan.Moment.ShouldBe(ProtonOfferMoment.News);
        plan.ProjectId.ShouldBeNull();
        plan.Text.ShouldBe("2 new things could use a look. Want me to go through them?");
        plan.Items.ShouldBe(["p1:overdue_invoice", "p1:hours_change", "p3:overdue_invoice"]);
    }

    [Fact]
    public void The_project_they_have_open_comes_first()
    {
        var plan = Decide([Villa, Library, Cafe], [], page: 3)!;
        plan.Moment.ShouldBe(ProtonOfferMoment.Page);
        plan.ProjectId.ShouldBe(3);
        plan.Text.ShouldBe("Something on Cafe Rawda could use a look. Want the details?");
        plan.Ask.ShouldBe("What needs attention on Cafe Rawda?");
        plan.Items.ShouldBe(["p3:overdue_invoice"]);
    }

    [Fact]
    public void An_open_project_with_nothing_new_falls_back_to_the_rest()
    {
        var earlier = Past(Now.AddHours(-3), "p3:overdue_invoice");
        var plan = Decide([Library, Cafe], [earlier], page: 3)!;
        plan.Moment.ShouldBe(ProtonOfferMoment.News);
        plan.ProjectId.ShouldBe(2);
    }

    [Fact]
    public void It_never_asks_twice_in_a_row()
    {
        var justNow = Past(Now.AddMinutes(-29), "p2:project_overdue");
        Decide([Villa, Library], [justNow], page: 1).ShouldBeNull();
        Decide([Villa, Library], [Past(Now.AddMinutes(-31), "p2:project_overdue")], page: 1).ShouldNotBeNull();
    }

    [Fact]
    public void It_asks_a_few_times_a_day_at_most()
    {
        ProtonPastOffer[] three = [Past(Now.AddHours(-8), "a"), Past(Now.AddHours(-5), "b"), Past(Now.AddHours(-2), "c")];
        Decide([Villa], three).ShouldBeNull();
        // yesterday's offers don't count toward today's
        ProtonPastOffer[] spread = [Past(DayStart.AddHours(-3), "a"), Past(Now.AddHours(-5), "b"), Past(Now.AddHours(-2), "c")];
        Decide([Villa], spread)!.Moment.ShouldBe(ProtonOfferMoment.News);
    }

    [Fact]
    public void Something_about_a_whole_business_has_its_own_key_and_no_project()
    {
        var notLogging = new ProtonSignalGroup(null, null, "design", [Signal(ProtonSignalKind.NotLogging, null)]);
        var plan = Decide([notLogging], [Past(Now.AddHours(-3), "x")])!;
        plan.ProjectId.ShouldBeNull();
        plan.Items.ShouldBe(["d:design:not_logging"]);
        plan.Text.ShouldBe("Something new could use a look. Want me to go through it?");
    }

    [Fact]
    public void A_very_long_project_name_is_cut_to_fit()
    {
        var plan = Decide([Group(9, new string('x', 400), ProtonSignalKind.Idle)], [], page: 9)!;
        plan.Text.Length.ShouldBeLessThanOrEqualTo(ProtonOfferRules.MaxTextLength);
        plan.Ask.Length.ShouldBeLessThanOrEqualTo(ProtonOfferRules.MaxTextLength);
    }

    [Fact]
    public void An_unanswered_offer_stays_the_one_showing_for_a_while()
    {
        ProtonOfferRules.StillOpen(Now.AddMinutes(-9), Now, Limits).ShouldBeTrue();
        ProtonOfferRules.StillOpen(Now.AddMinutes(-10), Now, Limits).ShouldBeFalse();
    }

    [Fact]
    public void Items_survive_being_stored()
        => ProtonOfferRules.Split(ProtonOfferRules.Join(["p1:overdue_invoice", "d:design:not_logging"])).ShouldBe(["p1:overdue_invoice", "d:design:not_logging"]);
}
