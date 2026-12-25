using System.Text.Json;
using ID_Indetails.api.Authorization;
using ID_Indetails.api.Business.Auth;
using ID_Indetails.api.Business.Finance;
using ID_Indetails.api.Business.Projects;
using ID_Indetails.api.Constants;
using ID_Indetails.api.DTO.Request.Projects;
using ID_Indetails.api.DTO.Response.Projects;
using ID_Indetails.api.DTO.Response.WorkEntries;
using ID_Indetails.api.Exceptions.Base;
using ID_Indetails.api.Models;
using ID_Indetails.api.Repositories.Activity.Abstraction;
using ID_Indetails.api.Repositories.Common.Abstraction;
using ID_Indetails.api.Repositories.Finance.Abstraction;
using ID_Indetails.api.Repositories.MoneySummaries.Abstraction;
using ID_Indetails.api.Repositories.Projects.Abstraction;
using ID_Indetails.api.Services.Auth.Abstraction;
using ID_Indetails.api.Services.Common.Abstraction;
using ID_Indetails.api.Services.Finance.Abstraction;
using ID_Indetails.api.Services.Projects.Abstraction;
using ID_Indetails.api.Repositories.Expenses.Abstraction;

namespace ID_Indetails.api.Services.Projects.Implementation;

/// <summary>
/// A project's cost budget (<see cref="BudgetRules"/>). Every cost comes from the shared finance calculator: the
/// project's costs, Design's labour by department (as the departments window adds it up, never by person here) and a
/// site's expenses by category converted at each day's rate (as its account figures split them).
/// </summary>
public sealed class ProjectBudgetService(
    ICurrentUser currentUser,
    IPermissionService permissions,
    IProjectRepository projects,
    IProjectBudgetRepository budgets,
    IProjectDepartmentRepository departments,
    IProjectFinanceService finance,
    IProjectFinanceRepository financeSources,
    IMoneySummaryRepository summaries,
    IActivityEventRepository activity,
    IExpenseCategoryRepository expenseCategories,
    IUnitOfWork unitOfWork,
    IClock clock) : IProjectBudgetService
{
    private const string NotFoundMessage = "Project not found.";

    public async Task<ProjectBudgetResponse> GetAsync(long projectId, CancellationToken cancellationToken = default)
    {
        var actor = (await permissions.GetAccessAsync(currentUser.Id, cancellationToken)).Require(PermissionCodes.FinancialView);
        var project = await projects.GetAsync(projectId, cancellationToken);
        if (project is null || !actor.CanSee(project.DomainCode))
        {
            throw new NotFoundException(NotFoundMessage);
        }

        return await DescribeAsync(project, cancellationToken);
    }

    public async Task<IReadOnlyList<ProjectWithBudgetResponse>> OverviewAsync(string? domain, CancellationToken cancellationToken = default)
    {
        var actor = (await permissions.GetAccessAsync(currentUser.Id, cancellationToken)).Require(PermissionCodes.FinancialView);
        if (domain is not null && (!DomainCodes.IsBusiness(domain) || !actor.CanSee(domain)))
        {
            throw new NotFoundException("Domain not found.");
        }

        var all = new List<Project>();
        foreach (var business in domain is null ? actor.VisibleBusinesses : [domain])
        {
            all.AddRange(await summaries.DomainProjectsAsync(business, cancellationToken));
        }

        var current = await budgets.LatestAsync(all.Select(p => p.Id).ToList(), cancellationToken);
        var described = await DescribeAsync(
            all.Where(p => current.ContainsKey(p.Id)).Select(p => (p, (IReadOnlyList<ProjectBudgetRow>)[current[p.Id]])).ToList(), cancellationToken);
        return all
            .Select(p => new ProjectWithBudgetResponse(p.Id, p.Title, p.DomainCode, p.Status, p.ProgressPct, described.GetValueOrDefault(p.Id)))
            .ToList();
    }

    public async Task<ProjectBudgetResponse> SetAsync(long projectId, SetProjectBudgetRequest request, CancellationToken cancellationToken = default)
    {
        var actor = (await permissions.GetAccessAsync(currentUser.Id, cancellationToken))
            .Require(PermissionCodes.FinancialWrite, PermissionCodes.ProjectPricingManage);
        Project project;
        await using (var transaction = await unitOfWork.BeginTransactionAsync(cancellationToken))
        {
            // the project's row is held until the version is saved, so two budgets set at once can't share a number
            project = await projects.GetForUpdateAsync(projectId, cancellationToken) ?? throw new NotFoundException(NotFoundMessage);
            if (!actor.CanSee(project.DomainCode))
            {
                throw new NotFoundException(NotFoundMessage);
            }

            var writer = project.DomainCode == DomainCodes.Execution ? PermissionCodes.ProjectPricingManage : PermissionCodes.FinancialWrite;
            if (!actor.Has(writer) || !actor.Has(PermissionCodes.FinancialView))
            {
                throw new ForbiddenException(ErrorCodes.Forbidden, "Only whoever changes this project's money sets its budget.");
            }

            var lines = request.Lines
                .Select(l => new BudgetRules.Line(l.TeamId, l.Category, l.Amount))
                .ToList();
            IReadOnlyCollection<long> onProject = project.DomainCode == DomainCodes.Design
                ? (await departments.ListAsync([project.Id], cancellationToken)).Select(d => d.TeamId).ToList()
                : [];
            var effectiveFrom = request.EffectiveFrom ?? clock.CompanyToday;
            BudgetRules.Check(project.DomainCode, lines, onProject, effectiveFrom, clock.CompanyToday, await SiteCategoriesAsync(project, cancellationToken))
                .ThrowIfDenied();

            var latest = (await budgets.ListAsync(project.Id, cancellationToken)).FirstOrDefault();
            var budget = new ProjectBudget
            {
                ProjectId = project.Id,
                Version = (latest?.Version ?? 0) + 1,
                EffectiveFrom = effectiveFrom,
                Reason = request.Reason.Trim(),
                SetById = actor.UserId,
                SetAt = clock.UtcNow,
                Lines = lines.Select(l => new ProjectBudgetLine { TeamId = l.TeamId, Category = l.Category, AmountUsd = l.Amount }).ToList(),
            };
            budgets.Add(budget);

            // the totals go in the amount columns, which only those who see the money are shown; no person beside them
            activity.Add(new ActivityEvent
            {
                DomainCode = project.DomainCode,
                Kind = ActivityEventKinds.BudgetSet,
                OccurredAt = clock.UtcNow,
                ActorId = actor.UserId,
                ProjectId = project.Id,
                SubjectType = "project",
                SubjectId = project.Id,
                Amount = BudgetRules.TotalOf(lines),
                PrevAmount = latest is null ? null : latest.Lines.Sum(l => l.AmountUsd),
                Payload = JsonSerializer.Serialize(new { version = budget.Version }),
            });

            await unitOfWork.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        return await DescribeAsync(project, cancellationToken);
    }

    private async Task<ProjectBudgetResponse> DescribeAsync(Project project, CancellationToken cancellationToken)
        => (await DescribeAsync([(project, await budgets.ListAsync(project.Id, cancellationToken))], cancellationToken))[project.Id];

    /// <summary>Each project's budget against its cost so far, by project id, with one load per source whatever their number.</summary>
    /// <param name="projectVersions">Each project with the versions to show, newest first: the first is the current one.</param>
    private async Task<IReadOnlyDictionary<long, ProjectBudgetResponse>> DescribeAsync(
        IReadOnlyList<(Project Project, IReadOnlyList<ProjectBudgetRow> Versions)> projectVersions,
        CancellationToken cancellationToken)
    {
        if (projectVersions.Count == 0)
        {
            return new Dictionary<long, ProjectBudgetResponse>();
        }

        var described = projectVersions.Select(p => p.Project).ToList();
        var money = await finance.GetAsync(described, cancellationToken);
        var costs = await CostsAsync(described, money, cancellationToken);
        IReadOnlyList<ExpenseCategory> siteCategories = described.Any(p => p.DomainCode == DomainCodes.Execution)
            ? await expenseCategories.ListAsync(DomainCodes.Execution, cancellationToken)
            : [];
        return projectVersions.ToDictionary(
            p => p.Project.Id,
            p => Describe(p.Project, p.Versions, money[p.Project.Id].Costs, costs[p.Project.Id], siteCategories));
    }

    private static ProjectBudgetResponse Describe(
        Project project,
        IReadOnlyList<ProjectBudgetRow> versions,
        ProjectFinance.Costs projectCosts,
        IReadOnlyList<BudgetRules.Cost> costs,
        IReadOnlyList<ExpenseCategory> siteCategories)
    {
        var current = versions.FirstOrDefault();
        IReadOnlyList<ProjectBudgetLineRow> lines = current?.Lines ?? [];
        var figures = BudgetRules.Compare(lines.Select(l => new BudgetRules.Line(l.TeamId, l.Category, l.AmountUsd)).ToList(), costs);
        var names = siteCategories.ToDictionary(c => c.Code, c => c.Name);
        var order = BudgetRules.CategoriesOf(project.DomainCode, siteCategories.Select(c => c.Code).ToList());
        var rows = lines
            .Zip(figures.Lines, (line, f) => new ProjectBudgetLineResponse(
                f.TeamId,
                f.Category,
                line.TeamName ?? (f.Category is { } category ? BudgetRules.NameOf(category, names) : "Department"),
                f.Amount,
                f.Cost,
                f.Left))
            .OrderBy(r => r.TeamId is null)
            .ThenBy(r => r.TeamId is null ? string.Empty : r.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.Category is { } category ? IndexIn(order, category) : 0)
            .ToList();

        return new ProjectBudgetResponse(
            project.Id,
            project.DomainCode,
            current is null ? null : VersionOf(current),
            rows,
            figures.Uncovered,
            projectCosts.Unconverted
                .GroupBy(u => u.Currency.ToUpperInvariant())
                .Select(g => new CurrencyAmountResponse(g.Key, Math.Round(g.Sum(u => u.Amount), 2)))
                .OrderBy(u => u.Currency)
                .ToList(),
            versions.Select(VersionOf).ToList());
    }

    /// <summary>
    /// Each project's costs so far, by project id, keyed as budget lines hold them. Their sum is the project's cost: what
    /// no line of the business can hold (a site's employee labour, a Design project's site costs, should there be any) is
    /// keyed to none.
    /// </summary>
    private async Task<IReadOnlyDictionary<long, IReadOnlyList<BudgetRules.Cost>>> CostsAsync(
        IReadOnlyList<Project> described,
        IReadOnlyDictionary<long, ProjectFinancials> money,
        CancellationToken cancellationToken)
    {
        var design = described.Where(p => p.DomainCode == DomainCodes.Design).ToList();
        var labour = await finance.DepartmentLabourAsync(design, cancellationToken);
        var sites = described.Where(p => p.DomainCode != DomainCodes.Design).Select(p => p.Id).ToList();
        var rates = new ExchangeRateTable(sites.Count == 0 ? [] : await financeSources.ExchangeRatesAsync(cancellationToken));
        var siteExpenses = (sites.Count == 0 ? [] : await summaries.SiteExpensesAsync(sites, DateOnly.MinValue, DateOnly.MaxValue, cancellationToken))
            .ToLookup(e => e.ProjectId);

        return described.ToDictionary(p => p.Id, p =>
        {
            var costs = money[p.Id].Costs;
            var result = new List<BudgetRules.Cost>
            {
                new(null, BudgetRules.Expenses, costs.Expenses),
                new(null, BudgetRules.GroundLabour, costs.GroundLabour),
            };
            if (p.DomainCode == DomainCodes.Design)
            {
                // each person's labour rounded as the departments window rounds it, so a department's cost reads the same there
                result.AddRange(labour[p.Id]
                    .GroupBy(l => (l.TeamId, l.UserId))
                    .Select(g => new BudgetRules.Cost(g.Key.TeamId, null, Math.Round(g.Sum(l => l.Cost), 2))));
                result.Add(new BudgetRules.Cost(null, null, costs.SiteExpenses));
            }
            else
            {
                result.AddRange(siteExpenses[p.Id]
                    .Select(e => (e.Category, Usd: rates.ToUsd(e.Total, e.Currency, e.SpentOn)))
                    .Where(e => e.Usd is not null)
                    .GroupBy(e => e.Category)
                    .Select(g => new BudgetRules.Cost(null, g.Key, g.Sum(e => e.Usd!.Value))));
                result.Add(new BudgetRules.Cost(null, null, costs.Labour));
            }

            return (IReadOnlyList<BudgetRules.Cost>)result;
        });
    }

    private async Task<IReadOnlyList<string>> SiteCategoriesAsync(Project project, CancellationToken cancellationToken)
        => project.DomainCode == DomainCodes.Execution
            ? (await expenseCategories.ListAsync(DomainCodes.Execution, cancellationToken)).Select(c => c.Code).ToList()
            : [];

    private static ProjectBudgetVersionResponse VersionOf(ProjectBudgetRow row)
        => new(row.Version, row.EffectiveFrom, row.Reason, row.SetByName, row.SetAt, row.Lines.Sum(l => l.AmountUsd));

    private static int IndexIn(IReadOnlyList<string> list, string value)
    {
        for (var i = 0; i < list.Count; i++)
        {
            if (list[i] == value)
            {
                return i;
            }
        }

        return list.Count;
    }
}
