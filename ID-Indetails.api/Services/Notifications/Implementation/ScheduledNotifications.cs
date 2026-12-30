using ID_Indetails.api.Business.Billing;
using ID_Indetails.api.Business.Common;
using ID_Indetails.api.Business.Execution;
using ID_Indetails.api.Business.Finance;
using ID_Indetails.api.Business.Payroll;
using ID_Indetails.api.Business.Projects;
using ID_Indetails.api.Business.TimeOff;
using ID_Indetails.api.Business.WorkEntries;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Models;
using ID_Indetails.api.Repositories.Billing.Abstraction;
using ID_Indetails.api.Services.Billing.Abstraction;
using ID_Indetails.api.Repositories.Common.Abstraction;
using ID_Indetails.api.Repositories.Company.Abstraction;
using ID_Indetails.api.Repositories.Notifications.Abstraction;
using ID_Indetails.api.Repositories.Payroll.Abstraction;
using ID_Indetails.api.Repositories.Projects.Abstraction;
using ID_Indetails.api.Repositories.Requirements.Abstraction;
using ID_Indetails.api.Repositories.TimeOff.Abstraction;
using ID_Indetails.api.Repositories.WorkEntries.Abstraction;
using ID_Indetails.api.Services.Common.Abstraction;
using ID_Indetails.api.Services.Finance.Abstraction;
using ID_Indetails.api.Services.Meetings.Abstraction;
using ID_Indetails.api.Services.Notifications.Abstraction;
using ID_Indetails.api.Services.Opportunities.Abstraction;
using ID_Indetails.api.Services.Payroll.Abstraction;
using ID_Indetails.api.Services.Projects.Abstraction;
using ID_Indetails.api.Services.Projects.Implementation;
using ID_Indetails.api.Services.Push.Abstraction;
using ID_Indetails.api.Services.Realtime.Abstraction;
using ID_Indetails.api.Services.Reports.Implementation;
using ID_Indetails.api.Services.Settings.Abstraction;
using ID_Indetails.api.Services.TimeOff.Abstraction;
using ID_Indetails.api.Services.WorkEntries.Implementation;

namespace ID_Indetails.api.Services.Notifications.Implementation;

