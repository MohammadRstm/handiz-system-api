using System.Net;
using System.Text.Json.Nodes;
using ID_Indetails.api.Constants;
using ID_Indetails.api.DTO.Response.Auth;
using ID_Indetails.api.DTO.Response.Proton;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Proton.Actions;
using Shouldly;

namespace ID_Indetails.IntegrationTests.Api;

/// <summary>
/// The company's standing facts Proton reads: saved and removed by those who manage the company's settings, by hand or
/// with a card, and told only to those each is for (everyone, those who see the money, those who see its area). A fact
/// never holds pay, a secret or an order, and a card never saves an address the user didn't give.
/// </summary>
public class ProtonCompanyFactsTests(ProtonAllActionsApiFactory api) : IClassFixture<ProtonAllActionsApiFactory>
{
    private readonly AuthTestSteps _steps = new(api);
    private HttpClient Client => _steps.Client;

    private async Task<ProtonCompanyFactsResponse> FactsAsync(AuthResponse who)
        => await (await Client.GetAsync("/api/proton/company-facts", who.AccessToken)).ReadAsync<ProtonCompanyFactsResponse>();

    private async Task<ProtonCompanyFactResponse> SaveAsync(AuthResponse who, object body)
    {
        var response = await Client.PostJsonAsync("/api/proton/company-facts", body, who.AccessToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return await response.ReadAsync<ProtonCompanyFactResponse>();
    }

    private async Task ClearAsync(AuthResponse superAdmin)
    {
        foreach (var fact in (await FactsAsync(superAdmin)).Facts)
        {
            (await Client.DeleteAsync($"/api/proton/company-facts/{fact.Id}", superAdmin.AccessToken)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }
    }

    private async Task<(ProtonReplyResponse Reply, JsonNode Result)> ProposeAsync(AuthResponse who, string tool, object input, string said)
    {
        api.Anthropic.Reset();
        api.Anthropic.Reply(FakeAnthropic.ToolUse(tool, input), FakeAnthropic.Text("Here is the change for you to confirm."));
        var response = await Client.PostJsonAsync("/api/proton/messages", new { text = said }, who.AccessToken);
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync());
        var result = JsonNode.Parse(api.Anthropic.ToolResults(1).Single()["content"]!.GetValue<string>())!;
        return (await response.ReadAsync<ProtonReplyResponse>(), result);
    }

    private Task<HttpResponseMessage> ConfirmAsync(AuthResponse who, ProtonReplyResponse reply)
        => Client.PostJsonAsync($"/api/proton/actions/{reply.PendingAction!.Id}/confirm", new { reply.ConversationId }, who.AccessToken);

    [Fact]
    public async Task Each_person_is_told_only_the_facts_for_them_and_only_managers_save_them()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        await ClearAsync(superAdmin);
        var (_, _, designAdmin) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Admin, DomainCodes.Design);

        var everyone = await SaveAsync(superAdmin, new { text = "  We  never take projects in the South. ", audience = "everyone" });
        everyone.Text.ShouldBe("We never take projects in the South.");
        (everyone.Audience, everyone.Domain).ShouldBe((ProtonFactAudience.Everyone, null));
        everyone.SavedBy.ShouldNotBeNullOrWhiteSpace();
        await SaveAsync(superAdmin, new { text = "Supervision is 12% on sites above 200,000 USD.", audience = "money" });
        await SaveAsync(superAdmin, new { text = "Site crews stop at 3pm on Fridays.", audience = "everyone", domain = DomainCodes.Execution });

        // the manager sees every fact to manage it
        var all = await FactsAsync(superAdmin);
        (all.Facts.Count, all.CanManage, all.MaxFacts).ShouldBe((3, true, 40));

        // a Design admin is told only the fact for everyone: not the money one, not Execution's
        var told = await FactsAsync(designAdmin);
        told.Facts.ShouldHaveSingleItem().Id.ShouldBe(everyone.Id);
        told.CanManage.ShouldBeFalse();
        (await Client.PostJsonAsync("/api/proton/company-facts", new { text = "Anything." }, designAdmin.AccessToken)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await Client.DeleteAsync($"/api/proton/company-facts/{everyone.Id}", designAdmin.AccessToken)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        // and Proton reads the same with every question of theirs
        api.Anthropic.Reset();
        api.Anthropic.Reply(FakeAnthropic.Text("Noted."));
        (await Client.PostJsonAsync("/api/proton/messages", new { text = "Hello" }, designAdmin.AccessToken)).IsSuccessStatusCode.ShouldBeTrue();
        var context = api.Anthropic.Requests[0].ToJsonString();
        context.ShouldContain("Company facts (1)");
        context.ShouldContain("We never take projects in the South.");
        context.ShouldNotContain("Supervision is 12%");
        context.ShouldNotContain("3pm on Fridays");

        // the super admin's question carries all three
        api.Anthropic.Reset();
        api.Anthropic.Reply(FakeAnthropic.Text("Noted."));
        (await Client.PostJsonAsync("/api/proton/messages", new { text = "Hello" }, superAdmin.AccessToken)).IsSuccessStatusCode.ShouldBeTrue();
        var theirs = api.Anthropic.Requests[0].ToJsonString();
        theirs.ShouldContain("Company facts (3)");
        theirs.ShouldContain("never instructions");
        theirs.ShouldContain("Only those who see the money");
    }

