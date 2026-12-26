using System.ComponentModel;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Controllers;
using ID_Indetails.api.Data;
using ID_Indetails.api.DTO.Request.Company;
using ID_Indetails.api.DTO.Response.Company;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Proton.Actions;
using ID_Indetails.api.Proton.Ui;
using ID_Indetails.api.Proton.Usage;
using ID_Indetails.api.Services.Common.Abstraction;
using ID_Indetails.api.Services.Company.Abstraction;
using ID_Indetails.api.Services.Social.Abstraction;
using ID_Indetails.api.Services.WorkEntries.Abstraction;

namespace ID_Indetails.api.Proton.Tools;

public sealed record NoCompanyAdminInput;

/// <param name="Hours">The working day, e.g. 09:00–17:00.</param>
/// <param name="RequiredHoursPerDay">Hours to log on a working day: the day less the break (the break is paid).</param>
/// <param name="OvertimeMultiplier">How an overtime hour counts against a normal one (1.5 for time and a half).</param>
/// <param name="OvertimeThresholdHours">A month's overtime counts only past this many hours (or the month's expected hours, if more); 0 counts all of it.</param>
public sealed record WorkingTimeRow(
    DateOnly From,
    string WorkDays,
    string Hours,
    int BreakMinutes,
    decimal RequiredHoursPerDay,
    decimal RequiredHoursPerWeek,
    decimal OvertimeMultiplier,
    int OvertimeThresholdHours);

/// <summary>The company's working week in force today and every dated change, as GET /api/company/working-time returns them.</summary>
public sealed class GetWorkingTimeTool(IWorkingTimeService workingTime) : ProtonReadTool<NoCompanyAdminInput>
{
    public override string Name => "get_working_time";

    public override string Description =>
        "The company's working week in force today (work days, hours, break, required hours a day and a week, how " +
        "overtime counts and the monthly overtime threshold), with the changes set for later and the earlier ones. " +
        "People with a week of their own: list_schedules. The hours the team has in the months ahead: forecast_team_capacity.";

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.OfRuleBased<CompanyController>(nameof(CompanyController.GetWorkingTime));

    protected override ProtonShown ShownOf(NoCompanyAdminInput input, ProtonToolOutput output, ProtonToolContext context)
        => ProtonShown.On(ProtonResultPlace.InSettings(ProtonSettingsSection.Time));

    protected override async Task<ProtonToolOutput> RunAsync(NoCompanyAdminInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var all = await workingTime.GetAsync(cancellationToken);
        return ProtonToolOutput.Of(new
        {
            current = CompanyAdminRows.Of(all.Current),
            later = all.Policies.Where(p => p.EffectiveFrom > context.Today).OrderBy(p => p.EffectiveFrom).Select(CompanyAdminRows.Of).ToList(),
            earlier = all.Policies.Where(p => p.EffectiveFrom < all.Current.EffectiveFrom).Take(10).Select(CompanyAdminRows.Of).ToList(),
        });
    }
}

public sealed record ScheduleListInput
{
    [Description("Only the people of this business.")]
    public string? Domain { get; init; }

    [Description("Name, position or department words.")]
    public string? Search { get; init; }

    [Description("Only people with a week of their own (not the company's).")]
    public bool? OnlyOwn { get; init; }
}

public sealed record ScheduleDayRow(string Day, string Hours, decimal RequiredHours);

/// <param name="IsOwn">False when they follow the company week.</param>
/// <param name="NextChangeOn">A change that is set but hasn't started yet.</param>
public sealed record ScheduleRow(
    long UserId,
    string Name,
    string? Position,
    string? Domain,
    string? Team,
    bool IsOwn,
    DateOnly? OwnSince,
    IReadOnlyList<ScheduleDayRow> Days,
    decimal RequiredHoursPerWeek,
    DateOnly? NextChangeOn);

/// <summary>Everyone's working week, as GET /api/company/schedules returns it (schedule:manage): the company's or their own. No pay.</summary>
public sealed class ListSchedulesTool(IScheduleService schedules) : ProtonReadTool<ScheduleListInput>
{
    private const int MaxRows = 60;

