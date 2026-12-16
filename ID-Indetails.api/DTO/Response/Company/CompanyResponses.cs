using ID_Indetails.api.DTO.Response.Auth;
using ID_Indetails.api.DTO.Response.Expenses;
using ID_Indetails.api.Enums;

namespace ID_Indetails.api.DTO.Response.Company;

/// <param name="IsSetUp">False until a super admin first saves the settings; the other values are defaults until then.</param>
/// <param name="TimeZone">From configuration; every calendar date in the system is in this zone.</param>
/// <param name="LogoFileId">The company logo, read through <c>GET /api/files/{id}</c> (or <c>GET /api/company/logo</c>).</param>
/// <param name="Branding">The look of the app: theme, orb and pictures.</param>
public sealed record CompanySettingsResponse(
    bool IsSetUp,
    string Name,
    string? Address,
    string? Website,
    string? ContactEmail,
    long? LogoFileId,
    string TimeZone,
    byte WeekStart,
    bool Use24HourTime,
    string DefaultCurrency,
    DateTime? UpdatedAt,
    bool ProtonReadsFiles,
    bool ProtonReplySuggestions,
    BrandLookResponse Branding,
    bool VoiceTranscripts);

/// <summary>The look of the app, from Company settings; the defaults are the app's own look.</summary>
/// <param name="SignInPictureFileId">Shown beside the sign-in form (<c>GET /api/company/sign-in-picture</c>); null keeps the plain page.</param>
/// <param name="BackgroundMarkFileId">Shown faintly behind the home page (<c>GET /api/company/background-mark</c>); null keeps the company's own mark.</param>
public sealed record BrandLookResponse(BrandTheme Theme, OrbStyle OrbStyle, long? SignInPictureFileId, long? BackgroundMarkFileId)
{
    public static readonly BrandLookResponse Default = new(BrandTheme.Default, OrbStyle.Colour, null, null);
}

/// <summary>What the sign-in page shows before anyone signs in.</summary>
/// <param name="Name">Null until the company settings are saved.</param>
/// <param name="HasLogo">Whether <c>GET /api/company/logo</c> has an image.</param>
/// <param name="LogoFileId">The logo's file, which changes with every new logo: a client can add it to the logo's address so a cached image is never shown.</param>
/// <param name="SupportWhatsApp">The developer's WhatsApp number, digits only (wa.me/{number}), for "Contact the developer" and the sign-in pages.</param>
/// <param name="Look">The theme, orb and pictures; each picture's file id changes with every new one, like the logo's.</param>
public sealed record BrandingResponse(string? Name, bool HasLogo, long? LogoFileId, string SupportWhatsApp, BrandLookResponse Look);

/// <param name="RequiredMinutesPerDay">Hours required on a working day: the span minus the break (the break is paid).</param>
/// <param name="OvertimeThresholdHours">A salary's overtime is paid only past this many hours a month; 0 pays all of it.</param>
public sealed record WorkingTimePolicyResponse(
    long Id,
    DateOnly EffectiveFrom,
    IReadOnlyList<int> WorkDays,
    int StartMinute,
    int EndMinute,
    int BreakMinutes,
    decimal OvertimeMultiplier,
    int RequiredMinutesPerDay,
    int RequiredMinutesPerWeek,
    int OvertimeThresholdHours);

/// <param name="Policies">Every policy, newest first, including ones that haven't started yet.</param>
public sealed record WorkingTimeResponse(WorkingTimePolicyResponse Current, IReadOnlyList<WorkingTimePolicyResponse> Policies);

public sealed record ScheduleDayResponse(int Weekday, int StartMinute, int EndMinute, int RequiredMinutes);

/// <param name="IsOwn">False when the person follows the company week.</param>
/// <param name="NextChangeOn">A change that is set but hasn't started yet.</param>
/// <param name="ChangedOn">The day the schedule in force started (their own, or back to the company week); null when it was
/// never changed. A change starting that day can't be replaced, so after one made today the next starts tomorrow.</param>
public sealed record PersonScheduleResponse(
    long UserId,
    string Name,
    string? Position,
    string Role,
    string? Domain,
    TeamSummaryResponse? Team,
    bool IsOwn,
    DateOnly? OwnSince,
    IReadOnlyList<ScheduleDayResponse> Days,
    int RequiredMinutesPerWeek,
    DateOnly? NextChangeOn,
    long? PhotoFileId,
    DateOnly? ChangedOn);

