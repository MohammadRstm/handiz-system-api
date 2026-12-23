using System.Text.Json.Nodes;
using ID_Indetails.api.Constants;
using ID_Indetails.api.DTO.Response.Auth;
using ID_Indetails.api.DTO.Response.Proton;
using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Proton.Ui;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace ID_Indetails.IntegrationTests.Api;

/// <summary>
/// Proton opens what every area has (16 December 2026): the pages and windows messages, notifications, settings, help
/// and the person's own profile open in the person's own area, a service area's included (its staff see no projects),
/// and the chat group windows open only for those who manage groups. Opening shows and changes nothing.
/// Every test class shares one database, so each test follows its own rows.
/// </summary>
public class ProtonOpensSharedTests : IClassFixture<ProtonSocialApiFactory>
{
    private readonly ProtonSocialApiFactory _api;
    private readonly AuthTestSteps _steps;
    private readonly SocialTestSteps _social;

    public ProtonOpensSharedTests(ProtonSocialApiFactory api)
    {
        _api = api;
        _steps = new AuthTestSteps(api);
        _social = new SocialTestSteps(api, _steps);
        ((MemoryCache)api.Services.GetRequiredService<IMemoryCache>()).Clear();
        api.Meta.Reset();
    }

    private HttpClient Client => _steps.Client;

