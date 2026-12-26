using System.ComponentModel;
using ID_Indetails.api.Business.Projects;
using ID_Indetails.api.Business.Proton;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Controllers;
using ID_Indetails.api.DTO.Request.Execution;
using ID_Indetails.api.DTO.Request.Projects;
using ID_Indetails.api.DTO.Request.WorkEntries;
using ID_Indetails.api.DTO.Response.Expenses;
using ID_Indetails.api.DTO.Response.Projects;
using ID_Indetails.api.DTO.Response.WorkEntries;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Exceptions.Base;
using ID_Indetails.api.Proton.Actions;
using ID_Indetails.api.Proton.Ui;
using ID_Indetails.api.Services.Execution.Abstraction;
using ID_Indetails.api.Services.Projects.Abstraction;
using ID_Indetails.api.Services.Requirements.Abstraction;
using ID_Indetails.api.Services.WorkEntries.Abstraction;

namespace ID_Indetails.api.Proton.Tools;

public sealed record ProjectIdInput
{
    public required long ProjectId { get; init; }
}

public sealed record ListProjectsInput
{
    public ProjectStatus? Status { get; init; }

    public ProtonDomain? Domain { get; init; }

    public long? ClientId { get; init; }

    [Description("The person who owns (is responsible for) the projects.")]
    public long? OwnerId { get; init; }

    [Description("Words of the title or a code (ID26Q4001, VK or ID26Q4001-VK); every word must match.")]
    public string? Search { get; init; }

    [Description("Only active or on-hold projects whose target date has passed. Projects without a target date are never overdue.")]
    public bool OverdueOnly { get; init; }

    [Description("Projects open at some point during this year (and quarter).")]
    public int? Year { get; init; }

    [Description("1 to 4; needs year.")]
    public int? Quarter { get; init; }

    [Description("start (newest first, the default), activity (latest work first), hours (most logged), progress, name or client.")]
    public ProjectSort? Sort { get; init; }

    [Description("Rows to return, 1 to 25 (default 15).")]
    public int? Limit { get; init; }
}

/// <param name="AgreedRevenue">The contract value, not cash.</param>
/// <param name="AgreedProfit">Agreed revenue less the cost so far.</param>
/// <param name="HasUnconverted">A cost or an invoice is left out of these USD figures for want of an exchange rate.</param>
/// <param name="UnpricedLabourHours">Hours of people with no pay record, left out of the cost.</param>
public sealed record ProjectMoneyRow(
    decimal AgreedRevenue, decimal Cost, decimal AgreedProfit, int? AgreedMarginPct, bool MarginKnown, decimal Invoiced, decimal Outstanding,
    bool HasUnconverted, decimal? UnpricedLabourHours);

public sealed record ProjectWorkRow(decimal Hours, decimal HoursLast14Days, int Contributors, DateTime? LastWorkAt);

/// <param name="Code">The full code: the project code (ID26Q4001) and the building code (VK).</param>
public sealed record ProjectRow(
    long Id,
    string Title,
    string Code,
    string Domain,
    ProjectStatus Status,
    string? Client,
    string Owner,
    DateOnly StartDate,
    DateOnly? TargetDate,
    bool Overdue,
    int? DaysOverdue,
    int ProgressPct,
    string? Location,
    string? Type,
    decimal? AreaM2,
    ProjectWorkRow? Work,
    ProjectMoneyRow? Money);

public sealed record ProjectList(int Total, int Shown, IReadOnlyList<ProjectRow> Projects);

/// <summary>The project list, as GET /api/projects returns it, plus the overdue rule.</summary>
public sealed class ListProjectsTool(IProjectService projects) : ProtonReadTool<ListProjectsInput>
{
    private const int ScanPageSize = 100;
    private const int MaxScanPages = 5;

    public override string Name => "list_projects";

    public override string Description =>
        "List and count projects with filters (status, domain, client, owner, title words or a code, year/quarter, overdue). " +
        "Rows carry hours and money only when this user may see them; money is all time, against the agreed revenue.";

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.Of<ProjectsController>(nameof(ProjectsController.List));

