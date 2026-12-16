using ID_Indetails.api.DTO.Response.Insights;
using ID_Indetails.api.Enums;

namespace ID_Indetails.api.DTO.Response.Reports;

/// <param name="Hard">Makes someone overloaded on its own.</param>
/// <param name="Fact">What was measured, in words.</param>
/// <param name="Rule">The rule that fired, in words, with its threshold.</param>
public sealed record WorkloadSignResponse(WorkloadSignKind Kind, bool Hard, string Fact, string Rule);

/// <summary>A Design employee's hours over the last 4 weeks, to yesterday. Hours only, never pay.</summary>
/// <param name="AvailableMinutes">What there was to log: expected hours less excused days and time off.</param>
/// <param name="OvertimeMinutes">Overtime as employees see it.</param>
/// <param name="Pace">Logged ÷ available, a fraction (0.92 is 92%); null with under 40 hours to log.</param>
public sealed record WorkloadHoursResponse(int LoggedMinutes, int AvailableMinutes, int OvertimeMinutes, decimal? Pace);

/// <summary>A project someone worked on in the last 2 weeks (Design), or a site they oversee (Execution).</summary>
/// <param name="Minutes">Their minutes on it in the last 2 weeks; null for a site.</param>
/// <param name="Due">Its target date is in the next 2 weeks or already past.</param>
public sealed record WorkloadProjectResponse(long ProjectId, string Title, ProjectStatus Status, DateOnly? TargetDate, bool Due, int? Minutes);

/// <summary>Their open requirements on open projects.</summary>
/// <param name="DueSoon">Due today or in the 13 days after.</param>
/// <param name="NextDeadline">The soonest of those, if any.</param>
public sealed record WorkloadRequirementsResponse(int Overdue, int DueSoon, DateOnly? NextDeadline);

/// <summary>The meetings they are in (invited or attending) from today to 6 days ahead.</summary>
public sealed record WorkloadMeetingsResponse(int Count, int Minutes);

/// <summary>Their granted time off in the next 2 weeks.</summary>
/// <param name="WorkingDays">How many of its days are their working days.</param>
public sealed record WorkloadAwayResponse(DateOnly FirstDay, DateOnly LastDay, int WorkingDays, bool OffToday);

/// <param name="RoomRank">Their place from most room (1) to least, by the stated order.</param>
/// <param name="Hours">Design only; null for site staff, who log no hours.</param>
/// <param name="Projects">Design: the open projects they worked on in the last 2 weeks, most minutes first. Execution: the sites they oversee, active first.</param>
/// <param name="Signs">Signs of load, hard ones first.</param>
/// <param name="Room">What shows room; empty unless the level is has_room.</param>
/// <param name="Caveats">What holds room back, or keeps their hours from saying anything.</param>
public sealed record WorkloadPersonResponse(
    long UserId,
    string Name,
    long? PhotoFileId,
    long? TeamId,
    string? Department,
    WorkloadLevel Level,
    int RoomRank,
    WorkloadHoursResponse? Hours,
    IReadOnlyList<WorkloadProjectResponse> Projects,
    WorkloadRequirementsResponse Requirements,
    WorkloadMeetingsResponse Meetings,
    WorkloadAwayResponse? Away,
    IReadOnlyList<WorkloadSignResponse> Signs,
    IReadOnlyList<WorkloadSignResponse> Room,
    IReadOnlyList<WorkloadSignResponse> Caveats);

public sealed record WorkloadCountsResponse(int Overloaded, int Busy, int Steady, int HasRoom);

/// <summary>
/// How loaded each person of a business is, from stated rules: Design employees by their hours and what is ahead of
/// them, site staff by the sites they oversee and what is ahead. Never pay, never a judgement of how well anyone works.
/// </summary>
/// <param name="HoursFrom">The first day of the 4 weeks hours are read over (Design); null for Execution.</param>
/// <param name="HoursTo">Their last day, yesterday; null for Execution.</param>
/// <param name="AheadTo">The last day looked ahead to: today and the 13 days after.</param>
/// <param name="People">Most loaded first: by level, then their room rank from the end.</param>
public sealed record WorkloadResponse(
    string Domain,
    DateOnly Today,
    DateOnly? HoursFrom,
    DateOnly? HoursTo,
    DateOnly AheadTo,
    WorkloadCountsResponse Counts,
    IReadOnlyList<WorkloadPersonResponse> People,
    InsightBasisResponse Basis);
