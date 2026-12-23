using ID_Indetails.api.DTO.Response.Auth;
using ID_Indetails.api.DTO.Response.Common;
using ID_Indetails.api.Enums;

namespace ID_Indetails.api.DTO.Response.Payroll;

/// <summary>
/// One person's month. Minutes are hours worked or owed; money is in <see cref="Currency"/>.
/// The hours-ledger fields (<see cref="ExpectedMinutes"/>, <see cref="ShortMinutes"/>) are null for people
/// it doesn't apply to (anyone but Design employees).
/// </summary>
public sealed record SalaryRowResponse
{
    public required long UserId { get; init; }

    public required string Name { get; init; }

    public required string Email { get; init; }

    public required string Role { get; init; }

    public string? Domain { get; init; }

    public TeamSummaryResponse? Team { get; init; }

    /// <summary>The monthly salary the month is paid on.</summary>
    public required decimal Amount { get; init; }

    public required string Currency { get; init; }

    /// <summary>What an hour is worth this month (a salary ÷ the month's paid hours): it prices deductions.</summary>
    public required decimal HourlyRate { get; init; }

    /// <summary>The pay's overtime rate, the same every month (a salary ÷ 184 unless set otherwise): overtime is paid at it × the multiplier.</summary>
    public required decimal OvertimeRate { get; init; }

    /// <summary>False for Execution staff, admins and super admins, who don't log hours.</summary>
    public required bool TracksHours { get; init; }

    /// <summary>What their working days ask for: up to yesterday while the month runs, the whole month once it has ended.</summary>
    public int? ExpectedMinutes { get; init; }

    /// <summary>What the whole month's working days ask for, from the day they joined (the break included once it counts).</summary>
    public int? ExpectedFullMonthMinutes { get; init; }

    public required int NormalMinutes { get; init; }

    public required int MadeUpMinutes { get; init; }

    /// <summary>Overtime logged, after any made up a shortfall.</summary>
    public required int OvertimeMinutes { get; init; }

    /// <summary>
    /// The overtime paid at the multiplier: past <see cref="OvertimeThresholdMinutes"/> where one applies, otherwise all of
    /// <see cref="OvertimeMinutes"/>.
    /// </summary>
    public required int OvertimePaidMinutes { get; init; }

    /// <summary>
    /// A salary's overtime is paid only once <see cref="CountedMinutes"/> pass this: the working time's threshold (184
    /// hours from 1 November 2026) or the month's expected hours, if more. Null where no threshold applies (fixed
    /// salaries, months before it).
    /// </summary>
    public int? OvertimeThresholdMinutes { get; init; }

    /// <summary>What counts toward the threshold: every minute logged plus paid excuses. Null where no threshold applies.</summary>
    public int? CountedMinutes { get; init; }

    public required int ExcusedMinutes { get; init; }

    public int? ShortMinutes { get; init; }

    /// <summary>A closed month still short of hours.</summary>
    public required bool Flagged { get; init; }

    /// <summary>The month in progress is short so far.</summary>
    public required bool Behind { get; init; }

    public required bool ProRated { get; init; }

    /// <summary>The day they left (their account was deactivated); their pay and hours end there. Null while active.</summary>
    public DateOnly? LeftOn { get; init; }

    public long? PhotoFileId { get; init; }

    public string? Position { get; init; }

    public required int WorkingDays { get; init; }

    public required int WorkingDaysPaid { get; init; }

    /// <summary>The pay changed during the month: its days are paid at more than one salary (the detail's parts).</summary>
    public bool PayChanged { get; init; }

    public required decimal Deduction { get; init; }

    public required decimal BasePay { get; init; }

    public required decimal OvertimePay { get; init; }

    public required decimal Total { get; init; }

    /// <summary>The month's pay as a monthly amount: the salary it is paid on.</summary>
    public required decimal MonthlyPay { get; init; }

    /// <summary>
    /// While a salaried month runs, the salary accrued so far plus overtime pay; otherwise
    /// <see cref="Total"/>.
    /// </summary>
    public required decimal EarnedSoFar { get; init; }

    /// <summary>While a salaried month runs, what it comes to if things stay as they are; null otherwise.</summary>
    public decimal? FullMonthEstimate { get; init; }

    /// <summary>What comes off this month's pay for salary advances; null when nothing does. It changes no pay, only what is handed over.</summary>
    public decimal? AdvanceRepayment { get; init; }