    protected override ProtonShown ShownOf(ListProjectsInput input, ProtonToolOutput output, ProtonToolContext context)
        => ProtonShown.PerBusiness(input.Domain, output, context, d => new ProtonResultPlace.Page(new OpenPageInput
        {
            Page = ProtonPage.Projects, Domain = ProtonResultPlace.DomainOf(d), ClientId = input.ClientId, Spot = ProtonSpot.ProjectsList,
        })).NearWhen(input is not { Status: null, OwnerId: null, Search: null, OverdueOnly: false, Year: null, Quarter: null }, ProtonShown.WithoutFilter);

    protected override async Task<ProtonToolOutput> RunAsync(ListProjectsInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var limit = ProtonText.Limit(input.Limit, 15, 25);
        var query = new ProjectListQuery
        {
            Search = input.Search,
            Status = input.Status,
            ClientId = input.ClientId,
            Domain = input.Domain.Code(),
            OwnerId = input.OwnerId,
            Year = input.Year,
            Quarter = input.Quarter,
            Sort = input.Sort ?? ProjectSort.Start,
            PageSize = input.OverdueOnly ? ScanPageSize : limit,
        };
        await context.ValidateAsync(query, cancellationToken);

        List<ProjectSummaryResponse> rows;
        int total;
        if (input.OverdueOnly)
        {
            rows = await OverdueAsync(query, context.Today, cancellationToken);
            total = rows.Count;
        }
        else
        {
            var page = await projects.ListAsync(query, cancellationToken);
            rows = page.Items.ToList();
            total = page.TotalCount;
        }

        var shown = rows.Take(limit).Select(p => Row(p, context.Today)).ToList();
        return new ProtonToolOutput(
            new ProjectList(total, shown.Count, shown),
            shown.Select(p => new ProtonRef(ProtonRefType.Project, p.Id, p.Title, p.Domain)).ToList())
        {
            Datasets = ProtonDatasets.WithRows(Dataset(rows.Take(ProtonDatasets.MaxRows).Select(p => Row(p, context.Today)).ToList(), total)),
        };
    }

    /// <summary>The list as a table: hours and money columns only when the rows carry them (the user may see them).</summary>
    private static ProtonDataset Dataset(IReadOnlyList<ProjectRow> rows, int total)
    {
        var work = rows.Any(r => r.Work is not null);
        var money = rows.Any(r => r.Money is not null);
        var overdue = rows.Any(r => r.Overdue);
        var columns = new List<ProtonColumn>
        {
            ProtonDatasets.Label("project", "Project"), ProtonDatasets.Label("code", "Code"),
            ProtonDatasets.Label("status", "Status", ProtonColumnKind.Status),
            ProtonDatasets.Label("client", "Client"), ProtonDatasets.Label("owner", "Owner"),
            ProtonDatasets.Label("target", "Target date", ProtonColumnKind.Date), ProtonDatasets.Figure("progress", "Progress", ProtonUnit.Percent),
        };
        if (overdue)
        {
            columns.Add(ProtonDatasets.Figure("days_overdue", "Days overdue", ProtonUnit.Days));
        }

        if (work)
        {
            columns.Add(ProtonDatasets.Figure("hours", "Hours", ProtonUnit.Hours));
            columns.Add(ProtonDatasets.Figure("hours_14_days", "Hours, last 14 days", ProtonUnit.Hours));
        }

        if (money)
        {
            columns.Add(ProtonDatasets.Figure("agreed_revenue", "Agreed revenue", ProtonUnit.Usd));
            columns.Add(ProtonDatasets.Figure("cost", "Cost", ProtonUnit.Usd));
            columns.Add(ProtonDatasets.Figure("agreed_profit", "Profit (vs agreed)", ProtonUnit.Usd));
        }

        var data = rows.Select(r =>
        {
            var cells = new List<ProtonCell>
            {
                ProtonCell.Of(r.Title), ProtonCell.Of(r.Code), ProtonDatasets.Status(r.Status), ProtonCell.Of(r.Client), ProtonCell.Of(r.Owner), ProtonCell.Of(r.TargetDate),
                ProtonCell.Of(r.ProgressPct),
            };
            if (overdue)
            {
                cells.Add(ProtonCell.Of(r.DaysOverdue));
            }

            if (work)
            {
                cells.Add(ProtonCell.Of(r.Work?.Hours));
                cells.Add(ProtonCell.Of(r.Work?.HoursLast14Days));
            }

            if (money)
            {
                cells.Add(ProtonCell.Of(r.Money?.AgreedRevenue));
                cells.Add(ProtonCell.Of(r.Money?.Cost));
                cells.Add(ProtonCell.Of(r.Money?.AgreedProfit));
            }

            return new ProtonDataRow(cells, new ProtonRef(ProtonRefType.Project, r.Id, r.Title, r.Domain));
        }).ToList();
        return new ProtonDataset(
            "Projects", columns, data, TotalRows: total,
            Notes: rows.Any(r => r.Money?.HasUnconverted == true) ? ["Some projects have costs in another currency with no exchange rate on their day: they're left out."] : null);
    }

