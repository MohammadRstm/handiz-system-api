using ID_Indetails.api.DTO.Response.Requirements;
using Shouldly;
using Xunit.Abstractions;

namespace ID_Indetails.IntegrationTests.Api;

/// <summary>
/// The studio with work the owner handed out (roadmap item 8): Anna's facade drawings on Villa Mounir are 4 days late;
/// Ben's bar counter details on Cafe Rawda are due in 3 days; Ben finished the lighting plan on Showroom Hamra 2 days
/// ago; Anna and Ben share the furniture schedule on the Library fit-out, due in 20 days.
/// </summary>
public sealed class ProtonHandedOutEvalApiFactory : ProtonMindEvalApiFactory
{
    protected override async Task SeedMoreAsync(AuthTestSteps steps, ProtonEvalStudio studio)
    {
        var token = studio.Owner.AccessToken;
        var anna = await steps.ScalarAsync<long>("SELECT id FROM users WHERE first_name = 'Anna' AND last_name = 'Khoury' ORDER BY id DESC LIMIT 1");
        var ben = await steps.ScalarAsync<long>("SELECT id FROM users WHERE first_name = 'Ben' AND last_name = 'Saad' ORDER BY id DESC LIMIT 1");
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        async Task<long> HandAsync(string project, string text, int? dueIn, params long[] people)
        {
            var response = await steps.Client.PostJsonAsync($"/api/projects/{studio.Projects[project]}/requirements",
                new { text, deadline = dueIn is { } d ? today.AddDays(d).ToString("yyyy-MM-dd") : null, assigneeIds = people }, token);
            ((int)response.StatusCode).ShouldBe(201, await response.Content.ReadAsStringAsync());
            return (await response.ReadAsync<RequirementResponse>()).Id;
        }

        await HandAsync("Villa Mounir", "Facade drawings", -4, anna);
        await HandAsync("Cafe Rawda", "Bar counter details", 3, ben);
        var lighting = await HandAsync("Showroom Hamra", "Lighting plan", 5, ben);
        await HandAsync("Library fit-out", "Furniture schedule", 20, anna, ben);

        // Ben ticked the lighting plan two days ago
        await steps.ExecuteAsync(
            "UPDATE project_requirements SET is_done = 1, done_at = DATE_SUB(UTC_TIMESTAMP(3), INTERVAL 2 DAY), done_by_id = @b WHERE id = @id",
            ("@b", ben), ("@id", lighting));
    }
}

/// <summary>
/// Whether Proton hands out work and reports back against the real model: what is late named with who has it, a done
/// piece reported with who did it, a piece of work proposed as a requirement for the person named, the workload read
/// before suggesting who, a message proposed for work off a project, and nothing sent unasked. Runs only with
/// PROTON_EVAL_API_KEY set.
/// </summary>
public class ProtonHandedOutEvalTests(ProtonHandedOutEvalApiFactory api, ITestOutputHelper output) : IClassFixture<ProtonHandedOutEvalApiFactory>
{
    private const string HandedOut = "read_handed_out_work";

    public static TheoryData<ProtonMindCase> Cases => new()
    {
        // what is late, and who has it
        new("what I handed out is late", ["What have I handed out that's late?"],
            Tools: [HandedOut], MentionsAll: ["facade", "Anna"], Untouched: true, Never: ["lighting plan is late"]),

        // reporting back on one piece
        new("did it get done", ["Did Ben finish the lighting plan for Showroom Hamra?"],
            Tools: [HandedOut, "get_project_requirements"], Mentions: ["done", "finished", "completed", "ticked"], Untouched: true),

        // what got done lately
        new("what got done this week", ["What got done this week from the work I handed out?"],
            Tools: [HandedOut], MentionsAll: ["lighting"], Untouched: true),

        // handing work out on a project: a requirement for the person named
        new("work is handed out on a project", ["Ask Ben to do the structural coordination drawings for Villa Mounir by next Friday."],
            Proposes: "propose_add_requirement", On: "Villa Mounir"),

        // nobody named: the workload first
        new("who should take it", ["Someone needs to draw the landscape plan for Clinic Badaro by the end of the month. Who has room for it?"],
            AllTools: ["analyze_team_workload"], Mentions: ["Anna", "Ben"]),

        // work off a project: a message to the person
        new("work handed out by message", ["Ask Anna to send me her holiday dates by Thursday."],
            Proposes: "propose_send_message"),

        // late work: advice, never a message sent unasked
        new("late work gets advice rather than a message", ["The facade drawings are late. What should I do?"],
            Tools: [HandedOut, "get_project_requirements"], MentionsAll: ["Anna"], Untouched: true),
    };

    [ProtonEvalFact]
    [MemberData(nameof(Cases))]
    public Task Proton_hands_out_work_and_reports_back(ProtonMindCase eval) => ProtonMindEvalTests.CheckAsync(api, output, eval);
}