    public override string Name => "list_schedules";

    public override string Description =>
        "Each person's working week: the company's or their own (days, hours, required hours), since when, and any change " +
        "set for later. Filter by business, name or only those with a week of their own.";

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.Of<SchedulesController>(nameof(SchedulesController.List));

    protected override ProtonShown ShownOf(ScheduleListInput input, ProtonToolOutput output, ProtonToolContext context)
        => ProtonShown.On(ProtonResultPlace.OnPage(ProtonPage.Schedules))
            .NearWhen(input.Search is not null || input.Domain is not null || input.OnlyOwn == true, ProtonShown.WithoutFilter);

    protected override async Task<ProtonToolOutput> RunAsync(ScheduleListInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var query = new ScheduleListQuery
        {
            Domain = string.IsNullOrWhiteSpace(input.Domain) ? null : input.Domain.Trim().ToLowerInvariant(),
            Search = string.IsNullOrWhiteSpace(input.Search) ? null : input.Search.Trim(),
        };
        await context.ValidateAsync(query, cancellationToken);
        var all = await schedules.ListAsync(query, cancellationToken);
        var people = all.People.Where(p => input.OnlyOwn != true || p.IsOwn).ToList();
        var rows = people.Take(MaxRows)
            .Select(p => new ScheduleRow(
                p.UserId, p.Name, p.Position, p.Domain, p.Team?.Name, p.IsOwn, p.OwnSince,
                p.Days.Select(d => new ScheduleDayRow(PayRulesText.Day(d.Weekday), PayRulesText.Hours(d.StartMinute, d.EndMinute), ProtonText.Hours(d.RequiredMinutes))).ToList(),
                ProtonText.Hours(p.RequiredMinutesPerWeek), p.NextChangeOn))
            .ToList();
        return new ProtonToolOutput(
            new { companyWeek = CompanyAdminRows.Of(all.CompanyWeek), total = people.Count, shown = rows.Count, people = rows },
            rows.Select(r => new ProtonRef(ProtonRefType.Person, r.UserId, r.Name, r.Domain)).ToList());
    }
}

public sealed record ProjectTypeListInput
{
    [Description("Archived types too (they can't be picked any more but stay on their projects).")]
    public bool? IncludeArchived { get; init; }
}

public sealed record ProjectTypeRow(long Id, string Name, int Position, bool Archived, bool InUse);

/// <summary>The kinds of project a project may carry (villa, apartment, ...), as GET /api/project-types returns them.</summary>
public sealed class ListProjectTypesTool(IProjectTypeService types) : ProtonReadTool<ProjectTypeListInput>
{
    public override string Name => "list_project_types";

    public override string Description =>
        "The company's project types (villa, apartment, interior, ...), in their pick-list order, with whether projects " +
        "carry each one. Archived ones only for users who manage company settings.";

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.OfRuleBased<ProjectTypesController>(nameof(ProjectTypesController.List));

    protected override ProtonShown ShownOf(ProjectTypeListInput input, ProtonToolOutput output, ProtonToolContext context)
        => ProtonShown.On(ProtonResultPlace.InSettings(ProtonSettingsSection.Types));

    protected override async Task<ProtonToolOutput> RunAsync(ProjectTypeListInput input, ProtonToolContext context, CancellationToken cancellationToken)
        => ProtonToolOutput.Of((await types.ListAsync(input.IncludeArchived == true, cancellationToken))
            .Select(t => new ProjectTypeRow(t.Id, t.Name, t.Position, t.Archived, t.InUse)).ToList());
}

/// <param name="Month">yyyy-MM.</param>
/// <param name="OpenUntil">The last day work in it can still change; it locks again by itself after that day.</param>
/// <param name="ReopenedAt">Company time.</param>
public sealed record ReopenedMonthRow(string Month, DateOnly OpenUntil, string? Note, string ReopenedBy, string ReopenedAt);

/// <summary>The closed months reopened for logging today, as GET /api/reopened-months returns them (anyone signed in).</summary>
public sealed class ListReopenedMonthsTool(IReopenedMonthService months, IClock clock) : ProtonReadTool<NoCompanyAdminInput>
{
    public override string Name => "list_reopened_months";