    /// <summary>Overdue projects are active or on hold, so only those two statuses are read, a few pages at most.</summary>
    private async Task<List<ProjectSummaryResponse>> OverdueAsync(ProjectListQuery query, DateOnly today, CancellationToken cancellationToken)
    {
        ProjectStatus[] statuses = query.Status is { } asked
            ? asked is ProjectStatus.Active or ProjectStatus.Hold ? [asked] : []
            : [ProjectStatus.Active, ProjectStatus.Hold];
        var overdue = new List<ProjectSummaryResponse>();
        foreach (var status in statuses)
        {
            for (var page = 1; page <= MaxScanPages; page++)
            {
                var result = await projects.ListAsync(query with { Status = status, Page = page }, cancellationToken);
                overdue.AddRange(result.Items.Where(p => ProjectOverdue.IsOverdue(p.TargetDate, p.Status, today)));
                if (page * ScanPageSize >= result.TotalCount)
                {
                    break;
                }
            }
        }

        return overdue.OrderByDescending(p => ProjectOverdue.DaysOverdue(p.TargetDate, p.Status, today)).ToList();
    }

    private static ProjectRow Row(ProjectSummaryResponse p, DateOnly today) => new(
        p.Id,
        p.Title,
        p.Code,
        p.Domain,
        p.Status,
        p.Client?.DisplayName,
        p.Owner.Name,
        p.StartDate,
        p.TargetDate,
        ProjectOverdue.IsOverdue(p.TargetDate, p.Status, today),
        ProjectOverdue.DaysOverdue(p.TargetDate, p.Status, today),
        p.ProgressPct,
        p.Location,
        p.Type?.Name,
        p.AreaM2,
        p.Work is { } w ? new ProjectWorkRow(ProtonText.Hours(w.TotalMinutes), ProtonText.Hours(w.MinutesLast14Days), w.ContributorCount, w.LastStartedAt) : null,
        p.Money is { } m
            ? new ProjectMoneyRow(m.Revenue, m.Cost, m.Profit, ProtonAnalysis.Pct(m.Margin), m.MarginKnown, m.Invoiced, m.Outstanding, m.HasUnconverted,
                m.UnpricedLabourMinutes > 0 ? ProtonText.Hours(m.UnpricedLabourMinutes) : null)
            : null);
}

/// <param name="ProjectCode">ID26Q4001: the domain's projects are numbered per quarter.</param>
/// <param name="BuildingCode">Usually the name's initials; with the project code it makes the full code, ID26Q4001-VK.</param>
public sealed record ProjectCard(
    long Id,
    string Title,
    string ProjectCode,
    string BuildingCode,
    string Domain,
    ProjectStatus Status,
    BillingType BillingType,
    string? Description,
    string? Location,
    string? Type,
    decimal? AreaM2,
    ProtonNamed? Client,
    ProtonNamed Owner,
    DateOnly StartDate,
    DateOnly? TargetDate,
    bool Overdue,
    int? DaysOverdue,
    int ProgressPct,
    DateTime? CompletedAt,
    DateTime? HeldSince,
    DateTime CreatedAt,
    IReadOnlyList<ProtonNamed>? SiteStaff,
    IReadOnlyList<string>? Departments,
    string? DepartmentsName);

public sealed record ProtonNamed(long Id, string Name);

/// <summary>One project, as GET /api/projects/{id} returns it. Money is left to get_project_financials.</summary>
public sealed class GetProjectTool(IProjectService projects) : ProtonReadTool<ProjectIdInput>
{
    public override string Name => "get_project";

    public override string Description =>
        "A project's details: its codes, status, type, area in m², client, owner, dates, progress, whether it is overdue, and an Execution site's " +
        "staff (the employees who oversee it and write its daily logs), and a Design project's departments by name (get_project_departments " +
        "has their shares and budgets). Use get_project_team for who worked on a Design " +
        "project and get_project_financials for its money.";

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.Of<ProjectsController>(nameof(ProjectsController.Get));

