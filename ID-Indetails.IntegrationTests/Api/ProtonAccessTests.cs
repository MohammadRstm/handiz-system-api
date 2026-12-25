using System.Net;
using System.Text.Json.Nodes;
using ID_Indetails.api.Constants;
using ID_Indetails.api.DTO.Response.Auth;
using ID_Indetails.api.DTO.Response.Proton;
using ID_Indetails.api.Proton.Ui;
using Shouldly;

namespace ID_Indetails.IntegrationTests.Api;

/// <summary>
/// Whether Proton knows what the person asking can open and do, with a scripted model against the whole API: what it is
/// offered opens, what is closed is told apart from what doesn't exist, and a permission changed by hand counts at once.
/// </summary>
public class ProtonAccessTests(ProtonApiFactory api) : IClassFixture<ProtonApiFactory>
{
    private readonly AuthTestSteps _steps = new(api);
    private HttpClient Client => _steps.Client;

    private async Task<ProtonReplyResponse> AskAsync(AuthResponse who, object body)
    {
        var response = await Client.PostJsonAsync("/api/proton/messages", body, who.AccessToken);
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync());
        return await response.ReadAsync<ProtonReplyResponse>();
    }

    private string Said(int request) => api.Anthropic.ToolResults(request).Single()["content"]!.GetValue<string>();

    private JsonNode Result(int request) => JsonNode.Parse(Said(request))!;

    private async Task<(ProtonUiCommand? Opened, JsonNode Result)> CallAsync(AuthResponse who, string tool, object input)
    {
        api.Anthropic.Reset();
        api.Anthropic.Reply(FakeAnthropic.ToolUse(tool, input), FakeAnthropic.Text("Done."));
        var reply = await AskAsync(who, new { text = "Open it" });
        return (reply.UiCommands.SingleOrDefault(), Result(1));
    }

    /// <summary>What Proton is told on a question of theirs: its instructions, and the pages its open_page tool takes.</summary>
    private async Task<(string Prompt, IReadOnlyList<string> Pages, IReadOnlyList<string> Tools)> ToldAsync(AuthResponse who)
    {
        api.Anthropic.Reset();
        api.Anthropic.Reply(FakeAnthropic.Text("Hello."));
        await AskAsync(who, new { text = "Hi" });
        var request = api.Anthropic.Requests[0];
        var open = request["tools"]!.AsArray().Single(t => t!["name"]?.GetValue<string>() == "open_page")!;
        return (request["system"]!.AsArray().Single()!["text"]!.GetValue<string>(),
            open["input_schema"]!["properties"]!["page"]!["enum"]!.AsArray().Select(p => p!.GetValue<string>()).ToList(), api.Anthropic.ToolsOffered(0));
    }

    private async Task ChangeAsync(AuthResponse superAdmin, AuthResponse who, string action, params string[] codes)
    {
        var changed = await Client.PutJsonAsync($"/api/users/{who.User.Id}/permissions",
            new { changes = codes.Select(code => new { code, action, reason = "A test of Proton's access" }) }, superAdmin.AccessToken);
        changed.IsSuccessStatusCode.ShouldBeTrue(await changed.Content.ReadAsStringAsync());
    }

    private static string Status(JsonNode result) => result["status"]!.GetValue<string>();

    private static string Message(JsonNode result) => result["message"]!.GetValue<string>();

    /// <summary>
    /// People of different roles, businesses and hand-made permissions: every page Proton is offered for them opens, and
    /// a page it isn't offered is refused as their access, with the page's own endpoint refusing them too.
    /// </summary>
    [Fact]
    public async Task Every_page_offered_opens_and_a_closed_one_is_refused_as_their_access()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var (_, _, designer) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Employee, DomainCodes.Design);
        var (_, _, siteStaff) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Employee, DomainCodes.Execution);
        var (_, _, social) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Admin, DomainCodes.Social);
        var (_, _, custom) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Admin, DomainCodes.Design);
        await ChangeAsync(superAdmin, custom, "grant", PermissionCodes.FinancialView);
        await ChangeAsync(superAdmin, custom, "revoke", PermissionCodes.ClientView);

        foreach (var (who, open, closed) in new[]
        {
            (designer, "my_work", "financials"),
            (siteStaff, "my_sites", "clients"),
            (social, "social_posts", "projects"),
            (custom, "financials", "clients"),
        })
        {
            var (prompt, pages, _) = await ToldAsync(who);
            pages.ShouldContain(open);
            pages.ShouldNotContain(closed);
            prompt.ShouldContain("closed to them by their own permissions");
            foreach (var page in pages)
            {
                var (opened, result) = await CallAsync(who, "open_page", new { page });
                opened.ShouldNotBeNull($"{who.User.Role} {who.User.Domain}: {page}: {result.ToJsonString()}");
            }

            var (none, refused) = await CallAsync(who, "open_page", new { page = closed });
            none.ShouldBeNull();
            Status(refused).ShouldBe("forbidden");
            Message(refused).ShouldContain("access doesn't include it");
        }

        // the pages' own endpoints say the same
        (await Client.GetAsync("/api/clients", custom.AccessToken)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await Client.GetAsync("/api/clients", designer.AccessToken)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await Client.GetAsync("/api/clients", superAdmin.AccessToken)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task A_super_admin_is_told_in_one_sentence_that_everything_is_open()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var (prompt, pages, tools) = await ToldAsync(superAdmin);
        prompt.ShouldContain("This user is a super admin");
        prompt.ShouldNotContain("closed to them by their own permissions");
        pages.ShouldContain("financials");
        pages.ShouldContain("salaries");
        // no admin logs hours
        pages.ShouldNotContain("my_work");
        tools.ShouldContain("get_my_permissions");
    }

    [Fact]
    public async Task A_closed_tool_is_told_apart_from_one_that_does_not_exist()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var (_, _, designAdmin) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Admin, DomainCodes.Design);

        var (_, closed) = await CallAsync(designAdmin, "get_leads", new { });
        Status(closed).ShouldBe("forbidden");
        Message(closed).ShouldContain("isn't available to this user");
        Message(closed).ShouldContain("their access doesn't include it");
        var (_, unknown) = await CallAsync(designAdmin, "book_a_flight", new { });
        Status(unknown).ShouldBe("invalid");
        Message(unknown).ShouldContain("no tool of this name");

        // looking for one: closed is said to be closed, what no one has isn't
        api.Anthropic.Reset();
        api.Anthropic.Reply(
            FakeAnthropic.ToolUse("search_tools", new { query = "get_leads" }),
            FakeAnthropic.ToolUse("search_tools", new { query = "helicopter" }),
            FakeAnthropic.Text("The leads are closed to you."));
        await AskAsync(designAdmin, new { text = "Show me the leads" });
        Said(1).ShouldContain("Closed to this user: get_leads");
        Said(1).ShouldContain("don't call it missing");
        Said(2).ShouldStartWith("No tool matches");
    }

    /// <summary>A permission given or taken away: the next question is told so, and the chat of the old access can't go on.</summary>
    [Fact]
    public async Task A_permission_changed_between_questions_changes_what_the_next_is_told()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var (_, _, admin) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Admin, DomainCodes.Design);

        (await ToldAsync(admin)).Pages.ShouldNotContain("financials");
        await ChangeAsync(superAdmin, admin, "grant", PermissionCodes.FinancialView);
        var given = await ToldAsync(admin);
        given.Pages.ShouldContain("financials");
        given.Tools.ShouldContain("get_domain_finance");
        (await CallAsync(admin, "open_page", new { page = "financials" })).Opened!.Page.ShouldBe(ProtonPage.Financials);

        api.Anthropic.Reset();
        api.Anthropic.Reply(FakeAnthropic.Text("Hello."));
        var chat = await AskAsync(admin, new { text = "Hi" });
        await ChangeAsync(superAdmin, admin, "revoke", PermissionCodes.FinancialView);
        var carriedOn = await Client.PostJsonAsync("/api/proton/messages", new { conversationId = chat.ConversationId, text = "And the money?" }, admin.AccessToken);
        carriedOn.IsSuccessStatusCode.ShouldBeFalse();

        var taken = await ToldAsync(admin);
        taken.Pages.ShouldNotContain("financials");
        taken.Tools.ShouldNotContain("get_domain_finance");
        Status((await CallAsync(admin, "open_page", new { page = "financials" })).Result).ShouldBe("forbidden");
    }

    /// <summary>A permission taken away while Proton is still answering: what it already opened stays, and nothing more is read.</summary>
    [Fact]
    public async Task A_permission_taken_away_mid_answer_stops_the_next_lookup()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var (_, _, admin) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Admin, DomainCodes.Design);
        api.Anthropic.Reset();
        api.Anthropic.Reply(FakeAnthropic.ToolUse("list_projects", new { }));
        var gate = api.Anthropic.Hold(FakeAnthropic.ToolUse("open_page", new { page = "clients" }));
        api.Anthropic.Reply(FakeAnthropic.Text("Your access has just changed: ask me again."));

        var asking = AskAsync(admin, new { text = "Which projects are there? Then open the clients" });
        for (var i = 0; i < 200 && api.Anthropic.Requests.Count < 2; i++)
        {
            await Task.Delay(50);
        }

        await ChangeAsync(superAdmin, admin, "revoke", PermissionCodes.ClientView);
        gate.SetResult();

        (await asking).UiCommands.ShouldBeEmpty();
        Status(Result(1)).ShouldBe("ok");
        Status(Result(2)).ShouldBe("forbidden");
        Message(Result(2)).ShouldContain("access was changed while you were answering");
    }

    /// <summary>A person's own permissions, as they are now: with words, held or closed; never anyone else's.</summary>
    [Fact]
    public async Task Proton_reads_the_users_own_permissions_and_no_one_elses()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var (_, _, designer) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Employee, DomainCodes.Design);
        await ChangeAsync(superAdmin, designer, "grant", PermissionCodes.ReportView);
        await ChangeAsync(superAdmin, designer, "revoke", PermissionCodes.MeetingCreate);

        var (_, mine) = await CallAsync(designer, "get_my_permissions", new { });
        Status(mine).ShouldBe("ok");
        mine["data"]!["role"]!.GetValue<string>().ShouldBe(RoleCodes.Employee);
        mine["data"]!["sees"]!.AsArray().Select(s => s!.GetValue<string>()).ShouldContain("Design");
        mine["data"]!["holds"]!.AsArray().Select(s => s!.GetValue<string>()).ShouldContain("View projects");
        mine["data"]!["given_by_hand"]!.AsArray().Count.ShouldBe(1);
        mine["data"]!["taken_away"]!.AsArray().Count.ShouldBe(1);

        var (_, salaries) = await CallAsync(designer, "get_my_permissions", new { search = "salaries" });
        salaries["data"]!["matches"]!.AsArray().ShouldAllBe(m => !m!["held"]!.GetValue<bool>());

        // it takes no person
        Status((await CallAsync(designer, "get_my_permissions", new { user_id = superAdmin.User.Id })).Result).ShouldBe("invalid");
        Status((await CallAsync(designer, "get_permissions", new { user_id = superAdmin.User.Id })).Result).ShouldBe("forbidden");

        var (_, everything) = await CallAsync(superAdmin, "get_my_permissions", new { });
        everything["data"]!["holds_everything"]!.GetValue<string>().ShouldContain("Every permission");
    }
}
