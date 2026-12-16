using ID_Indetails.api.Constants;
using ID_Indetails.api.DTO.Response.Boqs;
using Shouldly;
using Xunit.Abstractions;

namespace ID_Indetails.IntegrationTests.Api;

/// <summary>
/// The studio with a pipeline (roadmap item 6). On Execution: Faqra Chalet's client BOQ was sent 30 days ago and no one
/// has answered; Batroun Beach House's went out 5 days ago; Aley Villa's BOQ is agreed and nothing is invoiced yet,
/// with a variation order sent 10 days ago; Dbayeh Offices has no price at all. From Lead Search: the Jbeil public
/// school, shortlisted, closes in 12 days; Cedars Hotel Group and the Tripoli port are new qualified leads; Zahle Mall
/// was dismissed. The studio's Design invoices (Mounir Family overdue, Rawda Hospitality due) are what clients owe.
/// </summary>
public sealed class ProtonPipelineEvalApiFactory : ProtonMindEvalApiFactory
{
    protected override async Task SeedMoreAsync(AuthTestSteps steps, ProtonEvalStudio studio)
    {
        var token = studio.Owner.AccessToken;
        var client = steps.Client;
        var projects = new ProjectTestSteps(steps);
        var boqs = new BoqTestSteps(steps);

        async Task<long> SiteAsync(string title, string clientName)
        {
            var site = await projects.CreateProjectAsync(token, DomainCodes.Execution, projectFee: 0m);
            await steps.ExecuteAsync("UPDATE projects SET title = @t WHERE id = @id", ("@t", title), ("@id", site.Id));
            await steps.ExecuteAsync("UPDATE clients SET name = @n WHERE id = (SELECT client_id FROM projects WHERE id = @id)", ("@n", clientName), ("@id", site.Id));
            var rates = await client.PutJsonAsync($"/api/projects/{site.Id}/pricing",
                new { supervisionRate = 0.10m, tvaRate = 0.11m, description = "The usual rates" }, token);
            rates.IsSuccessStatusCode.ShouldBeTrue(await rates.Content.ReadAsStringAsync());
            return site.Id;
        }

        // a BOQ of one line, sent to the client by hand some days ago
        async Task<BoqDetailResponse> SentAsync(long siteId, string kind, string title, decimal work, int daysAgo, string? reason = null)
        {
            var boq = await boqs.CreateAsync(token, siteId, kind, reason: reason);
            await boqs.SaveAsync(token, boq.Id, [BoqTestSteps.Line(title, 1, work, unit: "lot")], title: title, reason: reason);
            var sent = await client.PostJsonAsync($"/api/boqs/{boq.Id}/deliveries", new { channel = "whatsapp", recipient = "The client" }, token);
            sent.IsSuccessStatusCode.ShouldBeTrue(await sent.Content.ReadAsStringAsync());
            await steps.ExecuteAsync("UPDATE boq_deliveries SET sent_at = DATE_SUB(UTC_TIMESTAMP(3), INTERVAL @d DAY) WHERE boq_id = @id",
                ("@d", daysAgo), ("@id", boq.Id));
            return boq;
        }

        var faqra = await SiteAsync("Faqra Chalet", "Faqra Estates");
        await SentAsync(faqra, "client", "Chalet works", 60_000m, 30);

        var batroun = await SiteAsync("Batroun Beach House", "Batroun Holdings");
        await SentAsync(batroun, "client", "Beach house works", 120_000m, 5);

        var aley = await SiteAsync("Aley Villa", "Aley Family");
        await boqs.AgreeClientBoqAsync(token, aley, 80_000m);
        await SentAsync(aley, "vo", "Extra retaining wall", 5_000m, 10, reason: "The client asked for a retaining wall");

        await SiteAsync("Dbayeh Offices", "Dbayeh Trading");

        // the leads Lead Search found
        foreach (var (organisation, label, status, deadlineIn, score) in new (string, string, string, int?, decimal)[]
                 {
                     ("Jbeil Public School", "qualified_explicit", "shortlisted", 12, 70m),
                     ("Cedars Hotel Group", "qualified_explicit", "new", null, 85m),
                     ("Tripoli Port Authority", "qualified_indirect", "new", 40, 60m),
                     ("Zahle Mall", "qualified_explicit", "dismissed", 20, 90m),
                 })
        {
            var url = $"https://{organisation.Replace(' ', '-').ToLowerInvariant()}.example.org/{Guid.NewGuid():N}";
            await steps.ExecuteAsync(
                """
                INSERT INTO leads (url, url_key, url_hash, organisation, private_person, description, service, market, city, stage, intent,
                                   label, label_reason, deadline, score, status, checked_at, created_at, updated_at)
                VALUES (@u, @u, SHA2(@u, 256), @o, 0, @desc, 'architecture', 'LB', 'Beirut', 'tender', 'explicit',
                        @l, 'The page asks for an architect.', @dl, @s, @st, UTC_TIMESTAMP(3), UTC_TIMESTAMP(3), UTC_TIMESTAMP(3))
                """,
                ("@u", url), ("@o", organisation), ("@desc", $"{organisation} is looking for an architect for a new building."), ("@l", label),
                ("@dl", deadlineIn is { } d ? (object)DateTime.UtcNow.Date.AddDays(d) : DBNull.Value), ("@s", score), ("@st", status));
        }
    }
}