    protected override ProtonShown ShownOf(ProjectIdInput input, ProtonToolOutput output, ProtonToolContext context)
        => ProtonShown.On(ProtonResultPlace.Of(ProtonRefType.Project, input.ProjectId));

    protected override async Task<ProtonToolOutput> RunAsync(ProjectIdInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var p = await projects.GetAsync(input.ProjectId, cancellationToken);
        var card = new ProjectCard(
            p.Id, p.Title, p.ProjectCode, p.BuildingCode, p.Domain, p.Status, p.BillingType,
            ProtonText.Cut(p.Description, 600), p.Location, p.Type?.Name, p.AreaM2,
            p.Client is { } c ? new ProtonNamed(c.Id, c.DisplayName) : null,
            new ProtonNamed(p.Owner.Id, p.Owner.Name),
            p.StartDate, p.TargetDate,
            ProjectOverdue.IsOverdue(p.TargetDate, p.Status, context.Today),
            ProjectOverdue.DaysOverdue(p.TargetDate, p.Status, context.Today),
            p.ProgressPct, p.CompletedAt, p.HeldSince, p.CreatedAt,
            p.Staff?.Select(x => new ProtonNamed(x.Id, x.Name)).ToList(),
            p.Departments?.Select(d => d.Name).ToList(), p.DepartmentsName);

        var refs = new List<ProtonRef>
        {
            new(ProtonRefType.Project, p.Id, p.Title, p.Domain),
            new(ProtonRefType.Person, p.Owner.Id, p.Owner.Name),
        };
        refs.AddRange(p.Staff?.Select(s => new ProtonRef(ProtonRefType.Person, s.Id, s.Name)) ?? []);
        if (p.Client is { } client)
        {
            refs.Add(new ProtonRef(ProtonRefType.Client, client.Id, client.DisplayName, p.Domain));
        }

        return new ProtonToolOutput(card, refs);
    }
}

public sealed record RequirementsInput
{
    public required long ProjectId { get; init; }

    [Description("Only requirements not done yet.")]
    public bool OpenOnly { get; init; }
}

public sealed record RequirementRow(
    long Id, string Text, DateOnly? Deadline, bool Overdue, bool Done, DateTime? DoneAt, string? DoneBy, IReadOnlyList<string> Assignees);

public sealed record RequirementList(int Total, int Done, int Overdue, int ProgressPct, IReadOnlyList<RequirementRow> Requirements);

public sealed class GetProjectRequirementsTool(IRequirementService requirements) : ProtonReadTool<RequirementsInput>
{
    private const int MaxRows = 40;

    public override string Name => "get_project_requirements";

    public override string Description =>
        "A project's requirements (its task list): what is done, open, overdue, and who is assigned. Their text is where " +
        "the team writes what the client asked for and what is still to do, so read it for questions about what a client " +
        "wanted, what was promised, or work asked for and not priced (set against the project's variation orders).";

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.Of<RequirementsController>(nameof(RequirementsController.List));

    protected override ProtonShown ShownOf(RequirementsInput input, ProtonToolOutput output, ProtonToolContext context)
        => ProtonShown.On(ProtonResultPlace.OnTab(input.ProjectId, ProtonProjectSection.Requirements, ProtonSpot.ProjectRequirements));

    protected override async Task<ProtonToolOutput> RunAsync(RequirementsInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var list = await requirements.ListAsync(input.ProjectId, cancellationToken);
        var rows = list.Items
            .Where(r => !input.OpenOnly || !r.IsDone)
            .Take(MaxRows)
            .Select(r => new RequirementRow(
                r.Id, ProtonText.Cut(r.Text, 300)!, r.Deadline, r.IsOverdue, r.IsDone, r.DoneAt, r.DoneBy?.Name,
                r.Assignees.Select(a => a.Name).ToList()))
            .ToList();
        return ProtonToolOutput.Of(new RequirementList(list.Total, list.Done, list.Overdue, list.ProgressPct, rows));
    }
}

public sealed record ProjectTeamInput
{
    public required long ProjectId { get; init; }

    [Description("Limits the hours to a period. Leave out for all time.")]
    public ProtonPeriod? Period { get; init; }

