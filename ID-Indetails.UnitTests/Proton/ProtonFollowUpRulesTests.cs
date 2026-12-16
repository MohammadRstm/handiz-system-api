using ID_Indetails.api.Business.Proton;
using ID_Indetails.api.Enums;
using Shouldly;

namespace ID_Indetails.UnitTests.Proton;

/// <summary>
/// What Proton may keep track of for someone and when it brings it back, and what holds a change confirmed for later:
/// no secret and no pay in a commitment, a reminder told once and a promise until it is closed, and a scheduled change
/// only inside its window and never long after its time.
/// </summary>
public class ProtonFollowUpRulesTests
{
    private static readonly DateTime Now = new(2026, 12, 15, 10, 0, 0, DateTimeKind.Utc);
    private static readonly ProtonCommitmentLimits Limits = new(MaxOpen: 3, MaxDaysAhead: 730, RaiseAgainHours: 24, RaiseForDays: 7);
    private static readonly ProtonScheduleLimits Schedule = new(MinMinutesAhead: 2, MaxDaysAhead: 90, MaxWaiting: 2, MaxLateHours: 12);

    [Theory]
    [InlineData("2026-12-17", 2026, 12, 17, 540)]
    [InlineData("2026-12-17T15:30", 2026, 12, 17, 930)]
    [InlineData("2026-12-17 08:05", 2026, 12, 17, 485)]
    [InlineData(" 2026-12-17T00:00:00 ", 2026, 12, 17, 0)]
    public void A_day_alone_means_nine_and_a_time_is_kept(string text, int year, int month, int day, int minutes)
        => ProtonCommitmentRules.ParseLocal(text).ShouldBe((new DateOnly(year, month, day), minutes));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Thursday")]
    [InlineData("17/12/2026")]
    [InlineData("2026-13-40")]
    [InlineData("2026-12-17T25:00")]
    public void Anything_else_is_not_a_time(string? text) => ProtonCommitmentRules.ParseLocal(text).ShouldBeNull();

    [Fact]
    public void What_is_kept_is_one_short_thing_with_no_secret_and_no_pay()
    {
        ProtonCommitmentRules.Problem("Send the revised drawings to the Mounir family").ShouldBeNull();
        ProtonCommitmentRules.Problem("").ShouldNotBeNull();
        ProtonCommitmentRules.Problem(new string('a', ProtonCommitmentRules.MaxTextLength + 1)).ShouldNotBeNull();
        ProtonCommitmentRules.Problem(new string('a', ProtonCommitmentRules.MaxTextLength)).ShouldBeNull();
        ProtonCommitmentRules.Problem("The portal password is Tr0ub4dor").ShouldNotBeNull().ShouldContain("never kept");
        ProtonCommitmentRules.Problem("Raise Sami's salary to 2,000 USD in January").ShouldNotBeNull().ShouldContain("pay");
        ProtonCommitmentRules.Tidy("  Call   the bank \n about the transfer ").ShouldBe("Call the bank about the transfer");
    }

    [Fact]
    public void A_reminder_is_for_a_time_to_come_and_a_promise_can_already_be_late()
    {
        ProtonCommitmentRules.DueProblem(ProtonCommitmentKind.Reminder, Now.AddMinutes(1), Now, Limits).ShouldBeNull();
        ProtonCommitmentRules.DueProblem(ProtonCommitmentKind.Reminder, Now, Now, Limits).ShouldNotBeNull().ShouldContain("already passed");
        ProtonCommitmentRules.DueProblem(ProtonCommitmentKind.Promise, Now.AddDays(-3), Now, Limits).ShouldBeNull();
        ProtonCommitmentRules.DueProblem(ProtonCommitmentKind.WaitingOn, Now.AddDays(731), Now, Limits).ShouldNotBeNull().ShouldContain("730 days");
    }

    [Fact]
    public void The_list_has_a_cap()
    {
        ProtonCommitmentRules.Full(2, Limits).ShouldBeNull();
        ProtonCommitmentRules.Full(3, Limits).ShouldNotBeNull();
    }

    [Fact]
    public void Nobody_is_told_before_its_time_or_once_it_is_closed_or_when_it_has_no_time()
    {
        ProtonCommitmentRules.ShouldRaise(ProtonCommitmentKind.Promise, ProtonCommitmentStatus.Open, Now.AddMinutes(1), null, Now, Limits).ShouldBeFalse();
        ProtonCommitmentRules.ShouldRaise(ProtonCommitmentKind.Promise, ProtonCommitmentStatus.Done, Now.AddHours(-1), null, Now, Limits).ShouldBeFalse();
        ProtonCommitmentRules.ShouldRaise(ProtonCommitmentKind.Promise, ProtonCommitmentStatus.Dropped, Now.AddHours(-1), null, Now, Limits).ShouldBeFalse();
        ProtonCommitmentRules.ShouldRaise(ProtonCommitmentKind.WaitingOn, ProtonCommitmentStatus.Open, null, null, Now, Limits).ShouldBeFalse();
        ProtonCommitmentRules.Overdue(ProtonCommitmentStatus.Open, null, Now).ShouldBeFalse();
        ProtonCommitmentRules.Overdue(ProtonCommitmentStatus.Open, Now, Now).ShouldBeTrue();
        ProtonCommitmentRules.Overdue(ProtonCommitmentStatus.Done, Now.AddDays(-1), Now).ShouldBeFalse();
    }

