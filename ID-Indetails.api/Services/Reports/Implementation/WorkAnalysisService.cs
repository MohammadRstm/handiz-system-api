using System.Globalization;
using ID_Indetails.api.Authorization;
using ID_Indetails.api.Business.Auth;
using ID_Indetails.api.Business.Common;
using ID_Indetails.api.Business.Payroll;
using ID_Indetails.api.Business.Proton;
using ID_Indetails.api.Business.WorkEntries;
using ID_Indetails.api.Configuration.Options;
using ID_Indetails.api.Constants;
using ID_Indetails.api.DTO.Request.Reports;
using ID_Indetails.api.DTO.Response.Common;
using ID_Indetails.api.DTO.Response.Insights;
using ID_Indetails.api.DTO.Response.Reports;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Exceptions.Base;
using ID_Indetails.api.Models;
using ID_Indetails.api.Proton.Analysis;
using ID_Indetails.api.Repositories.Company.Abstraction;
using ID_Indetails.api.Repositories.Payroll.Abstraction;
using ID_Indetails.api.Repositories.TimeOff.Abstraction;
using ID_Indetails.api.Repositories.WorkEntries.Abstraction;
using ID_Indetails.api.Services.Auth.Abstraction;
using ID_Indetails.api.Services.Common.Abstraction;
using ID_Indetails.api.Services.Payroll.Abstraction;
using ID_Indetails.api.Services.Payroll.Implementation;
using ID_Indetails.api.Services.Reports.Abstraction;
using ID_Indetails.api.Services.WorkEntries.Implementation;
using Microsoft.Extensions.Options;

namespace ID_Indetails.api.Services.Reports.Implementation;

