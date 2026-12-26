using System.ComponentModel;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Controllers;
using ID_Indetails.api.DTO.Request.Employees;
using ID_Indetails.api.DTO.Request.TimeOff;
using ID_Indetails.api.DTO.Response.TimeOff;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Proton.Actions;
using ID_Indetails.api.Proton.Ui;
using ID_Indetails.api.Services.Common.Abstraction;
using ID_Indetails.api.Services.Employees.Abstraction;
using ID_Indetails.api.Services.Messaging.Abstraction;
using ID_Indetails.api.Services.TimeOff.Abstraction;

namespace ID_Indetails.api.Proton.Tools;

public sealed record ListTimeOffInput
{
    [Description("pending (waiting for a decision, soonest first), current (approved and not over yet) or past (everything else, latest first). Default pending.")]
    public TimeOffView? View { get; init; }

    [Description("The page of 50, from 1. Default 1.")]
    public int? Page { get; init; }
}

/// <param name="Person">Who asked (or the support staff member it was recorded for).</param>
/// <param name="WorkingDays">Their working days from the first day to the last.</param>
/// <param name="DaysTaken">Working days actually taken off.</param>
/// <param name="TakenThisYear">Working days of time off they have taken this calendar year.</param>
/// <param name="Meetings">Meetings they are already in during it: they stay.</param>
public sealed record TimeOffRow(
    long Id,
    string? Person,
    long? PersonId,
    string? Department,
    DateOnly FirstDay,
    DateOnly LastDay,
    string Reason,
    TimeOffStatus Status,
    bool? IsPaid,
    int WorkingDays,
    int DaysTaken,
    string? DecidedBy,
    string? DecisionNote,
    DateOnly? EndedOn,
    string? EndedBy,
    string? EndNote,
    int? TakenThisYear,
    IReadOnlyList<TimeOffMeetingRow>? Meetings);

/// <param name="Starts">Company time.</param>
public sealed record TimeOffMeetingRow(long Id, string? Topic, string Starts, string Ends);

/// <summary>
/// The time-off requests to decide on or look back at, as GET /api/time-off returns them (time_off:decide, the super
/// admins): who asked, the days, why, whether it is paid, the working days it takes and those taken this year.
/// </summary>
public sealed class ListTimeOffTool(ITimeOffService timeOff, IClock clock) : ProtonReadTool<ListTimeOffInput>
{
    public const int PageSize = 50;

    public override string Name => "list_time_off";

    public override string Description =>
        "Time-off requests, for those who decide them: pending ones waiting for a decision (soonest first), current ones " +
        "(approved and not over yet) or past ones. Each has the person, their department, the days, their reason, the " +
        "status, whether it is paid (once approved), its working days, the working days of time off they took this year " +
        "and the meetings they are in during it. There is no yearly allowance. Use the id with propose_time_off_decision.";

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.Of<TimeOffController>(nameof(TimeOffController.List));

    protected override ProtonShown ShownOf(ListTimeOffInput input, ProtonToolOutput output, ProtonToolContext context)
        => ProtonShown.On(ProtonResultPlace.OnPage(ProtonPage.TimeOff)).NearWhen(input.View is not null, ProtonShown.WithoutFilter);

    protected override async Task<ProtonToolOutput> RunAsync(ListTimeOffInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var query = new TimeOffListQuery { View = input.View ?? TimeOffView.Pending, Page = input.Page ?? 1, PageSize = PageSize };
        await context.ValidateAsync(query, cancellationToken);
        var page = await timeOff.ListAsync(query, cancellationToken);
        var rows = page.Items.Select(r => TimeOffText.Row(r, clock)).ToList();
        return new ProtonToolOutput(
            new { view = query.View, page = query.Page, total = page.TotalCount, more = query.Page * PageSize < page.TotalCount, requests = rows },
            page.Items.Where(r => r.Person is not null)
                .Select(r => new ProtonRef(ProtonRefType.Person, r.Person!.Id, r.Person.Name, DomainCodes.Design))
                .DistinctBy(r => r.Id)
                .ToList());
    }
}

public sealed record ListMyTimeOffInput;

/// <param name="IsPaid">Null until approved.</param>
public sealed record MyTimeOffRow(
    long Id,
    DateOnly FirstDay,
    DateOnly LastDay,
    string Reason,
    TimeOffStatus Status,
    bool? IsPaid,
    int WorkingDays,
    int DaysTaken,
    string? DecisionNote,
    DateOnly? EndedOn,
    string? EndNote);

/// <summary>The caller's own time-off requests, as GET /api/me/time-off returns them (Design employees).</summary>
public sealed class ListMyTimeOffTool(ITimeOffService timeOff) : ProtonReadTool<ListMyTimeOffInput>
{
    public override string Name => "list_my_time_off";

    public override string Description =>
        "The user's own time-off requests, latest first: the days, their reason, the status (pending, approved, declined, " +
        "withdrawn, expired, cancelled, rejected or ended), whether it is paid once approved, and the working days it takes.";

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.Of<MeTimeOffController>(nameof(MeTimeOffController.Mine));

