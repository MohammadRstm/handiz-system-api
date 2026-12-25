using System.Security.Claims;
using ID_Indetails.api.Business.Auth;
using ID_Indetails.api.Constants;
using ID_Indetails.api.DTO.Request.WorkEntries;
using ID_Indetails.api.DTO.Response.Boa;
using ID_Indetails.api.DTO.Response.Projects;
using ID_Indetails.api.DTO.Response.WorkEntries;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Exceptions.Base;
using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Proton.Ui;
using ID_Indetails.api.Proton.Ui.Targets;
using ID_Indetails.api.Services.Boa.Abstraction;
using ID_Indetails.api.Services.Common.Abstraction;
using ID_Indetails.api.Services.Meetings.Abstraction;
using ID_Indetails.api.Services.Projects.Abstraction;
using ID_Indetails.api.Services.Requirements.Abstraction;
using ID_Indetails.api.Services.WorkEntries.Abstraction;
using Microsoft.AspNetCore.Authorization;
using Moq;
using Shouldly;

namespace ID_Indetails.UnitTests.Proton.Targets;

/// <summary>Design's records and windows with items: what the reader reads, and what its rules check before a window opens on one.</summary>
public class DesignTargetsTests
{
    private static readonly ProtonRef Villa = new(ProtonRefType.Project, 7, "Villa", DomainCodes.Design);

    private static ProtonToolContext ContextOf(params string[] permissions) => new(
        new ClaimsPrincipal(),
        new UserAccess(1, RoleCodes.SuperAdmin, null, permissions, false, [DomainCodes.Design]),
        new Mock<IAuthorizationService>().Object,
        new Mock<IServiceProvider>().Object,
        new DateOnly(2026, 12, 16),
        DayOfWeek.Monday);

    /// <summary>open_surface refuses the window to this person, as a matter of their access, before it reads anything.</summary>
    private static async Task<bool> ClosedAsync(ProtonSurface surface, string person)
        => await ProtonPlaces.SurfaceAsync(surface, DomainCodes.Design, ProtonTestPeople.Context(ProtonTestPeople.All[person])) is { ByAccess: true };

    private static OpenSurfaceInput Input(ProtonSurface surface, long? item = null) => new() { Surface = surface, Id = 7, ItemId = item };

    private static ProjectDepartmentsResponse Departments(params long[] teams) => new()
    {
        Departments = teams.Select(id => new ProjectDepartmentResponse { Id = id, Name = $"Team {id}" }).ToList(),
    };

    private sealed class Fixture
    {
        public Mock<IProjectService> Projects { get; } = new();

        public Mock<IProjectDepartmentService> Departments { get; } = new();

        public Mock<IWorkInsightsService> Insights { get; } = new();

        public Mock<IBoaService> Boa { get; } = new();

        public DesignSurfaceRules Rules => new(Projects.Object, Departments.Object, Insights.Object, Boa.Object);
    }

    [Fact]
    public void The_reader_reads_exactly_the_four_design_records()
    {
        var reader = new DesignRecordReader(
            new Mock<IWorkEntryQueryService>().Object, new Mock<IRequirementService>().Object, new Mock<IMeetingService>().Object,
            new Mock<IDesignVoService>().Object, new Mock<IProjectService>().Object, new Mock<IClock>().Object);

        var read = Enum.GetValues<ProtonRefType>().Where(reader.Reads).ToList();

        read.ShouldBe([ProtonRefType.WorkEntry, ProtonRefType.Requirement, ProtonRefType.Meeting, ProtonRefType.DesignVo], ignoreOrder: true);
        read.ForEach(type => DesignTargets.Area.Records.ShouldContainKey(type));
    }

    [Fact]
    public void The_rules_check_exactly_the_windows_with_items()
    {
        var rules = new Fixture().Rules;

        Enum.GetValues<ProtonSurface>().Where(rules.Checks).ShouldBe(
        [
            ProtonSurface.DepartmentShares, ProtonSurface.DepartmentsHistory, ProtonSurface.PlanHours,
            ProtonSurface.DepartmentCost, ProtonSurface.ProjectContributor, ProtonSurface.BoaEntry,
        ], ignoreOrder: true);
    }

    [Fact]
    public async Task A_departments_cost_opens_for_a_team_on_the_project_and_for_those_who_see_the_money_only()
    {
        var fixture = new Fixture();
        fixture.Departments.Setup(d => d.GetAsync(7, It.IsAny<CancellationToken>())).ReturnsAsync(Departments(3, 4));

        (await fixture.Rules.ItemAsync(Input(ProtonSurface.DepartmentCost, 4), Villa, ContextOf(PermissionCodes.FinancialView), default)).ShouldBe(4);
        await Should.ThrowAsync<NotFoundException>(() => fixture.Rules.ItemAsync(Input(ProtonSurface.DepartmentCost, 9), Villa, ContextOf(PermissionCodes.FinancialView), default));
        await Should.ThrowAsync<ProtonToolInputException>(() => fixture.Rules.ItemAsync(Input(ProtonSurface.DepartmentCost), Villa, ContextOf(PermissionCodes.FinancialView), default));
        // the money is asked before the window's own rules, as for every window
        (await ClosedAsync(ProtonSurface.DepartmentCost, "design admin")).ShouldBeTrue();
        (await ClosedAsync(ProtonSurface.DepartmentCost, "design admin who sees money")).ShouldBeFalse();
    }