/// <summary>
/// People's working days, holidays and time off come from the hours ledger's own inputs (<see cref="IPayrollInputs"/>,
/// <see cref="HoursLedger"/>), so a day means the same here as in Salaries and utilization.
/// </summary>
public sealed class WorkAnalysisService(
    ICurrentUser currentUser,
    IPermissionService permissions,
    IWorkEntryRepository entries,
    IPayrollRepository payroll,
    IPayrollInputs inputs,
    ITimeOffRepository timeOff,
    ICompanyRepository company,
    IClock clock,
    IOptions<ProtonOptions> options) : IWorkAnalysisService
{
    /// <summary>The full months someone's usual hours are averaged over.</summary>
    public const int UsualMonths = 3;

    private const int MaxPending = 200;

    public async Task<IReadOnlyList<WorkFactResponse>> FactsAsync(WorkReportQuery query, CancellationToken cancellationToken = default)
    {
        await ViewerAsync(cancellationToken);
        return await LoadAsync(query.From, query.To ?? clock.CompanyToday, query, cancellationToken);
    }

    public async Task<UnusualHoursResponse> UnusualAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken = default)
    {
        await ViewerAsync(cancellationToken);
        var thresholds = ProtonAnalysisService.ThresholdsOf(options.Value.Insights);
        var today = clock.CompanyToday;
        var until = to < today ? to : today;
        var firstDayOfWeek = CompanyCalendar.Of(await company.GetSettingsAsync(cancellationToken: cancellationToken)).FirstDayOfWeek;

        var people = await PeopleAsync(from, null, cancellationToken);
        var months = MonthsOf(from, until);
        var byPerson = (await inputs.ForAsync(people, months, cancellationToken)).Where(m => m.Input.LedgerApplies).ToLookup(m => m.User.Id, m => m.Input);

        var items = new List<UnusualHoursItemResponse>();
        var silent = new List<(PersonRefResponse Person, DateOnly From, DateOnly To, int Days)>();
        var read = new List<(PersonRefResponse Person, IReadOnlyList<HourAnomalyRules.Day> Days)>();
        foreach (var person in people)
        {
            var who = new PersonRefResponse(person.Id, NameOf(person));
            var days = byPerson[person.Id].SelectMany(i => DaysOf(i, from, until)).OrderBy(d => d.Date).ToList();
            if (HourAnomalyRules.LongDays(days) is { Count: > 0 } longDays)
            {
                items.Add(OnDays(UnusualHoursKind.LongDays, who, longDays, HourAnomalyRules.LongDaysRule,
                    $"{who.Name} logged {HourAnomalyRules.LongDayMinutes / 60} h or more on {Count(longDays.Count, "day")} ({Dates(longDays)}): " +
                    $"{Hours(longDays.Sum(d => d.Logged))} h in all, {Hours(longDays.Max(d => d.Logged))} h on the longest."));
            }

            if (HourAnomalyRules.DaysOffWorked(days) is { Count: > 0 } offDays)
            {
                items.Add(OnDays(UnusualHoursKind.WorkOnDaysOff, who, offDays, HourAnomalyRules.DaysOffRule,
                    $"{who.Name} logged {Hours(offDays.Sum(d => d.Logged))} h on {Count(offDays.Count, "day")} off ({Dates(offDays)})."));
            }

            var past = days.Where(d => d.Date < today).ToList();
            read.Add((who, past));
            silent.AddRange(HourAnomalyRules.Silent(past).Select(r => (who, r.From, r.To, r.Days)));
        }

        var nobody = read.SelectMany(p => p.Days)
            .GroupBy(d => d.Date)
            .Where(g => g.All(d => d.Logged == 0) && g.Any(d => d is { Expected: > 0, Off: false, Due: true }))
            .Select(g => g.Key)
            .ToHashSet();
        var shortBlanks = read
            .Select(p => new ShortBlanksResponse(p.Person, HourAnomalyRules.ShortBlanks(p.Days, nobody)))
            .Where(p => p.Days.Count > 0)
            .OrderByDescending(p => p.Days.Count)
            .ThenBy(p => p.Person.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        // the same days for several people are one thing to say
        items.AddRange(silent
            .GroupBy(s => (s.From, s.To))
            .Select(g => new UnusualHoursItemResponse(
                UnusualHoursKind.NothingLogged, g.Select(s => s.Person).ToList(), null, null, g.Key.From, g.Key.To, g.Max(s => s.Days), 0, null,
                $"{(g.Count() == 1 ? g.First().Person.Name : $"{g.Count()} of {Count(people.Count, "person", "people")}")} logged nothing from {Day(g.Key.From)} to {Day(g.Key.To)} " +
                $"({(g.Min(s => s.Days) == g.Max(s => s.Days) ? "" : "up to ")}{Count(g.Max(s => s.Days), "working day")}), with no time off recorded.",
                HourAnomalyRules.SilentRule)));

        // whole weeks, each against the ones before it
        var firstWeek = WorkStats.WeekStartOf(from, firstDayOfWeek);
        var readFrom = firstWeek.AddDays(-7 * thresholds.BaselinePeriods);
        var facts = await LoadAsync(readFrom, until, new WorkReportQuery(), cancellationToken);
        var weeks = new List<DateOnly>();
        for (var week = readFrom; week.AddDays(6) < today && week.AddDays(6) <= until; week = week.AddDays(7))
        {
            weeks.Add(week);
        }

        items.AddRange(WeeksOf(facts, f => f.UserId, weeks, firstDayOfWeek, thresholds, onlyAbove: true).Select(w => OfWeek(
            UnusualHoursKind.PersonWeek, [new PersonRefResponse(w.Any.UserId, w.Any.Person)], null, null, w.Any.Person, w.Week, w.Hours, w.Average, thresholds)));
        items.AddRange(WeeksOf(facts, f => f.ProjectId, weeks, firstDayOfWeek, thresholds, onlyAbove: false).Select(w => OfWeek(
            UnusualHoursKind.ProjectWeek, [], w.Any.ProjectId, w.Any.Project, w.Any.Project, w.Week, w.Hours, w.Average, thresholds)));

        return new UnusualHoursResponse(
            from,
            until,
            people.Count,
            facts.Where(f => f.Day >= from).Select(f => (DateOnly?)f.Day).Max(),
            items
                .OrderBy(i => i.Kind)
                .ThenByDescending(i => i.People.Count)
                .ThenByDescending(i => i.UsualMinutes is { } usual ? Math.Abs(i.Minutes - usual) : i.Days * 1000 + i.Minutes)
                .ToList(),
            shortBlanks,
            nobody.Where(d => !silent.Any(s => d >= s.From && d <= s.To)).Order().ToList(),
            new InsightBasisResponse(
                "Design employees' logged hours against their own schedules, the company holidays and approved time off; and whole weeks " +
                $"against the average of the {thresholds.BaselinePeriods} before them.",
                [HourAnomalyRules.LongDaysRule, HourAnomalyRules.DaysOffRule, HourAnomalyRules.SilentRule, ProtonSignals.UnusualRule(thresholds)],
                ["Why: the data doesn't say. Hours are what people recorded.", "Admins and site staff: they log no hours."]));
    }

    public async Task<TeamCapacityResponse> CapacityAsync(DateOnly firstMonth, int months, long? teamId, CancellationToken cancellationToken = default)
    {
        var actor = await ViewerAsync(cancellationToken);
        var today = clock.CompanyToday;
        var ahead = Enumerable.Range(0, months).Select(i => firstMonth.AddMonths(i)).ToList();
        var thisMonth = WorkStats.MonthStartOf(today);
        var before = Enumerable.Range(1, UsualMonths).Select(i => thisMonth.AddMonths(-i)).Order().ToList();

        var people = await PeopleAsync(firstMonth, teamId, cancellationToken);
        var loaded = (await inputs.ForAsync(people, [.. before, .. ahead], cancellationToken)).Where(m => m.Input.LedgerApplies).ToLookup(m => (m.User.Id, m.Input.Month), m => m.Input);
        var pending = actor.Has(PermissionCodes.TimeOffDecide)
            ? (await timeOff.ListAsync(TimeOffView.Pending, today, 1, MaxPending, cancellationToken)).Items.ToLookup(r => r.Request.UserId, r => (r.Request.FirstDay, r.Request.LastDay))
            : null;

        var rows = new List<(User User, DateOnly Month, MonthAhead Ahead)>();
        foreach (var person in people)
        {
            rows.AddRange(ahead
                .Where(m => loaded.Contains((person.Id, m)))
                .Select(m => (person, m, AheadOf(loaded[(person.Id, m)].First(), pending?[person.Id].ToList()))));
        }

        // a month someone wasn't here for from its first week says nothing of what they usually log
        int? UsualOf(User person)
        {
            var read = before.Where(m => loaded.Contains((person.Id, m))).Select(m => loaded[(person.Id, m)].First()).ToList();
            var since = read.SelectMany(i => i.Work.Select(w => w.Day).Prepend(i.JoinedOn)).DefaultIfEmpty(DateOnly.MaxValue).Min();
            var whole = read.Where(i => since < i.Month.AddDays(7)).Select(i => i.Work.Sum(w => w.Minutes)).ToList();
            return whole.Count == 0 ? null : (int)Math.Round(whole.Average());
        }

        var listed = rows
            .GroupBy(r => r.User.Id)
            .Select(g => (g.First().User, Ahead: g.Select(r => r.Ahead).ToList()))
            .Select(p => new CapacityPersonResponse(
                p.User.Id, NameOf(p.User), p.User.TeamId, p.User.Team?.Name, p.Ahead.Sum(a => a.WorkingDays), p.Ahead.Sum(a => a.ToLog), p.Ahead.Sum(a => a.TimeOffDays),
                pending is null ? null : p.Ahead.Sum(a => a.PendingDays), UsualOf(p.User)))
            .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var usual = listed.ToDictionary(p => p.UserId, p => p.UsualMinutes);
        CapacityMonthResponse MonthOf(DateOnly month)
        {
            var here = rows.Where(r => r.Month == month).ToList();
            var all = here.Select(r => r.Ahead).ToList();
            // usual hours are held against the same people's: not of someone who has left by then or has only just joined
            var working = here.Where(r => r.Ahead.ToLog > 0).ToList();
            var known = working.Where(r => usual[r.User.Id] is not null).ToList();
            return new CapacityMonthResponse(
                month, all.Sum(a => a.ToLog), all.Sum(a => a.Expected), all.Sum(a => a.Holidays), all.Sum(a => a.TimeOff), pending is null ? null : all.Sum(a => a.Pending),
                known.Sum(r => usual[r.User.Id]!.Value), known.Sum(r => r.Ahead.ToLog), working.Count - known.Count);
        }

        return new TeamCapacityResponse(
            ahead.Select(MonthOf).ToList(),
            listed
                .GroupBy(p => (p.TeamId, p.Department))
                .Select(g => new CapacityDepartmentResponse(
                    g.Key.TeamId, g.Key.Department ?? "No department", g.Count(), g.Sum(p => p.HoursToLog), g.Sum(p => p.UsualMinutes ?? 0), g.Count(p => p.UsualMinutes is null)))
                .OrderByDescending(d => d.HoursToLog)
                .ToList(),
            listed,
            before[0],
            thisMonth.AddDays(-1),
            new InsightBasisResponse(
                "Each Design employee's working days in the months to come, by their own schedule: the required hours of each (the paid break " +
                "apart), less company holidays and approved time off.",
                [
                    $"Usual hours are what someone logged in an average month of the last {UsualMonths} full ones.",
                    "A department is the person's department today.",
                ],
                [
                    "Which project someone will work on: no plan of it is recorded.",
                    "Leave nobody has asked for yet, sickness, and people who will join.",
                    .. pending is null ? new[] { "Time off waiting for an answer: only those who decide on it see it." } : [],
                ]));
    }

    private sealed record MonthAhead(int WorkingDays, int ToLog, int Expected, int Holidays, int TimeOffDays, int TimeOff, int PendingDays, int Pending);

    private static MonthAhead AheadOf(SalaryCalculator.Input input, IReadOnlyList<(DateOnly First, DateOnly Last)>? pending)
    {
        var days = HoursLedger.WorkingDaysIn(input.Month, input.Month.AddMonths(1), input.JoinedOn, input.LeftOn, input.Calendar, input.Gaps);
        if (input.Excuses.Any(e => e.Kind == ExcuseKind.WholeMonth))
        {
            return new MonthAhead(0, 0, 0, 0, days.Count, days.Sum(d => d.Hours.Required), 0, 0);
        }

        var off = input.Excuses.SelectMany(e => e.Days).ToHashSet();
        var holidays = days.Where(d => input.Calendar.Holidays.Contains(d.Day)).ToList();
        var away = days.Where(d => off.Contains(d.Day) && !input.Calendar.Holidays.Contains(d.Day)).ToList();
        var left = days.Where(d => !off.Contains(d.Day) && !input.Calendar.Holidays.Contains(d.Day)).ToList();
        var asked = left.Where(d => pending?.Any(p => d.Day >= p.First && d.Day <= p.Last) == true).ToList();
        var excused = input.Excuses.Sum(e => e.Minutes ?? 0);
        return new MonthAhead(
            left.Count,
            Math.Max(0, left.Sum(d => d.Hours.Required) - excused),
            Math.Max(0, left.Sum(d => d.Hours.Expected) - excused),
            holidays.Sum(d => d.Hours.Required),
            away.Count,
            away.Sum(d => d.Hours.Required) + excused,
            asked.Count,
            asked.Sum(d => d.Hours.Required));
    }

    /// <summary>Someone's days of a month within the period, each with what their schedule has and what they logged.</summary>
    private static IEnumerable<HourAnomalyRules.Day> DaysOf(SalaryCalculator.Input input, DateOnly from, DateOnly until)
    {
        var next = input.Month.AddMonths(1);
        var first = from > input.Month ? from : input.Month;
        var end = until < next ? until.AddDays(1) : next;
        // the days they had to be here; on any other day their schedule still says whether it was a day off
        var employed = HoursLedger.WorkingDaysIn(first, end, input.JoinedOn, input.LeftOn, input.Calendar, input.Gaps).Select(d => d.Day).ToHashSet();
        var whole = input.Excuses.Any(e => e.Kind == ExcuseKind.WholeMonth);
        var off = input.Excuses.SelectMany(e => e.Days).ToHashSet();
        var logged = input.Work.GroupBy(w => w.Day).ToDictionary(g => g.Key, g => g.Sum(w => w.Minutes));
        for (var day = first; day < end; day = day.AddDays(1))
        {
            yield return new HourAnomalyRules.Day(
                day, logged.GetValueOrDefault(day), input.Calendar.ExpectedHoursOn(day)?.Span ?? 0, off.Contains(day) || input.Calendar.Holidays.Contains(day),
                employed.Contains(day) && !whole);
        }
    }

    private static IEnumerable<(WorkFactResponse Any, DateOnly Week, decimal Hours, decimal Average)> WeeksOf(
        IReadOnlyList<WorkFactResponse> facts, Func<WorkFactResponse, long> key, IReadOnlyList<DateOnly> weeks, DayOfWeek firstDayOfWeek,
        ProtonThresholds thresholds, bool onlyAbove)
        => facts.GroupBy(key).SelectMany(g =>
        {
            var minutes = g.GroupBy(f => WorkStats.WeekStartOf(f.Day, firstDayOfWeek)).ToDictionary(w => w.Key, w => w.Sum(f => f.Minutes));
            var hours = weeks.Select(w => minutes.GetValueOrDefault(w) / 60m).ToList();
            return HourAnomalyRules.FarFromAverage(hours, thresholds.BaselinePeriods, onlyAbove, thresholds).Select(f => (g.First(), weeks[f.Week], f.Hours, f.Average));
        });

    private static UnusualHoursItemResponse OnDays(
        UnusualHoursKind kind, PersonRefResponse who, IReadOnlyList<HourAnomalyRules.Day> days, string rule, string fact)
        => new(kind, [who], null, null, days[0].Date, days[^1].Date, days.Count, days.Sum(d => d.Logged), null, fact, rule);

    private static UnusualHoursItemResponse OfWeek(
        UnusualHoursKind kind, IReadOnlyList<PersonRefResponse> people, long? projectId, string? project, string name, DateOnly week, decimal hours, decimal average,
        ProtonThresholds thresholds)
        => new(kind, people, projectId, project, week, week.AddDays(6), 7, (int)Math.Round(hours * 60), (int)Math.Round(average * 60),
            $"{name} had {hours.ToString("0.#", CultureInfo.InvariantCulture)} h in the week of {Day(week)}, against {average.ToString("0.#", CultureInfo.InvariantCulture)} h " +
            $"in an average week of the {thresholds.BaselinePeriods} before.",
            ProtonSignals.UnusualRule(thresholds));

    private async Task<IReadOnlyList<WorkFactResponse>> LoadAsync(DateOnly? from, DateOnly to, WorkReportQuery query, CancellationToken cancellationToken)
        => (await entries.FactsAsync(
                new WorkEntrySearch(
                    query.UserId, query.ProjectId, query.ClientId, from is { } first ? clock.CompanyDayStartUtc(first) : null, clock.CompanyDayStartUtc(to.AddDays(1)),
                    InternalOnly: query.Internal),
                cancellationToken))
            .Select(f => new WorkFactResponse(
                clock.ToCompanyDate(f.StartedAt), f.ProjectId, f.Project, f.ProjectStatus, f.ClientId, f.Client, f.UserId, f.Person, f.TeamId, f.Department,
                f.Minutes, f.OutsideScope))
            .ToList();

    private async Task<IReadOnlyList<User>> PeopleAsync(DateOnly since, long? teamId, CancellationToken cancellationToken)
        => (await payroll.PeopleAsync([DomainCodes.Design], false, DomainCodes.Design, null, since, cancellationToken))
            .Where(PayrollInputs.LedgerApplies)
            .Where(p => teamId is null || p.TeamId == teamId)
            .ToList();

    private async Task<UserAccess> ViewerAsync(CancellationToken cancellationToken)
    {
        var actor = (await permissions.GetAccessAsync(currentUser.Id, cancellationToken)).Require(PermissionCodes.ReportView);
        return actor.CanSee(DomainCodes.Design) ? actor : throw new NotFoundException("Domain not found.");
    }

    private static List<DateOnly> MonthsOf(DateOnly from, DateOnly to)
    {
        var months = new List<DateOnly>();
        for (var month = WorkStats.MonthStartOf(from); month <= to; month = month.AddMonths(1))
        {
            months.Add(month);
        }

        return months;
    }

    private static string NameOf(User user) => PersonName.Of(user.FirstName, user.LastName, user.Email);

    private static string Dates(IReadOnlyList<HourAnomalyRules.Day> days)
        => days.Count <= 4 ? string.Join(", ", days.Select(d => Day(d.Date))) : $"between {Day(days[0].Date)} and {Day(days[^1].Date)}";

    private static string Count(int count, string one, string? many = null) => count == 1 ? $"1 {one}" : $"{count} {many ?? one + "s"}";

    private static string Hours(int minutes) => (minutes / 60m).ToString("0.#", CultureInfo.InvariantCulture);

    private static string Day(DateOnly day) => day.ToString("d MMM yyyy", CultureInfo.InvariantCulture);
}
