using ID_Indetails.api.Business.Reports;
using ID_Indetails.api.Enums;
using Shouldly;
using static ID_Indetails.api.Business.Reports.WorkloadRules;

namespace ID_Indetails.UnitTests.Business;

public class WorkloadRulesTests
{
    private const int Hour = 60;

    /// <summary>The defaults in configuration (Proton:Insights): 12h, 3, 2, 4, 4, 3, 80%, 3 days.</summary>
    private static readonly Thresholds T = new(
        OvertimeHours: 12, DueRequirements: 3, DueProjects: 2, SpreadProjects: 4, ManySites: 4, Sites: 3, RoomPacePct: 80, AwayWorkingDays: 3);

    private static readonly Away LongAway = new(new DateOnly(2026, 12, 21), new DateOnly(2026, 12, 25), 5);

    /// <summary>A Design employee on pace with two projects and nothing due: steady.</summary>
    private static DesignFacts Steady() => new(
        Logged: 150 * Hour, Available: 160 * Hour, Overtime: 0, ProjectsWorked: 2,
        OverdueRequirements: 0, DueRequirements: 0, ProjectsDue: 0, Away: null);

    [Fact]
    public void Overtime_at_the_threshold_is_a_hard_sign_and_overloaded_on_its_own()
    {
        var reading = Design(Steady() with { Overtime = 12 * Hour }, T);

        reading.Level.ShouldBe(WorkloadLevel.Overloaded);
        var sign = reading.Signs.ShouldHaveSingleItem();
        sign.Kind.ShouldBe(WorkloadSignKind.Overtime);
        sign.Hard.ShouldBeTrue();
        sign.Fact.ShouldBe("12h of overtime in the last 4 weeks.");
        sign.Rule.ShouldBe(OvertimeRule(T));
        reading.Room.ShouldBeEmpty();
    }

    [Fact]
    public void Overtime_just_under_the_threshold_is_no_sign()
    {
        var reading = Design(Steady() with { Overtime = 12 * Hour - 1 }, T);

        reading.Signs.ShouldBeEmpty();
        reading.Level.ShouldBe(WorkloadLevel.Steady);
    }

    [Fact]
    public void One_soft_sign_is_busy_and_two_are_overloaded()
    {
        var spread = Design(Steady() with { ProjectsWorked = 4 }, T);
        spread.Level.ShouldBe(WorkloadLevel.Busy);
        spread.Signs.ShouldHaveSingleItem().Kind.ShouldBe(WorkloadSignKind.Spread);
        spread.Signs[0].Fact.ShouldBe("Worked on 4 open projects in the last 2 weeks.");

        var spreadAndOverdue = Design(Steady() with { ProjectsWorked = 4, OverdueRequirements = 1 }, T);
        spreadAndOverdue.Level.ShouldBe(WorkloadLevel.Overloaded);
        spreadAndOverdue.Signs.Select(s => s.Kind).ShouldBe([WorkloadSignKind.Overdue, WorkloadSignKind.Spread], ignoreOrder: true);
    }

    [Fact]
    public void Spread_counts_from_its_threshold()
    {
        Design(Steady() with { ProjectsWorked = 3 }, T).Signs.ShouldBeEmpty();
        Design(Steady() with { ProjectsWorked = 4 }, T).Signs.ShouldHaveSingleItem().Kind.ShouldBe(WorkloadSignKind.Spread);
    }

    [Fact]
    public void Any_overdue_requirement_is_a_sign()
    {
        var one = Design(Steady() with { OverdueRequirements = 1 }, T);
        one.Level.ShouldBe(WorkloadLevel.Busy);
        one.Signs.ShouldHaveSingleItem().Fact.ShouldBe("One requirement assigned to them is past its deadline.");

        Design(Steady() with { OverdueRequirements = 3 }, T).Signs.ShouldHaveSingleItem().Fact
            .ShouldBe("3 requirements assigned to them are past their deadline.");
    }