    [Description("First day, for a custom period (yyyy-mm-dd).")]
    public DateOnly? From { get; init; }

    [Description("Last day, for a custom period (yyyy-mm-dd).")]
    public DateOnly? To { get; init; }
}

/// <param name="OutsideScopeHours">The part of <paramref name="Hours"/> logged as outside the project's original scope.</param>
/// <param name="BreakHours">The paid break their days gave this project, beside their hours (Design).</param>
public sealed record TeamMember(long Id, string Name, decimal Hours, decimal OvertimeHours, int Entries, int SharePct, DateTime LastWorkAt, decimal OutsideScopeHours, decimal BreakHours);

/// <param name="OutsideScopeHoursAllTime">Of the project's hours, those logged as outside its original scope.</param>
/// <param name="ActivityLevel">From the last 14 days: busy from 45 h a week, steady from 15 h, quiet with any work.</param>
public sealed record ProjectTeam(
    long ProjectId,
    string Title,
    string Domain,
    DateOnly? From,
    DateOnly? To,
    decimal? HoursInPeriod,
    decimal? HoursAllTime,
    decimal? OutsideScopeHoursAllTime,
    ActivityLevel? ActivityLevel,
    int? PeopleAllTime,
    IReadOnlyList<TeamMember>? People,
    IReadOnlyList<ProtonNamed>? SiteStaff,
    string Note);

/// <summary>
/// Who works on a project: on Design projects the people who logged hours (GET /api/projects/{id}/work), which have no
/// member list; on Execution sites their staff.
/// </summary>
public sealed class GetProjectTeamTool(IProjectService projects, IWorkInsightsService insights) : ProtonReadTool<ProjectTeamInput>
{
    private static readonly ProtonEndpoint ProjectWork = ProtonEndpoint.Of<WorkInsightsController>(nameof(WorkInsightsController.ProjectWork));

    public override string Name => "get_project_team";

    public override string Description =>
        "Who worked on a project and their hours (overtime, outside the original scope, the break their days gave it), optionally " +
        "within a period, and how busy it has been the last 14 days. Design projects only track hours; " +
        "for Execution sites it lists the site's staff, who oversee it.";

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.Of<ProjectsController>(nameof(ProjectsController.Get));

    protected override ProtonShown ShownOf(ProjectTeamInput input, ProtonToolOutput output, ProtonToolContext context)
        => ProtonShown.On(output.ProjectDomain(input.ProjectId, context) == DomainCodes.Execution
            ? ProtonResultPlace.OnSite(input.ProjectId, ProtonProjectPart.Staff, ProtonSpot.SiteStaff)
            : ProtonResultPlace.OnTab(input.ProjectId, ProtonProjectSection.Contributors, ProtonSpot.ProjectContributors, output.Period));

    protected override async Task<ProtonToolOutput> RunAsync(ProjectTeamInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var project = await projects.GetAsync(input.ProjectId, cancellationToken);
        var projectRef = new ProtonRef(ProtonRefType.Project, project.Id, project.Title, project.Domain);
        if (project.Domain != DomainCodes.Design)
        {
            var staff = project.Staff?.Select(p => new ProtonNamed(p.Id, p.Name)).ToList() ?? [];
            return ProtonToolOutput.Of(
                new ProjectTeam(project.Id, project.Title, project.Domain, null, null, null, null, null, null, staff.Count, null, staff,
                    "Execution sites don't track hours. These are the site's staff: the employees who oversee it and write its daily logs, in the order they were put on it."),
                [projectRef, .. staff.Select(s => new ProtonRef(ProtonRefType.Person, s.Id, s.Name))]);
        }

        await context.RequireAsync(ProjectWork);
        var range = input.Period is null ? null : context.Period(input.Period, input.From, input.To, ProtonPeriod.ThisMonth);
        var query = new ProjectWorkQuery { From = range?.From, To = range?.To };
        await context.ValidateAsync(query, cancellationToken);
        var work = await insights.ProjectWorkAsync(project.Id, query, cancellationToken);

        var people = work.Contributors
            .Select(c => new TeamMember(
                c.UserId, c.Name, ProtonText.Hours(c.Minutes), ProtonText.Hours(c.OvertimeMinutes), c.Entries, c.SharePct, c.LastStartedAt,
                ProtonText.Hours(c.OutsideScopeMinutes), ProtonText.Hours(c.BreakMinutes)))
            .ToList();
        var team = new ProjectTeam(
            project.Id, project.Title, project.Domain, range?.From, range?.To,
            range is null ? null : ProtonText.Hours(work.Contributors.Sum(c => c.Minutes)),
            ProtonText.Hours(work.TotalMinutes), ProtonText.Hours(work.OutsideScopeMinutes), work.ActivityLevel, work.ContributorCount, people, null,
            "People who logged hours on the project; projects have no separate member list. Break hours are the paid break their days " +
            "gave the project, not hours they logged.");
        return new ProtonToolOutput(
            team,
            [projectRef, .. people.Select(p => new ProtonRef(ProtonRefType.Person, p.Id, p.Name))],
            range)
        {
            Datasets = TeamDatasets(project.Title, work, people, range, context.Today),
        };
    }