public sealed record SchedulesResponse(WorkingTimePolicyResponse CompanyWeek, IReadOnlyList<PersonScheduleResponse> People);

public sealed record OverheadAmountResponse(DateOnly EffectiveFrom, decimal Amount);

/// <param name="CurrentAmount">What it costs this month; null when it isn't charged this month.</param>
/// <param name="PerYear">Twelve months at the current amount, while it runs.</param>
public sealed record OverheadLineResponse(
    long Id,
    string Name,
    OverheadGroupSummaryResponse Group,
    string Currency,
    decimal? CurrentAmount,
    decimal? PerYear,
    DateOnly StartedOn,
    DateOnly? EndedOn,
    bool IsCancelled,
    IReadOnlyList<OverheadAmountResponse> Amounts);

public sealed record OverheadGroupSummaryResponse(long Id, string Name);

/// <param name="Lines">How many lines use it, past ones included; only one used by none can be removed.</param>
public sealed record OverheadGroupResponse(long Id, string Name, int Lines);

public sealed record OverheadGroupTotalResponse(long GroupId, string Name, string Currency, decimal Total);

/// <param name="MonthTotals">This month's overhead, one total per currency.</param>
public sealed record OverheadResponse(
    IReadOnlyList<OverheadLineResponse> Lines,
    IReadOnlyList<CurrencyTotalResponse> MonthTotals,
    IReadOnlyList<OverheadGroupTotalResponse> GroupTotals);

/// <param name="Month">First day of the month.</param>
/// <param name="Totals">The month's recurring overhead, one total per currency.</param>
/// <param name="OneOffTotals">The month's one-off expenses, one total per currency.</param>
public sealed record OverheadMonthResponse(
    DateOnly Month,
    IReadOnlyList<CurrencyTotalResponse> Totals,
    IReadOnlyList<CurrencyTotalResponse> OneOffTotals);

/// <param name="CanEdit">The caller may change or remove it: they hold <c>overhead:manage</c> and its month is still the current one.</param>
public sealed record OneOffExpenseResponse(
    long Id,
    string Name,
    OverheadGroupSummaryResponse Group,
    string Currency,
    decimal Amount,
    DateOnly SpentOn,
    DateTime CreatedAt,
    bool CanEdit);

/// <param name="Month">First day of the month.</param>
/// <param name="IsOpen">The month is the current company month: its one-offs can still be changed.</param>
/// <param name="Items">Newest day first.</param>
/// <param name="Totals">One total per currency, never converted.</param>
public sealed record OneOffExpenseListResponse(
    DateOnly Month,
    bool IsOpen,
    IReadOnlyList<OneOffExpenseResponse> Items,
    IReadOnlyList<CurrencyTotalResponse> Totals);

/// <summary>A label payments and expenses are filed under.</summary>
/// <param name="Archived">It can't be picked any more but stays on what already carries it.</param>
/// <param name="InUse">Payments or expenses are filed under it, so it can be archived but not deleted.</param>
public sealed record AccountLabelResponse(long Id, string Name, int Position, bool Archived, bool InUse);

/// <summary>A kind of project a project may carry.</summary>
/// <param name="Archived">It can't be picked any more but stays on the projects that already carry it.</param>
/// <param name="InUse">Projects carry it, so it can be archived but not deleted.</param>
public sealed record ProjectTypeResponse(long Id, string Name, int Position, bool Archived, bool InUse);

/// <summary>A company holiday: every day of it is a paid day off with nothing to log.</summary>
/// <param name="Days">Its days, first to last.</param>
/// <param name="Starts">The days that start at an hour (minutes after midnight); every other day is the whole day.</param>
public sealed record HolidayResponse(long Id, string Name, IReadOnlyList<DateOnly> Days, IReadOnlyList<HolidayStartResponse> Starts);

/// <summary>A holiday day that starts at an hour: a normal working day until <paramref name="Minute"/>, a paid holiday from then on.</summary>
public sealed record HolidayStartResponse(DateOnly Day, int Minute);

/// <summary>
/// Hours already logged on some days, for the holiday form: adding a holiday on them turns those hours into overtime.
/// </summary>
/// <param name="People">How many Design employees logged hours on those days, on days they work.</param>
public sealed record HolidayHoursResponse(int People);
