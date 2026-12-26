using System.ComponentModel;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Controllers;
using ID_Indetails.api.Proton.Actions;
using ID_Indetails.api.Proton.Ui;
using ID_Indetails.api.Services.Common.Abstraction;
using ID_Indetails.api.Services.Company.Abstraction;

namespace ID_Indetails.api.Proton.Tools;

public sealed record CompanyCalendarInput
{
    [Description("One day to see in full: who worked on which project, in which department and when, who was off, and the holiday on it.")]
    public DateOnly? Day { get; init; }

    [Description("Without day: the year whose days to list (this year by default), each with its minutes logged, how many logged them and how many were off.")]
    public int? Year { get; init; }

    [Description("Without day: only this month of the year (1 to 12).")]
    public int? Month { get; init; }
}

public sealed record CalendarDayTotalRow(DateOnly Day, int Minutes, int People, int Off);

public sealed record CalendarEntryRow(string Start, string End, int Minutes, string? Description);

public sealed record CalendarWorkerRow(long Id, string Name, string? Department, int Minutes, IReadOnlyList<CalendarEntryRow> Entries);

public sealed record CalendarProjectRow(long Id, string Title, string Code, int Minutes, IReadOnlyList<CalendarWorkerRow> People);

/// <param name="Paid">Whether their time off that day is paid.</param>
public sealed record CalendarOffRow(long Id, string Name, string? Department, bool Paid);

/// <summary>
/// The company calendar, as GET /api/company/calendar and /days/{day} return it (company:view): Design work across every
/// project a year at a time, or one day in full with the holiday and who was off. Minutes only, never what they cost.
/// </summary>
public sealed class GetCompanyCalendarTool(ICompanyCalendarService calendar, IClock clock) : ProtonReadTool<CompanyCalendarInput>
{
    private const int MaxEntriesPerPerson = 20;

    public override string Name => "get_company_calendar";

    public override string Description =>
        "The company calendar of Design work: for a year (or one month of it), each day's minutes logged, by how many " +
        "people, and how many were off; or one day in full, with each project's people, their department and their " +
        "entries' times and descriptions, the departments' minutes, who was off (paid or not) and the holiday on it.";

    // the year and the day share their policy
    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.Of<CompanyCalendarController>(nameof(CompanyCalendarController.Year));

    protected override ProtonShown ShownOf(CompanyCalendarInput input, ProtonToolOutput output, ProtonToolContext context)
        => ProtonShown.On(input.Day is { } day
            ? new ProtonResultPlace.Page(new OpenPageInput { Page = ProtonPage.CompanyCalendar, Day = day })
            : ProtonResultPlace.ForMonth(ProtonPage.CompanyCalendar, input.Year ?? context.Today.Year, input.Month));

    protected override async Task<ProtonToolOutput> RunAsync(CompanyCalendarInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        if (input.Day is { } day)
        {
            var d = await calendar.DayAsync(day, cancellationToken);
            var projects = d.Projects.Select(p => new CalendarProjectRow(p.Id, p.Title, p.Code, p.Minutes,
                p.People.Select(w => new CalendarWorkerRow(w.Id, w.Name, w.Department, w.Minutes,
                    w.Entries.Take(MaxEntriesPerPerson)
                        .Select(e => new CalendarEntryRow(clock.Local(e.StartedAt), clock.Local(e.EndedAt), e.Minutes, ProtonText.Cut(e.Description, 150)))
                        .ToList())).ToList())).ToList();
            return new ProtonToolOutput(
                new
                {
                    day = d.Day,
                    holiday = d.Holiday,
                    minutes = d.Minutes,
                    projects,
                    departments = d.Departments,
                    off = d.TimeOff.Select(t => new CalendarOffRow(t.Id, t.Name, t.Department, t.Paid)).ToList(),
                },
                d.Projects.Select(p => new ProtonRef(ProtonRefType.Project, p.Id, p.Title, DomainCodes.Design))
                    .Concat(d.TimeOff.Select(t => new ProtonRef(ProtonRefType.Person, t.Id, t.Name, DomainCodes.Design)))
                    .ToList());
        }

        var year = input.Year ?? context.Today.Year;
        if (year is < 2000 or > 2100)
        {
            throw new ProtonToolInputException("Give a year between 2000 and 2100.");
        }

        if (input.Month is < 1 or > 12)
        {
            throw new ProtonToolInputException("A month is 1 to 12.");
        }

        var y = await calendar.YearAsync(year, cancellationToken);
        var days = y.Days.Where(x => input.Month is not { } month || x.Day.Month == month)
            .Select(x => new CalendarDayTotalRow(x.Day, x.Minutes, x.People, x.Off))
            .ToList();
        return ProtonToolOutput.Of(new { year = y.Year, month = input.Month, days });
    }
}
