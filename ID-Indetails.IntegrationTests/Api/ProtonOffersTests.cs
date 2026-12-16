using System.Net;
using System.Text.Json.Nodes;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Data;
using ID_Indetails.api.DTO.Response.Auth;
using ID_Indetails.api.DTO.Response.Proton;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Models;
using ID_Indetails.api.Proton.Offers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace ID_Indetails.IntegrationTests.Api;

/// <summary>
/// Proton asks before it speaks: an offer shows no figure and calls no model, is made once and remembered, is each
/// person's own, covers only what they may see, and stops when they turn it off.
/// </summary>
public class ProtonOffersTests(ProtonAllActionsApiFactory api) : IClassFixture<ProtonAllActionsApiFactory>
{
    private readonly AuthTestSteps _steps = new(api);
    private HttpClient Client => _steps.Client;
    private ProjectTestSteps Projects => new(_steps);

    private async Task<ProtonOfferItem?> NextAsync(AuthResponse who, long? projectId = null)
    {
        var response = await Client.PostJsonAsync("/api/proton/offers/next", new { projectId }, who.AccessToken);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return (await response.ReadAsync<ProtonOfferResponse>()).Offer;
    }

    private Task<HttpResponseMessage> AnswerAsync(AuthResponse who, long offerId, string answer)
        => Client.PostJsonAsync($"/api/proton/offers/{offerId}/answer", new { answer }, who.AccessToken);