/// <summary>
/// <list type="bullet">
/// <item>Weekly summary: from the first day of a week, what each Design admin and employee who logs work logged the
/// week before (zero included). While Design's <c>weeklySummary</c> is on.</item>
/// <item>Idle projects: an active Design project with no work for 7 days, to its owner and whoever closes projects.
/// Again after each new quiet stretch. While Design's <c>notifyIdle</c> is on.</item>
/// <item>Deadlines: the day before an open requirement of an active project is due, to its assignees; once it is
/// overdue, to them and whoever manages requirements. Deadlines passed more than a week ago are left alone, so turning
/// this on doesn't flood anyone with old ones.</item>
/// <item>Overdue invoices: once per invoice, to whoever sees the domain's money.</item>
/// <item>Short hours: from the first of a month, who finished the month before short of their hours, to whoever
/// sees salaries.</item>
/// <item>Missed hours: the morning after a working day, a reminder to each Design employee who logged less than it
/// asked for, and one list of them to whoever sees everyone's Design work (see <see cref="MissedHours"/>).</item>
/// <item>Cost warnings: once per project, when an active client project's cost passes 85% of its payment, to whoever
/// sees the domain's money.</item>
/// <item>Draft invoices: once per draft still unissued 3 days after it was created, to whoever sees the domain's money.</item>
/// <item>Auto-archive: see <see cref="IProjectAutoArchive"/>.</item>
/// <item>Log-your-hours and labour-week reminders, pushes only: see <see cref="IPushReminders"/>.</item>
/// <item>Time off: see <see cref="ITimeOffSchedule"/>.</item>
/// <item>Opportunities' next steps, the morning they are due: see <see cref="IOpportunityUpkeep"/>.</item>
/// <item>Meeting reminders, every minute: see <see cref="IMeetingReminders"/>.</item>
/// </list>
/// </summary>
public sealed class ScheduledNotifications(
    INotificationSender sender,
    INotificationRepository notifications,
    IDomainSettingsService domainSettings,
    ICompanyRepository company,
    IWorkEntryRepository entries,
    IProjectRepository projects,
    IRequirementRepository requirements,
    IInvoiceRepository invoices,
    ISalaryService salaries,
    IProjectFinanceService finance,
    IProjectAutoArchive autoArchive,
    IInvoiceScheduleService invoiceSchedule,
    IInvoiceReminderService invoiceReminders,
    IPushReminders reminders,
    IPayrollRepository payroll,
    IPayrollInputs payrollInputs,
    ITimeOffRepository timeOff,
    ITimeOffSchedule timeOffSchedule,
    IOpportunityUpkeep opportunities,
    IMeetingReminders meetingReminders,
    IUnitOfWork unitOfWork,
    ILiveUpdates live,
    IPushQueue pushes,
    IClock clock) : IScheduledNotifications
{
    public const int OverdueLookbackDays = 7;
    public const int ShortPeopleShown = 5;
    public const int DraftReminderDays = 3;
    private const int PageSize = 200;

    public async Task RunAsync(ScheduledCheck check, CancellationToken cancellationToken = default)
    {
        var today = clock.CompanyToday;
        await (check switch
        {
            ScheduledCheck.WeeklySummary => WeeklySummaryAsync(today, cancellationToken),
            ScheduledCheck.IdleProjects => IdleProjectsAsync(today, cancellationToken),
            ScheduledCheck.RequirementDeadlines => RequirementDeadlinesAsync(today, cancellationToken),
            ScheduledCheck.OverdueInvoices => OverdueInvoicesAsync(today, cancellationToken),
            ScheduledCheck.ShortHours => ShortHoursAsync(today, cancellationToken),
            ScheduledCheck.ProfitWarnings => ProfitWarningsAsync(cancellationToken),
            ScheduledCheck.DraftInvoices => DraftInvoicesAsync(today, cancellationToken),
            ScheduledCheck.AutoArchive => autoArchive.RunAsync(cancellationToken),
            ScheduledCheck.ScheduledInvoices => invoiceSchedule.RunAsync(cancellationToken),
            ScheduledCheck.InvoiceReminders => invoiceReminders.RunAsync(cancellationToken),
            ScheduledCheck.LogReminders => reminders.LogHoursAsync(cancellationToken),
            ScheduledCheck.LabourWeekReminders => reminders.LabourWeeksAsync(cancellationToken),
            ScheduledCheck.MissedHours => MissedHoursAsync(cancellationToken),
            ScheduledCheck.TimeOff => timeOffSchedule.RunAsync(cancellationToken),
            ScheduledCheck.OpportunitySteps => opportunities.RemindAsync(cancellationToken),
            ScheduledCheck.MeetingReminders => meetingReminders.RunAsync(cancellationToken),
            _ => throw new ArgumentOutOfRangeException(nameof(check)),
        });
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await live.FlushAsync(cancellationToken);
        await pushes.FlushAsync(cancellationToken);
    }

    private async Task WeeklySummaryAsync(DateOnly today, CancellationToken cancellationToken)
    {
        if (!(await domainSettings.CurrentAsync(DomainCodes.Design, cancellationToken)).WeeklySummary)
        {
            return;
        }

        var calendar = CompanyCalendar.Of(await company.GetSettingsAsync(cancellationToken: cancellationToken));
        var weekStart = WorkStats.WeekStartOf(today, calendar.FirstDayOfWeek);
        var lastWeek = weekStart.AddDays(-7);
        var worked = (await entries.RowsAsync(
                new WorkEntrySearch(From: clock.CompanyDayStartUtc(lastWeek), To: clock.CompanyDayStartUtc(weekStart)),
                cancellationToken))
            .ToLookup(r => r.UserId);
        var loggers = (await sender.HoldersAsync(DomainCodes.Design, PermissionCodes.WorkEntryCreate, cancellationToken)).ToHashSet();

        foreach (var personId in (await sender.DomainMembersAsync(DomainCodes.Design, cancellationToken)).Where(loggers.Contains))
        {
            var rows = worked[personId].ToList();
            await sender.SendOnceAsync(
                new NotificationDraft(NotificationKinds.WeeklySummary, null, DomainCodes.Design, null, null, null,
                    new
                    {
                        weekStart = lastWeek,
                        minutes = rows.Sum(r => r.Minutes),
                        entries = rows.Count,
                        projects = rows.Select(r => r.ProjectId).Distinct().Count(),
                    }),
                $"weekly-summary-{lastWeek:yyyy-MM-dd}",
                [personId],
                cancellationToken);
        }
    }

    private async Task IdleProjectsAsync(DateOnly today, CancellationToken cancellationToken)
    {
        if (!(await domainSettings.CurrentAsync(DomainCodes.Design, cancellationToken)).NotifyIdle)
        {
            return;
        }

        var active = await ActiveProjectsAsync(DomainCodes.Design, cancellationToken);
        if (active.Count == 0)
        {
            return;
        }

        var lastWork = (await entries.ContributionsAsync(active.Select(p => p.Id).ToList(), cancellationToken))
            .GroupBy(c => c.ProjectId)
            .ToDictionary(g => g.Key, g => clock.ToCompanyDate(g.Max(c => c.LastStartedAt)));
        var managers = await sender.HoldersAsync(DomainCodes.Design, PermissionCodes.ProjectChangeStatus, cancellationToken);

        foreach (var project in active)
        {
            DateOnly? lastWorkOn = lastWork.TryGetValue(project.Id, out var day) ? day : null;
            var quietSince = lastWorkOn ?? project.StartDate;
            var days = today.DayNumber - quietSince.DayNumber;
            if (days < ReportService.IdleDays)
            {
                continue;
            }

            await sender.SendOnceAsync(
                new NotificationDraft(NotificationKinds.ProjectIdle, null, project.DomainCode, project.Id, "project", project.Id,
                    new { projectTitle = project.Title, days, lastWorkOn }),
                $"project-idle-{project.Id}-{quietSince:yyyy-MM-dd}",
                managers.Append(project.OwnerId),
                cancellationToken);
        }
    }

    private async Task RequirementDeadlinesAsync(DateOnly today, CancellationToken cancellationToken)
    {
        var tomorrow = today.AddDays(1);
        foreach (var r in await requirements.DueBetweenAsync(tomorrow, tomorrow, cancellationToken))
        {
            await sender.SendOnceAsync(
                Deadline(NotificationKinds.RequirementDueSoon, r),
                $"requirement-due-{r.Id}-{r.Deadline:yyyy-MM-dd}",
                r.AssigneeIds,
                cancellationToken);
        }

        var managers = new Dictionary<string, IReadOnlyList<long>>();
        foreach (var r in await requirements.DueBetweenAsync(today.AddDays(-OverdueLookbackDays), today.AddDays(-1), cancellationToken))
        {
            if (!managers.TryGetValue(r.DomainCode, out var domainManagers))
            {
                domainManagers = await sender.HoldersAsync(r.DomainCode, PermissionCodes.RequirementManage, cancellationToken);
                managers[r.DomainCode] = domainManagers;
            }

            await sender.SendOnceAsync(
                Deadline(NotificationKinds.RequirementOverdue, r),
                $"requirement-overdue-{r.Id}-{r.Deadline:yyyy-MM-dd}",
                r.AssigneeIds.Concat(domainManagers),
                cancellationToken);
        }
    }

    private async Task OverdueInvoicesAsync(DateOnly today, CancellationToken cancellationToken)
    {
        var holders = new Dictionary<string, IReadOnlyList<long>>();
        for (var page = 1; ; page++)
        {
            var (items, total) = await invoices.SearchAsync(
                new InvoiceSearch(DomainCodes.All, null, null, null, Overdue: true, null, today, page, PageSize), cancellationToken);
            foreach (var invoice in items.Select(r => r.Invoice))
            {
                var domain = invoice.Project.DomainCode;
                if (!holders.TryGetValue(domain, out var moneyPeople))
                {
                    moneyPeople = await sender.HoldersAsync(domain, PermissionCodes.FinancialView, cancellationToken);
                    holders[domain] = moneyPeople;
                }

                await sender.SendOnceAsync(
                    new NotificationDraft(NotificationKinds.InvoiceOverdue, null, domain, invoice.ProjectId, "invoice", invoice.Id,
                        new { number = invoice.Number, dueOn = DateOnly.FromDateTime(invoice.DueAt!.Value) }),
                    $"invoice-overdue-{invoice.Id}",
                    moneyPeople,
                    cancellationToken);
            }

            if (page * PageSize >= total)
            {
                return;
            }
        }
    }

    private async Task ShortHoursAsync(DateOnly today, CancellationToken cancellationToken)
    {
        var month = WorkStats.MonthStartOf(today).AddMonths(-1);
        var key = $"hours-short-{month:yyyy-MM}";
        var recipients = await sender.HoldersAsync(DomainCodes.Design, PermissionCodes.SalaryView, cancellationToken);

        // The salaries behind this are calculated, so skip them once everyone has been told.
        if (recipients.Count == 0 || (await notifications.RecipientsWithKeyAsync(key, recipients, cancellationToken)).Count == recipients.Count)
        {
            return;
        }

        var flagged = await salaries.FlaggedAsync(month, cancellationToken);
        if (flagged.Count == 0)
        {
            return;
        }

        await sender.SendOnceAsync(
            new NotificationDraft(NotificationKinds.HoursShort, null, DomainCodes.Design, null, null, null,
                new
                {
                    month = month.ToString("yyyy-MM"),
                    count = flagged.Count,
                    people = flagged.Take(ShortPeopleShown).Select(p => new { id = p.UserId, name = p.Name, shortMinutes = p.ShortMinutes }),
                }),
            key,
            recipients,
            cancellationToken);
    }

    private async Task MissedHoursAsync(CancellationToken cancellationToken)
    {
        var day = MissedHours.DayToCheck(clock.ToCompanyTime(clock.UtcNow));
        var loggers = (await sender.HoldersAsync(DomainCodes.Design, PermissionCodes.WorkEntryCreate, cancellationToken)).ToHashSet();
        var people = (await sender.DomainMembersAsync(DomainCodes.Design, cancellationToken)).Where(loggers.Contains).ToList();
        if (people.Count == 0)
        {
            return;
        }

        var calendars = await payrollInputs.CalendarsAsync(people, cancellationToken);
        var excuses = (await payroll.ExcusesAsync(people, [WorkStats.MonthStartOf(day)], cancellationToken)).ToLookup(x => x.UserId);
        var off = (await timeOff.GrantedAsync(people, day, day, cancellationToken)).ToLookup(x => x.UserId, x => x.Period);
        var logged = (await entries.RowsAsync(
                new WorkEntrySearch(From: clock.CompanyDayStartUtc(day), To: clock.CompanyDayStartUtc(day.AddDays(1))),
                cancellationToken))
            .GroupBy(r => r.UserId)
            .ToDictionary(g => g.Key, g => g.Sum(r => r.Minutes));

        var missed = (await payroll.UsersAsync(people, cancellationToken))
            .Select(user => (User: user, Short: MissedHours.Check(
                day,
                calendars[user.Id],
                payrollInputs.EmploymentOf(user),
                excuses[user.Id].Select(x => new SalaryCalculator.Excuse(x.Kind, x.Minutes, x.Days.Select(d => d.Day).ToList(), x.IsPaid))
                    .Concat(TimeOffRules.ExcusesIn(WorkStats.MonthStartOf(day), off[user.Id]))
                    .ToList(),
                logged.GetValueOrDefault(user.Id))))
            .Where(m => m.Short is not null)
            .Select(m => new { m.User.Id, Name = PersonName.Of(m.User.FirstName, m.User.LastName, m.User.Email), m.Short!.LoggedMinutes, m.Short.RequiredMinutes })
            .OrderBy(m => m.Name)
            .ToList();
        if (missed.Count == 0)
        {
            return;
        }

        foreach (var person in missed)
        {
            await sender.SendOnceAsync(
                new NotificationDraft(NotificationKinds.HoursMissed, null, DomainCodes.Design, null, null, null,
                    new { day, loggedMinutes = person.LoggedMinutes, requiredMinutes = person.RequiredMinutes }),
                $"hours-missed-{day:yyyy-MM-dd}",
                [person.Id],
                cancellationToken);
        }

        await sender.SendOnceAsync(
            new NotificationDraft(NotificationKinds.HoursMissedList, null, DomainCodes.Design, null, null, null,
                new
                {
                    day,
                    count = missed.Count,
                    people = missed.Select(m => new { id = m.Id, name = m.Name, loggedMinutes = m.LoggedMinutes, requiredMinutes = m.RequiredMinutes }),
                }),
            $"hours-missed-list-{day:yyyy-MM-dd}",
            await sender.HoldersAsync(DomainCodes.Design, PermissionCodes.WorkEntryViewAll, cancellationToken),
            cancellationToken);
    }
    /// <summary>
    /// A project's profit also drops without anyone's change: pay, schedules, exchange rates, a voided payment. Whatever
    /// the profit floor didn't see, this tells whoever sees the money, under the floor's own keys (see <c>ProfitFloor</c>).
    /// </summary>
    private async Task ProfitWarningsAsync(CancellationToken cancellationToken)
    {
        foreach (var domain in DomainCodes.All)
        {
            var guarded = (await ActiveProjectsAsync(domain, cancellationToken))
                .Where(p => ProfitFloorRules.Applies(p.BillingType, p.DomainCode, p.Revenue, p.ProjectFee))
                .ToList();
            if (guarded.Count == 0)
            {
                continue;
            }

            var money = await finance.GetAsync(guarded, cancellationToken);
            foreach (var project in guarded)
            {
                var m = money[project.Id];
                var standing = ProfitFloorRules.StandingOf(m.Summary.Profit, m.Summary.Revenue);
                if (standing != ProfitFloorRules.Standing.Fine)
                {
                    await ProfitFloor.AlertAsync(sender, project, standing, m.Summary.Profit, m.Summary.Revenue, null, cancellationToken);
                }
            }
        }
    }

    private async Task DraftInvoicesAsync(DateOnly today, CancellationToken cancellationToken)
    {
        var createdBy = clock.UtcNow.AddDays(-DraftReminderDays);
        var holders = new Dictionary<string, IReadOnlyList<long>>();
        for (var page = 1; ; page++)
        {
            var (items, total) = await invoices.SearchAsync(
                new InvoiceSearch(DomainCodes.All, null, null, InvoiceStatus.Draft, null, null, today, page, PageSize), cancellationToken);
            // a scheduled draft waits for its day, not for someone
            foreach (var invoice in items.Select(r => r.Invoice).Where(i => i.CreatedAt <= createdBy && (i.SendOn is null || i.SendOn < today)))
            {
                var domain = invoice.Project.DomainCode;
                if (!holders.TryGetValue(domain, out var moneyPeople))
                {
                    moneyPeople = await sender.HoldersAsync(domain, PermissionCodes.FinancialView, cancellationToken);
                    holders[domain] = moneyPeople;
                }

                await sender.SendOnceAsync(
                    new NotificationDraft(NotificationKinds.InvoiceDraftWaiting, null, domain, invoice.ProjectId, "invoice", invoice.Id,
                        new { projectTitle = invoice.Project.Title, createdOn = clock.ToCompanyDate(invoice.CreatedAt) }),
                    $"invoice-draft-{invoice.Id}",
                    moneyPeople,
                    cancellationToken);
            }

            if (page * PageSize >= total)
            {
                return;
            }
        }
    }

    private async Task<IReadOnlyList<Project>> ActiveProjectsAsync(string domain, CancellationToken cancellationToken)
    {
        var all = new List<Project>();
        for (var page = 1; ; page++)
        {
            var (items, total) = await projects.SearchAsync(
                new ProjectSearch([domain], null, ProjectStatus.Active, null, null, domain, page, PageSize), cancellationToken);
            all.AddRange(items);
            if (page * PageSize >= total)
            {
                return all;
            }
        }
    }

    private static NotificationDraft Deadline(string kind, RequirementDeadline r)
        => new(kind, null, r.DomainCode, r.ProjectId, "requirement", r.Id, new { projectTitle = r.ProjectTitle, text = r.Text, deadline = r.Deadline });
}