    /// <summary>
    /// What is handed over: the month's pay less <see cref="AdvanceRepayment"/>, never below 0. The pay is the full-month
    /// estimate while the month runs, otherwise <see cref="Total"/>.
    /// </summary>
    public required decimal ToHandOver { get; init; }
}

/// <param name="EarnedSoFar">The rows' <see cref="SalaryRowResponse.EarnedSoFar"/>: equal to <paramref name="Total"/> once the month has closed.</param>
/// <param name="AdvanceRepayment">What comes off these salaries for advances; 0 when nothing does.</param>
/// <param name="ToHandOver">The rows' <see cref="SalaryRowResponse.ToHandOver"/> added up.</param>
public sealed record SalaryTotalResponse(
    string Currency,
    int People,
    decimal BasePay,
    decimal OvertimePay,
    decimal Deduction,
    decimal Total,
    decimal EarnedSoFar,
    decimal AdvanceRepayment,
    decimal ToHandOver);

/// <param name="ExpectedMinutes">Hours the schedules ask for, of the people under the hours rule; null when nobody listed is.</param>
public sealed record SalarySummaryResponse(
    int People,
    int NormalMinutes,
    int OvertimeMinutes,
    int MadeUpMinutes,
    int ShortPeople,
    int OvertimePaidMinutes,
    int ShortMinutes,
    int? ExpectedMinutes,
    int? ExpectedFullMonthMinutes = null);

/// <summary>Someone employed in the month with no pay set, so they have no salary to list.</summary>
public sealed record PersonWithoutPayResponse(long UserId, string Name, string Role, string? Domain);

/// <param name="Month">First day of the month.</param>
/// <param name="Totals">One line per currency; currencies are never added together.</param>
/// <param name="WithoutPay">People of the filtered list left out because no pay is set for them.</param>
/// <param name="Advances">Salary advances at a glance (requests waiting, what is left, leavers to settle).</param>
public sealed record SalariesResponse(
    DateOnly Month,
    bool InProgress,
    decimal OvertimeMultiplier,
    PagedResponse<SalaryRowResponse> Rows,
    IReadOnlyList<SalaryTotalResponse> Totals,
    SalarySummaryResponse Summary,
    IReadOnlyList<PersonWithoutPayResponse> WithoutPay,
    SalaryAdvanceSummaryResponse Advances);

/// <summary>What someone is owed for one month of the year.</summary>
/// <param name="Amount">The monthly salary in force, in <paramref name="Currency"/>.</param>
/// <param name="Total">What they are owed that month, as Salaries works it out.</param>
public sealed record SalaryYearMonthResponse(DateOnly Month, decimal Amount, string Currency, decimal Total);

/// <param name="Months">Only the months they have a salary for.</param>
public sealed record SalaryYearRowResponse(
    long UserId,
    string Name,
    string Email,
    string Role,
    string? Domain,
    TeamSummaryResponse? Team,
    long? PhotoFileId,
    string? Position,
    IReadOnlyList<SalaryYearMonthResponse> Months);

/// <summary>One month's total in one currency.</summary>
public sealed record SalaryYearTotalResponse(DateOnly Month, string Currency, int People, decimal Total);

/// <summary>A year of salaries, person by person and month by month, up to this month.</summary>
/// <param name="Months">The first day of each month shown, oldest first.</param>
/// <param name="Totals">Per month and currency; currencies are never added together.</param>
public sealed record SalaryYearResponse(
    int Year,
    IReadOnlyList<DateOnly> Months,
    IReadOnlyList<SalaryYearRowResponse> Rows,
    IReadOnlyList<SalaryYearTotalResponse> Totals);

/// <param name="PaidMinutes">Its overtime paid at the multiplier: past the threshold, the month's latest overtime first.</param>
public sealed record OvertimeWorkResponse(long WorkEntryId, DateOnly Day, int Minutes, int OvertimeMinutes, int MadeUpMinutes, int PaidMinutes);

public sealed record HourExcuseResponse(
    long Id,
    DateOnly Month,
    ExcuseKind Kind,
    int? Minutes,
    IReadOnlyList<DateOnly> Days,
    bool IsPaid,
    string Note,
    DateTime CreatedAt,
    long? CreatedById);