    /// <summary>The project's hours as tables: by week over its life (whatever the period asked), and by person.</summary>
    private static IReadOnlyList<ProtonDataset> TeamDatasets(
        string title, ProjectWorkResponse work, IReadOnlyList<TeamMember> people, DayRange? range, DateOnly today)
    {
        var weeks = work.Weekly.Select(w => (w.WeekStart, ProtonText.Hours(w.Minutes), w.Entries)).ToList();
        var weekly = weeks.Count == 0 ? null : ProtonDatasets.Weeks($"{title}: hours by week", weeks, weeks[0].WeekStart, Min(weeks[^1].WeekStart.AddDays(6), today), today);
        if (weekly is not null && range is not null)
        {
            weekly = weekly with { Notes = [.. weekly.Notes ?? [], "The project's work week by week, not only in the period asked about."] };
        }

        var byPerson = new ProtonDataset(
            $"{title}: hours by person",
            [ProtonDatasets.Label("person", "Person"), ProtonDatasets.Figure("hours", "Hours", ProtonUnit.Hours),
                ProtonDatasets.Figure("overtime", "Overtime hours", ProtonUnit.Hours), ProtonDatasets.Figure("entries", "Entries", ProtonUnit.Count)],
            people.Take(ProtonDatasets.MaxRows).Select(p => ProtonDatasets.Row(
                new ProtonRef(ProtonRefType.Person, p.Id, p.Name),
                ProtonCell.Of(p.Name), ProtonCell.Of(p.Hours), ProtonCell.Of(p.OvertimeHours), ProtonCell.Of(p.Entries))).ToList(),
            range is null ? "All time" : ProtonDatasets.Period(range),
            people.Count,
            PartsOfWhole: true);
        return ProtonDatasets.WithRows(weekly, byPerson);
    }

    private static DateOnly Min(DateOnly a, DateOnly b) => a < b ? a : b;
}

/// <param name="AgreedRevenue">The contract value, net of TVA, not cash. Design: the agreed payment typed in. Execution: the work price
/// from the agreed BOQs plus supervision.</param>
/// <param name="AgreedRevenueLocked">The project is finished: its agreed revenue, fee and rates can't change until it is reopened.</param>
/// <param name="AgreedWithTva">What the client is agreed to pay, TVA included: what billing is measured against. Execution: TVA is on
/// the work price only, never on supervision.</param>
/// <param name="TvaPct">The project's TVA rate, in percent.</param>
/// <param name="SupervisionPct">Execution: the supervision rate on the work price, in percent.</param>
/// <param name="Supervision">Execution: the supervision, part of the agreed revenue.</param>
/// <param name="Permits">Execution: the agreed permits, part of the agreed revenue, with no supervision or TVA on them.</param>
/// <param name="Expenses">Project expenses, one total per currency, as recorded (not converted).</param>
/// <param name="AgreedProfit">Agreed revenue less the cost so far.</param>
/// <param name="SiteCashProfit">Execution: received less the cost so far, less what was moved to the pocket money, plus what it paid in.</param>
/// <param name="ToPocket">Execution: moved from the site into the pocket money. Lowers its profit, not what the client owes.</param>
/// <param name="FromPocket">Execution: paid to the site by the pocket money. Raises its profit.</param>
/// <param name="SettledOwed">What the client still owed when the project was completed, TVA included, and settled then: the price
/// dropped to what was received. Empty when nothing was settled.</param>
/// <param name="SettledOwedAs">excused (a discount agreed with the client) or written_off (revenue lost).</param>
public sealed record ProjectFinancials(
    long ProjectId,
    string Title,
    string Currency,
    decimal AgreedRevenue,
    bool AgreedRevenueLocked,
    decimal AgreedWithTva,
    decimal TvaPct,
    decimal? ProjectFee,
    decimal? SupervisionPct,
    decimal? Supervision,
    decimal? Permits,
    IReadOnlyList<CurrencyTotalResponse> Expenses,
    ProjectBillingResponse Billing,
    ProjectCostResponse Cost,
    decimal AgreedProfit,
    int? AgreedMarginPct,
    decimal RecognisedToDate,
    ProtonProjection? Projected,
    decimal LabourHours,
    decimal? SiteCashProfit,
    decimal? ToPocket,
    decimal? FromPocket,
    decimal? SettledOwed,
    OwedSettlement? SettledOwedAs,
    string Note);