    /// <summary>A project of the person's own whose target date passed 20 days ago: something for Proton to offer.</summary>
    private async Task<(long Id, string Title)> LateProjectAsync(AuthResponse superAdmin, string domain = DomainCodes.Design)
    {
        var project = await Projects.CreateProjectAsync(superAdmin.AccessToken, domain);
        var target = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-20).ToString("yyyy-MM-dd");
        await _steps.ExecuteAsync("UPDATE projects SET start_date = DATE_SUB(@d, INTERVAL 30 DAY), target_date = @d WHERE id = @id", ("@d", target), ("@id", project.Id));
        return (project.Id, project.Title);
    }

    private Task EarlierAsync(AuthResponse who, int minutes)
        => _steps.ExecuteAsync("UPDATE proton_offers SET created_at = DATE_SUB(created_at, INTERVAL @m MINUTE) WHERE user_id = @id", ("@m", minutes), ("@id", who.User.Id));

    private async Task<List<ProtonOffer>> RowsAsync(AuthResponse who)
    {
        await using var scope = api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<IdIndetailsDbContext>();
        return await db.ProtonOffers.AsNoTracking().Where(o => o.UserId == who.User.Id).OrderBy(o => o.Id).ToListAsync();
    }

    private async Task<CurrentUserResponse> MeAsync(AuthResponse who)
        => await (await Client.GetAsync("/api/auth/me", who.AccessToken)).ReadAsync<CurrentUserResponse>();

    [Fact]
    public async Task Proton_asks_once_shows_no_figure_and_calls_no_model()
    {
        api.Anthropic.Reset();
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var late = await LateProjectAsync(superAdmin);

        var offer = (await NextAsync(superAdmin)).ShouldNotBeNull();

        offer.Moment.ShouldBe(ProtonOfferMoment.DayStart);
        offer.Text.ShouldMatch(@"^(One thing|\d+ things) could use a look today(, \d+ of them new)?\. Want me to go through (it|them)\?$");
        offer.Ask.ShouldBe("What needs my attention today?");
        // only a question: no project, no date, no amount
        offer.Text.ShouldNotContain(late.Title);
        api.Anthropic.Requests.ShouldBeEmpty();
        await using (var scope = api.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<IdIndetailsDbContext>();
            (await db.ProtonUsage.CountAsync(u => u.UserId == superAdmin.User.Id)).ShouldBe(0);
        }

        // asked again while it waits (another tab, a reload): the same offer, not a second one
        (await NextAsync(superAdmin)).ShouldNotBeNull().Id.ShouldBe(offer.Id);
        var row = (await RowsAsync(superAdmin)).ShouldHaveSingleItem();
        row.Answer.ShouldBeNull();
        row.Items.Split(',').ShouldContain($"p{late.Id}:project_overdue");

        (await AnswerAsync(superAdmin, offer.Id, "accepted")).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await RowsAsync(superAdmin)).ShouldHaveSingleItem().Answer.ShouldBe(ProtonOfferAnswer.Accepted);
        // the first answer stands
        (await AnswerAsync(superAdmin, offer.Id, "declined")).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await RowsAsync(superAdmin)).ShouldHaveSingleItem().Answer.ShouldBe(ProtonOfferAnswer.Accepted);

        // it doesn't ask twice in a row, and what it offered is told: hours later it still has nothing new to ask
        (await NextAsync(superAdmin)).ShouldBeNull();
        await EarlierAsync(superAdmin, 120);
        (await NextAsync(superAdmin)).ShouldBeNull();

        // "told" is what the stored offer says it covered: without it, the same things would be offered again
        await _steps.ExecuteAsync("UPDATE proton_offers SET items = 'p0:idle' WHERE user_id = @id", ("@id", superAdmin.User.Id));
        (await NextAsync(superAdmin)).ShouldNotBeNull().Id.ShouldNotBe(offer.Id);
    }

    [Fact]
    public async Task The_project_in_front_of_them_is_offered_first_by_name_and_only_once()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var late = await LateProjectAsync(superAdmin);

        var offer = (await NextAsync(superAdmin, late.Id)).ShouldNotBeNull();

        offer.Moment.ShouldBe(ProtonOfferMoment.Page);
        offer.Text.ShouldMatch(@"^(Something|\d+ things) on ");
        offer.Text.ShouldContain(late.Title);
        offer.Ask.ShouldBe($"What needs attention on {late.Title}?");
        var row = (await RowsAsync(superAdmin)).ShouldHaveSingleItem();
        row.ProjectId.ShouldBe(late.Id);
        row.Items.Split(',').ShouldAllBe(i => i.StartsWith($"p{late.Id}:"));

        (await AnswerAsync(superAdmin, offer.Id, "declined")).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        await EarlierAsync(superAdmin, 120);
        // a no is remembered: opening the project again doesn't bring the same question back
        var again = await NextAsync(superAdmin, late.Id);
        (again is null || again.Moment != ProtonOfferMoment.Page).ShouldBeTrue();
        again?.Text.ShouldNotContain(late.Title);
    }

    [Fact]
    public async Task An_offer_nobody_answered_goes_away_as_ignored()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        await LateProjectAsync(superAdmin);
        var offer = (await NextAsync(superAdmin)).ShouldNotBeNull();

        await EarlierAsync(superAdmin, 11);

        (await NextAsync(superAdmin)).ShouldBeNull();
        (await RowsAsync(superAdmin)).ShouldHaveSingleItem().Answer.ShouldBe(ProtonOfferAnswer.Ignored);
        // a late yes still counts: they clicked it as it faded
        (await AnswerAsync(superAdmin, offer.Id, "accepted")).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await RowsAsync(superAdmin)).ShouldHaveSingleItem().Answer.ShouldBe(ProtonOfferAnswer.Accepted);
    }

    [Fact]
    public async Task An_offer_is_its_persons_own_and_covers_only_what_they_may_see()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var (_, _, designAdmin) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Admin, DomainCodes.Design);
        var (_, _, other) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Admin, DomainCodes.Design);
        var site = await LateProjectAsync(superAdmin, DomainCodes.Execution);
        await LateProjectAsync(superAdmin);

        // a site of another business, opened by id: nothing about it is offered or named
        var offer = (await NextAsync(designAdmin, site.Id)).ShouldNotBeNull();
        offer.Moment.ShouldNotBe(ProtonOfferMoment.Page);
        offer.Text.ShouldNotContain(site.Title);
        (await RowsAsync(designAdmin)).ShouldHaveSingleItem().Items.Split(',').ShouldNotContain(i => i.StartsWith($"p{site.Id}:"));

        // someone else can't answer it, and can't tell it exists
        await (await AnswerAsync(other, offer.Id, "accepted")).ShouldFailWithAsync(404, ErrorCodes.NotFound);
        await (await AnswerAsync(superAdmin, offer.Id, "accepted")).ShouldFailWithAsync(404, ErrorCodes.NotFound);
        (await RowsAsync(designAdmin)).ShouldHaveSingleItem().Answer.ShouldBeNull();
        await (await AnswerAsync(designAdmin, long.MaxValue, "accepted")).ShouldFailWithAsync(404, ErrorCodes.NotFound);

        // only yes, not now or ignored are theirs to say
        ((int)(await AnswerAsync(designAdmin, offer.Id, "aloud")).StatusCode).ShouldBe(400);
        ((int)(await AnswerAsync(designAdmin, offer.Id, "maybe")).StatusCode).ShouldBe(400);
        ((int)(await Client.PostJsonAsync("/api/proton/offers/next", new { projectId = 0 }, designAdmin.AccessToken)).StatusCode).ShouldBe(400);

        // without proton:use there is nothing to ask for or answer
        (await Client.PutJsonAsync($"/api/users/{other.User.Id}/permissions",
            new { changes = new[] { new { code = PermissionCodes.ProtonUse, action = "revoke", reason = "test" } } }, superAdmin.AccessToken)).IsSuccessStatusCode.ShouldBeTrue();
        await (await Client.PostJsonAsync("/api/proton/offers/next", new { }, other.AccessToken)).ShouldFailWithAsync(403, ErrorCodes.Forbidden);
        await (await AnswerAsync(other, offer.Id, "accepted")).ShouldFailWithAsync(403, ErrorCodes.Forbidden);
        (await Client.PostJsonAsync("/api/proton/offers/next", new { })).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Turning_offers_off_is_each_persons_own_choice()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var (_, _, admin) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Admin, DomainCodes.Design);
        await LateProjectAsync(superAdmin);
        (await MeAsync(superAdmin)).ProtonSpeaksFirst.ShouldBeTrue();

        var off = await Client.PutJsonAsync("/api/me/proton-offers", new { enabled = false }, superAdmin.AccessToken);
        off.StatusCode.ShouldBe(HttpStatusCode.OK, await off.Content.ReadAsStringAsync());
        (await off.ReadAsync<CurrentUserResponse>()).ProtonSpeaksFirst.ShouldBeFalse();

        (await NextAsync(superAdmin)).ShouldBeNull();
        (await RowsAsync(superAdmin)).ShouldBeEmpty();
        // nobody else's changed
        (await MeAsync(admin)).ProtonSpeaksFirst.ShouldBeTrue();
        (await NextAsync(admin)).ShouldNotBeNull();

        (await Client.PutJsonAsync("/api/me/proton-offers", new { enabled = true }, superAdmin.AccessToken)).IsSuccessStatusCode.ShouldBeTrue();
        (await NextAsync(superAdmin)).ShouldNotBeNull();
    }

    [Fact]
    public async Task Proton_turns_its_offers_off_for_the_person_only_on_their_yes()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        await LateProjectAsync(superAdmin);

        api.Anthropic.Reset();
        api.Anthropic.Reply(FakeAnthropic.ToolUse("propose_my_proton_offers", new { enabled = false }), FakeAnthropic.Text("Here is the change for you to confirm."));
        var asked = await Client.PostJsonAsync("/api/proton/messages", new { text = "Stop offering to tell me things." }, superAdmin.AccessToken);
        asked.IsSuccessStatusCode.ShouldBeTrue(await asked.Content.ReadAsStringAsync());
        var reply = await asked.ReadAsync<ProtonReplyResponse>();
        var card = reply.PendingAction.ShouldNotBeNull();
        card.Preview.Changes.ShouldHaveSingleItem().ShouldSatisfyAllConditions(c => c.Before.ShouldBe("On"), c => c.After.ShouldBe("Off"));

        // proposed, not done
        (await MeAsync(superAdmin)).ProtonSpeaksFirst.ShouldBeTrue();
        var confirmed = await Client.PostJsonAsync($"/api/proton/actions/{card.Id}/confirm", new { reply.ConversationId }, superAdmin.AccessToken);
        confirmed.StatusCode.ShouldBe(HttpStatusCode.OK, await confirmed.Content.ReadAsStringAsync());
        (await MeAsync(superAdmin)).ProtonSpeaksFirst.ShouldBeFalse();
        (await NextAsync(superAdmin)).ShouldBeNull();

        // already off: there is nothing to propose
        api.Anthropic.Reset();
        api.Anthropic.Reply(FakeAnthropic.ToolUse("propose_my_proton_offers", new { enabled = false }), FakeAnthropic.Text("They are already off."));
        var again = await Client.PostJsonAsync("/api/proton/messages", new { text = "Stop offering to tell me things." }, superAdmin.AccessToken);
        (await again.ReadAsync<ProtonReplyResponse>()).PendingAction.ShouldBeNull();
        JsonNode.Parse(api.Anthropic.ToolResults(1).Single()["content"]!.GetValue<string>())!["message"]!.GetValue<string>().ShouldContain("already off");
    }

    [Fact]
    public async Task Old_offers_are_deleted_with_the_daily_clean_up()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        await LateProjectAsync(superAdmin);
        var old = (await NextAsync(superAdmin)).ShouldNotBeNull();
        await EarlierAsync(superAdmin, 91 * 24 * 60);
        var recent = (await NextAsync(superAdmin)).ShouldNotBeNull();

        await using (var scope = api.Services.CreateAsyncScope())
        {
            (await scope.ServiceProvider.GetRequiredService<ProtonOfferService>().DeleteOldAsync(CancellationToken.None)).ShouldBeGreaterThanOrEqualTo(1);
        }

        (await RowsAsync(superAdmin)).ShouldHaveSingleItem().Id.ShouldBe(recent.Id);
        recent.Id.ShouldNotBe(old.Id);
    }
}