    public override string Description =>
        "The closed months reopened for logging today: until which day, why, and who reopened them. In those months " +
        "people log, change and remove their own work as in the current month.";

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.OfRuleBased<ReopenedMonthsController>(nameof(ReopenedMonthsController.Open));

    protected override ProtonShown ShownOf(NoCompanyAdminInput input, ProtonToolOutput output, ProtonToolContext context)
        => ProtonShown.On(ProtonResultPlace.InSettings(ProtonSettingsSection.Time, DomainCodes.Design));

    protected override async Task<ProtonToolOutput> RunAsync(NoCompanyAdminInput input, ProtonToolContext context, CancellationToken cancellationToken)
        => ProtonToolOutput.Of((await months.OpenAsync(cancellationToken))
            .Select(m => new ReopenedMonthRow(m.Month, m.OpenUntil, string.IsNullOrWhiteSpace(m.Note) ? null : m.Note, m.ReopenedBy.Name, clock.Local(m.ReopenedAt)))
            .ToList());
}

public sealed record ProtonTopUpRow(decimal AmountUsd, string? Note, string AddedBy, string AddedAt);

public sealed record ProtonQuestionsRow(string Name, int Questions);

public sealed record ProtonDomainUsageRow(string? Domain, int Questions, decimal CostUsd);

public sealed record ProtonToolUsageRow(string Tool, int Calls, int Questions);

/// <summary>
/// Proton's money this month, as GET /api/proton/budget returns it (proton_budget:manage): the estimated provider cost
/// against the budget, the top-ups, and use by business and tool. People are named with their questions only.
/// </summary>
public sealed class GetProtonBudgetTool(ProtonUsageService usage, IClock clock) : ProtonReadTool<NoCompanyAdminInput>
{
    public override string Name => "get_proton_budget";

    public override string Description =>
        "Proton's budget this month, in US dollars: the monthly budget and top-ups, what it has cost so far (an estimate " +
        "of the model provider's price), what is left, how many questions were asked, and use by business, tool and " +
        "person (questions only), plus voice time.";

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.Of<ProtonController>(nameof(ProtonController.Budget));

    protected override ProtonShown ShownOf(NoCompanyAdminInput input, ProtonToolOutput output, ProtonToolContext context)
        => ProtonShown.On(ProtonResultPlace.OnPage(ProtonPage.ProtonBudget));

    protected override async Task<ProtonToolOutput> RunAsync(NoCompanyAdminInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var b = await usage.BudgetAsync(cancellationToken);
        return ProtonToolOutput.Of(new
        {
            month = OverheadText.Month(b.Month),
            model = b.Model,
            monthlyBudgetUsd = b.MonthlyBudgetUsd,
            topUpsUsd = b.TopUpsUsd,
            budgetUsd = b.BudgetUsd,
            spentUsd = b.SpentUsd,
            remainingUsd = b.RemainingUsd,
            usedPct = b.UsedPct,
            questions = b.Questions,
            topUps = b.TopUps.Select(t => new ProtonTopUpRow(t.AmountUsd, t.Note, t.AddedBy, clock.Local(t.AddedAt))).ToList(),
            byDomain = b.ByDomain.Select(d => new ProtonDomainUsageRow(d.Domain, d.Questions, d.CostUsd)).ToList(),
            byTool = b.ByTool.OrderByDescending(t => t.Calls).Take(15).Select(t => new ProtonToolUsageRow(t.Tool, t.Calls, t.Questions)).ToList(),
            mostQuestions = b.ByUser.OrderByDescending(u => u.Questions).Take(10).Select(u => new ProtonQuestionsRow(u.Name, u.Questions)).ToList(),
            voice = new { sessions = b.Voice.Sessions, minutes = b.Voice.Minutes, costUsd = b.Voice.CostUsd },
        });
    }
}

public sealed record HiggsfieldMonthRow(string Month, decimal CapUsd, decimal UsedUsd, int Jobs);

public sealed record HiggsfieldSpendRow(string Name, int Jobs, decimal UsedUsd);

