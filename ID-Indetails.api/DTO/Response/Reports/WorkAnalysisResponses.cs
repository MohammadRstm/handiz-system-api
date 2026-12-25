using ID_Indetails.api.Business.WorkEntries;
using ID_Indetails.api.DTO.Response.Common;
using ID_Indetails.api.DTO.Response.Insights;
using ID_Indetails.api.Enums;

namespace ID_Indetails.api.DTO.Response.Reports;

/// <summary>A work entry as an analysis adds it up, on its company day.</summary>
/// <param name="TeamId">The department the hours were logged in; null when the person had none.</param>
public sealed record WorkFactResponse(
    DateOnly Day,
    long ProjectId,
    string Project,
    ProjectStatus ProjectStatus,
    long? ClientId,
    string? Client,
    long UserId,
    string Person,
    long? TeamId,
    string? Department,
    int Minutes,
    bool OutsideScope);

/// <summary>Something unusual in the logged hours: what was measured, and the rule that calls it so. Never why.</summary>
/// <param name="People">Who it is about, by name; empty for a project's week.</param>
/// <param name="Days">How many days it covers: the long days, the days off worked, the working days with nothing logged; a week's 7.</param>
/// <param name="Minutes">What was logged on them.</param>
/// <param name="UsualMinutes">A week's average before it.</param>
public sealed record UnusualHoursItemResponse(
    UnusualHoursKind Kind,
    IReadOnlyList<PersonRefResponse> People,
    long? ProjectId,
    string? ProjectTitle,
    DateOnly From,
    DateOnly To,
    int Days,
    int Minutes,
    int? UsualMinutes,
    string Fact,
    string Rule);

/// <param name="People">How many people's days were read.</param>
/// <param name="LastDayLogged">The latest day anyone logged work in the period; null when nobody did.</param>
/// <param name="ShortBlanks">Working days someone logged nothing on with no time off, too few in a row to be an item; without the days nobody logged on.</param>
/// <param name="NobodyLogged">Working days nobody logged anything on, outside the runs that are items.</param>
public sealed record UnusualHoursResponse(
    DateOnly From,
    DateOnly To,
    int People,
    DateOnly? LastDayLogged,
    IReadOnlyList<UnusualHoursItemResponse> Items,
    IReadOnlyList<ShortBlanksResponse> ShortBlanks,
    IReadOnlyList<DateOnly> NobodyLogged,
    InsightBasisResponse Basis);

public sealed record ShortBlanksResponse(PersonRefResponse Person, IReadOnlyList<DateOnly> Days);

/// <param name="HoursToLog">Minutes: the required hours of the working days, less company holidays and approved time off.</param>
/// <param name="PendingMinutes">What time off still waiting for an answer would take off that; null when the caller doesn't decide on it.</param>
/// <param name="ExpectedMinutes">The same days with their paid break, as Salaries and utilization expect them.</param>
/// <param name="UsualMinutes">What the people here that month logged in an average month of the last three full ones.</param>
/// <param name="ComparableMinutes">The part of <paramref name="HoursToLog"/> that is of people who have a usual month: what <paramref name="UsualMinutes"/> can be held against.</param>
/// <param name="WithoutUsual">People here that month with no full month behind them yet.</param>
public sealed record CapacityMonthResponse(
    DateOnly Month, int HoursToLog, int ExpectedMinutes, int HolidayMinutes, int TimeOffMinutes, int? PendingMinutes, int UsualMinutes, int ComparableMinutes, int WithoutUsual);

/// <summary>Someone's hours to come over all the months asked for.</summary>
/// <param name="WorkingDays">Their working days, less holidays and approved time off.</param>
/// <param name="UsualMinutes">What they logged in an average month of the last three full ones; null when they weren't here for one.</param>
public sealed record CapacityPersonResponse(
    long UserId, string Name, long? TeamId, string? Department, int WorkingDays, int HoursToLog, int TimeOffDays, int? PendingDays, int? UsualMinutes);

/// <param name="WithoutUsual">Its people with no full month behind them yet: in <paramref name="HoursToLog"/>, not in <paramref name="UsualMinutes"/>.</param>
public sealed record CapacityDepartmentResponse(long? TeamId, string Name, int People, int HoursToLog, int UsualMinutes, int WithoutUsual);

/// <summary>The hours Design's people have to log in months to come. Hours only: never pay.</summary>
/// <param name="UsualFrom">The first of the three full months the usual hours are averaged over.</param>
public sealed record TeamCapacityResponse(
    IReadOnlyList<CapacityMonthResponse> Months,
    IReadOnlyList<CapacityDepartmentResponse> Departments,
    IReadOnlyList<CapacityPersonResponse> People,
    DateOnly UsualFrom,
    DateOnly UsualTo,
    InsightBasisResponse Basis);
