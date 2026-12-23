using ID_Indetails.api.Business.Payroll;
using ID_Indetails.api.DTO.Response.Company;
using ID_Indetails.api.Enums;

namespace ID_Indetails.api.DTO.Response.Payroll;

/// <summary>
/// One month of the caller's hours ledger. <see cref="ExpectedMinutes"/> runs up to yesterday while the month is
/// in progress; <see cref="ExpectedFullMonthMinutes"/> is the whole month.
/// </summary>
/// <param name="InsideMinutes">Worked within the caller's hours, up to what each day requires.</param>
/// <param name="MadeUpMinutes">Overtime that made up missing hours.</param>
/// <param name="OvertimePaidMinutes">Overtime left after that, paid as overtime.</param>
/// <param name="MissedDays">Working days with no work within hours and no excuse.</param>
/// <param name="Excuses">The month's excuses, with their notes.</param>
/// <param name="TimeOff">The month's days of approved time off, which count like excused days.</param>
public sealed record MyLedgerMonthResponse(
    DateOnly Month,
    bool InProgress,
    MyTime.LedgerStatus Status,
    int ExpectedMinutes,
    int ExpectedFullMonthMinutes,
    int ExcusedMinutes,
    bool WholeMonthExcused,
    int InsideMinutes,
    int MadeUpMinutes,
    int OvertimePaidMinutes,
    int ShortMinutes,
    IReadOnlyList<DateOnly> MissedDays,
    IReadOnlyList<MyExcuseResponse> Excuses,
    IReadOnlyList<MonthTimeOffResponse> TimeOff);

/// <param name="Applies">The hours ledger applies to Design employees only; for anyone else there are no months.</param>
/// <param name="TotalMonths">Months from the one the person joined to this one (or the one they left).</param>
public sealed record MyHoursResponse(bool Applies, int Page, int PageSize, int TotalMonths, IReadOnlyList<MyLedgerMonthResponse> Months);

/// <param name="MadeUpMinutes">
/// Part of its overtime that made up missing hours; null where the ledger doesn't apply, or on someone else's overtime
/// for a caller without salary:view.
/// </param>
public sealed record MyOvertimeEntryResponse(
    long WorkEntryId,
    long ProjectId,
    string ProjectTitle,
    string? ProjectIcon,
    string? ProjectTint,
    string Description,
    DateTime StartedAt,
    DateTime EndedAt,
    int Minutes,
    int OvertimeMinutes,
    int? MadeUpMinutes);

public sealed record MyOvertimeDayResponse(DateOnly Date, bool DayOff, int OvertimeMinutes, IReadOnlyList<MyOvertimeEntryResponse> Entries);

/// <summary>
/// A working day short of its hours: what it expected (its whole span once the break counts), the normal work logged
/// on it, the break counted with that work (0 before the break counts, and on a day with nothing logged), and how short that left it.
/// </summary>
/// <param name="ShortMinutes">Short on the day itself: <paramref name="ExcusedMinutes"/> + <paramref name="MadeUpMinutes"/> + <paramref name="MissingMinutes"/>.</param>
/// <param name="ExcusedMinutes">Covered by hours excused in the month, or worked as normal hours on a day off.</param>
/// <param name="MadeUpMinutes">Covered by the month's overtime.</param>
/// <param name="MissingMinutes">Still missing.</param>
/// <param name="MadeUpBy">The work entries whose overtime made the day up, earliest first.</param>
public sealed record MyShortDayResponse(
    DateOnly Date,
    int ExpectedMinutes,
    int WorkedMinutes,
    int BreakMinutes,
    int ShortMinutes,
    int ExcusedMinutes,
    int MadeUpMinutes,
    int MissingMinutes,
    IReadOnlyList<MadeUpByResponse> MadeUpBy);

/// <param name="Minutes">The part of the entry's overtime that went to the day.</param>
public sealed record MadeUpByResponse(
    long WorkEntryId,
    string ProjectTitle,
    string? ProjectIcon,
    string? ProjectTint,
    string Description,
    DateTime StartedAt,
    DateTime EndedAt,
    int Minutes);

