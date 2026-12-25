using System.Security.Claims;
using ID_Indetails.api.Business.Auth;
using ID_Indetails.api.Constants;
using ID_Indetails.api.DTO.Response.Messaging;
using ID_Indetails.api.DTO.Response.Portal;
using ID_Indetails.api.Exceptions.Base;
using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Proton.Ui;
using ID_Indetails.api.Proton.Ui.Targets;
using ID_Indetails.api.Services.Messaging.Abstraction;
using ID_Indetails.api.Services.Portal.Abstraction;
using Microsoft.AspNetCore.Authorization;
using Moq;
using Shouldly;

namespace ID_Indetails.UnitTests.Proton.Targets;

/// <summary>What every area has: its windows and the item two of them open on, checked as their pages check it (16 December 2026).</summary>
public class SharedTargetsTests
{
    private static readonly ProtonRef Villa = new(ProtonRefType.Project, 12, "Villa Mounir", DomainCodes.Design);

    private static ProtonToolContext ContextOf(params string[] permissions) => new(
        new ClaimsPrincipal(), new UserAccess(1, RoleCodes.Admin, DomainCodes.Design, permissions, false, [DomainCodes.Design]),
        Mock.Of<IAuthorizationService>(), Mock.Of<IServiceProvider>(), new DateOnly(2026, 12, 16), DayOfWeek.Monday);

    private static ChatGroupDetailResponse Group(long id) => new(id, "Site leads", null, [], true, new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc));

    private static ProjectFileResponse File(long id, bool canEdit, bool removed = false) => new()
    {
        Id = id, Section = default, Title = "Plan", SortOrder = 1, ForClient = false, Removed = removed, IsHero = false, CanBeHero = false,
        File = new PortalContentFileResponse
        {
            Id = id, Name = "plan.pdf", ContentType = "application/pdf", Preview = default, OriginalBytes = 1, StoredBytes = 1,
            UploadedAt = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc), UploadedBy = null,
        },
        PreviewUrl = null, PreviewUrlExpiresAt = null, CreatedAt = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc),
        UpdatedAt = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc), UpdatedBy = null, UploadedBy = null, CanEdit = canEdit,
        Comments = new ProjectFileCommentCountsResponse(0, 0), ClientState = null,
    };

    private static SharedSurfaceRules Rules(IReadOnlyList<ChatGroupDetailResponse> groups, params ProjectFileResponse[] files)
    {
        var messaging = new Mock<IMessagingService>();
        messaging.Setup(m => m.GroupsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(groups);
        var portal = new Mock<IPortalContentService>();
        portal.Setup(p => p.GetAsync(Villa.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new ProjectFilesResponse
        {
            ProjectId = Villa.Id, StorageReady = true, CanEdit = true, ReadOnlyReason = null, CanManage = false, CanChooseForClient = false,
            IsClientProject = true, Usage = new PortalUsageResponse(0, 0, 0), AcceptedExtensions = [], Items = files,
        });
        return new SharedSurfaceRules(messaging.Object, portal.Object);
    }

    [Fact]
    public void The_rules_check_only_the_windows_that_open_on_an_item()
    {
        var rules = Rules([]);
        Enum.GetValues<ProtonSurface>().Where(rules.Checks).ShouldBe([ProtonSurface.ManageChatGroup, ProtonSurface.RenameProjectFile], ignoreOrder: true);
    }

    [Fact]
    public void The_windows_every_area_has_are_listed_for_every_area()
    {
        foreach (var surface in new[] { ProtonSurface.EditMyProfile, ProtonSurface.NewChatGroup, ProtonSurface.AllChatGroups, ProtonSurface.ManageChatGroup, ProtonSurface.MyAccess })
        {
            SharedTargets.Area.Surfaces[surface].Everywhere.ShouldBeTrue();
        }

        foreach (var page in new[] { ProtonPage.Messages, ProtonPage.Notifications, ProtonPage.Settings, ProtonPage.Help, ProtonPage.Assistant, ProtonPage.ProtonChanges, ProtonPage.ProtonFollowUps })
        {
            SharedTargets.Area.Pages[page].Everywhere.ShouldBeTrue();
        }
    }

    [Fact]
    public void The_messages_page_and_settings_glosses_say_what_they_are_not()
    {
        SharedTargets.Area.Pages[ProtonPage.Messages].Words.ShouldContain("not one chat");
        SharedTargets.Area.Surfaces[ProtonSurface.SettingsSection].Words.ShouldContain("not the company's settings page");
    }

    [Fact]
    public async Task A_chat_group_to_manage_is_one_that_exists_for_someone_who_manages_groups()
    {
        var rules = Rules([Group(40), Group(41)]);
        var manager = ContextOf(PermissionCodes.MessageManageGroups);
        var input = new OpenSurfaceInput { Surface = ProtonSurface.ManageChatGroup, ItemId = 41 };

        (await rules.ItemAsync(input, null, manager, CancellationToken.None)).ShouldBe(41);
        await Should.ThrowAsync<NotFoundException>(() => rules.ItemAsync(input with { ItemId = 99 }, null, manager, CancellationToken.None));
        await Should.ThrowAsync<ProtonToolInputException>(() => rules.ItemAsync(input with { ItemId = null }, null, manager, CancellationToken.None));
        // managing groups is asked before the window's own rules, as for every window
        (await ProtonPlaces.SurfaceAsync(ProtonSurface.ManageChatGroup, ProtonTestPeople.Context(ProtonTestPeople.All["design admin"])))
            .ShouldNotBeNull().Refusal().ShouldBeOfType<ForbiddenException>();
        (await ProtonPlaces.SurfaceAsync(ProtonSurface.ManageChatGroup, ProtonTestPeople.Context(ProtonTestPeople.All["super admin"]))).ShouldBeNull();
    }

    [Fact]
    public async Task A_file_to_rename_is_one_of_the_projects_that_the_user_may_edit()
    {
        var rules = Rules([], File(7, canEdit: true), File(8, canEdit: false), File(9, canEdit: true, removed: true));
        var context = ContextOf(PermissionCodes.ProjectView);
        var input = new OpenSurfaceInput { Surface = ProtonSurface.RenameProjectFile, ItemId = 7 };

        (await rules.ItemAsync(input, Villa, context, CancellationToken.None)).ShouldBe(7);
        // not the project's, one already removed, or one the user may not change
        await Should.ThrowAsync<NotFoundException>(() => rules.ItemAsync(input with { ItemId = 70 }, Villa, context, CancellationToken.None));
        await Should.ThrowAsync<NotFoundException>(() => rules.ItemAsync(input with { ItemId = 9 }, Villa, context, CancellationToken.None));
        await Should.ThrowAsync<ProtonToolInputException>(() => rules.ItemAsync(input with { ItemId = 8 }, Villa, context, CancellationToken.None));
        await Should.ThrowAsync<ProtonToolInputException>(() => rules.ItemAsync(input with { ItemId = null }, Villa, context, CancellationToken.None));
    }
}