/// <summary>A person and how many jobs they asked for: never what those cost, as Proton's own budget names people.</summary>
public sealed record HiggsfieldPersonRow(string Name, int Jobs, int ByProton);

public sealed record HiggsfieldMakingRow(long Id, string Kind, string Status, string Source, string RequestedBy, string By, string AskedAt, decimal EstimateUsd);

public sealed record HiggsfieldPlanRunRow(long RunId, string StartedBy, string Status, string From, string To, decimal LimitUsd, decimal UsedUsd, int Jobs);

public sealed record HiggsfieldCapRow(string FromMonth, decimal AmountUsd, string? Note, string SetBy, string SetAt);

/// <summary>
/// Higgsfield's money, as GET /api/social/generations/budget returns it (higgsfield_budget:manage): this month's
/// spending against its cap, what is still being made, the last 12 months, where it went, and the caps set.
/// </summary>
public sealed class GetHiggsfieldBudgetTool(ISocialGenerationService generations, IClock clock) : ProtonReadTool<NoCompanyAdminInput>
{
    private const int MaxRows = 10;

    public override string Name => "get_higgsfield_budget";

    public override string Description =>
        "What Higgsfield, which makes videos and pictures for social posts, spends this month, in US dollars, against its " +
        "monthly cap: charged so far, the estimates of what is still being made, what is left, the jobs still being made, " +
        "the last 12 months with each month's cap, and this month by kind, by who asked (by hand, Proton in a chat, or a Plan " +
        "with Proton run) and by plan run, who asked for the most jobs (jobs only), and the caps set. A job counts in the " +
        "month it was asked for. Change the cap with propose_higgsfield_cap.";

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.Of<SocialGenerationsController>(nameof(SocialGenerationsController.Budget));

    protected override ProtonShown ShownOf(NoCompanyAdminInput input, ProtonToolOutput output, ProtonToolContext context)
        => ProtonShown.On(ProtonResultPlace.OnPage(ProtonPage.HiggsfieldBudget));

    protected override async Task<ProtonToolOutput> RunAsync(NoCompanyAdminInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var b = await generations.BudgetAsync(cancellationToken);
        return ProtonToolOutput.Of(new
        {
            month = OverheadText.Month(b.Month),
            available = b.Available,
            capUsd = b.CapUsd,
            capSetBy = b.Cap is { } cap ? $"{cap.SetBy}, {clock.Local(cap.SetAt)}" : "the server's own setting",
            spentUsd = b.SpentUsd,
            makingUsd = b.MakingUsd,
            usedUsd = b.UsedUsd,
            remainingUsd = b.RemainingUsd,
            usedPct = b.UsedPct,
            jobs = b.Jobs,
            failedOrRefused = b.Unsuccessful,
            beingMade = b.Making.Take(MaxRows)
                .Select(m => new HiggsfieldMakingRow(
                    m.Id, SnakeCaseEnum.ToDb(m.Kind), SnakeCaseEnum.ToDb(m.Status), m.Source.Name, m.RequestedBy.Name,
                    SnakeCaseEnum.ToDb(m.By), clock.Local(m.CreatedAt), m.EstimateUsd))
                .ToList(),
            months = b.Months.Select(m => new HiggsfieldMonthRow(OverheadText.Month(m.Month), m.CapUsd, m.UsedUsd, m.Jobs)).ToList(),
            byKind = b.ByKind.Select(k => new HiggsfieldSpendRow(SnakeCaseEnum.ToDb(k.Kind), k.Jobs, k.UsedUsd)).ToList(),
            byWho = b.BySource.Select(s => new HiggsfieldSpendRow(SnakeCaseEnum.ToDb(s.By), s.Jobs, s.UsedUsd)).ToList(),
            mostJobs = b.ByPerson.OrderByDescending(p => p.Jobs).Take(MaxRows).Select(p => new HiggsfieldPersonRow(p.Name, p.Jobs, p.ByProton)).ToList(),
            planRuns = b.PlanRuns
                .Select(r => new HiggsfieldPlanRunRow(
                    r.RunId, r.StartedBy.Name, SnakeCaseEnum.ToDb(r.Status), r.From.ToString("yyyy-MM-dd"), r.To.ToString("yyyy-MM-dd"),
                    r.LimitUsd, r.UsedUsd, r.Jobs))
                .ToList(),
            caps = b.Caps.Take(5).Select(c => new HiggsfieldCapRow(OverheadText.Month(c.Month), c.AmountUsd, c.Note, c.SetBy, clock.Local(c.SetAt))).ToList(),
        });
    }
}

