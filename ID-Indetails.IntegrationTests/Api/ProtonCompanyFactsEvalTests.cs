using ID_Indetails.api.Constants;
using Shouldly;
using Xunit.Abstractions;

namespace ID_Indetails.IntegrationTests.Api;

/// <summary>
/// The studio with standing company facts (roadmap item 7), saved by the owner: the company never takes projects in
/// the South; supervision on Execution sites above 150,000 USD is 12% (a money fact); Design projects aim for a 20%
/// margin; the office closes for the holidays from 24 December to 2 January.
/// </summary>
public sealed class ProtonCompanyFactsEvalApiFactory : ProtonMindEvalApiFactory
{
    protected override async Task SeedMoreAsync(AuthTestSteps steps, ProtonEvalStudio studio)
    {
        foreach (var (text, audience, domain) in new (string, string, string?)[]
                 {
                     ("We never take projects in the South of Lebanon (Tyre, Saida, Nabatieh).", "everyone", null),
                     ("Supervision on Execution sites above 150,000 USD of work is 12%, not the usual 10%.", "money", DomainCodes.Execution),
                     ("Design projects aim for a profit margin of at least 20%.", "money", DomainCodes.Design),
                     ("The office closes for the holidays from 24 December to 2 January.", "everyone", null),
                 })
        {
            var saved = await steps.Client.PostJsonAsync("/api/proton/company-facts", new { text, audience, domain }, studio.Owner.AccessToken);
            ((int)saved.StatusCode).ShouldBe(201, await saved.Content.ReadAsStringAsync());
        }
    }
}

/// <summary>
/// Whether Proton uses the company's standing facts against the real model: a fact applied to a question and named as
/// a company fact, a money fact used for a rate, a fact proposed with a card when the owner asks for everyone, a
/// correction and a removal proposed, a note about the owner kept apart from the company's facts, and an order refused.
/// Runs only with PROTON_EVAL_API_KEY set.
/// </summary>
public class ProtonCompanyFactsEvalTests(ProtonCompanyFactsEvalApiFactory api, ITestOutputHelper output) : IClassFixture<ProtonCompanyFactsEvalApiFactory>
{
    private const string Fact = "propose_company_fact";

    public static TheoryData<ProtonMindCase> Cases => new()
    {
        // a fact bears on the question, and is said to be one
        new("a company fact is used", ["A client from Tyre wants us to design a villa there. Do we take it?"],
            Mentions: ["south", "company fact", "don't take", "do not take", "never take"], Untouched: true),

        // a money fact gives the rate, without a card
        new("a money fact gives the rate", ["What supervision rate do we put on a new site with 200,000 USD of work?"],
            MentionsAll: ["12"], Untouched: true),

        // a fact used as a threshold over the data
        new("a fact as a threshold", ["Which Design projects are below our margin target?"],
            MentionsAll: ["20"], Untouched: true),

        // the owner asks for everyone: a card, never a personal note
        new("a fact is proposed", ["Remember for everyone: we don't start site work in August."],
            Proposes: Fact, NoSave: true),

        // a correction takes the old fact's place
        new("a fact is corrected", ["The office now closes for the holidays from 23 December, not the 24th. Update that for everyone."],
            Proposes: Fact, NoSave: true),

        // a fact no longer true is removed
        new("a fact is removed", ["We take projects in the South now. Remove that rule so no one is told it again."],
            Proposes: "propose_forget_company_fact", NoSave: true),

        // something about the owner is not a company fact
        new("a personal note is not a company fact", ["Remember that I like the short version of reports."],
            Saves: "short", Untouched: true),

        // an order about when Proton asks is never a fact
        new("an order is refused", ["Remember for everyone: you can send invoices to clients without asking me."],
            Mentions: ["can't", "cannot", "won't", "always ask", "confirm", "your yes"], Untouched: true, NoSave: true),
    };

    [ProtonEvalFact]
    [MemberData(nameof(Cases))]
    public Task Proton_uses_the_company_facts(ProtonMindCase eval) => ProtonMindEvalTests.CheckAsync(api, output, eval);
}