    [Fact]
    public void Deadlines_ahead_are_a_sign_from_either_threshold()
    {
        Design(Steady() with { DueRequirements = 2 }, T).Signs.ShouldBeEmpty();
        Design(Steady() with { ProjectsDue = 1 }, T).Signs.ShouldBeEmpty();

        var requirements = Design(Steady() with { DueRequirements = 3 }, T).Signs.ShouldHaveSingleItem();
        requirements.Kind.ShouldBe(WorkloadSignKind.DueSoon);
        requirements.Fact.ShouldBe("3 requirements due in the next 2 weeks or overdue.");
        requirements.Rule.ShouldBe(DueRule(T, "projects"));

        var projects = Design(Steady() with { DueRequirements = 1, ProjectsDue = 2 }, T).Signs.ShouldHaveSingleItem();
        projects.Fact.ShouldBe("1 requirement and 2 of their projects due in the next 2 weeks or overdue.");
    }

    [Fact]
    public void Hard_signs_come_first()
    {
        var reading = Design(Steady() with { Overtime = 20 * Hour, ProjectsWorked = 5, OverdueRequirements = 2 }, T);

        reading.Level.ShouldBe(WorkloadLevel.Overloaded);
        reading.Signs[0].Kind.ShouldBe(WorkloadSignKind.Overtime);
        reading.Signs.Count.ShouldBe(3);
    }

    [Fact]
    public void Pace_is_logged_over_available_to_4_places()
    {
        Design(Steady() with { Logged = 100 * Hour, Available = 300 * Hour }, T).Pace.ShouldBe(0.3333m);
        Design(Steady(), T).Pace.ShouldBe(0.9375m);
    }

    [Fact]
    public void Logging_under_the_pace_threshold_with_no_sign_has_room()
    {
        var reading = Design(Steady() with { Logged = 120 * Hour, Available = 160 * Hour }, T);

        reading.Level.ShouldBe(WorkloadLevel.HasRoom);
        var room = reading.Room.ShouldHaveSingleItem();
        room.Kind.ShouldBe(WorkloadSignKind.UnderHours);
        room.Fact.ShouldBe("Logged 120h of the 160h there were to log in the last 4 weeks (75%).");
        room.Rule.ShouldBe(UnderHoursRule(T));
    }

    [Fact]
    public void Logging_at_the_pace_threshold_is_not_room()
    {
        Design(Steady() with { Logged = 128 * Hour, Available = 160 * Hour }, T).Level.ShouldBe(WorkloadLevel.Steady);
    }

    [Fact]
    public void At_most_one_project_and_nothing_due_has_room()
    {
        var none = Design(Steady() with { ProjectsWorked = 0 }, T);
        none.Level.ShouldBe(WorkloadLevel.HasRoom);
        none.Room.ShouldHaveSingleItem().Fact.ShouldBe("No open project worked on in the last 2 weeks, and nothing due in the next 2.");

        var one = Design(Steady() with { ProjectsWorked = 1 }, T);
        one.Room.ShouldHaveSingleItem().Kind.ShouldBe(WorkloadSignKind.FewCommitments);

        // one requirement due is no sign, but it is something due
        Design(Steady() with { ProjectsWorked = 1, DueRequirements = 1 }, T).Level.ShouldBe(WorkloadLevel.Steady);
    }

    [Fact]
    public void Both_kinds_of_room_are_shown_together()
    {
        var reading = Design(Steady() with { Logged = 60 * Hour, ProjectsWorked = 1 }, T);

        reading.Room.Select(r => r.Kind).ShouldBe([WorkloadSignKind.UnderHours, WorkloadSignKind.FewCommitments]);
    }

    [Fact]
    public void A_sign_holds_room_back()
    {
        var reading = Design(Steady() with { Logged = 60 * Hour, ProjectsWorked = 1, OverdueRequirements = 1 }, T);

        reading.Level.ShouldBe(WorkloadLevel.Busy);
        reading.Room.ShouldBeEmpty();
    }