/// <summary>With Proton switched off there is nothing to offer, and asking is no error: the app asks on every page.</summary>
public class ProtonOffersSwitchedOffTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    private readonly AuthTestSteps _steps = new(api);

    [Fact]
    public async Task Nothing_is_offered_while_Proton_is_off()
    {
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();

        var response = await _steps.Client.PostJsonAsync("/api/proton/offers/next", new { }, superAdmin.AccessToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        (await response.ReadAsync<ProtonOfferResponse>()).Offer.ShouldBeNull();
    }
}

/// <summary>A voice conversation asks the offer aloud, once, and the note beside the button doesn't ask it again.</summary>
public class ProtonVoiceOfferTests(ProtonVoiceApiFactory api) : IClassFixture<ProtonVoiceApiFactory>
{
    private const string Sdp = "v=0\r\no=- 1 2 IN IP4 127.0.0.1\r\ns=-\r\n";

    private readonly AuthTestSteps _steps = new(api);

    [Fact]
    public async Task The_voice_is_told_to_ask_once_and_tell_nothing_until_a_yes()
    {
        api.Anthropic.Reset();
        api.Voice.Reset();
        var (_, _, superAdmin) = await _steps.ActiveSuperAdminAsync();
        var project = await new ProjectTestSteps(_steps).CreateProjectAsync(superAdmin.AccessToken, DomainCodes.Design);
        var target = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-20).ToString("yyyy-MM-dd");
        await _steps.ExecuteAsync("UPDATE projects SET start_date = DATE_SUB(@d, INTERVAL 30 DAY), target_date = @d WHERE id = @id", ("@d", target), ("@id", project.Id));

        var started = await _steps.Client.PostJsonAsync("/api/proton/voice/sessions", new { sdp = Sdp }, superAdmin.AccessToken);
        started.StatusCode.ShouldBe(HttpStatusCode.OK, await started.Content.ReadAsStringAsync());

        var instructions = api.Voice.Starts.Single(s => s.UserId == superAdmin.User.Id).Instructions;
        instructions.ShouldContain("could use a look today");
        instructions.ShouldContain("What needs my attention today?");
        instructions.ShouldContain("ask before you tell");
        // the question only: what the things are comes from the backend, on a yes
        instructions.ShouldNotContain(project.Title);

        await using var scope = api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<IdIndetailsDbContext>();
        var row = await db.ProtonOffers.AsNoTracking().SingleAsync(o => o.UserId == superAdmin.User.Id);
        row.Answer.ShouldBe(ProtonOfferAnswer.Aloud);
        // asked aloud, so the note doesn't ask the same thing
        var next = await _steps.Client.PostJsonAsync("/api/proton/offers/next", new { }, superAdmin.AccessToken);
        (await next.ReadAsync<ProtonOfferResponse>()).Offer.ShouldBeNull();
    }
}
