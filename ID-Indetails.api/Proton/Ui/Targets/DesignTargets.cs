using System.Globalization;
using ID_Indetails.api.Business.Auth;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Controllers;
using ID_Indetails.api.DTO.Request.Meetings;
using ID_Indetails.api.DTO.Request.WorkEntries;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Exceptions.Base;
using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Services.Boa.Abstraction;
using ID_Indetails.api.Services.Common.Abstraction;
using ID_Indetails.api.Services.Meetings.Abstraction;
using ID_Indetails.api.Services.Projects.Abstraction;
using ID_Indetails.api.Services.Requirements.Abstraction;
using ID_Indetails.api.Services.WorkEntries.Abstraction;
using ID_Indetails.api.Validators.Reports;

namespace ID_Indetails.api.Proton.Ui.Targets;

/// <summary>
/// Projects and the work on them: the pages both businesses have (the dashboard, projects, meetings, the workload),
/// Design's own (people, reports, activity, logged work) and a project's own windows.
/// </summary>
public static class DesignTargets
{
    /// <summary>A variation order is shown only to those who see the money.</summary>
    private static ProtonEndpoint VoRead => ProtonEndpoint.Of<DesignVosController>(nameof(DesignVosController.List));

    public static readonly ProtonTargetArea Area = new(
        "Design and Execution",
        "the two businesses; Design only where it says",
        new Dictionary<ProtonPage, ProtonPageSpec>
        {
            [ProtonPage.Dashboard] = new("the dashboard", "the business's Overview page (the app titles it Overview): its figures and what needs a look; not the company's overview",
                ProtonEndpoint.Of<DashboardController>(nameof(DashboardController.Get))) { Days = new ProtonPageDays(MaxDays: OverviewQueryValidator.MaxDays) },
            [ProtonPage.Projects] = new("projects", "the list of projects (sites in Execution); client_id for one client's",
                ProtonEndpoint.Of<ProjectsController>(nameof(ProjectsController.List))),
            [ProtonPage.People] = new("people", "Design's list of employees, not a report; one person is open_record person",
                ProtonEndpoint.Of<EmployeesController>(nameof(EmployeesController.List)), OnlyIn: DomainCodes.Design),
            [ProtonPage.Meetings] = new("meetings", "the business's list of meetings; not the Calendar",
                ProtonEndpoint.Of<MeetingsController>(nameof(MeetingsController.List))),
            [ProtonPage.Activity] = new("activity", "Design's feed of recent work and changes",
                ProtonEndpoint.Of<ActivityController>(nameof(ActivityController.List)), OnlyIn: DomainCodes.Design),
            [ProtonPage.Reports] = new("reports", "Design's work reports, optionally a tab",
                ProtonEndpoint.Of<ReportsController>(nameof(ReportsController.Work)), OnlyIn: DomainCodes.Design)
            {
                Tabs = new Dictionary<ProtonPageTab, ProtonEndpoint?>
                {
                    [ProtonPageTab.Overview] = null,
                    [ProtonPageTab.Projects] = null,
                    [ProtonPageTab.People] = null,
                    // each Design employee's hours (report:view)
                    [ProtonPageTab.Utilization] = ProtonEndpoint.Of<ReportsController>(nameof(ReportsController.Utilization)),
                    [ProtonPageTab.Money] = null,
                    [ProtonPageTab.Entries] = null,
                },
                // the page's own rules for them
                TabNeeds = new Dictionary<ProtonPageTab, string>
                {
                    [ProtonPageTab.Money] = PermissionCodes.FinancialView,
                    [ProtonPageTab.Entries] = PermissionCodes.WorkEntryViewAll,
                },
                // the page's own pickers: the days, one project's work, and one person's for those who see everyone's
                Days = new ProtonPageDays(MaxDays: WorkReportQueryValidator.MaxDays) { ByMonth = new HashSet<ProtonPageTab> { ProtonPageTab.Utilization } },
                TakesProject = true,
                TakesPerson = PermissionCodes.WorkEntryViewAll,
            },
            [ProtonPage.NotLogging] = new("who isn't logging", "Design employees who logged nothing this week",
                ProtonEndpoint.Of<ReportsController>(nameof(ReportsController.NotLogging)), OnlyIn: DomainCodes.Design),
            [ProtonPage.Workload] = new("the workload", "who is overloaded and who has room",
                ProtonEndpoint.Of<ReportsController>(nameof(ReportsController.Workload))),
            [ProtonPage.HandedOut] = new("the work you handed out", "the work the user handed out and where it stands",
                ProtonEndpoint.Of<MyWorkController>(nameof(MyWorkController.HandedOut))),
            // everyone's own Calendar in the two businesses (since 16 Dec 2026): the meetings they see and what Proton keeps track of for them
            [ProtonPage.Calendar] = new("your calendar", "the user's own month: meetings, holidays and what you keep track of; year and month",
                ProtonEndpoint.Of<MeetingsController>(nameof(MeetingsController.List))),
            // the person's own pages: their route decides who has them (employees)
            [ProtonPage.MyWork] = new("your work", "an employee's own logged work (Design), optionally one project's", null)
            {
                EmployeeOnly = true,
                TakesProject = true,
            },
            [ProtonPage.MyTimeOff] = new("your time off", "an employee's own time off page, not the request form",
                ProtonEndpoint.Of<MeTimeOffController>(nameof(MeTimeOffController.Mine)), OnlyIn: DomainCodes.Design) { EmployeeOnly = true },
            [ProtonPage.LogHours] = new("your Home page", "a Design employee's Home page; not the log_work form",
                ProtonEndpoint.Of<MyWorkController>(nameof(MyWorkController.Summary)), OnlyIn: DomainCodes.Design) { EmployeeOnly = true },
            [ProtonPage.Requirements] = new("your requirements", "an employee's assigned requirements across projects, or one project's; not a project's tab",
                ProtonEndpoint.Of<MyWorkController>(nameof(MyWorkController.Requirements)), OnlyIn: DomainCodes.Design)
            {
                EmployeeOnly = true,
                TakesProject = true,
            },
        },
        new Dictionary<ProtonSurface, ProtonSurfaceSpec>
        {
            [ProtonSurface.NewProject] = new("the new project form", "the new project form",
                ProtonEndpoint.OfWrite<ProjectsController>(nameof(ProjectsController.Create))),
            [ProtonSurface.EditProject] = new("the project's details form", "change a project's name, description, place or date; not read-only",
                ProtonEndpoint.OfWrite<ProjectsController>(nameof(ProjectsController.Update)), ProtonRefType.Project),
            [ProtonSurface.ProjectReport] = new("the project report", "a Design project's report options, printed as a PDF",
                ProtonEndpoint.Of<ProjectsController>(nameof(ProjectsController.Report)), ProtonRefType.Project, DomainCodes.Design),
            // a site records its costs in its expenses list, so only a Design project has this form
            [ProtonSurface.AddProjectExpense] = new("the add expense form", "add an expense to a Design project, not a site's",
                ProtonEndpoint.OfWrite<ExpensesController>(nameof(ExpensesController.Create)), ProtonRefType.Project, DomainCodes.Design),
            [ProtonSurface.NewMeeting] = new("the new meeting form", "the new meeting form, optionally on a project",
                ProtonEndpoint.OfWrite<MeetingsController>(nameof(MeetingsController.Create)), ProtonRefType.Project) { RecordOptional = true },
            [ProtonSurface.LogWork] = new("the log work form", "the form that logs the user's own hours (Design), optionally on a project, a day and overtime; not the Log hours page (log_hours)",
                ProtonEndpoint.OfWrite<WorkEntriesController>(nameof(WorkEntriesController.Create)), ProtonRefType.Project, DomainCodes.Design)
            {
                RecordOptional = true,
                TakesDay = true,
                Options = new HashSet<ProtonOpenOption> { ProtonOpenOption.Overtime },
                EmployeeOnly = true,
            },
            [ProtonSurface.RequestTimeOff] = new("the time off request form", "ask for time off; not the my_time_off page",
                ProtonEndpoint.OfWrite<MeTimeOffController>(nameof(MeTimeOffController.Ask)), OnlyIn: DomainCodes.Design) { EmployeeOnly = true },
            [ProtonSurface.ProjectDepartments] = new("the project's departments", "which departments work on a Design client project",
                ProtonEndpoint.OfWrite<ProjectDepartmentsController>(nameof(ProjectDepartmentsController.Set)), ProtonRefType.Project, DomainCodes.Design),
            [ProtonSurface.DepartmentShares] = new("the departments' shares", "split a Design project's price between its departments; not payment_history",
                ProtonEndpoint.OfWrite<ProjectDepartmentsController>(nameof(ProjectDepartmentsController.SetShares)), ProtonRefType.Project, DomainCodes.Design)
            {
                AlsoNeeds = [PermissionCodes.FinancialView, PermissionCodes.FinancialWrite],
            },
            [ProtonSurface.DepartmentsHistory] = new("the departments' history", "a Design project's departments and shares over time; not its budget's",
                ProtonEndpoint.Of<ProjectDepartmentsController>(nameof(ProjectDepartmentsController.History)), ProtonRefType.Project, DomainCodes.Design),
            [ProtonSurface.PlanHours] = new("the planned hours", "planned hours for each of a Design project's departments, not logged hours",
                ProtonEndpoint.OfWrite<ProjectDepartmentsController>(nameof(ProjectDepartmentsController.Set)), ProtonRefType.Project, DomainCodes.Design),
            [ProtonSurface.DepartmentCost] = new("the department's cost", "who logged one department's hours on a project and their cost (item_id: the team)",
                ProtonEndpoint.Of<ProjectDepartmentsController>(nameof(ProjectDepartmentsController.Get)), ProtonRefType.Project, DomainCodes.Design)
            {
                // the window shows what each hour cost
                AlsoNeeds = [PermissionCodes.FinancialView],
            },
            [ProtonSurface.ProjectContributor] = new("their work on the project", "one person's work on a Design project, entry by entry (item_id: the person)",
                ProtonEndpoint.Of<WorkInsightsController>(nameof(WorkInsightsController.Contributor)), ProtonRefType.Project, DomainCodes.Design),
            [ProtonSurface.BoaEntry] = new("the BOA row", "add a row to a Design project's BOA, or change one (item_id)",
                ProtonEndpoint.OfWrite<BoaController>(nameof(BoaController.Add)), ProtonRefType.Project, DomainCodes.Design),
            // a project's own windows, each on its page
            [ProtonSurface.ProjectProgress] = new("the project's progress", "set a project's progress by hand",
                ProtonEndpoint.OfWrite<ProjectsController>(nameof(ProjectsController.SetProgress)), ProtonRefType.Project),
            [ProtonSurface.ProjectClient] = new("the project's client and type", "a Design project's client, and whether it is internal",
                ProtonEndpoint.OfWrite<ProjectsController>(nameof(ProjectsController.UpdateBilling)), ProtonRefType.Project, DomainCodes.Design),
            [ProtonSurface.ProjectAbout] = new("the project's details", "a project's details and photo, read-only: not the project page (open_record), nor the form that changes them", ProtonRecords.ProjectGet, ProtonRefType.Project),
            // a project's cost budget and its variation orders, on their own links
            [ProtonSurface.ProjectBudget] = new("the budget window", "set or revise a project's cost budget",
                ProtonEndpoint.OfWrite<ProjectBudgetsController>(nameof(ProjectBudgetsController.Set)), ProtonRefType.Project)
            {
                AlsoReads = [ProtonEndpoint.Of<ProjectBudgetsController>(nameof(ProjectBudgetsController.Get))],
                NeedsIn = new Dictionary<string, string>
                {
                    [DomainCodes.Design] = PermissionCodes.FinancialWrite,
                    [DomainCodes.Execution] = PermissionCodes.ProjectPricingManage,
                },
            },
            [ProtonSurface.BudgetHistory] = new("the budget's history", "a project's cost budget versions, each with its reason",
                ProtonEndpoint.Of<ProjectBudgetsController>(nameof(ProjectBudgetsController.Get)), ProtonRefType.Project),
            [ProtonSurface.NewDesignVo] = new("the new variation order form", "a new variation order (VO) on a Design client project",
                ProtonEndpoint.OfWrite<DesignVosController>(nameof(DesignVosController.Create)), ProtonRefType.Project, DomainCodes.Design)
            {
                AlsoReads = [VoRead],
            },
            [ProtonSurface.SendDesignVo] = new("the send variation order window", "email a Design variation order to the client (item_id)",
                ProtonEndpoint.OfWrite<DesignVosController>(nameof(DesignVosController.Email)), ProtonRefType.Project, DomainCodes.Design, EmailsSomeone: true)
            {
                AlsoReads = [VoRead],
            },
        },
        new Dictionary<ProtonRefType, ProtonRecordKind>
        {
            [ProtonRefType.Project] = new("project", "a Design project or an Execution site, optionally on a tab (section) and part",
                ProtonRecords.ProjectGet, ProtonEndpoint.Of<ProjectsController>(nameof(ProjectsController.List))),
            [ProtonRefType.WorkEntry] = new("work entry", "one logged work entry with its comments",
                ProtonEndpoint.Of<WorkEntriesController>(nameof(WorkEntriesController.Get)), IdsFrom: "list_work_entries or list_my_work"),
            [ProtonRefType.Requirement] = new("requirement", "one requirement of a project",
                ProtonEndpoint.Of<RequirementsController>(nameof(RequirementsController.List)), IdsFrom: "get_project_requirements"),
            [ProtonRefType.Meeting] = new("meeting", "one meeting: its time, topic, people and notes",
                ProtonEndpoint.Of<MeetingsController>(nameof(MeetingsController.List)), IdsFrom: "list_meetings"),
            [ProtonRefType.DesignVo] = new("variation order", "one Design variation order with its lines and PDF",
                ProtonEndpoint.Of<DesignVosController>(nameof(DesignVosController.List)), IdsFrom: "list_design_vos"),
        });
}