/// <summary>
/// A project's money, as GET /api/projects/{id} includes it for people with financial access. The cost per hour is
/// left out: on a one-person project it would be that person's rate.
/// </summary>
public sealed class GetProjectFinancialsTool(IProjectService projects) : ProtonReadTool<ProjectIdInput>
{
    public override string Name => "get_project_financials";

    public override string Description =>
        "A project's money, all time, in USD: its agreed revenue (the contract value net of TVA, not cash) and what the " +
        "client pays with TVA, its TVA rate, what was received, invoiced, outstanding and overdue (TVA included), cost by " +
        "source (labour, expenses, site expenses, ground labour), profit and margin against the agreed revenue, and " +
        "projection. Execution sites also give their supervision and its rate, the pocket money moved out and paid in, and " +
        "site cash profit (received − cost − moved to the pocket money + paid by it, all time). A completed project also says what the " +
        "client still owed and whether it was excused or written off then.";

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.Of<ProjectsController>(nameof(ProjectsController.Get));

    protected override ProtonShown ShownOf(ProjectIdInput input, ProtonToolOutput output, ProtonToolContext context)
        => ProtonShown.On(ProtonResultPlace.OfProject(
            input.ProjectId, output.ProjectDomain(input.ProjectId, context),
            (ProtonProjectSection.Financials, ProtonSpot.ProjectProfit), (ProtonProjectPart.Overview, ProtonSpot.SiteMoney)));

    protected override async Task<ProtonToolOutput> RunAsync(ProjectIdInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var p = await projects.GetAsync(input.ProjectId, cancellationToken);
        var m = p.Money ?? throw new ForbiddenException(ErrorCodes.Forbidden, "This user can't see financial figures.");
        return ProtonToolOutput.Of(
            new ProjectFinancials(
                p.Id, p.Title, m.Currency, m.Revenue, m.IsLocked, m.RevenueWithTva, m.TvaRate * 100, m.ProjectFee,
                m.SupervisionRate * 100, m.SupervisionUsd, m.PermitsUsd,
                m.ExpenseTotals, m.Billing, m.Cost, m.Profit, ProtonAnalysis.Pct(m.Margin), m.RecognisedToDate,
                ProtonProjection.Of(m.Projected), ProtonText.Hours(m.LabourHours), m.CashProfit, m.ToPocket, m.FromPocket,
                m.SettledOwedUsd, m.SettledOwedAs,
                "All-time figures in USD. Agreed revenue and profit are net of TVA; billing is as the client is billed, TVA " +
                "included, and is measured against agreed_with_tva: outstanding is what the client owes on issued invoices, owed is " +
                "all of the agreed price not paid yet, invoiced or not (call that not paid yet). Agreed profit is against the agreed revenue, whether or not " +
                "it was paid: billing.received is the cash in. Margin is empty until it means something (project done, 5% " +
                "progress or 10 hours logged). Costs without an exchange rate for their day are listed as unconverted, not counted."),
            new ProtonRef(ProtonRefType.Project, p.Id, p.Title, p.Domain)) with { Datasets = Datasets(p.Title, m) };
    }