    [Fact]
    public async Task A_contributor_opens_only_for_someone_with_work_on_the_project()
    {
        var fixture = new Fixture();
        fixture.Insights.Setup(i => i.ContributorAsync(7, 11, It.IsAny<ProjectWorkQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ProjectContributorDetailResponse(7, new WorkEntryPersonResponse(11, "Rana"), 60, 0, 1, 100, [], []));
        fixture.Insights.Setup(i => i.ContributorAsync(7, 12, It.IsAny<ProjectWorkQuery>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new NotFoundException("This person has no work on the project."));

        (await fixture.Rules.ItemAsync(Input(ProtonSurface.ProjectContributor, 11), Villa, ContextOf(), default)).ShouldBe(11);
        await Should.ThrowAsync<NotFoundException>(() => fixture.Rules.ItemAsync(Input(ProtonSurface.ProjectContributor, 12), Villa, ContextOf(), default));
        await Should.ThrowAsync<ProtonToolInputException>(() => fixture.Rules.ItemAsync(Input(ProtonSurface.ProjectContributor), Villa, ContextOf(), default));
    }

    [Fact]
    public async Task A_boa_row_opens_for_a_row_of_the_project_and_no_row_is_a_new_one()
    {
        var fixture = new Fixture();
        fixture.Boa.Setup(b => b.ListAsync(7, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new BoaResponse([new BoaEntryResponse(5, new DateOnly(2026, 3, 23), null, null, null, null, false, DateTime.UtcNow, null, null)], 0, 0, 0, 0));

        (await fixture.Rules.ItemAsync(Input(ProtonSurface.BoaEntry), Villa, ContextOf(), default)).ShouldBeNull();
        (await fixture.Rules.ItemAsync(Input(ProtonSurface.BoaEntry, 5), Villa, ContextOf(), default)).ShouldBe(5);
        await Should.ThrowAsync<NotFoundException>(() => fixture.Rules.ItemAsync(Input(ProtonSurface.BoaEntry, 6), Villa, ContextOf(), default));
    }

    [Fact]
    public async Task The_departments_windows_need_a_design_client_project_with_departments_and_shares_need_the_money_open()
    {
        var fixture = new Fixture();
        fixture.Departments.Setup(d => d.GetAsync(7, It.IsAny<CancellationToken>())).ReturnsAsync(Departments(3, 4));
        fixture.Projects.Setup(p => p.GetAsync(7, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ProjectResponse { BillingType = BillingType.Client, Money = new ProjectMoneyResponse { IsLocked = false } });
        var money = ContextOf(PermissionCodes.FinancialView, PermissionCodes.FinancialWrite);

        (await fixture.Rules.ItemAsync(Input(ProtonSurface.DepartmentShares), Villa, money, default)).ShouldBeNull();
        (await fixture.Rules.ItemAsync(Input(ProtonSurface.DepartmentsHistory), Villa, ContextOf(), default)).ShouldBeNull();
        (await fixture.Rules.ItemAsync(Input(ProtonSurface.PlanHours), Villa, ContextOf(), default)).ShouldBeNull();
        // changing them needs money to be written, not only seen
        (await ClosedAsync(ProtonSurface.DepartmentShares, "design admin who sees money")).ShouldBeTrue();
        (await ClosedAsync(ProtonSurface.DepartmentShares, "super admin")).ShouldBeFalse();

        fixture.Projects.Setup(p => p.GetAsync(7, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ProjectResponse { BillingType = BillingType.Client, Money = new ProjectMoneyResponse { IsLocked = true } });
        await Should.ThrowAsync<ProtonToolInputException>(() => fixture.Rules.ItemAsync(Input(ProtonSurface.DepartmentShares), Villa, money, default));

        fixture.Projects.Setup(p => p.GetAsync(7, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ProjectResponse { BillingType = BillingType.Internal });
        await Should.ThrowAsync<ProtonToolInputException>(() => fixture.Rules.ItemAsync(Input(ProtonSurface.DepartmentsHistory), Villa, ContextOf(), default));

        fixture.Departments.Setup(d => d.GetAsync(7, It.IsAny<CancellationToken>())).ReturnsAsync(Departments());
        await Should.ThrowAsync<ProtonToolInputException>(() => fixture.Rules.ItemAsync(Input(ProtonSurface.PlanHours), Villa, ContextOf(), default));
    }
}