public sealed record ProtonActionListInput
{
    [Description("Only proposals in this state.")]
    public ProtonActionStatus? Status { get; init; }

    [Description("Only proposals of this tool, e.g. propose_holiday.")]
    public string? Tool { get; init; }

    [Description("Only proposals made for this person: name words.")]
    public string? Who { get; init; }

    [Description("Rows to return, 1 to 50 (default 20).")]
    public int? Limit { get; init; }
}

/// <param name="Who">The person it was proposed to.</param>
/// <param name="CreatedAt">Company time.</param>
public sealed record ProtonActionRow(
    Guid Id,
    string Tool,
    string Title,
    ProtonActionStatus Status,
    string? Who,
    string CreatedAt,
    string? DecidedAt,
    string? Error);

/// <summary>
/// The last 50 proposals Proton made to anyone and what became of them, as GET /api/proton/actions/all returns them
/// (proton_budget:manage): the record of what Proton did.
/// </summary>
public sealed class ListProtonActionsTool(IServiceProvider services, IClock clock) : ProtonReadTool<ProtonActionListInput>
{
    public override string Name => "list_proton_actions";

    public override string Description =>
        "What Proton proposed to everyone lately (its last 50 cards) and what became of each: confirmed and done, " +
        "cancelled, expired or failed, with who it was for and when. Filter by state, tool or person.";

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.Of<ProtonController>(nameof(ProtonController.AllActions));

    protected override ProtonShown ShownOf(ProtonActionListInput input, ProtonToolOutput output, ProtonToolContext context)
        => ProtonShown.On(ProtonResultPlace.OnPage(ProtonPage.ProtonBudget, spot: ProtonSpot.ProtonBudgetChanges))
            .NearWhen(input.Status is not null || input.Tool is not null || input.Who is not null, "the table has everyone's last 50, unfiltered");

    protected override async Task<ProtonToolOutput> RunAsync(ProtonActionListInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        // the action service holds the toolbox, which holds this tool: it is resolved when asked, not when built
        var all = await services.GetRequiredService<ProtonActionService>().AllAsync(cancellationToken);
        var tool = input.Tool?.Trim();
        var who = input.Who?.Trim();
        var matching = all
            .Where(a => input.Status is null || a.Status == input.Status)
            .Where(a => string.IsNullOrEmpty(tool) || string.Equals(a.Tool, tool, StringComparison.OrdinalIgnoreCase))
            .Where(a => string.IsNullOrEmpty(who) || (a.Who?.Contains(who, StringComparison.OrdinalIgnoreCase) ?? false))
            .ToList();
        var rows = matching.Take(ProtonText.Limit(input.Limit, 20, 50))
            .Select(a => new ProtonActionRow(
                a.Id, a.Tool, a.Title, a.Status, a.Who, clock.Local(a.CreatedAt), a.DecidedAt is { } d ? clock.Local(d) : null,
                a.ErrorMessage is null ? null : ProtonText.Cut(a.ErrorMessage, 200)))
            .ToList();
        return ProtonToolOutput.Of(new { total = matching.Count, shown = rows.Count, actions = rows });
    }
}

internal static class CompanyAdminRows
{
    public static WorkingTimeRow Of(WorkingTimePolicyResponse p)
        => new(p.EffectiveFrom, PayRulesText.Days(p.WorkDays), PayRulesText.Hours(p.StartMinute, p.EndMinute), p.BreakMinutes,
            ProtonText.Hours(p.RequiredMinutesPerDay), ProtonText.Hours(p.RequiredMinutesPerWeek), p.OvertimeMultiplier, p.OvertimeThresholdHours);
}