/// <param name="Applies">Whether the person keeps an hours balance at all (Design employees on a salary); no days when not.</param>
/// <param name="Days">The month's working days short of their hours, oldest first; while the month runs, up to yesterday.</param>
/// <param name="MissingMinutes">Still missing over the month, as its hours balance has it.</param>
/// <param name="MissingDays">Days with hours still missing.</param>
/// <param name="MadeUpDays">Days overtime made up, with nothing missing any more.</param>
public sealed record MyShortDaysResponse(
    DateOnly Month,
    bool InProgress,
    bool Applies,
    int MissingMinutes,
    int MissingDays,
    int MadeUpDays,
    IReadOnlyList<MyShortDayResponse> Days);

/// <param name="MadeUpMinutes">Overtime that made up missing hours; null as on each entry.</param>
/// <param name="PaidMinutes">Overtime paid as overtime; null as on each entry.</param>
/// <param name="Days">Days with overtime, newest first.</param>
public sealed record MyOvertimeResponse(
    DateOnly Month,
    bool InProgress,
    int OvertimeMinutes,
    int? MadeUpMinutes,
    int? PaidMinutes,
    int Entries,
    IReadOnlyList<MyOvertimeDayResponse> Days);

/// <summary>One day of the caller's schedule and what they logged on it.</summary>
/// <param name="IsWorkingDay">False on a day off (anything logged is overtime) and on a company holiday (nothing is expected).</param>
/// <param name="LeftMinutes">Required minutes not yet covered by work within hours.</param>
/// <param name="ExpectedMinutes">
/// The day's hours in the month: from 1 December 2026 the whole span (8h on a 9 to 5), the paid break added by the system
/// once the required minutes are logged; before, the required minutes.
/// </param>
/// <param name="MonthShortMinutes">
/// What the day's month is short of its required hours so far (null where the hours ledger doesn't apply). Overtime
/// logged in the month first makes this up, as normal hours.
/// </param>
/// <param name="Holiday">The company holiday's name when the day is one: a paid day off, and hours logged on it wait for approval.</param>
public sealed record MyScheduleDayResponse(
    DateOnly Date,
    bool IsWorkingDay,
    int? StartMinute,
    int? EndMinute,
    int RequiredMinutes,
    int ExpectedMinutes,
    int PaidBreakMinutes,
    int LoggedMinutes,
    int InsideMinutes,
    int OvertimeMinutes,
    int LeftMinutes,
    int? MonthShortMinutes,
    string? Holiday = null,
    int? HolidayStartMinute = null);

/// <param name="Schedule">The caller's week: their own schedule where they have one, otherwise the company week.</param>
/// <param name="CompanyWeek">The company policy in force: its break and overtime multiplier apply to everyone.</param>
/// <param name="Day">The day asked for (today by default).</param>
public sealed record MyScheduleResponse(PersonScheduleResponse Schedule, WorkingTimePolicyResponse CompanyWeek, MyScheduleDayResponse Day);

/// <summary>An excuse in the caller's month; who made it isn't shown.</summary>
public sealed record MyExcuseResponse(ExcuseKind Kind, int? Minutes, IReadOnlyList<DateOnly> Days, bool IsPaid, string Note);

/// <summary>
/// The overtime of work about to be logged, and where it falls, for the log form's warning. The month's shortfall that
/// overtime first makes up is <c>monthShortMinutes</c> on <c>GET /api/me/schedule</c>.
/// </summary>
/// <param name="DayOff">A day off: every minute is overtime, and the other fields are 0 or null.</param>
/// <param name="AfterHoursMinutes">After the day's end, time past midnight included.</param>
/// <param name="PastRequiredMinutes">Within the hours, beyond what the day asks for.</param>
/// <param name="DayStartMinute">The day's hours, in minutes after midnight (company time).</param>
public sealed record OvertimePreviewResponse(
    int Minutes,
    int OvertimeMinutes,
    bool DayOff,
    int BeforeHoursMinutes,
    int AfterHoursMinutes,
    int PastRequiredMinutes,
    int? DayStartMinute,
    int? DayEndMinute,
    int? RequiredMinutes);
