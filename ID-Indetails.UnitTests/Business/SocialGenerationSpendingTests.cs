using ID_Indetails.api.Business.Social;
using ID_Indetails.api.Enums;
using Shouldly;

namespace ID_Indetails.UnitTests.Business;

public class SocialGenerationSpendingTests
{
    private static readonly DateOnly November = new(2026, 11, 1);
    private static readonly DateOnly December = new(2026, 12, 1);

    private static SocialGenerationSpend Job(
        SocialGenerationStatus status,
        decimal estimate,
        decimal cost,
        SocialGenerationKind kind = SocialGenerationKind.Animate,
        long by = 1,
        string name = "Rana Haddad",
        bool byProton = false,
        long? run = null,
        DateOnly? month = null)
        => new(0, kind, status, by, name, byProton, run, month ?? December, estimate, cost);

    [Fact]
    public void A_job_takes_its_charge_once_ended_and_its_estimate_while_open()
    {
        SocialGenerationSpending.Used(Job(SocialGenerationStatus.Queued, 0.5m, 0)).ShouldBe(0.5m);
        SocialGenerationSpending.Used(Job(SocialGenerationStatus.Running, 0.5m, 0)).ShouldBe(0.5m);
        SocialGenerationSpending.Used(Job(SocialGenerationStatus.Done, 0.5m, 0.5m)).ShouldBe(0.5m);
        // failed and refused jobs cost nothing, unless one was given up on and kept its estimate
        SocialGenerationSpending.Used(Job(SocialGenerationStatus.Failed, 0.5m, 0)).ShouldBe(0m);
        SocialGenerationSpending.Used(Job(SocialGenerationStatus.Refused, 0.5m, 0)).ShouldBe(0m);
        SocialGenerationSpending.Used(Job(SocialGenerationStatus.Failed, 0.5m, 0.5m)).ShouldBe(0.5m);
    }

    [Fact]
    public void The_cap_in_force_is_the_newest_set_from_that_month_or_before_else_the_configured_one()
    {
        var settings = new List<SocialGenerationCapSetting>
        {
            new(1, November, 80m),
            new(2, December, 30m),
            // set again the same month: the later one wins
            new(3, December, 40m),
        };

        SocialGenerationSpending.CapOf(new DateOnly(2026, 10, 1), settings, 50m).ShouldBe(50m);
        SocialGenerationSpending.CapOf(November, settings, 50m).ShouldBe(80m);
        SocialGenerationSpending.CapOf(December, settings, 50m).ShouldBe(40m);
        // it stays until it is set again
        SocialGenerationSpending.CapOf(new DateOnly(2027, 3, 1), settings, 50m).ShouldBe(40m);
        SocialGenerationSpending.CapOf(December, [], 50m).ShouldBe(50m);
    }

    [Theory]
    [InlineData(0, 50, 0)]
    [InlineData(12.5, 50, 25)]
    [InlineData(49.99, 50, 99)]
    [InlineData(60, 50, 100)]
    [InlineData(0, 0, 0)]
    [InlineData(0.1, 0, 100)]
    public void How_much_of_the_cap_is_used(decimal used, decimal cap, int pct)
        => SocialGenerationSpending.UsedPct(used, cap).ShouldBe(pct);

    [Fact]
    public void What_is_left_is_never_below_zero()
    {
        SocialGenerationSpending.Remaining(20m, 50m).ShouldBe(30m);
        SocialGenerationSpending.Remaining(60m, 50m).ShouldBe(0m);
    }

    [Fact]
    public void A_job_is_by_hand_by_proton_or_by_a_plan_run()
    {
        SocialGenerationSpending.SourceOf(byProton: false, planRunId: null).ShouldBe(SocialGenerationSource.ByHand);
        SocialGenerationSpending.SourceOf(byProton: true, planRunId: null).ShouldBe(SocialGenerationSource.Proton);
        SocialGenerationSpending.SourceOf(byProton: true, planRunId: 7).ShouldBe(SocialGenerationSource.PlanRun);
    }

    [Fact]
    public void The_month_breaks_down_by_kind_who_asked_person_and_plan_run()
    {
        var jobs = new List<SocialGenerationSpend>
        {
            Job(SocialGenerationStatus.Done, 0.4m, 0.4m, SocialGenerationKind.Animate, by: 1, name: "Rana"),
            Job(SocialGenerationStatus.Running, 0.8m, 0, SocialGenerationKind.Transition, by: 1, name: "Rana", byProton: true),
            Job(SocialGenerationStatus.Done, 0.1m, 0.1m, SocialGenerationKind.Relight, by: 2, name: "Karim", byProton: true, run: 9),
            Job(SocialGenerationStatus.Queued, 0.4m, 0, SocialGenerationKind.Animate, by: 2, name: "Karim", byProton: true, run: 9),
            Job(SocialGenerationStatus.Refused, 0.1m, 0, SocialGenerationKind.Stage, by: 2, name: "Karim"),
        };

        SocialGenerationSpending.Total(jobs).ShouldBe(new SpendTotal(5, 1.7m));

        var byKind = SocialGenerationSpending.ByKind(jobs);
        // the costliest first, a tie in the kinds' own order
        byKind.Select(k => k.Kind).ShouldBe([SocialGenerationKind.Animate, SocialGenerationKind.Transition, SocialGenerationKind.Relight, SocialGenerationKind.Stage]);
        byKind.Single(k => k.Kind == SocialGenerationKind.Animate).Total.ShouldBe(new SpendTotal(2, 0.8m));
        byKind.Single(k => k.Kind == SocialGenerationKind.Stage).Total.ShouldBe(new SpendTotal(1, 0m));

        SocialGenerationSpending.BySource(jobs).ShouldBe(
        [
            (SocialGenerationSource.ByHand, new SpendTotal(2, 0.4m)),
            (SocialGenerationSource.Proton, new SpendTotal(1, 0.8m)),
            (SocialGenerationSource.PlanRun, new SpendTotal(2, 0.5m)),
        ]);

        var people = SocialGenerationSpending.ByPerson(jobs);
        people.Select(p => p.Name).ShouldBe(["Rana", "Karim"]);
        people[0].Total.ShouldBe(new SpendTotal(2, 1.2m));
        people[0].ByProton.ShouldBe(1);
        people[1].ByProton.ShouldBe(2);

        SocialGenerationSpending.ByPlanRun(jobs).ShouldHaveSingleItem().ShouldBe((9L, new SpendTotal(2, 0.5m)));
    }

    [Fact]
    public void Who_asked_lists_all_three_even_when_nothing_was_made()
        => SocialGenerationSpending.BySource([]).Select(s => s.Source)
            .ShouldBe([SocialGenerationSource.ByHand, SocialGenerationSource.Proton, SocialGenerationSource.PlanRun]);

    [Fact]
    public void Each_month_has_its_own_cap_and_jobs()
    {
        var jobs = new List<SocialGenerationSpend>
        {
            Job(SocialGenerationStatus.Done, 1m, 1m, month: November),
            Job(SocialGenerationStatus.Done, 2m, 2m),
            Job(SocialGenerationStatus.Queued, 0.5m, 0),
        };

        var months = SocialGenerationSpending.ByMonth([December, November, new DateOnly(2026, 10, 1)], jobs, [new(1, December, 30m)], 50m);

        months.ShouldBe(
        [
            (December, 30m, new SpendTotal(2, 2.5m)),
            (November, 50m, new SpendTotal(1, 1m)),
            (new DateOnly(2026, 10, 1), 50m, new SpendTotal(0, 0m)),
        ]);
    }
}
