using System.Globalization;
using System.Text;
using ID_Indetails.api.Authorization;
using ID_Indetails.api.Business.Auth;
using ID_Indetails.api.Business.Employees;
using ID_Indetails.api.Business.Pay;
using ID_Indetails.api.Business.Payroll;
using ID_Indetails.api.Constants;
using ID_Indetails.api.DTO.Request.Payroll;
using ID_Indetails.api.DTO.Response.Auth;
using ID_Indetails.api.DTO.Response.Common;
using ID_Indetails.api.DTO.Response.Payroll;
using ID_Indetails.api.Exceptions.Base;
using ID_Indetails.api.Models;
using ID_Indetails.api.Repositories.Payroll.Abstraction;
using ID_Indetails.api.Services.Auth.Abstraction;
using ID_Indetails.api.Services.Common.Abstraction;
using ID_Indetails.api.Services.Common.Implementation;
using ID_Indetails.api.Services.Payroll.Abstraction;

namespace ID_Indetails.api.Services.Payroll.Implementation;

/// <summary>
/// Salaries of everyone with a pay record in the caller's domains, calculated for a month from pay
/// history, working time, schedules, work entries and excuses (one query per source).
/// </summary>
public sealed class SalaryService(
    ICurrentUser currentUser,
    IPermissionService permissions,
    IPayrollRepository payroll,
    IPayrollInputs inputs,
    ISalaryAdvanceRepository advances,
    ISalaryAdvanceSchedules advanceSchedules,
    ISalaryAdvanceService advanceService,
    IClock clock) : ISalaryService
{
    private sealed record Computed(User User, SalaryCalculator.Result Result, IReadOnlyList<HourExcuse> Excuses, SalaryCalculator.Input Input, PersonMonth Month);

    public async Task<SalariesResponse> ListAsync(SalaryListQuery query, CancellationToken cancellationToken = default)
    {
        (await permissions.GetAccessAsync(currentUser.Id, cancellationToken)).Require(PermissionCodes.SalaryView);
        var (month, computed, withoutPay) = await CalculateAsync(query.Month, query.Domain, query.Search, query.Role, null, cancellationToken);
        var rows = await RowsAsync(month, computed, cancellationToken);
        var policy = (await inputs.PoliciesAsync(cancellationToken)).LastOrDefault(p => p.EffectiveFrom <= clock.CompanyToday);

        return new SalariesResponse(
            month,
            InProgress(month),
            policy?.OvertimeMultiplier ?? 1m,
            new PagedResponse<SalaryRowResponse>(
                rows.Skip((query.Page - 1) * query.PageSize).Take(query.PageSize).ToList(), query.Page, query.PageSize, rows.Count),
            Totals(rows),
            new SalarySummaryResponse(
                rows.Count,
                rows.Sum(r => r.NormalMinutes),
                computed.Sum(c => c.Result.OvertimeMinutes),
                rows.Sum(r => r.MadeUpMinutes),
                rows.Count(r => r.ShortMinutes > 0),
                rows.Sum(r => r.OvertimePaidMinutes),
                rows.Sum(r => r.ShortMinutes ?? 0),
                rows.Any(r => r.ExpectedMinutes is not null) ? rows.Sum(r => r.ExpectedMinutes ?? 0) : null,
                rows.Any(r => r.ExpectedFullMonthMinutes is not null) ? rows.Sum(r => r.ExpectedFullMonthMinutes ?? 0) : null),
            withoutPay.Select(u => new PersonWithoutPayResponse(u.Id, NameOf(u), u.RoleCode, u.DomainCode)).ToList(),
            await advanceService.SummaryAsync(cancellationToken));
    }

    public async Task<SalaryYearResponse> YearAsync(SalaryYearQuery query, CancellationToken cancellationToken = default)
    {
        var actor = (await permissions.GetAccessAsync(currentUser.Id, cancellationToken)).Require(PermissionCodes.SalaryView);
        var today = clock.CompanyToday;
        var year = query.Year ?? today.Year;
        if (year > today.Year)
        {
            throw new RequestValidationException(ErrorCodes.SalaryMonthInFuture, "year", "Salaries can't be shown for a future year.");
        }

        var months = Enumerable.Range(1, 12).Select(m => new DateOnly(year, m, 1)).Where(m => m <= today).ToList();
        var people = (await payroll.PeopleAsync(
                actor.VisibleDomains, EmployeeRules.CanSee(actor, null), query.Domain, query.Search?.Trim(), months[0], cancellationToken))
            .Where(p => query.Role is null || p.RoleCode == query.Role)
            .ToList();
        var paid = (await inputs.ForAsync(people, months, cancellationToken))
            .Select(p => (p.User, p.Input.Month, Result: SalaryCalculator.Calculate(p.Input)))
            .Where(p => p.Result is not null)
            .ToList();

        var rows = paid
            .GroupBy(p => p.User.Id)
            .Select(g =>
            {
                var user = g.First().User;
                return new SalaryYearRowResponse(
                    user.Id,
                    NameOf(user),
                    user.Email,
                    user.RoleCode,
                    user.DomainCode,
                    user.Team is null ? null : new TeamSummaryResponse(user.Team.Id, user.Team.Name),
                    user.PhotoFileId,
                    user.Position,
                    g.OrderBy(p => p.Month)
                        .Select(p => new SalaryYearMonthResponse(p.Month, p.Result!.Terms.Amount, p.Result.Terms.Currency, p.Result.Total))
                        .ToList());
            })
            .ToList();
        var totals = paid
            .GroupBy(p => (p.Month, p.Result!.Terms.Currency))
            .OrderBy(g => g.Key.Month)
            .ThenBy(g => g.Key.Currency)
            .Select(g => new SalaryYearTotalResponse(g.Key.Month, g.Key.Currency, g.Count(), g.Sum(p => p.Result!.Total)))
            .ToList();

        return new SalaryYearResponse(year, months, rows, totals);
    }

    public async Task<SalaryDetailResponse> GetAsync(long userId, SalaryMonthQuery query, CancellationToken cancellationToken = default)
    {
        (await permissions.GetAccessAsync(currentUser.Id, cancellationToken)).Require(PermissionCodes.SalaryView);
        var (month, computed, _) = await CalculateAsync(query.Month, null, null, null, userId, cancellationToken);
        var person = computed.SingleOrDefault() ?? throw new NotFoundException("No salary for this person in that month.");
        var (result, input) = (person.Result, person.Input);
        int MadeUp(Overtime.Split w) => result.Ledger?.MadeUpByWork.GetValueOrDefault(w.Id) ?? 0;
        var employedDays = HoursLedger.Days(month, month.AddMonths(1))
            .Where(d => d >= input.JoinedOn && !(d > input.LeftOn) && !Employment.InGap(input.Gaps, d))
            .ToList();
        // a company holiday is paid already, so it isn't offered to excuse
        var workingDays = employedDays
            .Select(d => (Day: d, Hours: input.Calendar.WorkingHoursOn(d)))
            .Where(d => d.Hours is not null)
            .Select(d => new SalaryDayResponse(d.Day, d.Hours!.Required))
            .ToList();
        IReadOnlyList<HolidayDayResponse> holidays = input.LedgerApplies
            ? employedDays
                .Where(d => input.Calendar.HolidayOn(d) is not null && input.Calendar.HoursOn(d) is not null)
                .Select(d => new HolidayDayResponse(d, input.Calendar.HolidayOn(d)!, input.Calendar.HolidayStartOn(d)))
                .ToList()
            : [];

        var repaid = await AdvanceRepaymentsAsync(month, computed, cancellationToken);

        return new SalaryDetailResponse(
            ToRow(person, repaid.GetValueOrDefault(userId)),
            InProgress(month),
            result.DeductionMinutes,
            result.Ledger?.MissedDays ?? [],
            result.Work.Where(w => w.Overtime > 0)
                .Select(w => new OvertimeWorkResponse(w.Id, w.Day, w.Minutes, w.Overtime, MadeUp(w), result.PaidOvertimeByWork?.GetValueOrDefault(w.Id) ?? 0))
                .ToList(),
            person.Excuses.Select(HourExcuseService.ToResponse).ToList(),
            workingDays,
            await ProjectsAsync(userId, month, result, input, cancellationToken),
            MonthTimeOffResponse.Of(person.Month),
            await advanceService.ForSalaryAsync(person.User, month, cancellationToken),
            (result.Parts ?? []).Select(p => new SalaryPartResponse(p.From, p.To, p.Salary, p.OvertimeRate, p.Days, p.Pay)).ToList(),
            holidays);
    }

    /// <summary>The month's work grouped by project, each entry paid as Project pay pays it.</summary>
    private async Task<IReadOnlyList<SalaryProjectResponse>> ProjectsAsync(
        long userId,
        DateOnly month,
        SalaryCalculator.Result result,
        SalaryCalculator.Input input,
        CancellationToken cancellationToken)
    {
        if (result.Work.Count == 0)
        {
            return [];
        }

        // A day either side covers the time-zone offset, as the salary's own work does.
        var projectOf = (await payroll.WorkAsync(
                [userId],
                month.AddDays(-1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc),
                month.AddMonths(1).AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc),
                cancellationToken))
            .ToDictionary(e => e.Id, e => e.ProjectId);
        var priced = result.Work
            .Where(w => projectOf.ContainsKey(w.Id))
            .Select(w =>
            {
                var madeUp = result.Ledger?.MadeUpByWork.GetValueOrDefault(w.Id) ?? 0;
                var terms = SalaryCalculator.TermsOn(input.PayHistory, w.Day);
                return (ProjectId: projectOf[w.Id], Work: w, MadeUp: madeUp,
                    Pay: ProjectPay.Of(w, madeUp, terms, input.Calendar, noPremium: result.ThresholdMinutes is not null));
            })
            .ToList();

        var ids = priced.Select(p => p.ProjectId).Distinct().ToList();
        var labels = (await payroll.ProjectsAsync(DomainCodes.Design, cancellationToken))
            .Where(p => ids.Contains(p.Id))
            .ToDictionary(p => p.Id);
        var looks = await payroll.ProjectLooksAsync(ids, cancellationToken);

        return priced
            .GroupBy(p => (p.ProjectId, p.Pay.Currency))
            .Select(g => new SalaryProjectResponse(
                g.Key.ProjectId,
                labels.GetValueOrDefault(g.Key.ProjectId)?.Title ?? "Project",
                labels.GetValueOrDefault(g.Key.ProjectId)?.Code ?? string.Empty,
                looks.GetValueOrDefault(g.Key.ProjectId)?.Icon,
                looks.GetValueOrDefault(g.Key.ProjectId)?.Tint,
                g.Count(),
                g.Sum(p => p.Work.Normal),
                g.Sum(p => p.MadeUp),
                g.Sum(p => p.Work.Overtime - p.MadeUp),
                Math.Round(g.Sum(p => p.Pay.Pay), 2, MidpointRounding.AwayFromZero),
                g.Key.Currency))
            .OrderByDescending(p => p.NormalMinutes + p.MadeUpMinutes + p.OvertimeMinutes)
            .ThenBy(p => p.Title)
            .ToList();
    }

    public async Task<(string FileName, string Csv)> ExportAsync(SalaryListQuery query, CancellationToken cancellationToken = default)
    {
        (await permissions.GetAccessAsync(currentUser.Id, cancellationToken)).Require(PermissionCodes.SalaryView);
        var (month, computed, _) = await CalculateAsync(query.Month, query.Domain, query.Search, query.Role, null, cancellationToken);
        var rows = await RowsAsync(month, computed, cancellationToken);
        var csv = new StringBuilder();
        var monthText = month.ToString("yyyy-MM", CultureInfo.InvariantCulture);

        Csv.Line(csv, "Month", "Employee", "Email", "Domain", "Department", "Monthly salary", "Hourly rate", "Currency",
            "Expected hours", "Hours in schedule", "Overtime made up", "Overtime", "Overtime paid", "Excused hours", "Short hours", "Flagged",
            "Pro-rated", "Base pay", "Deduction", "Overtime pay", "To pay", "Advance", "To hand over");

        foreach (var r in rows)
        {
            Csv.Line(csv, monthText, r.Name, r.Email, r.Domain, r.Team?.Name, Csv.Money(r.Amount), Csv.Money(r.HourlyRate), r.Currency,
                Csv.Hours(r.ExpectedMinutes), Csv.Hours(r.NormalMinutes), Csv.Hours(r.MadeUpMinutes), Csv.Hours(r.OvertimeMinutes),
                Csv.Hours(r.OvertimePaidMinutes), Csv.Hours(r.ExcusedMinutes), Csv.Hours(r.ShortMinutes), r.Flagged ? "yes" : r.Behind ? "behind so far" : "no",
                r.ProRated ? $"{r.WorkingDaysPaid}/{r.WorkingDays} days" : "no",
                Csv.Money(r.BasePay), Csv.Money(r.Deduction), Csv.Money(r.OvertimePay), Csv.Money(r.Total),
                Csv.Money(r.AdvanceRepayment ?? 0), Csv.Money(r.ToHandOver));
        }

        foreach (var t in Totals(rows))
        {
            Csv.Line(csv, monthText, "TOTAL", null, null, null, null, null, null, t.Currency, null, null, null, null, null, null, null, null, null,
                Csv.Money(t.BasePay), Csv.Money(t.Deduction), Csv.Money(t.OvertimePay), Csv.Money(t.Total),
                Csv.Money(t.AdvanceRepayment), Csv.Money(t.ToHandOver));
        }

        var domain = query.Domain is null ? string.Empty : "-" + query.Domain;
        return ($"salaries-{monthText}{domain}.csv", csv.ToString());
    }

    private async Task<(DateOnly Month, IReadOnlyList<Computed> People, IReadOnlyList<User> WithoutPay)> CalculateAsync(
        string? monthText,
        string? domain,
        string? search,
        string? role,
        long? onlyUserId,
        CancellationToken cancellationToken)
    {
        var actor = await permissions.GetAccessAsync(currentUser.Id, cancellationToken);
        var today = clock.CompanyToday;
        var month = monthText is null
            ? new DateOnly(today.Year, today.Month, 1)
            : DateOnly.ParseExact(monthText + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (month > today)
        {
            throw new RequestValidationException(ErrorCodes.SalaryMonthInFuture, "month", "Salaries can't be shown for a future month.");
        }

        var people = (await payroll.PeopleAsync(
                actor.VisibleDomains, EmployeeRules.CanSee(actor, null), domain, search?.Trim(), month, cancellationToken))
            .Where(p => onlyUserId is null || p.Id == onlyUserId)
            .Where(p => role is null || p.RoleCode == role)
            .ToList();

        var (computed, withoutPay) = await ComputeAsync(month, people, cancellationToken);
        return (month, computed, withoutPay);
    }

    public async Task<IReadOnlyList<ShortPerson>> FlaggedAsync(DateOnly month, CancellationToken cancellationToken = default)
    {
        var people = await payroll.PeopleAsync([DomainCodes.Design], false, DomainCodes.Design, null, month, cancellationToken);
        return (await ComputeAsync(month, people, cancellationToken)).Paid
            .Where(c => c.Result.Ledger is { Flagged: true })
            .Select(c => new ShortPerson(c.User.Id, ToRow(c).Name, c.Result.Ledger!.Short))
            .OrderByDescending(p => p.ShortMinutes)
            .ToList();
    }

    /// <returns>The salaries, and the people employed in the month who have no pay set.</returns>
    private async Task<(IReadOnlyList<Computed> Paid, IReadOnlyList<User> WithoutPay)> ComputeAsync(
        DateOnly month,
        IReadOnlyList<User> people,
        CancellationToken cancellationToken)
    {
        var computed = new List<Computed>();
        var withoutPay = new List<User>();
        foreach (var personMonth in await inputs.ForAsync(people, [month], cancellationToken))
        {
            if (SalaryCalculator.Calculate(personMonth.Input) is { } result)
            {
                computed.Add(new Computed(personMonth.User, result, personMonth.Excuses, personMonth.Input, personMonth));
            }
            else if (LacksPay(personMonth.Input))
            {
                withoutPay.Add(personMonth.User);
            }
        }

        return (computed, withoutPay);
    }

    /// <summary>Joined by the end of the month (or today, while it runs) with no pay in force then.</summary>
    private bool LacksPay(SalaryCalculator.Input input)
    {
        var monthEnd = input.Month.AddMonths(1).AddDays(-1);
        var day = clock.CompanyToday < monthEnd ? clock.CompanyToday : monthEnd;
        return input.JoinedOn <= day && SalaryCalculator.TermsOn(input.PayHistory, day) is null;
    }

    private static string NameOf(User user)
    {
        var name = $"{user.FirstName} {user.LastName}".Trim();
        return name.Length > 0 ? name : user.Email;
    }

    private bool InProgress(DateOnly month) => clock.CompanyToday >= month && clock.CompanyToday < month.AddMonths(1);

    private async Task<List<SalaryRowResponse>> RowsAsync(DateOnly month, IReadOnlyList<Computed> computed, CancellationToken cancellationToken)
    {
        var repaid = await AdvanceRepaymentsAsync(month, computed, cancellationToken);
        return computed.Select(c => ToRow(c, repaid.GetValueOrDefault(c.User.Id))).ToList();
    }

    /// <summary>What comes off each person's pay for advances in the month, for everyone listed at once; people with none are left out.</summary>
    private async Task<IReadOnlyDictionary<long, decimal>> AdvanceRepaymentsAsync(
        DateOnly month,
        IReadOnlyList<Computed> computed,
        CancellationToken cancellationToken)
    {
        var given = await advances.GivenToAsync(computed.Select(c => c.User.Id).ToList(), cancellationToken);
        if (given.Count == 0)
        {
            return new Dictionary<long, decimal>();
        }

        var known = computed.ToDictionary(c => (c.User.Id, month), c => advanceSchedules.PayOf(c.Result, c.Input));
        var scheduled = await advanceSchedules.ScheduleAsync(given, month, known, cancellationToken);
        return scheduled.Values
            .GroupBy(g => g.Advance.UserId)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.Schedule.TakenIn(month)))
            .Where(p => p.Value > 0)
            .ToDictionary(p => p.Key, p => p.Value);
    }

    private SalaryRowResponse ToRow(Computed c, decimal advance = 0)
    {
        var (user, r) = (c.User, c.Result);
        var estimate = MyTime.EstimateOf(r, c.Input, InProgress(c.Input.Month));
        var monthlyPay = SalaryCalculator.MonthlyPay(r);
        return new SalaryRowResponse
        {
            UserId = user.Id,
            Name = NameOf(user),
            Email = user.Email,
            Role = user.RoleCode,
            Domain = user.DomainCode,
            Team = user.Team is null ? null : new TeamSummaryResponse(user.Team.Id, user.Team.Name),
            Amount = r.Terms.Amount,
            Currency = r.Terms.Currency,
            HourlyRate = r.HourlyRate,
            OvertimeRate = r.OvertimeRate,
            // Design's employees log hours; Execution staff are paid their salary, and so are admins and super admins, in
            // any month they held that role
            TracksHours = c.Input.LedgerApplies,
            ExpectedMinutes = r.Ledger?.Expected,
            ExpectedFullMonthMinutes = r.Ledger is null ? null : MyTime.ExpectedFullMonth(c.Input.Month, c.Input.JoinedOn, c.Input.Calendar),
            NormalMinutes = r.NormalMinutes,
            MadeUpMinutes = r.MadeUpMinutes,
            OvertimeMinutes = r.OvertimeMinutes - r.MadeUpMinutes,
            OvertimePaidMinutes = r.OvertimePaidMinutes,
            OvertimeThresholdMinutes = r.ThresholdMinutes,
            CountedMinutes = r.ThresholdMinutes is null ? null : r.CountedMinutes,
            ExcusedMinutes = r.ExcusedMinutes,
            ShortMinutes = r.Ledger?.Short,
            Flagged = r.Ledger?.Flagged ?? false,
            Behind = r.Ledger?.Behind ?? false,
            ProRated = r.ProRated,
            LeftOn = c.Input.LeftOn,
            PhotoFileId = user.PhotoFileId,
            Position = user.Position,
            WorkingDays = r.WorkingDays,
            WorkingDaysPaid = r.WorkingDaysPaid,
            PayChanged = r.Parts is { Count: > 1 },
            Deduction = r.Deduction,
            BasePay = r.BasePay,
            OvertimePay = r.OvertimePay,
            Total = r.Total,
            MonthlyPay = monthlyPay,
            EarnedSoFar = estimate.EarnedSoFar,
            FullMonthEstimate = estimate.FullMonth,
            AdvanceRepayment = advance > 0 ? advance : null,
            ToHandOver = Math.Max(0, (estimate.FullMonth ?? r.Total) - advance),
        };
    }

    private static IReadOnlyList<SalaryTotalResponse> Totals(IEnumerable<SalaryRowResponse> rows)
        => rows.GroupBy(r => r.Currency)
            .OrderBy(g => g.Key)
            .Select(g => new SalaryTotalResponse(g.Key, g.Count(), g.Sum(r => r.BasePay), g.Sum(r => r.OvertimePay), g.Sum(r => r.Deduction), g.Sum(r => r.Total), g.Sum(r => r.EarnedSoFar), g.Sum(r => r.AdvanceRepayment ?? 0), g.Sum(r => r.ToHandOver)))
            .ToList();
}