/// <summary>A working day of someone's month, with the minutes it requires.</summary>
public sealed record SalaryDayResponse(DateOnly Date, int RequiredMinutes);

/// <summary>
/// The hours someone worked on one project in the month, and what they were paid for them (as on Project pay:
/// hours within schedule and made-up hours at their rate that day, the rest of the overtime at the multiplier, or at
/// their rate too when the month's overtime is paid past a threshold).
/// </summary>
/// <param name="NormalMinutes">Worked within their scheduled hours.</param>
/// <param name="MadeUpMinutes">Overtime that made up hours they were short, paid as normal hours.</param>
/// <param name="OvertimeMinutes">The rest of the overtime, paid at the overtime rate.</param>
/// <param name="Pay">In <paramref name="Currency"/>; a person paid in two currencies that month has a row for each.</param>
/// <param name="Code">The project's full code, ID26Q4001-VK.</param>
public sealed record SalaryProjectResponse(
    long ProjectId,
    string Title,
    string Code,
    string? Icon,
    string? Tint,
    int Entries,
    int NormalMinutes,
    int MadeUpMinutes,
    int OvertimeMinutes,
    decimal Pay,
    string Currency);

/// <param name="MissedDays">Working days with no work within hours and no excuse.</param>
/// <param name="DeductionMinutes">Shortfall (with the paid break of each missed day) and unpaid excuses.</param>
/// <param name="WorkingDays">The month's working days while the person was employed, to choose days to excuse from (company holidays left out).</param>
/// <param name="Projects">Where their hours and overtime went, most time first. Empty for people who don't log hours.</param>
/// <param name="TimeOff">The month's days of approved time off: read-only here, decided on Company › Time off.</param>
/// <param name="Advances">The person's advances that are waiting, open or come off this month.</param>
/// <param name="Parts">The stretches of the month on one salary, oldest first: two or more when the pay changed in it.</param>
/// <param name="Holidays">The month's company holidays on the person's working days while employed: paid days off, set on the company overview. Empty where the hours ledger doesn't apply.</param>
public sealed record SalaryDetailResponse(
    SalaryRowResponse Salary,
    bool InProgress,
    int DeductionMinutes,
    IReadOnlyList<DateOnly> MissedDays,
    IReadOnlyList<OvertimeWorkResponse> OvertimeWork,
    IReadOnlyList<HourExcuseResponse> Excuses,
    IReadOnlyList<SalaryDayResponse> WorkingDays,
    IReadOnlyList<SalaryProjectResponse> Projects,
    IReadOnlyList<MonthTimeOffResponse> TimeOff,
    IReadOnlyList<SalaryAdvanceResponse> Advances,
    IReadOnlyList<SalaryPartResponse> Parts,
    IReadOnlyList<HolidayDayResponse> Holidays);

/// <summary>A day of a company holiday, with the holiday's name.</summary>
public sealed record HolidayDayResponse(DateOnly Day, string Name, int? StartMinute = null);

/// <summary>A stretch of a month paid on one salary: its working days and what they earned before any deduction.</summary>
/// <param name="From">Its first working day the person was employed on.</param>
/// <param name="To">Its last one.</param>
public sealed record SalaryPartResponse(DateOnly From, DateOnly To, decimal Salary, decimal OvertimeRate, int Days, decimal Pay);

/// <summary>Approved time off in a month: <paramref name="Days"/> are its working days that month.</summary>
public sealed record MonthTimeOffResponse(long RequestId, DateOnly FirstDay, DateOnly LastDay, bool IsPaid, IReadOnlyList<DateOnly> Days)
{
    public static IReadOnlyList<MonthTimeOffResponse> Of(ID_Indetails.api.Services.Payroll.Abstraction.PersonMonth month)
    {
        var input = month.Input;
        var next = input.Month.AddMonths(1);
        return month.TimeOff
            .Select(p => new MonthTimeOffResponse(
                p.Id,
                p.FirstDay,
                p.LastTaken,
                p.IsPaid ?? false,
                ID_Indetails.api.Business.TimeOff.TimeOffRules.DaysBetween(p.FirstDay < input.Month ? input.Month : p.FirstDay, p.LastTaken < next ? p.LastTaken : next.AddDays(-1))
                    .Where(d => input.Calendar.WorkingHoursOn(d) is not null)
                    .ToList()))
            .OrderBy(t => t.FirstDay)
            .ToList();
    }
}