    /// <summary>One tool call on its own typed question: what the app is told to open, if anything, and the tool's result.</summary>
    private async Task<(ProtonUiCommand? Opened, JsonNode Result)> CallAsync(AuthResponse who, string tool, object input)
    {
        _api.Anthropic.Reset();
        _api.Anthropic.Reply(FakeAnthropic.ToolUse(tool, input), FakeAnthropic.Text("Done."));
        var response = await Client.PostJsonAsync("/api/proton/messages", new { text = "Open it" }, who.AccessToken);
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync());
        var reply = await response.ReadAsync<ProtonReplyResponse>();
        return (reply.UiCommands.SingleOrDefault(), JsonNode.Parse(_api.Anthropic.ToolResults(1).Single()["content"]!.GetValue<string>())!);
    }

    private static string Status(JsonNode result) => result["status"]!.GetValue<string>();

    /// <summary>A website admin, who has no Proton by default: the super admin gives it.</summary>
    private async Task<AuthResponse> WebsiteAdminAsync(AuthResponse superAdmin)
    {
        var (_, _, person) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Admin, DomainCodes.Website);
        var grant = await Client.PutJsonAsync($"/api/users/{person.User.Id}/permissions",
            new { changes = new[] { new { code = PermissionCodes.ProtonUse, action = "grant", reason = "Integration test" } } }, superAdmin.AccessToken);
        grant.IsSuccessStatusCode.ShouldBeTrue(await grant.Content.ReadAsStringAsync());
        return person;
    }

    [Theory]
    [InlineData("messages", ProtonPage.Messages)]
    [InlineData("notifications", ProtonPage.Notifications)]
    [InlineData("settings", ProtonPage.Settings)]
    [InlineData("help", ProtonPage.Help)]
    [InlineData("my_advances", ProtonPage.MyAdvances)]
    [InlineData("assistant", ProtonPage.Assistant)]
    [InlineData("proton_changes", ProtonPage.ProtonChanges)]
    [InlineData("proton_follow_ups", ProtonPage.ProtonFollowUps)]
    public async Task A_social_media_admin_opens_the_pages_every_area_has_in_the_social_media_area(string name, ProtonPage page)
    {
        var (_, staff) = await _social.PeopleAsync();

        var (opened, result) = await CallAsync(staff, "open_page", new { page = name });

        Status(result).ShouldBe("ok", result.ToJsonString());
        (opened!.Type, opened.Page, opened.Domain).ShouldBe((ProtonUiCommandType.OpenPage, page, DomainCodes.Social));
    }

    [Theory]
    [InlineData("messages", ProtonPage.Messages)]
    [InlineData("notifications", ProtonPage.Notifications)]
    [InlineData("settings", ProtonPage.Settings)]
    [InlineData("help", ProtonPage.Help)]
    [InlineData("my_advances", ProtonPage.MyAdvances)]
    public async Task A_website_admin_opens_the_pages_every_area_has_in_the_website_area(string name, ProtonPage page)
    {
        var (superAdmin, _) = await _social.PeopleAsync();
        var website = await WebsiteAdminAsync(superAdmin);

        var (opened, result) = await CallAsync(website, "open_page", new { page = name });

        Status(result).ShouldBe("ok", result.ToJsonString());
        (opened!.Type, opened.Page, opened.Domain).ShouldBe((ProtonUiCommandType.OpenPage, page, DomainCodes.Website));
    }

    [Fact]
    public async Task A_service_areas_help_opens_on_a_topic_and_its_settings_on_the_sections_it_has()
    {
        var (superAdmin, social) = await _social.PeopleAsync();
        var website = await WebsiteAdminAsync(superAdmin);

        (await CallAsync(social, "open_page", new { page = "help", topic = "social" })).Opened!.HelpTopic.ShouldBe(ProtonHelpTopic.Social);
        (await CallAsync(website, "open_surface", new { surface = "settings_section", section = "contact" })).Opened!.Domain.ShouldBe(DomainCodes.Website);
        (await CallAsync(social, "open_surface", new { surface = "settings_section", section = "general" })).Opened!.Domain.ShouldBe(DomainCodes.Social);
        (await CallAsync(social, "open_surface", new { surface = "report_bug" })).Opened!.Domain.ShouldBe(DomainCodes.Social);
        (await CallAsync(social, "open_surface", new { surface = "my_access" })).Opened!.Domain.ShouldBe(DomainCodes.Social);

        // a business's section is not in a service area's settings
        var (finance, refused) = await CallAsync(website, "open_surface", new { surface = "settings_section", section = "finance" });
        finance.ShouldBeNull();
        Status(refused).ShouldNotBe("ok");
    }

    [Fact]
    public async Task The_own_profile_form_opens_in_the_area_of_whoever_has_it()
    {
        var (superAdmin, social) = await _social.PeopleAsync();
        var website = await WebsiteAdminAsync(superAdmin);
        var (_, _, designEmployee) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Employee, DomainCodes.Design);

        (await CallAsync(social, "open_surface", new { surface = "edit_my_profile" })).Opened!.Domain.ShouldBe(DomainCodes.Social);
        (await CallAsync(website, "open_surface", new { surface = "edit_my_profile" })).Opened!.Domain.ShouldBe(DomainCodes.Website);
        var (opened, _) = await CallAsync(designEmployee, "open_surface", new { surface = "edit_my_profile" });
        (opened!.Surface, opened.Domain).ShouldBe((ProtonSurface.EditMyProfile, DomainCodes.Design));
    }

    [Fact]
    public async Task The_chat_group_windows_open_for_those_who_manage_groups_and_not_for_the_rest()
    {
        var (superAdmin, social) = await _social.PeopleAsync();

        (await CallAsync(superAdmin, "open_surface", new { surface = "new_chat_group" })).Opened!.Surface.ShouldBe(ProtonSurface.NewChatGroup);
        (await CallAsync(superAdmin, "open_surface", new { surface = "all_chat_groups" })).Opened!.Surface.ShouldBe(ProtonSurface.AllChatGroups);

        foreach (var surface in new[] { "new_chat_group", "all_chat_groups" })
        {
            var (none, refused) = await CallAsync(social, "open_surface", new { surface });
            none.ShouldBeNull();
            Status(refused).ShouldNotBe("ok");
        }
    }

    [Fact]
    public async Task One_chat_group_opens_for_its_manager_and_a_missing_group_opens_nothing()
    {
        var (superAdmin, social) = await _social.PeopleAsync();
        var created = await Client.PostJsonAsync("/api/messages/groups",
            new { name = $"Site leads {Guid.NewGuid().ToString("N")[..6]}", memberIds = new[] { social.User.Id } }, superAdmin.AccessToken);
        created.IsSuccessStatusCode.ShouldBeTrue(await created.Content.ReadAsStringAsync());
        var group = await created.ReadAsync<ID_Indetails.api.DTO.Response.Messaging.ChatGroupDetailResponse>();

        var (opened, result) = await CallAsync(superAdmin, "open_surface", new { surface = "manage_chat_group", item_id = group.Id });
        Status(result).ShouldBe("ok", result.ToJsonString());
        (opened!.Surface, opened.ItemId).ShouldBe((ProtonSurface.ManageChatGroup, group.Id));

        (await CallAsync(superAdmin, "open_surface", new { surface = "manage_chat_group", item_id = long.MaxValue })).Opened.ShouldBeNull();
        (await CallAsync(superAdmin, "open_surface", new { surface = "manage_chat_group" })).Opened.ShouldBeNull();
        var (none, refused) = await CallAsync(social, "open_surface", new { surface = "manage_chat_group", item_id = group.Id });
        none.ShouldBeNull();
        Status(refused).ShouldNotBe("ok");
    }
}