    protected override ProtonShown ShownOf(ListMyTimeOffInput input, ProtonToolOutput output, ProtonToolContext context)
        => ProtonShown.On(ProtonResultPlace.OnPage(ProtonPage.MyTimeOff));

    protected override async Task<ProtonToolOutput> RunAsync(ListMyTimeOffInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var mine = await timeOff.MineAsync(cancellationToken);
        return ProtonToolOutput.Of(new
        {
            requests = mine.Take(50).Select(r => new MyTimeOffRow(
                r.Id, r.FirstDay, r.LastDay, r.Reason, r.Status, r.IsPaid, r.WorkingDays, r.DaysTaken, r.DecisionNote, r.EndedOn, r.EndNote)).ToList(),
        });
    }
}

public sealed record WhoIsAwayInput
{
    [Description("The first day to look at. Leave out for today.")]
    public DateOnly? From { get; init; }

    [Description("The last day to look at (at most 92 days after the first). Leave out for the first day alone.")]
    public DateOnly? To { get; init; }
}

/// <param name="LastDay">The last day actually taken off.</param>
public sealed record AwayRow(long UserId, string Name, DateOnly FirstDay, DateOnly LastDay);

/// <summary>
/// Who is off on any day of a range, as GET /api/time-off/away returns it (everyone signed in, for the Off flags): never
/// whether it is paid, nor why. People are named as the caller's own contacts (or the people list, for those who see it)
/// name them; anyone else is only counted.
/// </summary>
public sealed class WhoIsAwayTool(ITimeOffService timeOff, IMessagingService messaging, IEmployeeService employees) : ProtonReadTool<WhoIsAwayInput>
{
    private const int MaxLookups = 30;

    private static readonly ProtonEndpoint People = ProtonEndpoint.Of<EmployeesController>(nameof(EmployeesController.List));

    public override string Name => "who_is_away";

    public override string Description =>
        "Who is off (approved time off) on a day or on any day of a range of up to 92 days, today by default, and until " +
        "when: never whether it is paid, nor why. Use it for \"who is off today?\", \"is anyone away next week?\".";

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.OfRuleBased<TimeOffController>(nameof(TimeOffController.Away));

    protected override ProtonShown ShownOf(WhoIsAwayInput input, ProtonToolOutput output, ProtonToolContext context)
    {
        var first = input.From ?? context.Today;
        return (input.To ?? first) == first
            ? ProtonShown.On(new ProtonResultPlace.Page(new OpenPageInput { Page = ProtonPage.CompanyCalendar, Day = first }))
            : ProtonShown.Near("the calendar has the whole month", ProtonResultPlace.ForMonth(ProtonPage.CompanyCalendar, first.Year, first.Month));
    }

    protected override async Task<ProtonToolOutput> RunAsync(WhoIsAwayInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var from = input.From ?? context.Today;
        var query = new AwayQuery { From = from, To = input.To ?? from };
        await context.ValidateAsync(query, cancellationToken);
        var away = await timeOff.AwayAsync(query, cancellationToken);

        var names = (await messaging.ContactsAsync(cancellationToken)).ToDictionary(c => c.Id, c => c.Name);
        if (away.Any(a => !names.ContainsKey(a.UserId)) && await context.CanCallAsync(People))
        {
            foreach (var id in away.Select(a => a.UserId).Where(id => !names.ContainsKey(id)).Distinct().Take(MaxLookups))
            {
                var found = (await employees.ListAsync(new EmployeeListQuery { Id = id, PageSize = 1 }, cancellationToken)).Items.FirstOrDefault();
                if (found is not null)
                {
                    names[id] = $"{found.FirstName} {found.LastName}".Trim() is { Length: > 0 } name ? name : found.Email;
                }
            }
        }

        var rows = away.Where(a => names.ContainsKey(a.UserId))
            .Select(a => new AwayRow(a.UserId, names[a.UserId], a.FirstDay, a.LastDay))
            .OrderBy(a => a.FirstDay).ThenBy(a => a.Name)
            .ToList();
        return new ProtonToolOutput(
            new { from = query.From, to = query.To, away = rows, othersAway = away.Count(a => !names.ContainsKey(a.UserId)) },
            rows.DistinctBy(r => r.UserId).Select(r => new ProtonRef(ProtonRefType.Person, r.UserId, r.Name)).ToList());
    }
}

internal static class TimeOffText
{
    public static TimeOffRow Row(TimeOffResponse r, IClock clock) => new(
        r.Id, r.Person?.Name, r.Person?.Id, r.Person?.DepartmentName, r.FirstDay, r.LastDay, r.Reason, r.Status, r.IsPaid,
        r.WorkingDays, r.DaysTaken, r.DecidedByName, r.DecisionNote, r.EndedOn, r.EndedByName, r.EndNote, r.TakenThisYear,
        r.Meetings is { Count: > 0 } meetings
            ? meetings.Select(m => new TimeOffMeetingRow(m.Id, m.Topic, clock.Local(m.StartsAt), clock.Local(m.EndsAt))).ToList()
            : null);
}
