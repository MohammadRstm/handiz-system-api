using ID_Indetails.api.Business.Payroll;
using ID_Indetails.api.Business.WorkingTime;
using ID_Indetails.api.Enums;
using Shouldly;
using Work = ID_Indetails.api.Business.Payroll.Overtime.Work;

namespace ID_Indetails.UnitTests.Business;

/// <summary>
/// Which short days overtime made up (decided 23 December 2026): the oldest short day first, within the month. A 9 to 5
/// with an hour's break in December 2026, so 7 hours logged are a full day and an empty day is 8 hours short.
/// </summary>
public class MadeUpDaysTests
{
    private const byte MondayToFriday = 62;
    private static readonly DateOnly December = new(2026, 12, 1);
    private static readonly DateOnly Monday = new(2026, 12, 7);
    private static readonly DateOnly Tuesday = new(2026, 12, 8);
    private static readonly DateOnly Thursday = new(2026, 12, 10);
    private static readonly DateOnly Saturday = new(2026, 12, 12);

    private static readonly PersonCalendar Calendar = new([new PersonCalendar.Policy(new(2000, 1, 1), MondayToFriday, 540, 1020, 60, 1.5m)], []);

    [Fact]
    public void A_saturday_fills_the_oldest_short_day_first_and_leaves_the_rest_short()
    {
        // Monday 5 of 7 hours, Tuesday nothing, Saturday 8 hours
        var days = Of([.. FullDaysBut(Monday, Tuesday), new(901, Monday, 540, 300), new(902, Saturday, 540, 480)]);

        days.Select(d => (d.Short.Day, d.Short.Short, d.MadeUp, d.Missing)).ShouldBe([(Monday, 120, 120, 0), (Tuesday, 480, 360, 120)]);
        days[0].By.ShouldBe([new MadeUpDays.Cover(902, 120)]);
        days[1].By.ShouldBe([new MadeUpDays.Cover(902, 360)]);
    }

    [Fact]
    public void Staying_late_covers_an_older_day_before_the_day_itself()
    {
        // both 2 hours short; Thursday stayed 2 hours late
        var days = Of([.. FullDaysBut(Tuesday, Thursday), new(901, Tuesday, 540, 300), new(902, Thursday, 540, 300), new(903, Thursday, 1020, 120)]);

        days.Select(d => (d.Short.Day, d.MadeUp, d.Missing)).ShouldBe([(Tuesday, 120, 0), (Thursday, 0, 120)]);
    }

    [Fact]
    public void Overtime_worked_before_the_short_day_covers_it_too_and_several_entries_can()
    {
        // 5 hours the Saturday before, 3 on the Sunday
        var days = Of([.. FullDaysBut(Tuesday), new(901, new(2026, 12, 5), 540, 300), new(902, new(2026, 12, 6), 540, 180)]);

        var day = days.ShouldHaveSingleItem();
        day.Missing.ShouldBe(0);
        day.By.ShouldBe([new MadeUpDays.Cover(901, 300), new MadeUpDays.Cover(902, 180)]);
    }

    [Fact]
    public void Two_hours_late_without_a_break_is_an_hour_short_so_an_hour_late_makes_it_up()
    {
        // 11 to 5 straight through, then 5 to 7
        IReadOnlyList<Work> work = [.. FullDaysBut(Tuesday), new(901, Tuesday, 660, 360), new(902, Tuesday, 1020, 120)];

        Of(work).ShouldHaveSingleItem().ShouldSatisfyAllConditions(d => d.MadeUp.ShouldBe(60), d => d.Missing.ShouldBe(0));
        LedgerOf(work).OvertimePaid.ShouldBe(60);
    }

    [Fact]
    public void Excused_minutes_fill_the_oldest_days_before_overtime_does()
    {
        // 2 hours excused bring 17 minutes of their break
        var days = Of(
            [.. FullDaysBut(Monday, Tuesday), new(901, Monday, 540, 300), new(902, Saturday, 540, 480)],
            new SalaryCalculator.Excuse(ExcuseKind.Minutes, 120, [], true));

        days.Select(d => (d.Short.Day, d.Excused, d.MadeUp, d.Missing)).ShouldBe([(Monday, 120, 0, 0), (Tuesday, 17, 463, 0)]);
    }

    [Fact]
    public void Normal_hours_worked_on_a_day_off_leave_nothing_missing()
    {
        var wednesday = new DateOnly(2026, 12, 9);
        var days = Of(
            [.. FullDaysBut(Monday, wednesday), new(901, Monday, 540, 300), new(902, wednesday, 540, 180)],
            new SalaryCalculator.Excuse(ExcuseKind.Days, null, [wednesday], true));

        days.ShouldHaveSingleItem().ShouldSatisfyAllConditions(d => d.Excused.ShouldBe(120), d => d.MadeUp.ShouldBe(0), d => d.Missing.ShouldBe(0));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(180)]
    [InlineData(600)]
    [InlineData(1200)]
    public void The_days_add_up_to_the_month_s_ledger(int overtime)
    {
        List<Work> work = [.. FullDaysBut(Monday, Tuesday), new(901, Monday, 540, 300)];
        if (overtime > 0)
        {
            work.Add(new Work(902, Saturday, 0, overtime));
        }

        var days = Of(work);
        var ledger = LedgerOf(work);

        days.Sum(d => d.MadeUp).ShouldBe(ledger.MadeUp);
        days.Sum(d => d.Missing).ShouldBe(ledger.Short);
        days.ShouldAllBe(d => d.Excused + d.MadeUp + d.Missing == d.Short.Short && d.By.Sum(c => c.Minutes) == d.MadeUp);
    }

    [Fact]
    public void While_the_month_runs_a_day_s_overtime_counts_once_the_day_has_ended()
    {
        IReadOnlyList<Work> work = [.. FullDaysBut(Tuesday), new(901, Saturday, 540, 480)];

        Of(work, today: Saturday).ShouldHaveSingleItem().Missing.ShouldBe(480);
        Of(work, today: Saturday.AddDays(1)).ShouldHaveSingleItem().Missing.ShouldBe(0);
    }

    /// <summary>7 hours from 09:00 on every working day of December but these.</summary>
    private static IEnumerable<Work> FullDaysBut(params DateOnly[] days)
        => HoursLedger.Days(December, December.AddMonths(1))
            .Where(d => Calendar.HoursOn(d) is not null && !days.Contains(d))
            .Select(d => new Work(d.Day, d, 540, 420));

    private static IReadOnlyList<MadeUpDays.Day> Of(IReadOnlyList<Work> work, params SalaryCalculator.Excuse[] excuses)
        => Of(work, new DateOnly(2027, 1, 10), excuses);

    private static IReadOnlyList<MadeUpDays.Day> Of(IReadOnlyList<Work> work, DateOnly today, params SalaryCalculator.Excuse[] excuses)
    {
        var input = InputOf(work, today, excuses);
        var counted = SalaryCalculator.SoFar(input, Overtime.Of(input.Work, Calendar));
        return MadeUpDays.Of(SalaryCalculator.ShortDaysOf(input, counted), SalaryCalculator.LedgerOf(input, counted), counted);
    }

    private static HoursLedger.Result LedgerOf(IReadOnlyList<Work> work)
        => SalaryCalculator.LedgerOf(InputOf(work, new(2027, 1, 10), []), Overtime.Of(work, Calendar));

    private static SalaryCalculator.Input InputOf(IReadOnlyList<Work> work, DateOnly today, IReadOnlyList<SalaryCalculator.Excuse> excuses)
        => new(December, today, new(2026, 1, 1), true, [], Calendar, work, excuses);
}
