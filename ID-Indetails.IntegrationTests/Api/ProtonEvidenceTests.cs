using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ID_Indetails.api.Constants;
using ID_Indetails.api.DTO.Response.Auth;
using ID_Indetails.api.DTO.Response.Projects;
using ID_Indetails.api.DTO.Response.Proton;
using ID_Indetails.api.Proton.Ui;
using Shouldly;

namespace ID_Indetails.IntegrationTests.Api;

/// <summary>
/// The page behind an answer (26 December 2026), with a scripted model: a lookup gives a place, show_evidence names it,
/// and the app is told what to open before the answer's first word. Nothing is given that this person couldn't open.
/// </summary>
public class ProtonEvidenceTests(ProtonApiFactory api) : IClassFixture<ProtonApiFactory>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower) },
    };

    private static readonly object InMarch = new { domain = "design", period = "custom", from = "2026-03-01", to = "2026-03-31" };

    private readonly AuthTestSteps _steps = new(api);
    private HttpClient Client => _steps.Client;

    private async Task<(AuthResponse Who, ProjectResponse Project)> StartAsync()
    {
        api.Anthropic.Reset();
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        return (superAdmin, await new ProjectTestSteps(_steps).CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Design, revenue: 9_000));
    }

    private async Task<ProtonReplyResponse> AskAsync(AuthResponse who, Guid? conversationId = null)
    {
        var response = await Client.PostJsonAsync("/api/proton/messages", new { conversationId, text = "Why is the margin down?" }, who.AccessToken);
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync());
        return await response.ReadAsync<ProtonReplyResponse>();
    }

    private async Task<List<(string Name, JsonNode Data)>> StreamAsync(AuthResponse who)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/proton/messages/stream")
        {
            Content = new StringContent("""{"text":"Why is the margin down?"}""", Encoding.UTF8, "application/json"),
        };
        request.Headers.Authorization = new("Bearer", who.AccessToken);
        using var response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
        return (await response.Content.ReadAsStringAsync()).Split("\n\n", StringSplitOptions.RemoveEmptyEntries)
            .Select(chunk => chunk.Split('\n'))
            .Where(lines => lines[0].StartsWith("event: ", StringComparison.Ordinal))
            .Select(lines => (lines[0]["event: ".Length..], JsonNode.Parse(lines[1]["data: ".Length..])!))
            .ToList();
    }

    /// <summary>What the model was told of its call in this request, the last of that round.</summary>
    private JsonNode Told(int request) => JsonNode.Parse(api.Anthropic.ToolResults(request)[^1]["content"]!.GetValue<string>())!;

    [Fact]
    public async Task The_page_is_given_before_the_answers_first_word_and_again_with_the_reply()
    {
        var (superAdmin, project) = await StartAsync();
        api.Anthropic.Reply(
            FakeAnthropic.Blocks("tool_use",
                new { type = "tool_use", id = "toolu_1", name = "get_domain_finance", input = InMarch },
                new { type = "tool_use", id = "toolu_2", name = "get_project_financials", input = new { project_id = project.Id } }),
            FakeAnthropic.ToolUse("show_evidence", new { main = "s1", links = new[] { "s2" } }),
            FakeAnthropic.Text("The labour cost more in March."));

        var events = await StreamAsync(superAdmin);

        // it is no tool worth naming, and it says so in a fixed phrase
        var status = events.Last(e => e.Name == "status").Data;
        status["text"]!.GetValue<string>().ShouldBe("Finding the page that shows it…");
        status["tool"].ShouldBeNull();
        var at = events.FindIndex(e => e.Name == "evidence");
        at.ShouldBeInRange(0, events.FindIndex(e => e.Name == "delta") - 1);
        events.Count(e => e.Name == "evidence").ShouldBe(1);

        var evidence = events[at].Data.Deserialize<ProtonEvidence>(Json)!;
        var (main, link) = (evidence.Main!, evidence.Links.ShouldHaveSingleItem());
        (main.Fit, main.Differs).ShouldBe((ProtonShownFit.Exact, null));
        (main.Opens.Page, main.Opens.Domain, main.Opens.Spot).ShouldBe((ProtonPage.Financials, DomainCodes.Design, ProtonSpot.FinancialsFigures));
        (main.Opens.From, main.Opens.To).ShouldBe((new DateOnly(2026, 3, 1), new DateOnly(2026, 3, 31)));
        (link.Opens.Type, link.Opens.Id).ShouldBe((ProtonUiCommandType.OpenProject, project.Id));

        var done = events[^1].Data.Deserialize<ProtonReplyResponse>(Json)!;
        done.Reply.ShouldBe("The labour cost more in March.");
        done.Evidence!.Main.ShouldBe(main);
        done.Evidence.Links.ShouldBe([link]);
        done.UiCommands.ShouldBeEmpty("nothing was asked to open");
        // the model isn't told it opened: the app decides that
        Told(2)["main"]!.GetValue<string>().ShouldBe(main.Opens.Label);
        Told(2)["note"]!.GetValue<string>().ShouldContain("don't say it is open");
    }

    [Fact]
    public async Task What_the_conclusion_was_worked_out_from_is_only_offered()
    {
        var (superAdmin, _) = await StartAsync();
        api.Anthropic.Reply(
            FakeAnthropic.ToolUse("analyze_money", InMarch),
            FakeAnthropic.ToolUse("show_evidence", new { main = "s1" }),
            FakeAnthropic.Text("I grouped March's money by client."));

        var evidence = (await AskAsync(superAdmin)).Evidence.ShouldNotBeNull();

        evidence.Main.ShouldBeNull();
        var link = evidence.Links.ShouldHaveSingleItem();
        link.Fit.ShouldBe(ProtonShownFit.Sources);
        link.Differs.ShouldNotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task A_comparison_shows_its_own_period_and_a_sum_beside_it_doesnt_hold_the_page_back()
    {
        var (superAdmin, _) = await StartAsync();
        api.Anthropic.Reply(
            FakeAnthropic.ToolUse("compare_money", InMarch),
            FakeAnthropic.Blocks("tool_use",
                new { type = "tool_use", id = "toolu_1", name = "calculate", input = new { label = "difference", expression = "3 - 2" } },
                new { type = "tool_use", id = "toolu_2", name = "show_evidence", input = new { main = "s1" } }),
            FakeAnthropic.Text("March cost more than February."));

        var events = await StreamAsync(superAdmin);

        events.FindIndex(e => e.Name == "evidence").ShouldBeInRange(0, events.FindIndex(e => e.Name == "delta") - 1);
        var main = events[^1].Data.Deserialize<ProtonReplyResponse>(Json)!.Evidence!.Main!;
        (main.Fit, main.Differs).ShouldBe((ProtonShownFit.Near, ProtonShown.OnePeriod));
        (main.Opens.Page, main.Opens.From, main.Opens.To).ShouldBe((ProtonPage.Financials, new DateOnly(2026, 3, 1), new DateOnly(2026, 3, 31)));
    }

    [Fact]
    public async Task Nobody_is_moved_past_a_card_or_a_page_they_asked_for()
    {
        var (superAdmin, project) = await StartAsync();
        api.Anthropic.Reply(
            FakeAnthropic.ToolUse("get_project_financials", new { project_id = project.Id }),
            FakeAnthropic.Blocks("tool_use",
                new { type = "tool_use", id = "toolu_2", name = "show_evidence", input = new { main = "s1" } },
                new { type = "tool_use", id = "toolu_3", name = "open_page", input = new { page = "clients", domain = "design" } }),
            FakeAnthropic.Text("Here are the clients."));
        var opened = await AskAsync(superAdmin);
        opened.UiCommands.ShouldHaveSingleItem().Page.ShouldBe(ProtonPage.Clients);
        opened.Evidence!.Main.ShouldBeNull();
        opened.Evidence.Links.ShouldHaveSingleItem().Opens.Id.ShouldBe(project.Id);

        api.Anthropic.Reply(
            FakeAnthropic.ToolUse("propose_add_requirement", new { project_id = project.Id, text = "Check the plans" }),
            FakeAnthropic.ToolUse("show_evidence", new { main = "s1" }),
            FakeAnthropic.Text("It is on the card."));
        // the place was given two answers ago: a chat keeps them
        var proposed = await AskAsync(superAdmin, opened.ConversationId);
        proposed.PendingActions.ShouldHaveSingleItem();
        proposed.Evidence!.Main.ShouldBeNull();
        proposed.Evidence.Links.ShouldHaveSingleItem().Opens.Id.ShouldBe(project.Id);
    }

    [Fact]
    public async Task A_place_no_lookup_gave_shows_nothing_and_the_answer_still_comes()
    {
        var (superAdmin, project) = await StartAsync();
        api.Anthropic.Reply(
            FakeAnthropic.ToolUse("get_project_financials", new { project_id = project.Id }),
            FakeAnthropic.ToolUse("show_evidence", new { main = "s7" }),
            FakeAnthropic.Text("It is on track."));

        var events = await StreamAsync(superAdmin);

        events.ShouldNotContain(e => e.Name == "evidence");
        var done = events[^1].Data.Deserialize<ProtonReplyResponse>(Json)!;
        (done.Reply, done.Evidence).ShouldBe(("It is on track.", null));
        Told(2)["message"]!.GetValue<string>().ShouldContain("no place \"s7\"");
    }

    /// <summary>
    /// The place is checked again when it opens: what was true when it was looked up may not be now. A deleted project
    /// gives nothing, not its name.
    /// </summary>
    [Fact]
    public async Task A_page_that_is_no_longer_theirs_is_never_given()
    {
        var (superAdmin, project) = await StartAsync();
        var (_, _, designer) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Employee, DomainCodes.Design);
        api.Anthropic.Reply(FakeAnthropic.ToolUse("get_project", new { project_id = project.Id }), FakeAnthropic.Text("It is active."));
        var first = await AskAsync(designer);
        var shown = Told(1)["shown"]!;
        shown["place"]!.GetValue<string>().ShouldBe("s1");

        // someone else's chat knows none of it: ids are the chat's own
        api.Anthropic.Reply(FakeAnthropic.ToolUse("show_evidence", new { main = "s1" }), FakeAnthropic.Text("Nothing to show."));
        (await AskAsync(superAdmin)).Evidence.ShouldBeNull();

        (await Client.PostJsonAsync($"/api/projects/{project.Id}/archive", new { }, superAdmin.AccessToken)).IsSuccessStatusCode.ShouldBeTrue();
        (await Client.DeleteJsonAsync($"/api/projects/{project.Id}", new { title = project.Title }, superAdmin.AccessToken)).IsSuccessStatusCode.ShouldBeTrue();
        api.Anthropic.Reply(FakeAnthropic.ToolUse("show_evidence", new { main = "s1" }), FakeAnthropic.Text("It is gone."));
        (await AskAsync(designer, first.ConversationId)).Evidence.ShouldBeNull();
        Told(api.Anthropic.Requests.Count - 1)["status"]!.GetValue<string>().ShouldBe("refused");
    }
}