/// <summary>
/// Reads the Design business's records for open_record, each through the service its page's GET uses, as the caller:
/// a work entry only as <see cref="WorkEntriesController.Get"/> allows (an employee reads their own, never a
/// colleague's hours), a meeting among the ones its list shows them, a requirement and a variation order through their
/// project. None is searched by name: their ids come from the read tools.
/// </summary>
public sealed class DesignRecordReader(
    IWorkEntryQueryService workEntries,
    IRequirementService requirements,
    IMeetingService meetings,
    IDesignVoService vos,
    IProjectService projects,
    IClock clock) : IProtonRecordReader
{
    public bool Reads(ProtonRefType type) => type is ProtonRefType.WorkEntry or ProtonRefType.Requirement or ProtonRefType.Meeting or ProtonRefType.DesignVo;

    public async Task<ProtonOpenable> ReadAsync(ProtonRefType type, long id, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var record = type switch
        {
            ProtonRefType.WorkEntry => await WorkEntryAsync(id, cancellationToken),
            ProtonRefType.Requirement => await RequirementAsync(id, cancellationToken),
            ProtonRefType.Meeting => await MeetingAsync(id, cancellationToken),
            ProtonRefType.DesignVo => await DesignVoAsync(id, cancellationToken),
            _ => throw new ArgumentOutOfRangeException(nameof(type), type, "Not a Design record."),
        };
        return new ProtonOpenable(record, ProtonUiCommand.Open(record));
    }

    public Task<IReadOnlyList<FoundRecord>> SearchAsync(
        ProtonRefType type, string text, int max, ProtonToolContext context, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<FoundRecord>>([]);

    /// <summary>Named by its project and day; its parent is the person, whose page (or own profile) shows it.</summary>
    private async Task<ProtonRef> WorkEntryAsync(long id, CancellationToken cancellationToken)
    {
        var entry = (await workEntries.GetAsync(id, cancellationToken)).Entry;
        var day = clock.ToCompanyDate(entry.StartedAt).ToString("d MMM", CultureInfo.InvariantCulture);
        return new ProtonRef(ProtonRefType.WorkEntry, entry.Id, $"{entry.Project.Title} on {day}", DomainCodes.Design, entry.Person.Id);
    }

    /// <summary>
    /// The caller's own open requirement, else one read through its project's list, as the Requirements tab reads it: a
    /// requirement of a project the caller can't see reads as not found.
    /// </summary>
    private async Task<ProtonRef> RequirementAsync(long id, CancellationToken cancellationToken)
    {
        try
        {
            if ((await requirements.ListMineAsync(cancellationToken)).Items.FirstOrDefault(r => r.Id == id) is { } mine)
            {
                return new ProtonRef(ProtonRefType.Requirement, mine.Id, Short(mine.Text), DomainCodes.Design, mine.Project.Id);
            }
        }
        catch (Exception e) when (e is NotFoundException or ForbiddenException)
        {
            // not an assignee's list: read it through its project
        }

        var found = await requirements.GetAsync(id, cancellationToken);
        var project = await projects.GetAsync(found.ProjectId, cancellationToken);
        return new ProtonRef(ProtonRefType.Requirement, found.Requirement.Id, Short(found.Requirement.Text), project.Domain, project.Id);
    }

    /// <summary>A meeting has no GET of its own: it is one of the meetings the caller's list shows (a general meeting only to its people).</summary>
    private async Task<ProtonRef> MeetingAsync(long id, CancellationToken cancellationToken)
    {
        var meeting = (await meetings.ListAsync(new MeetingListQuery(), cancellationToken)).FirstOrDefault(m => m.Id == id)
            ?? throw new NotFoundException("Meeting not found.");
        var name = !string.IsNullOrWhiteSpace(meeting.Topic) ? Short(meeting.Topic)
            : meeting.Project is { } project ? $"{project.Title} meeting" : "a general meeting";
        return new ProtonRef(ProtonRefType.Meeting, meeting.Id, name, meeting.Domain, meeting.Project?.Id);
    }

    /// <summary>The variation order's document read (financial:view, a Design client project the caller sees).</summary>
    private async Task<ProtonRef> DesignVoAsync(long id, CancellationToken cancellationToken)
    {
        var vo = (await vos.GetDocumentAsync(id, cancellationToken)).Vo;
        return new ProtonRef(ProtonRefType.DesignVo, vo.Id, $"{vo.Number}: {Short(vo.Title)}", DomainCodes.Design, vo.ProjectId);
    }

    private static string Short(string text)
    {
        var line = text.ReplaceLineEndings(" ").Trim();
        return line.Length <= NameLength ? line : $"{line[..NameLength].TrimEnd()}…";
    }

    /// <summary>How much of a requirement's text or a meeting's topic names it.</summary>
    private const int NameLength = 60;
}

/// <summary>
/// The item the Design business's windows open on, checked as their pages check it: a department's, a contributor's
/// or a BOA row of this project, and the windows only a Design client project with departments has. Reads go through
/// the services the windows' own pages read.
/// </summary>
public sealed class DesignSurfaceRules(
    IProjectService projects,
    IProjectDepartmentService departments,
    IWorkInsightsService workInsights,
    IBoaService boa) : IProtonSurfaceRules
{
    private static readonly IReadOnlySet<ProtonSurface> Windows = new HashSet<ProtonSurface>
    {
        ProtonSurface.DepartmentShares, ProtonSurface.DepartmentsHistory, ProtonSurface.PlanHours,
        ProtonSurface.DepartmentCost, ProtonSurface.ProjectContributor, ProtonSurface.BoaEntry,
    };

    public bool Checks(ProtonSurface surface) => Windows.Contains(surface);

    public async Task<long?> ItemAsync(OpenSurfaceInput input, ProtonRef? record, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var project = record ?? throw new ProtonToolInputException("Which project? Give its id from find.");
        switch (input.Surface)
        {
            case ProtonSurface.DepartmentShares:
                // the page offers it to whoever writes the money, on an unlocked client project with two departments or more
                await ClientProjectAsync(project, context, cancellationToken, requireMoneyOpen: true);
                return (await departments.GetAsync(project.Id, cancellationToken)).Departments.Count >= 2
                    ? null
                    : throw new ProtonToolInputException("Shares are split between two departments or more.");
            case ProtonSurface.DepartmentsHistory:
                await ClientProjectAsync(project, context, cancellationToken);
                return (await departments.GetAsync(project.Id, cancellationToken)).Departments.Count > 0
                    ? null
                    : throw new ProtonToolInputException("The project has no departments, so no history.");
            case ProtonSurface.PlanHours:
                return (await departments.GetAsync(project.Id, cancellationToken)).Departments.Count > 0
                    ? null
                    : throw new ProtonToolInputException("The project has no departments to plan hours for.");
            case ProtonSurface.DepartmentCost:
                var team = input.ItemId ?? throw new ProtonToolInputException("Which department? Give its team id from get_project_departments.");
                return (await departments.GetAsync(project.Id, cancellationToken)).Departments.Any(d => d.Id == team)
                    ? team
                    : throw new NotFoundException("Not found.");
            case ProtonSurface.ProjectContributor:
                var person = input.ItemId ?? throw new ProtonToolInputException("Which person? Give their user id from get_project_work.");
                // the drawer's own read: it is not found for someone with no work on the project; nothing it holds is passed on
                await workInsights.ContributorAsync(project.Id, person, new ProjectWorkQuery(), cancellationToken);
                return person;
            case ProtonSurface.BoaEntry:
                // no row is a new one; a row must be this project's
                if (input.ItemId is not { } row)
                {
                    return null;
                }

                return (await boa.ListAsync(project.Id, cancellationToken)).Entries.Any(e => e.Id == row)
                    ? row
                    : throw new NotFoundException("Not found.");
            default:
                return null;
        }
    }

    /// <summary>The departments' windows are a Design client project's; the shares one also needs its money open to change.</summary>
    private async Task ClientProjectAsync(ProtonRef project, ProtonToolContext context, CancellationToken cancellationToken, bool requireMoneyOpen = false)
    {
        var shown = await projects.GetAsync(project.Id, cancellationToken);
        if (shown.BillingType != BillingType.Client)
        {
            throw new ProtonToolInputException("Departments' shares and history are only on a Design client project.");
        }

        if (requireMoneyOpen && shown.Money?.IsLocked != false)
        {
            throw new ProtonToolInputException("The shares can't be changed here: the project's money is locked.");
        }
    }
}