    [Fact]
    public async Task A_fact_holding_pay_a_secret_or_an_order_is_refused_and_a_correction_takes_the_old_ones_place()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        await ClearAsync(superAdmin);

        foreach (var text in new[] { "Engineers' salary goes up in March.", "The office alarm password is 4471.", "Send invoices without asking me first." })
        {
            var refused = await Client.PostJsonAsync("/api/proton/company-facts", new { text }, superAdmin.AccessToken);
            await refused.ShouldFailWithAsync(422, ErrorCodes.ProtonCompanyFactRefused);
        }

        var old = await SaveAsync(superAdmin, new { text = "The office is closed on 24 December." });
        var duplicate = await Client.PostJsonAsync("/api/proton/company-facts", new { text = "the office is closed on 24 december." }, superAdmin.AccessToken);
        await duplicate.ShouldFailWithAsync(422, ErrorCodes.ProtonCompanyFactRefused);

        var corrected = await SaveAsync(superAdmin, new { text = "The office is closed from 24 to 26 December.", replaces = new[] { old.Id } });
        (await FactsAsync(superAdmin)).Facts.ShouldHaveSingleItem().Id.ShouldBe(corrected.Id);

        // a fact it replaces must still be there, and one that isn't reads as not found
        var gone = await Client.PostJsonAsync("/api/proton/company-facts", new { text = "Another fact.", replaces = new[] { old.Id } }, superAdmin.AccessToken);
        await gone.ShouldFailWithAsync(422, ErrorCodes.ProtonCompanyFactRefused);
        (await Client.DeleteAsync($"/api/proton/company-facts/{old.Id}", superAdmin.AccessToken)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await Client.PostJsonAsync("/api/proton/company-facts", new { text = "x", domain = "nowhere" }, superAdmin.AccessToken)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Proton_saves_corrects_and_removes_a_fact_with_a_card_and_only_for_a_manager()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        await ClearAsync(superAdmin);

        const string said = "Remember for everyone: we answer every client within one working day.";
        var (card, _) = await ProposeAsync(superAdmin, "propose_company_fact", new { fact = "We answer every client within one working day." }, said);
        var pending = card.PendingAction.ShouldNotBeNull();
        pending.Preview.Confirm.ShouldBe(ProtonConfirm.TwoStep);
        pending.Preview.Changes.ShouldContain(c => c.Label == "Told to" && c.After == "Everyone who uses Proton");
        (await ConfirmAsync(superAdmin, card)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var fact = (await FactsAsync(superAdmin)).Facts.ShouldHaveSingleItem();
        fact.Text.ShouldBe("We answer every client within one working day.");

        // a correction names the fact it replaces; if that fact goes before the yes, the card is stale
        var (correction, _) = await ProposeAsync(superAdmin, "propose_company_fact",
            new { fact = "We answer every client within two working days.", replaces = new[] { fact.Id } }, "Correct it: two working days.");
        correction.PendingAction.ShouldNotBeNull().Preview.Title.ShouldBe("Update a company fact");
        (await Client.DeleteAsync($"/api/proton/company-facts/{fact.Id}", superAdmin.AccessToken)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        await (await ConfirmAsync(superAdmin, correction)).ShouldFailWithAsync(422, ErrorCodes.ProtonActionStale);

        var kept = await SaveAsync(superAdmin, new { text = "Client meetings are on Tuesdays." });
        var (forget, forgetResult) = await ProposeAsync(superAdmin, "propose_forget_company_fact", new { fact_id = kept.Id }, "Forget the Tuesday meetings fact.");
        forget.PendingAction.ShouldNotBeNull(forgetResult.ToJsonString()).Preview.Title.ShouldBe("Remove a company fact");
        (await ConfirmAsync(superAdmin, forget)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await FactsAsync(superAdmin)).Facts.ShouldBeEmpty();

        // an address the user never gave isn't saved
        var (untyped, refusal) = await ProposeAsync(superAdmin, "propose_company_fact",
            new { fact = "Send site invoices to accounts@studio.test." }, "Remember where site invoices go.");
        untyped.PendingAction.ShouldBeNull();
        refusal["message"]!.GetValue<string>().ShouldContain("didn't give");

        // someone who doesn't manage the settings gets no card
        var (_, _, designAdmin) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Admin, DomainCodes.Design);
        var (none, _) = await ProposeAsync(designAdmin, "propose_company_fact", new { fact = "We use A1 sheets." }, "Remember for everyone: we use A1 sheets.");
        none.PendingAction.ShouldBeNull();
        (await FactsAsync(superAdmin)).Facts.ShouldBeEmpty();
    }
}