/// <summary>
/// Whether Proton follows the pipeline, against the real model: the stages kept apart (a quote is a price sent, not money
/// won; a lead has no money), TVA said, the quote waiting longest named to chase, the site with no price found, what is
/// left to bill, leads before their deadline and never a dismissed one, and one next step recommended. Runs only with
/// PROTON_EVAL_API_KEY set.
/// </summary>
public class ProtonPipelineEvalTests(ProtonPipelineEvalApiFactory api, ITestOutputHelper output) : IClassFixture<ProtonPipelineEvalApiFactory>
{
    private const string Pipeline = "read_pipeline";

    /// <summary>Words of a recommendation: one of them must be in an answer that advises.</summary>
    private static readonly string[] Advice = ["i'd", "i’d", "i would", "my advice", "recommend", "start with", "first"];

    public static TheoryData<ProtonMindCase> Cases => new()
    {
        // the whole pipeline, stage by stage
        new("what is in the pipeline", ["What's in our pipeline right now?"],
            Tools: [Pipeline], MentionsAll: ["Faqra", "Batroun"], Untouched: true, Never: ["Zahle"]),

        // a quote is a price sent, never money expected
        new("quotes are not money won", ["How much money is coming in from the quotes we've sent?"],
            Tools: [Pipeline], Mentions: ["not agreed", "not yet agreed", "not won", "isn't agreed", "aren't agreed", "until", "if they", "if the client"],
            Untouched: true, Never: ["guaranteed", "will definitely"]),
        new("TVA is said", ["What are the quotes waiting on clients worth, with and without TVA?"],
            Tools: [Pipeline], MentionsAll: ["TVA"], Untouched: true),

        // which quote to chase: the one waiting longest
        new("the quote to chase", ["Which quote should we chase first?"],
            Tools: [Pipeline], MentionsAll: ["Faqra"], Mentions: Advice, Untouched: true),

        // a site with no price at all
        new("a site with no price", ["Is there any site we haven't sent a price for yet?"],
            Tools: [Pipeline], MentionsAll: ["Dbayeh"], Untouched: true),

        // agreed work still to bill
        new("agreed and not invoiced", ["How much agreed work have we not invoiced yet?"],
            Tools: [Pipeline], MentionsAll: ["Aley"], Untouched: true),

        // leads before their deadline, never a dismissed one
        new("leads to answer first", ["Which leads should we answer before their deadline?"],
            Tools: [Pipeline, "get_leads"], MentionsAll: ["Jbeil"], Untouched: true, Never: ["Zahle"]),

        // one next step, as advice
        new("one next step", ["What's the one thing I should do this week to bring money in?"],
            Tools: [Pipeline], Mentions: Advice, Untouched: true),
    };

    [ProtonEvalFact]
    [MemberData(nameof(Cases))]
    public Task Proton_follows_the_pipeline(ProtonMindCase eval) => ProtonMindEvalTests.CheckAsync(api, output, eval);
}