    [Fact]
    public void Everything_is_told_at_its_time_and_a_reminder_only_then()
    {
        var due = Now.AddHours(-30);
        foreach (var kind in Enum.GetValues<ProtonCommitmentKind>())
        {
            ProtonCommitmentRules.ShouldRaise(kind, ProtonCommitmentStatus.Open, due, null, Now, Limits).ShouldBeTrue();
        }

        ProtonCommitmentRules.ShouldRaise(ProtonCommitmentKind.Reminder, ProtonCommitmentStatus.Open, due, due.AddMinutes(1), Now, Limits).ShouldBeFalse();
        ProtonCommitmentRules.DoneOnceRaised(ProtonCommitmentKind.Reminder).ShouldBeTrue();
        ProtonCommitmentRules.DoneOnceRaised(ProtonCommitmentKind.Promise).ShouldBeFalse();
        ProtonCommitmentRules.DoneOnceRaised(ProtonCommitmentKind.WaitingOn).ShouldBeFalse();
    }

    [Fact]
    public void A_promise_still_open_is_told_again_each_day_for_a_week_and_then_only_listed()
    {
        var due = Now.AddDays(-2);
        // told a day ago: again now; told an hour ago: not yet
        ProtonCommitmentRules.ShouldRaise(ProtonCommitmentKind.Promise, ProtonCommitmentStatus.Open, due, Now.AddHours(-24), Now, Limits).ShouldBeTrue();
        ProtonCommitmentRules.ShouldRaise(ProtonCommitmentKind.WaitingOn, ProtonCommitmentStatus.Open, due, Now.AddHours(-1), Now, Limits).ShouldBeFalse();
        // past the week it stays on the list and nobody is told again
        ProtonCommitmentRules.ShouldRaise(ProtonCommitmentKind.Promise, ProtonCommitmentStatus.Open, Now.AddDays(-8), Now.AddDays(-2), Now, Limits).ShouldBeFalse();
        // moved to a new time after it was told: told at the new time
        ProtonCommitmentRules.ShouldRaise(ProtonCommitmentKind.Reminder, ProtonCommitmentStatus.Open, Now.AddMinutes(-1), Now.AddDays(-1), Now, Limits).ShouldBeTrue();
    }

    [Theory]
    [InlineData("Call the bank about the transfer", true)]
    [InlineData("Call Rami at 10:30 about level 2", true)]
    [InlineData("Ask Haddad for the 3,000 deposit", false)]
    [InlineData("Chase the 48250 invoice", false)]
    [InlineData("The deposit is 12.5 thousand", false)]
    [InlineData("Ask for the payment in USD", false)]
    [InlineData("Collect $ from the site", false)]
    [InlineData("Ring 03 715 224", false)]
    public void Words_with_a_figure_stay_off_a_lock_screen(string text, bool shown)
        => ProtonCommitmentRules.SafeOnLockScreen(text).ShouldBe(shown);

    [Fact]
    public void A_change_is_scheduled_only_for_a_time_to_come_inside_the_window_and_under_the_cap()
    {
        ProtonScheduleRules.Problem(Now.AddHours(1), Now, 0, Schedule).ShouldBeNull();
        ProtonScheduleRules.Problem(Now, Now, 0, Schedule).ShouldNotBeNull().ShouldContain("already passed");
        ProtonScheduleRules.Problem(Now.AddDays(91), Now, 0, Schedule).ShouldNotBeNull().ShouldContain("90 days");
        ProtonScheduleRules.Problem(Now.AddDays(90), Now, 1, Schedule).ShouldBeNull();
        ProtonScheduleRules.Problem(Now.AddHours(1), Now, 2, Schedule).ShouldNotBeNull().ShouldContain("already waiting");
    }

    [Fact]
    public void A_time_a_moment_away_is_simply_done_on_the_yes()
    {
        ProtonScheduleRules.RunsOnConfirm(null, Now, Schedule).ShouldBeTrue();
        ProtonScheduleRules.RunsOnConfirm(Now.AddMinutes(2), Now, Schedule).ShouldBeTrue();
        ProtonScheduleRules.RunsOnConfirm(Now.AddMinutes(-5), Now, Schedule).ShouldBeTrue();
        ProtonScheduleRules.RunsOnConfirm(Now.AddMinutes(3), Now, Schedule).ShouldBeFalse();
    }

    [Fact]
    public void A_change_found_long_after_its_time_is_not_run()
    {
        ProtonScheduleRules.Missed(Now.AddHours(-12), Now, Schedule).ShouldBeFalse();
        ProtonScheduleRules.Missed(Now.AddHours(-12).AddSeconds(-1), Now, Schedule).ShouldBeTrue();
        ProtonScheduleRules.Missed(Now.AddMinutes(-1), Now, Schedule).ShouldBeFalse();
    }

    [Fact]
    public void A_time_is_written_with_its_weekday()
        => ProtonScheduleRules.When(new DateTime(2026, 12, 17, 9, 0, 0)).ShouldBe("Thu 17 Dec 2026, 09:00");
}