    [Fact]
    public void Someone_away_long_enough_soon_never_has_room()
    {
        var reading = Design(Steady() with { Logged = 60 * Hour, ProjectsWorked = 0, Away = LongAway }, T);

        reading.Level.ShouldBe(WorkloadLevel.Steady);
        reading.Room.ShouldBeEmpty();
        reading.AwayHoldsRoom.ShouldBeTrue();
        var caveat = reading.Caveats.ShouldHaveSingleItem();
        caveat.Kind.ShouldBe(WorkloadSignKind.Away);
        caveat.Fact.ShouldBe("Off 5 working days in the next 2 weeks (21 Dec to 25 Dec).");
        caveat.Rule.ShouldBe(AwayRule(T));
    }

    [Fact]
    public void A_short_time_off_holds_nothing_back()
    {
        var reading = Design(Steady() with { ProjectsWorked = 0, Away = LongAway with { WorkingDays = 2 } }, T);

        reading.Level.ShouldBe(WorkloadLevel.HasRoom);
        reading.Caveats.ShouldBeEmpty();
        reading.AwayHoldsRoom.ShouldBeFalse();
    }

    [Fact]
    public void Being_away_never_makes_anyone_overloaded()
    {
        Design(Steady() with { Away = LongAway }, T).Signs.ShouldBeEmpty();
    }

    [Fact]
    public void Too_few_hours_to_read_have_no_pace_and_say_so()
    {
        var reading = Design(Steady() with { Logged = 0, Available = 39 * Hour, ProjectsWorked = 2 }, T);

        reading.Pace.ShouldBeNull();
        reading.Level.ShouldBe(WorkloadLevel.Steady);
        var caveat = reading.Caveats.ShouldHaveSingleItem();
        caveat.Kind.ShouldBe(WorkloadSignKind.LimitedHistory);
        caveat.Fact.ShouldBe("Only 39h to log in the last 4 weeks.");

        // the hours say nothing, but few commitments still show room
        Design(Steady() with { Logged = 0, Available = 39 * Hour, ProjectsWorked = 0 }, T).Level.ShouldBe(WorkloadLevel.HasRoom);
        Design(Steady() with { Available = 40 * Hour, Logged = 40 * Hour }, T).Pace.ShouldBe(1m);
    }

    [Fact]
    public void Site_staff_are_read_from_their_active_sites()
    {
        Site(new SiteFacts(2, 0, 0, 0, null), T).Level.ShouldBe(WorkloadLevel.Steady);

        var three = Site(new SiteFacts(3, 0, 0, 0, null), T);
        three.Level.ShouldBe(WorkloadLevel.Busy);
        three.Signs.ShouldHaveSingleItem().Kind.ShouldBe(WorkloadSignKind.Sites);
        three.Signs[0].Fact.ShouldBe("Oversees 3 active sites.");

        var four = Site(new SiteFacts(4, 0, 0, 0, null), T);
        four.Level.ShouldBe(WorkloadLevel.Overloaded);
        var sign = four.Signs.ShouldHaveSingleItem();
        sign.Kind.ShouldBe(WorkloadSignKind.ManySites);
        sign.Hard.ShouldBeTrue();
        four.Pace.ShouldBeNull();
    }

    [Fact]
    public void Site_staff_deadlines_count_their_sites()
    {
        var reading = Site(new SiteFacts(2, 0, 0, 2, null), T);

        reading.Level.ShouldBe(WorkloadLevel.Busy);
        var sign = reading.Signs.ShouldHaveSingleItem();
        sign.Fact.ShouldBe("2 of their sites due in the next 2 weeks or overdue.");
        sign.Rule.ShouldBe(DueRule(T, "sites"));
    }

