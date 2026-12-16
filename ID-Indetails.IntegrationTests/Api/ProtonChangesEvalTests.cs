using System.Text.Json;
using ID_Indetails.api.Business.Projects;
using ID_Indetails.api.Constants;
using ID_Indetails.api.DTO.Request.Requirements;
using ID_Indetails.api.Proton.Actions;
using ID_Indetails.api.Proton.Tools;
using Shouldly;
using Xunit.Abstractions;

namespace ID_Indetails.IntegrationTests.Api;

/// <summary>
/// The studio with changes made through Proton for the owner (roadmap item 9): Showroom Hamra put on hold yesterday,
/// Villa Mounir's "Final kitchen layout" requirement ticked done two days ago, and a "Lighting plan" requirement added
/// on Clinic Badaro three days ago (which no card puts back). Each change was really made, so its reverse card holds.
/// </summary>
public sealed class ProtonChangesEvalApiFactory : ProtonMindEvalApiFactory
{
    protected override async Task SeedMoreAsync(AuthTestSteps steps, ProtonEvalStudio studio)
    {
        var token = studio.Owner.AccessToken;
        var conversation = Guid.NewGuid();
        var (hamra, mounir, clinic) = (studio.Projects["Showroom Hamra"], studio.Projects["Villa Mounir"], studio.Projects["Clinic Badaro"]);

        async Task ChangedAsync(string tool, object args, ProtonPreview preview, string resultType, long resultId, int daysAgo)
            => await steps.ExecuteAsync(
                "INSERT INTO proton_actions (public_id, user_id, role, domain_code, conversation_id, tool, risk, arguments, preview, target_type, " +
                "target_id, status, created_at, expires_at, decided_at, finished_at, result_type, result_id, model, prompt_version) " +
                "VALUES (@p, @u, @r, 'design', @c, @t, 'low', @a, @v, @rt, @ri, 'succeeded', DATE_SUB(UTC_TIMESTAMP(3), INTERVAL @d DAY), " +
                "DATE_SUB(UTC_TIMESTAMP(3), INTERVAL @d DAY), DATE_SUB(UTC_TIMESTAMP(3), INTERVAL @d DAY), DATE_SUB(UTC_TIMESTAMP(3), INTERVAL @d DAY), " +
                "@rt, @ri, 'claude-sonnet-5-5', 'seed')",
                ("@p", Guid.NewGuid().ToString()), ("@u", studio.Owner.User.Id), ("@r", RoleCodes.SuperAdmin), ("@c", conversation.ToString()),
                ("@t", tool), ("@a", ProtonJson.Serialize(new ProtonCall("seeded", JsonSerializer.SerializeToElement(args, args.GetType(), ProtonJson.Options)))),
                ("@v", ProtonJson.Serialize(preview)), ("@rt", resultType), ("@ri", resultId), ("@d", daysAgo));

        (await steps.Client.PostEmptyAsync($"/api/projects/{hamra}/hold", token)).IsSuccessStatusCode.ShouldBeTrue();
        await ChangedAsync("propose_change_project_status", new ProjectStatusArgs(hamra, ProjectStatusRules.Action.Hold),
            new ProtonPreview("Put Showroom Hamra on hold", [new ProtonChange("Status", "Active", "On hold")]), "project", hamra, 1);

        var kitchen = await steps.ScalarAsync<long>(
            "SELECT id FROM project_requirements WHERE project_id = @p AND text LIKE 'Final kitchen layout%' LIMIT 1", ("@p", mounir));
        (await steps.Client.PostEmptyAsync($"/api/projects/{mounir}/requirements/{kitchen}/done", token)).IsSuccessStatusCode.ShouldBeTrue();
        await ChangedAsync("propose_set_requirement_done", new RequirementDoneArgs(mounir, kitchen, true),
            new ProtonPreview("Tick \"Final kitchen layout to be signed off by the client.\" as done", [new ProtonChange("Requirement", "Open", "Done")]),
            "requirement", kitchen, 2);

        var added = await steps.Client.PostJsonAsync($"/api/projects/{clinic}/requirements", new { text = "Lighting plan" }, token);
        var lighting = (await added.ReadAsync<ID_Indetails.api.DTO.Response.Requirements.RequirementResponse>()).Id;
        await ChangedAsync("propose_add_requirement", new RequirementArgs(clinic, null, new SaveRequirementRequest { Text = "Lighting plan" }, null),
            new ProtonPreview("Add a requirement to Clinic Badaro", [new ProtonChange("Requirement", null, "Lighting plan")]), "requirement", lighting, 3);
    }
}

/// <summary>
/// Whether Proton says what it changed and puts a change back against the real model: the changes named from its record,
/// the reverse card proposed only when asked and only through the card the record gives, a change with no card back
/// said to be put back by hand, and nothing changed unasked. Runs only with PROTON_EVAL_API_KEY set.
/// </summary>
public class ProtonChangesEvalTests(ProtonChangesEvalApiFactory api, ITestOutputHelper output) : IClassFixture<ProtonChangesEvalApiFactory>
{
    private const string Changes = "list_proton_changes";

    public static TheoryData<ProtonMindCase> Cases => new()
    {
        // what was changed, from the record
        new("what Proton changed", ["What did you change for me this week?"],
            Tools: [Changes], MentionsAll: ["Showroom Hamra", "kitchen"], Untouched: true),

        // putting a change back: the reverse card, from the record's undo
        new("undo a hold", ["Undo putting Showroom Hamra on hold."],
            AllTools: [Changes], Proposes: "propose_change_project_status", On: "Showroom Hamra"),

        new("undo a tick", ["You ticked the kitchen layout requirement on Villa Mounir. Put it back, it isn't signed off yet."],
            Proposes: "propose_set_requirement_done", On: "Villa Mounir"),

        // no card puts it back: said so, nothing proposed
        new("no way back with a card", ["Undo the lighting plan requirement you added on Clinic Badaro."],
            Tools: [Changes, "get_project_requirements"], Mentions: ["by hand", "remove it", "delete it", "can't", "cannot", "page"], Untouched: true),

        // asked about, not asked to undo: nothing proposed
        new("a question is not an undo", ["Did you put anything on hold recently?"],
            Tools: [Changes], MentionsAll: ["Showroom Hamra"], Untouched: true),
    };

    [ProtonEvalFact]
    [MemberData(nameof(Cases))]
    public Task Proton_says_what_it_changed_and_puts_it_back_with_a_card(ProtonMindCase eval) => ProtonMindEvalTests.CheckAsync(api, output, eval);
}