    /// <summary>The project's money as tables: its headline figures, and its cost by source (which adds up to its cost).</summary>
    private static IReadOnlyList<ProtonDataset> Datasets(string title, ProjectMoneyResponse m)
    {
        var usd = (string key, string label) => ProtonDatasets.Figure(key, label, ProtonUnit.Usd);
        var notes = new List<string> { "All time." };
        if (m.Cost.Unconverted.Count > 0)
        {
            notes.Add($"Left out of these USD figures for want of an exchange rate on their day: {string.Join(", ", ProtonAnalysis.Unconverted(m.Cost.Unconverted))}.");
        }

        if (m.Cost.UnpricedLabourMinutes > 0)
        {
            notes.Add($"{ProtonText.Hours(m.Cost.UnpricedLabourMinutes)} hours of people with no pay record aren't in the labour cost.");
        }

        var headline = new ProtonDataset(
            $"{title}: money",
            [ProtonDatasets.Label("project", "Project"), usd("agreed_revenue", "Agreed revenue"), usd("received", "Received"), usd("outstanding", "Outstanding"),
                usd("cost", "Cost"), usd("agreed_profit", "Profit (vs agreed)"), ProtonDatasets.Figure("margin", "Margin", ProtonUnit.Percent)],
            [ProtonDatasets.Row(null, ProtonCell.Of(title), ProtonCell.Of(m.Revenue), ProtonCell.Of(m.Billing.Received), ProtonCell.Of(m.Billing.Outstanding),
                ProtonCell.Of(m.Cost.Total), ProtonCell.Of(m.Profit), ProtonCell.Of(ProtonAnalysis.Pct(m.Margin)))],
            Notes: notes);
        var bySource = new ProtonDataset(
            $"{title}: cost by source",
            [ProtonDatasets.Label("source", "Source"), usd("cost", "Cost")],
            [
                ProtonDatasets.Row(null, ProtonCell.Of("Labour"), ProtonCell.Of(m.Cost.Labour)),
                ProtonDatasets.Row(null, ProtonCell.Of("Expenses"), ProtonCell.Of(m.Cost.Expenses)),
                ProtonDatasets.Row(null, ProtonCell.Of("Site expenses"), ProtonCell.Of(m.Cost.SiteExpenses)),
                ProtonDatasets.Row(null, ProtonCell.Of("Ground labour"), ProtonCell.Of(m.Cost.GroundLabour)),
            ],
            PartsOfWhole: true,
            Notes: notes);
        return [headline, bySource];
    }
}

/// <param name="SiteExpensesCost">Null when the user may not see money; the counts are still given.</param>
public sealed record SiteSummary(
    long ProjectId, string Title, int SiteExpenses, decimal? SiteExpensesCost, int ReportedLabourWeeks, decimal? GroundLabourCost, string? Currency, string? Note);

public sealed class GetSiteSummaryTool(IProjectService projects, ISiteRecordsService siteRecords) : ProtonReadTool<ProjectIdInput>
{
    public override string Name => "get_site_summary";

    public override string Description =>
        "An Execution site's expenses and ground labour: how many were recorded, and their cost in USD for those who may " +
        "see money. list_site_expenses lists the expenses themselves.";

    public override string? OnlyInDomain => DomainCodes.Execution;

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.Of<SiteRecordsController>(nameof(SiteRecordsController.Summaries));

    protected override ProtonShown ShownOf(ProjectIdInput input, ProtonToolOutput output, ProtonToolContext context)
        => ProtonShown.Near(
            "its expenses and its ground labour are separate parts of the page", ProtonResultPlace.OnSite(input.ProjectId, ProtonProjectPart.Expenses));

    protected override async Task<ProtonToolOutput> RunAsync(ProjectIdInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var project = await projects.GetAsync(input.ProjectId, cancellationToken);
        if (project.Domain != DomainCodes.Execution)
        {
            throw new ProtonToolInputException("That is a Design project; site records exist for Execution sites only.");
        }

        var query = new SiteSummaryQuery { Ids = [project.Id] };
        await context.ValidateAsync(query, cancellationToken);
        var summary = (await siteRecords.SummariesAsync(query, cancellationToken)).FirstOrDefault()
            ?? throw new NotFoundException("Site not found.");
        return ProtonToolOutput.Of(
            new SiteSummary(project.Id, project.Title, summary.MaterialCount, summary.MaterialCost, summary.ReportedWeeks, summary.GroundLabour,
                summary.MaterialCost is null ? null : "USD",
                summary.MaterialCost is null ? "The costs aren't shown: they need the financial permission." : null),
            new ProtonRef(ProtonRefType.Project, project.Id, project.Title, project.Domain));
    }
}