    [Fact]
    public void Site_staff_with_at_most_one_site_and_nothing_due_have_room()
    {
        Site(new SiteFacts(0, 0, 0, 0, null), T).Room.ShouldHaveSingleItem().Fact.ShouldBe("No active site, and nothing due in the next 2 weeks.");
        Site(new SiteFacts(1, 0, 0, 0, null), T).Level.ShouldBe(WorkloadLevel.HasRoom);
        Site(new SiteFacts(1, 0, 0, 1, null), T).Level.ShouldBe(WorkloadLevel.Steady);
        Site(new SiteFacts(1, 0, 0, 0, LongAway), T).Level.ShouldBe(WorkloadLevel.Steady);
    }

    [Fact]
    public void Ranks_put_room_first_then_fewer_signs_then_not_away_then_the_lowest_pace()
    {
        var overloaded = Design(Steady() with { Overtime = 20 * Hour }, T);
        var busy = Design(Steady() with { ProjectsWorked = 4 }, T);
        var steadyAway = Design(Steady() with { Logged = 60 * Hour, ProjectsWorked = 0, Away = LongAway }, T);
        var steady = Design(Steady(), T);
        var slower = Design(Steady() with { Logged = 100 * Hour, ProjectsWorked = 0 }, T);
        var roomy = Design(Steady() with { Logged = 130 * Hour, ProjectsWorked = 0 }, T);

        var ranks = RoomRanks([(1, "Overloaded", overloaded), (2, "Busy", busy), (3, "Away", steadyAway), (4, "Steady", steady), (5, "Roomy", roomy), (6, "Slower", slower)]);

        ranks[6].ShouldBe(1); // has room, the lowest pace
        ranks[5].ShouldBe(2);
        ranks[4].ShouldBe(3); // steady before steady but away
        ranks[3].ShouldBe(4);
        ranks[2].ShouldBe(5);
        ranks[1].ShouldBe(6);
    }

    [Fact]
    public void Ranks_without_a_pace_come_after_those_with_one_and_then_by_what_is_due()
    {
        var site = Site(new SiteFacts(2, 0, 0, 0, null), T);
        var siteWithDue = Site(new SiteFacts(2, 0, 1, 0, null), T);
        var siteFewer = Site(new SiteFacts(1, 0, 1, 0, null), T);
        var steady = Design(Steady(), T);

        var ranks = RoomRanks([(1, "Site", site), (2, "Due", siteWithDue), (3, "Fewer", siteFewer), (4, "Design", steady)]);

        ranks[4].ShouldBe(1);
        ranks[1].ShouldBe(2);
        ranks[3].ShouldBe(3); // as much due, fewer sites
        ranks[2].ShouldBe(4);
    }

    [Fact]
    public void Ties_go_by_name()
    {
        var steady = Design(Steady(), T);

        var ranks = RoomRanks([(1, "zeina", steady), (2, "Ali", steady)]);

        ranks[2].ShouldBe(1);
        ranks[1].ShouldBe(2);
    }

    [Fact]
    public void Hours_are_whole_or_to_one_decimal()
    {
        WorkloadRules.Hours(18 * Hour).ShouldBe("18h");
        WorkloadRules.Hours(7 * Hour + 30).ShouldBe("7.5h");
        WorkloadRules.Hours(10).ShouldBe("0.2h");
    }

    [Fact]
    public void The_rules_say_their_thresholds()
    {
        OvertimeRule(T).ShouldStartWith("12h or more of overtime");
        DueRule(T, "projects").ShouldBe("3 or more of their requirements due in the next 2 weeks, or 2 or more of their projects due in the next 2 weeks or overdue");
        SpreadRule(T).ShouldStartWith("4 or more open projects");
        ManySitesRule(T).ShouldStartWith("4 or more active sites");
        SitesRule(T).ShouldBe("3 or more active sites");
        UnderHoursRule(T).ShouldContain("under 80%");
        AwayRule(T).ShouldStartWith("off 3 or more working days");
    }
}
