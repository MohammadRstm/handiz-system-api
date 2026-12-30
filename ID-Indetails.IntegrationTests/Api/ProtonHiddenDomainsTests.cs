using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ID_Indetails.api.Constants;
using ID_Indetails.api.DTO.Response.Auth;
using ID_Indetails.api.DTO.Response.Proton;
using ID_Indetails.api.Proton.Ui;
using Microsoft.AspNetCore.Hosting;
using Shouldly;

namespace ID_Indetails.IntegrationTests.Api;

/// <summary>The app as the demo runs it: Execution isn't shown, nor a Design project's BOA.</summary>
public sealed class ProtonHiddenDomainsApiFactory : ProtonApiFactory
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Proton:HiddenDomains:0", DomainCodes.Execution);
        builder.UseSetting("Proton:HiddenPermissions:0", PermissionCodes.BoaManage);
        builder.UseSetting("Proton:Actions:Access", "true");
    }
}

/// <summary>
/// Where the app doesn't show a business, Proton is told so with each question and opens nothing of it, with a scripted
/// model: its pages, its records and its windows are refused in words to pass on, and the other business still opens.
/// </summary>
public class ProtonHiddenDomainsTests(ProtonHiddenDomainsApiFactory api) : IClassFixture<ProtonHiddenDomainsApiFactory>
{
    private readonly AuthTestSteps _steps = new(api);
    private HttpClient Client => _steps.Client;

    /// <summary>One tool call on its own typed question: what the app is told to open, if anything, and the tool's result.</summary>
    private async Task<(ProtonUiCommand? Opened, JsonNode Result)> CallAsync(AuthResponse who, string tool, object input)
    {
        api.Anthropic.Reset();
        api.Anthropic.Reply(FakeAnthropic.ToolUse(tool, input), FakeAnthropic.Text("Done."));
        var response = await Client.PostJsonAsync("/api/proton/messages", new { text = "Open it" }, who.AccessToken);
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync());
        var reply = await response.ReadAsync<ProtonReplyResponse>();
        return (reply.UiCommands.SingleOrDefault(), JsonNode.Parse(api.Anthropic.ToolResults(1).Single()["content"]!.GetValue<string>())!);
    }

    [Fact]
    public async Task Nothing_of_a_hidden_business_opens_and_Proton_is_told_what_to_say()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var projects = new ProjectTestSteps(_steps);
        var site = await projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Execution, projectFee: 0m);
        var design = await projects.CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Design);

        foreach (var (tool, input) in new (string, object)[]
        {
            ("open_page", new { page = "pocket" }),
            ("open_page", new { page = "projects", domain = "execution" }),
            ("open_record", new { type = "project", id = site.Id }),
            ("open_surface", new { surface = "site_staff", id = site.Id }),
        })
        {
            var (opened, result) = await CallAsync(superAdmin, tool, input);
            opened.ShouldBeNull();
            result["status"]!.GetValue<string>().ShouldBe("invalid", result.ToJsonString());
            result["message"]!.GetValue<string>().ShouldStartWith("Execution isn't available here");
        }

        var (shown, _) = await CallAsync(superAdmin, "open_record", new { type = "project", id = design.Id });
        shown.ShouldNotBeNull().Id.ShouldBe(design.Id);
    }

    [Fact]
    public async Task A_part_of_the_app_that_is_not_shown_is_never_named_and_does_not_open()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var project = await new ProjectTestSteps(_steps).CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Design);

        // the project still opens, on its first tab
        var (opened, _) = await CallAsync(superAdmin, "open_record", new { type = "project", id = project.Id, section = "boa" });
        opened.ShouldNotBeNull().Id.ShouldBe(project.Id);
        opened.Section.ShouldBeNull();
        // the tools, the prompt and the context of a question, all that Proton is told
        Regex.IsMatch(api.Anthropic.Requests[0].ToJsonString(), "(?<![a-z])boa(?![a-z])", RegexOptions.IgnoreCase).ShouldBeFalse();

        var (window, refused) = await CallAsync(superAdmin, "open_surface", new { surface = "boa_entry", id = project.Id });
        window.ShouldBeNull();
        refused["status"]!.GetValue<string>().ShouldBe("invalid", refused.ToJsonString());
        refused["message"]!.GetValue<string>().ShouldContain("isn't available here");

        (await CallAsync(superAdmin, "get_project_boa", new { project_id = project.Id })).Result["status"]!.GetValue<string>().ShouldBe("forbidden");
    }

    [Fact]
    public async Task Its_permission_is_neither_listed_nor_given()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var (_, _, admin) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Admin, DomainCodes.Design);

        var (_, listed) = await CallAsync(superAdmin, "get_permissions", new { user_id = superAdmin.User.Id });
        listed["status"]!.GetValue<string>().ShouldBe("ok", listed.ToJsonString());
        listed.ToJsonString().ShouldNotContain(PermissionCodes.BoaManage);

        var (_, given) = await CallAsync(superAdmin, "propose_permissions", new
        {
            user_id = admin.User.Id,
            reason = "Asked for it",
            changes = new[] { new { code = PermissionCodes.BoaManage, action = "grant" } },
        });
        given["message"]!.GetValue<string>().ShouldStartWith($"Unknown permission: {PermissionCodes.BoaManage}");
    }

    [Fact]
    public async Task Each_question_says_the_business_is_not_available_and_leaves_it_out_of_what_the_user_sees()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        await CallAsync(superAdmin, "open_page", new { page = "projects", domain = "design" });

        var question = api.Anthropic.Requests[0]["messages"]!.ToJsonString();
        question.ShouldContain("Not available here: Execution.");
        question.ShouldContain("who can see: design, website");
    }

    [Fact]
    public async Task The_briefing_leaves_the_hidden_business_out()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var site = await new ProjectTestSteps(_steps).CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Execution, projectFee: 0m);
        // far enough past its target to be the most pressing thing there is
        await _steps.ExecuteAsync("UPDATE projects SET start_date = '2020-01-01', target_date = '2020-02-01' WHERE id = @id", ("@id", site.Id));

        var response = await Client.GetAsync("/api/proton/briefing", superAdmin.AccessToken);
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync());
        (await response.ReadAsync<ProtonBriefingResponse>()).Items.ShouldNotContain(i => i.Domain == DomainCodes.Execution);
    }
}
