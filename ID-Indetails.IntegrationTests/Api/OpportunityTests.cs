using System.Net;
using System.Text.Json.Nodes;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Data;
using ID_Indetails.api.DTO.Response.Auth;
using ID_Indetails.api.DTO.Response.Common;
using ID_Indetails.api.DTO.Response.Notifications;
using ID_Indetails.api.DTO.Response.Opportunities;
using ID_Indetails.api.DTO.Response.Proton;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Models;
using ID_Indetails.api.Proton.Actions;
using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Proton.Ui;
using ID_Indetails.api.Repositories.Opportunities.Abstraction;
using ID_Indetails.api.Services.Common.Abstraction;
using ID_Indetails.api.Services.Notifications.Abstraction;
using ID_Indetails.api.Services.Opportunities.Implementation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace ID_Indetails.IntegrationTests.Api;

/// <summary>
/// The opportunity board (docs/lead-search.md, "Opportunities"): who may use it, one made by hand and from each kind of
/// record, its moves, contact and history, winning it, its reminders and clean-up, and Proton's reading and cards. Every test class shares one
/// database, so each test follows its own rows and the board's figures are compared before and after.
/// </summary>
public class OpportunityTests : IClassFixture<ProtonApiFactory>
{
    private const string Board = "/api/opportunities";

    private readonly ProtonApiFactory _api;
    private readonly AuthTestSteps _steps;

    public OpportunityTests(ProtonApiFactory api)
    {
        _api = api;
        _steps = new AuthTestSteps(api);
    }

    private HttpClient Client => _steps.Client;

    private static string Unique(string text) => $"{text} {Guid.NewGuid().ToString("N")[..6]}";

    private static async Task<T> OkAsync<T>(Task<HttpResponseMessage> call, HttpStatusCode status = HttpStatusCode.OK)
    {
        var response = await call;
        response.StatusCode.ShouldBe(status, await response.Content.ReadAsStringAsync());
        return await response.ReadAsync<T>();
    }

    private async Task<AuthResponse> SuperAdminAsync() => (await _steps.ActiveSuperAdminAsync()).Item3;

    /// <summary>A Design admin given <paramref name="codes"/>, and nothing else of the Leads area.</summary>
    private async Task<AuthResponse> GrantedAsync(AuthResponse superAdmin, params string[] codes)
    {
        var (_, _, person) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Admin, DomainCodes.Design);
        if (codes.Length > 0)
        {
            (await Client.PutJsonAsync($"/api/users/{person.User.Id}/permissions",
                new { changes = codes.Select(code => new { code, action = "grant", reason = "Integration test" }) }, superAdmin.AccessToken))
                .StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        return person;
    }

    private Task<HttpResponseMessage> TryAddAsync(AuthResponse who, object body) => Client.PostJsonAsync(Board, body, who.AccessToken);

    private Task<OpportunityResponse> AddAsync(AuthResponse who, object body) => OkAsync<OpportunityResponse>(TryAddAsync(who, body), HttpStatusCode.Created);

    private Task<OpportunityResponse> ByHandAsync(AuthResponse who, string? organisation = null, string stage = "research")
        => AddAsync(who, new { details = new { name = Unique("Seafront hotel"), organisation = organisation ?? Unique("Marsa Hotels"), source = "referral" }, stage });

    private Task<OpportunityResponse> OfAsync(AuthResponse who, long id) => OkAsync<OpportunityResponse>(Client.GetAsync($"{Board}/{id}", who.AccessToken));

    private Task<HttpResponseMessage> TryMoveAsync(AuthResponse who, long id, object body) => Client.PostJsonAsync($"{Board}/{id}/move", body, who.AccessToken);

    private Task<OpportunityResponse> MoveAsync(AuthResponse who, long id, object body) => OkAsync<OpportunityResponse>(TryMoveAsync(who, id, body));

    private async Task<T> SaveAsync<T>(T row) where T : class
    {
        using var scope = _api.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IdIndetailsDbContext>();
        db.Add(row);
        await db.SaveChangesAsync();
        return row;
    }

    private Task<Lead> LeadAsync(string organisation)
    {
        var key = Guid.NewGuid().ToString("N");
        return SaveAsync(new Lead
        {
            Url = $"https://example.com/{key}", UrlKey = $"example.com/{key}", UrlHash = (key + key)[..64], Organisation = organisation, Market = "SA",
            City = "Jeddah", Service = LeadService.Architecture, Language = "en", Label = LeadLabel.QualifiedExplicit, Score = 80,
            CheckedAt = DateTime.UtcNow, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
        });
    }

    private Task<WebsiteEnquiry> EnquiryAsync(string? source = null) => SaveAsync(new WebsiteEnquiry
    {
        Name = Unique("Karim"), Email = $"{Guid.NewGuid().ToString("N")[..8]}@example.com", Phone = "+961 3 111 111", Source = source,
        Message = "We would like a house above Batroun.", ReceivedAt = DateTime.UtcNow, Status = SocialLeadStatus.New,
    });

    private Task<SocialLead> AdLeadAsync() => SaveAsync(new SocialLead
    {
        ExternalId = Guid.NewGuid().ToString("N"), FormId = "form-1", FormName = "Villa enquiries", FullName = Unique("Rania"), Phone = "+961 3 000 000",
        Email = "rania@example.com", SentAt = DateTime.UtcNow, ReceivedAt = DateTime.UtcNow, Status = SocialLeadStatus.New,
    });

    private static object FromRecord(string name = "The house") => new { name, organisation = "The family" };

    // ---- who may use it ----

    [Fact]
    public async Task Only_super_admins_and_whoever_they_give_it_to_see_the_board_and_only_managers_change_it()
    {
        var superAdmin = await SuperAdminAsync();
        var made = await ByHandAsync(superAdmin);
        var id = made.Summary.Id;
        var viewer = await GrantedAsync(superAdmin, PermissionCodes.OpportunityView);
        var outsider = await GrantedAsync(superAdmin);

        (await OfAsync(viewer, id)).Summary.Name.ShouldBe(made.Summary.Name);
        var body = new { details = new { name = "x", organisation = "y", source = "other" } };
        foreach (var refused in new Func<Task<HttpResponseMessage>>[]
        {
            () => TryAddAsync(viewer, body),
            () => Client.PatchJsonAsync($"{Board}/{id}", new { ownerId = viewer.User.Id }, viewer.AccessToken),
            () => TryMoveAsync(viewer, id, new { stage = "contacted" }),
            () => Client.PostJsonAsync($"{Board}/{id}/notes", new { text = "x" }, viewer.AccessToken),
            () => Client.PutJsonAsync($"{Board}/{id}/contact", new { name = "x" }, viewer.AccessToken),
            () => Client.PostJsonAsync($"{Board}/{id}/win", new { clientId = 1 }, viewer.AccessToken),
            () => Client.DeleteAsync($"{Board}/{id}", viewer.AccessToken),
            () => Client.GetAsync(Board, outsider.AccessToken),
            () => Client.GetAsync($"{Board}/{id}", outsider.AccessToken),
            () => Client.GetAsync($"{Board}/summary", outsider.AccessToken),
            () => Client.GetAsync($"{Board}/owners", outsider.AccessToken),
        })
        {
            (await refused()).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        }

        var owners = await OkAsync<OpportunityOwnersResponse>(Client.GetAsync($"{Board}/owners", viewer.AccessToken));
        owners.Items.ShouldContain(p => p.Id == viewer.User.Id);
        owners.Items.ShouldContain(p => p.Id == superAdmin.User.Id);
        owners.Items.ShouldNotContain(p => p.Id == outsider.User.Id);
    }

    // ---- by hand ----

    [Fact]
    public async Task One_added_by_hand_belongs_to_whoever_added_it_and_its_changes_are_kept_in_its_history()
    {
        var superAdmin = await SuperAdminAsync();
        var viewer = await GrantedAsync(superAdmin, PermissionCodes.OpportunityView);
        var outsider = await GrantedAsync(superAdmin);
        var made = await ByHandAsync(superAdmin);
        var id = made.Summary.Id;
        (made.Summary.Stage, made.Summary.Source, made.Summary.Owner.Id, made.MadeFrom).ShouldBe((OpportunityStage.Research, OpportunitySource.Referral, superAdmin.User.Id, null));

        var changed = await OkAsync<OpportunityResponse>(Client.PatchJsonAsync($"{Board}/{id}", new
        {
            details = new { name = "Seafront hotel, phase 2", organisation = made.Summary.Organisation, market = "sa", source = "partner", introducedBy = "A structural engineer" },
            ownerId = viewer.User.Id,
            nextStep = new { text = "Send the profile", on = "2027-01-05" },
        }, superAdmin.AccessToken));
        (changed.Summary.Name, changed.Summary.Market, changed.Summary.Source, changed.IntroducedBy).ShouldBe(("Seafront hotel, phase 2", "SA", OpportunitySource.Partner, "A structural engineer"));
        (changed.Summary.Owner.Id, changed.Summary.NextStep, changed.Summary.NextStepOn).ShouldBe((viewer.User.Id, "Send the profile", new DateOnly(2027, 1, 5)));
        changed.History.Select(e => e.Kind).ShouldBe([OpportunityEventKind.NextStep, OpportunityEventKind.Owner, OpportunityEventKind.Created]);
        changed.History[0].Text.ShouldBe("Send the profile (by 2027-01-05)");

        // a part left out is unchanged; an empty next step clears it
        var cleared = await OkAsync<OpportunityResponse>(Client.PatchJsonAsync($"{Board}/{id}", new { nextStep = new { text = "" } }, superAdmin.AccessToken));
        (cleared.Summary.Name, cleared.Summary.NextStep, cleared.Summary.NextStepOn).ShouldBe(("Seafront hotel, phase 2", null, null));

        // someone who can't see the board can't own one, and a record's source is never typed
        await (await Client.PatchJsonAsync($"{Board}/{id}", new { ownerId = outsider.User.Id }, superAdmin.AccessToken)).ShouldFailWithAsync(400, ErrorCodes.ValidationFailed);
        await (await TryAddAsync(superAdmin, new { details = new { name = "x", organisation = "y", source = "enquiry" } })).ShouldFailWithAsync(400, ErrorCodes.ValidationFailed);
        await (await TryAddAsync(superAdmin, new { details = new { name = "x", organisation = "y" } })).ShouldFailWithAsync(400, ErrorCodes.ValidationFailed);
    }

    [Fact]
    public async Task Another_open_one_for_the_same_company_is_pointed_out_and_not_refused()
    {
        var superAdmin = await SuperAdminAsync();
        var company = Unique("Marsa Hotels");
        var first = await ByHandAsync(superAdmin, company);
        var second = await ByHandAsync(superAdmin, company.ToUpperInvariant());
        second.SameCompany.Select(s => s.Id).ShouldBe([first.Summary.Id]);

        await MoveAsync(superAdmin, first.Summary.Id, new { stage = "lost", lostReason = "price" });
        (await OfAsync(superAdmin, second.Summary.Id)).SameCompany.ShouldBeEmpty();
    }

    // ---- moves, contact and notes ----

    [Fact]
    public async Task It_moves_through_the_stages_is_lost_with_a_reason_and_can_be_opened_again()
    {
        var superAdmin = await SuperAdminAsync();
        var id = (await ByHandAsync(superAdmin)).Summary.Id;
        var contacted = await MoveAsync(superAdmin, id, new { stage = "contacted", note = "Called the owner.", nextStep = new { text = "Meet on site", on = "2020-01-01" } });
        (contacted.Summary.Stage, contacted.Summary.NextStep, contacted.Summary.Late).ShouldBe((OpportunityStage.Contacted, "Meet on site", true));
        contacted.History.Single(e => e.Kind == OpportunityEventKind.Moved).Text.ShouldBe("Called the owner.");

        await (await TryMoveAsync(superAdmin, id, new { stage = "contacted" })).ShouldFailWithAsync(422, ErrorCodes.OpportunityMoveRefused);
        await (await TryMoveAsync(superAdmin, id, new { stage = "won" })).ShouldFailWithAsync(422, ErrorCodes.OpportunityMoveRefused);
        await (await TryMoveAsync(superAdmin, id, new { stage = "lost" })).ShouldFailWithAsync(400, ErrorCodes.ValidationFailed);

        var lost = await MoveAsync(superAdmin, id, new { stage = "lost", lostReason = "architect_appointed" });
        (lost.Summary.LostReason, lost.Summary.NextStep, lost.Summary.Late).ShouldBe((OpportunityLostReason.ArchitectAppointed, null, false));
        lost.Summary.ClosedAt.ShouldNotBeNull();
        await (await Client.PatchJsonAsync($"{Board}/{id}", new { nextStep = new { text = "Call again" } }, superAdmin.AccessToken))
            .ShouldFailWithAsync(422, ErrorCodes.OpportunityClosed);

        var open = await MoveAsync(superAdmin, id, new { stage = "meeting" });
        (open.Summary.Stage, open.Summary.LostReason, open.Summary.ClosedAt).ShouldBe((OpportunityStage.Meeting, null, null));
    }

    [Fact]
    public async Task A_persons_details_wait_until_someone_was_contacted_and_can_always_be_taken_off()
    {
        var superAdmin = await SuperAdminAsync();
        var id = (await ByHandAsync(superAdmin)).Summary.Id;
        var contact = new { name = "Rania", role = "Owner", email = "rania@example.com", phone = "+961 3 000 000" };

        await (await Client.PutJsonAsync($"{Board}/{id}/contact", contact, superAdmin.AccessToken)).ShouldFailWithAsync(422, ErrorCodes.OpportunityContactTooEarly);
        await (await Client.PostJsonAsync($"{Board}/{id}/notes", new { text = "Rang them.", contactMade = true }, superAdmin.AccessToken))
            .ShouldFailWithAsync(422, ErrorCodes.OpportunityContactTooEarly);
        (await OkAsync<OpportunityResponse>(Client.PostJsonAsync($"{Board}/{id}/notes", new { text = "Looks serious." }, superAdmin.AccessToken)))
            .History[0].Kind.ShouldBe(OpportunityEventKind.Note);

        await MoveAsync(superAdmin, id, new { stage = "contacted" });
        var kept = await OkAsync<OpportunityResponse>(Client.PutJsonAsync($"{Board}/{id}/contact", contact, superAdmin.AccessToken));
        kept.Contact.ShouldBe(new OpportunityContactResponse("Rania", "Owner", "rania@example.com", "+961 3 000 000", null));

        await MoveAsync(superAdmin, id, new { stage = "research" });
        (await OkAsync<OpportunityResponse>(Client.PutJsonAsync($"{Board}/{id}/contact", new { }, superAdmin.AccessToken))).Contact.ShouldBeNull();
    }

    [Fact]
    public async Task One_lost_straight_from_research_keeps_nobodys_details()
    {
        var superAdmin = await SuperAdminAsync();
        var id = (await ByHandAsync(superAdmin)).Summary.Id;
        var contact = new { name = "Rania", email = "rania@example.com" };

        (await MoveAsync(superAdmin, id, new { stage = "lost", lostReason = "cancelled" })).CanKeepContact.ShouldBeFalse();
        await (await Client.PutJsonAsync($"{Board}/{id}/contact", contact, superAdmin.AccessToken)).ShouldFailWithAsync(422, ErrorCodes.OpportunityContactTooEarly);

        await MoveAsync(superAdmin, id, new { stage = "contacted" });
        (await MoveAsync(superAdmin, id, new { stage = "lost", lostReason = "no_reply" })).CanKeepContact.ShouldBeTrue();
        (await OkAsync<OpportunityResponse>(Client.PutJsonAsync($"{Board}/{id}/contact", contact, superAdmin.AccessToken))).Contact!.Name.ShouldBe("Rania");
    }

    // ---- from a record ----

    [Fact]
    public async Task One_made_from_a_lead_shortlists_it_and_a_lead_makes_only_one()
    {
        var superAdmin = await SuperAdminAsync();
        var lead = await LeadAsync(Unique("Municipality"));
        var manager = await GrantedAsync(superAdmin, PermissionCodes.OpportunityView, PermissionCodes.OpportunityManage);
        (await TryAddAsync(manager, new { details = FromRecord(), leadId = lead.Id })).StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        var made = await AddAsync(superAdmin, new { details = FromRecord(), leadId = lead.Id });
        (made.Summary.Source, made.MadeFrom, made.Contact).ShouldBe((OpportunitySource.LeadSearch, new OpportunityOriginResponse(OpportunitySource.LeadSearch, lead.Id), null));
        using (var scope = _api.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<IdIndetailsDbContext>();
            var shortlisted = await db.Leads.AsNoTracking().SingleAsync(l => l.Id == lead.Id);
            (shortlisted.Status, shortlisted.DecidedById).ShouldBe((LeadStatus.Shortlisted, (long?)superAdmin.User.Id));
        }

        await (await TryAddAsync(superAdmin, new { details = FromRecord(), leadId = lead.Id })).ShouldFailWithAsync(409, ErrorCodes.OpportunityExists);
        await MoveAsync(superAdmin, made.Summary.Id, new { stage = "lost", lostReason = "other" });
        var ofLead = await OkAsync<OpportunitiesResponse>(Client.GetAsync($"{Board}?leadId={lead.Id}", superAdmin.AccessToken));
        ofLead.Items.Single().Id.ShouldBe(made.Summary.Id, "the one made from a lead is found though it is closed");

        // someone without Lead Search sees where it came from, but not which lead
        var seen = await OfAsync(manager, made.Summary.Id);
        (seen.Summary.Source, seen.MadeFrom).ShouldBe((OpportunitySource.LeadSearch, null));
        (await TryAddAsync(superAdmin, new { details = FromRecord(), leadId = long.MaxValue })).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task One_made_from_an_enquiry_or_an_ad_lead_keeps_their_contact_and_winning_it_marks_them()
    {
        var superAdmin = await SuperAdminAsync();
        var manager = await GrantedAsync(superAdmin, PermissionCodes.OpportunityView, PermissionCodes.OpportunityManage);
        var (enquiry, adLead) = (await EnquiryAsync("instagram"), await AdLeadAsync());
        (await TryAddAsync(manager, new { details = FromRecord(), websiteEnquiryId = enquiry.Id })).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await TryAddAsync(manager, new { details = FromRecord(), socialLeadId = adLead.Id })).StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        var fromEnquiry = await AddAsync(superAdmin, new { details = FromRecord(), websiteEnquiryId = enquiry.Id });
        fromEnquiry.Contact.ShouldBe(new OpportunityContactResponse(enquiry.Name, null, enquiry.Email, enquiry.Phone, null));
        fromEnquiry.CanKeepContact.ShouldBeTrue();
        var fromAd = await AddAsync(superAdmin, new { details = FromRecord(), socialLeadId = adLead.Id });
        fromAd.Contact.ShouldBe(new OpportunityContactResponse(adLead.FullName, null, adLead.Email, adLead.Phone, null));

        var projects = new ProjectTestSteps(_steps);
        foreach (var (made, source) in new[] { (fromEnquiry, ClientSource.Instagram), (fromAd, ClientSource.LeadAd) })
        {
            var client = await projects.CreateClientAsync(superAdmin.AccessToken, DomainCodes.Design);
            var won = await OkAsync<OpportunityResponse>(Client.PostJsonAsync($"{Board}/{made.Summary.Id}/win", new { clientId = client.Id }, superAdmin.AccessToken));
            (won.Summary.Stage, won.Client?.Id).ShouldBe((OpportunityStage.Won, (long?)client.Id));

            using var scope = _api.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<IdIndetailsDbContext>();
            (await db.Clients.AsNoTracking().SingleAsync(c => c.Id == client.Id)).Source.ShouldBe(source);
            var marked = source == ClientSource.LeadAd
                ? await db.SocialLeads.AsNoTracking().Where(l => l.Id == adLead.Id).Select(l => new { l.Status, l.ClientId, l.HandledById }).SingleAsync()
                : await db.WebsiteEnquiries.AsNoTracking().Where(e => e.Id == enquiry.Id).Select(e => new { e.Status, e.ClientId, e.HandledById }).SingleAsync();
            (marked.Status, marked.ClientId, marked.HandledById).ShouldBe((SocialLeadStatus.BecameClient, (long?)client.Id, (long?)superAdmin.User.Id));
        }

        // enquiries are deleted after a year: the opportunity stays, without the link
        using (var scope = _api.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<IdIndetailsDbContext>();
            await db.WebsiteEnquiries.Where(e => e.Id == enquiry.Id).ExecuteDeleteAsync();
        }

        var after = await OfAsync(superAdmin, fromEnquiry.Summary.Id);
        (after.Summary.Source, after.MadeFrom).ShouldBe((OpportunitySource.Enquiry, null));
    }

    // ---- winning and deleting ----

    [Fact]
    public async Task It_is_won_only_with_a_client_the_winner_can_see_and_opening_it_again_lets_go_of_the_client()
    {
        var superAdmin = await SuperAdminAsync();
        var projects = new ProjectTestSteps(_steps);
        var theirs = await projects.CreateClientAsync(superAdmin.AccessToken, DomainCodes.Design);
        var elsewhere = await projects.CreateClientAsync(superAdmin.AccessToken, DomainCodes.Execution);
        var manager = await GrantedAsync(superAdmin, PermissionCodes.OpportunityView, PermissionCodes.OpportunityManage);
        var id = (await ByHandAsync(superAdmin)).Summary.Id;
        Task<HttpResponseMessage> WinAsync(AuthResponse who, long clientId) => Client.PostJsonAsync($"{Board}/{id}/win", new { clientId }, who.AccessToken);

        await (await WinAsync(manager, elsewhere.Id)).ShouldFailWithAsync(400, ErrorCodes.ValidationFailed);
        await (await WinAsync(manager, long.MaxValue)).ShouldFailWithAsync(400, ErrorCodes.ValidationFailed);
        (await OkAsync<OpportunityResponse>(WinAsync(manager, theirs.Id))).Client!.Id.ShouldBe(theirs.Id);
        await (await WinAsync(manager, theirs.Id)).ShouldFailWithAsync(422, ErrorCodes.OpportunityMoveRefused);

        (await MoveAsync(manager, id, new { stage = "proposal" })).Client.ShouldBeNull();
        (await OkAsync<OpportunityResponse>(WinAsync(superAdmin, elsewhere.Id))).Client!.Id.ShouldBe(elsewhere.Id);
        (await OfAsync(manager, id)).Client.ShouldBe(new OpportunityClientResponse(null, null), "a client of a business they can't see isn't named");
    }

    [Fact]
    public async Task Deleting_one_takes_its_history_and_leaves_the_lead_it_was_made_from()
    {
        var superAdmin = await SuperAdminAsync();
        var lead = await LeadAsync(Unique("Municipality"));
        var id = (await AddAsync(superAdmin, new { details = FromRecord(), leadId = lead.Id })).Summary.Id;
        (await Client.DeleteAsync($"{Board}/{id}", superAdmin.AccessToken)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await Client.GetAsync($"{Board}/{id}", superAdmin.AccessToken)).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        using var scope = _api.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IdIndetailsDbContext>();
        (await db.OpportunityEvents.AnyAsync(e => e.OpportunityId == id)).ShouldBeFalse();
        (await db.Leads.AnyAsync(l => l.Id == lead.Id)).ShouldBeTrue();
    }

    // ---- the list and its figures ----

    [Fact]
    public async Task The_board_lists_open_ones_by_their_next_step_and_counts_what_reached_each_stage()
    {
        var superAdmin = await SuperAdminAsync();
        Task<OpportunitySummaryResponse> SummaryAsync() => OkAsync<OpportunitySummaryResponse>(Client.GetAsync($"{Board}/summary", superAdmin.AccessToken));
        Task<OpportunitiesResponse> ListAsync(string filters) => OkAsync<OpportunitiesResponse>(Client.GetAsync($"{Board}?{filters}", superAdmin.AccessToken));
        var before = await SummaryAsync();
        var company = Unique("Cedar");

        var (none, later, late, lost) = (await ByHandAsync(superAdmin, company), await ByHandAsync(superAdmin, company), await ByHandAsync(superAdmin, company), await ByHandAsync(superAdmin, company));
        await OkAsync<OpportunityResponse>(Client.PatchJsonAsync($"{Board}/{later.Summary.Id}", new { nextStep = new { text = "Meet", on = "2999-01-01" } }, superAdmin.AccessToken));
        await MoveAsync(superAdmin, late.Summary.Id, new { stage = "contacted", nextStep = new { text = "Call", on = "2020-01-01" } });
        await MoveAsync(superAdmin, lost.Summary.Id, new { stage = "contacted" });
        await MoveAsync(superAdmin, lost.Summary.Id, new { stage = "lost", lostReason = "no_reply" });

        var search = $"search={Uri.EscapeDataString(company)}";
        (await ListAsync(search)).Items.Select(o => o.Id).ShouldBe([late.Summary.Id, later.Summary.Id, none.Summary.Id]);
        (await ListAsync($"{search}&late=true")).Items.Select(o => o.Id).ShouldBe([late.Summary.Id]);
        (await ListAsync($"{search}&withoutNextStep=true")).Items.Select(o => o.Id).ShouldBe([none.Summary.Id]);
        (await ListAsync($"{search}&show=closed")).Items.Select(o => o.Id).ShouldBe([lost.Summary.Id]);
        (await ListAsync($"{search}&stage=lost")).Total.ShouldBe(1);
        (await ListAsync($"{search}&show=all")).Total.ShouldBe(4);
        (await ListAsync($"{search}&source=partner")).Total.ShouldBe(0);
        (await ListAsync($"{search}&ownerId={superAdmin.User.Id}")).Total.ShouldBe(3);

        // other classes may add their own meanwhile, so the figures grew by at least this test's
        var after = await SummaryAsync();
        (after.ReachedThisMonth.Research - before.ReachedThisMonth.Research).ShouldBeGreaterThanOrEqualTo(4);
        (after.ReachedThisMonth.Contacted - before.ReachedThisMonth.Contacted).ShouldBeGreaterThanOrEqualTo(2);
        (after.Open.Research - before.Open.Research).ShouldBeGreaterThanOrEqualTo(2);
        (after.Late - before.Late).ShouldBeGreaterThanOrEqualTo(1);
    }

    // ---- on its own ----

    /// <summary>The board's own work at a time of the test's choosing, then saved as the scheduled check saves it.</summary>
    private async Task UpkeepAsync(DateTime now, Func<OpportunityUpkeep, Task> work)
    {
        using var scope = _api.Services.CreateScope();
        var services = scope.ServiceProvider;
        await work(new OpportunityUpkeep(services.GetRequiredService<IOpportunityRepository>(), services.GetRequiredService<INotificationSender>(),
            new ClockAt(services.GetRequiredService<IClock>(), now)));
        await services.GetRequiredService<IdIndetailsDbContext>().SaveChangesAsync();
    }

    private async Task<List<NotificationResponse>> RemindersAsync(AuthResponse who)
        => (await OkAsync<PagedResponse<NotificationResponse>>(Client.GetAsync("/api/notifications?pageSize=100", who.AccessToken)))
            .Items.Where(n => n.Kind == NotificationKinds.OpportunityStepDue).ToList();

    [Fact]
    public async Task Its_owner_is_reminded_once_on_the_morning_a_next_step_is_due()
    {
        var superAdmin = await SuperAdminAsync();
        var clock = _api.Services.GetRequiredService<IClock>();
        // days nobody else's opportunity uses
        var day = new DateOnly(2040, 1, 1).AddDays(Random.Shared.Next(0, 20_000));
        DateTime At(DateOnly on, int hour) => clock.FromCompanyTime(on, hour * 60);
        Task DueAsync(long id, DateOnly on) => OkAsync<OpportunityResponse>(
            Client.PatchJsonAsync($"{Board}/{id}", new { nextStep = new { text = "Send the profile", on } }, superAdmin.AccessToken));

        var due = await ByHandAsync(superAdmin);
        await DueAsync(due.Summary.Id, day);
        var lost = await ByHandAsync(superAdmin);
        await DueAsync(lost.Summary.Id, day);
        await MoveAsync(superAdmin, lost.Summary.Id, new { stage = "lost", lostReason = "cancelled" });

        await UpkeepAsync(At(day, 8), u => u.RemindAsync());
        (await RemindersAsync(superAdmin)).ShouldBeEmpty();

        await UpkeepAsync(At(day, 9), u => u.RemindAsync());
        await UpkeepAsync(At(day, 15), u => u.RemindAsync());
        var reminder = (await RemindersAsync(superAdmin)).ShouldHaveSingleItem();
        reminder.SubjectType.ShouldBe("opportunity");
        reminder.SubjectId.ShouldBe(due.Summary.Id);
        var payload = reminder.Payload.ShouldNotBeNull();
        payload.GetProperty("name").GetString().ShouldBe(due.Summary.Name);
        payload.GetProperty("organisation").GetString().ShouldBe(due.Summary.Organisation);
        payload.GetProperty("step").GetString().ShouldBe("Send the profile");

        // late is the board's to say; moved to another day, it is reminded of again
        await UpkeepAsync(At(day.AddDays(1), 9), u => u.RemindAsync());
        (await RemindersAsync(superAdmin)).Count.ShouldBe(1);
        await DueAsync(due.Summary.Id, day.AddDays(2));
        await UpkeepAsync(At(day.AddDays(2), 9), u => u.RemindAsync());
        (await RemindersAsync(superAdmin)).Count.ShouldBe(2);
    }

    [Fact]
    public async Task An_owner_who_can_no_longer_see_the_board_is_not_reminded()
    {
        var superAdmin = await SuperAdminAsync();
        var owner = await GrantedAsync(superAdmin, PermissionCodes.OpportunityView, PermissionCodes.OpportunityManage);
        var day = new DateOnly(2040, 1, 1).AddDays(Random.Shared.Next(0, 20_000));
        var id = (await ByHandAsync(owner)).Summary.Id;
        await OkAsync<OpportunityResponse>(Client.PatchJsonAsync($"{Board}/{id}", new { nextStep = new { text = "Call", on = day } }, owner.AccessToken));
        (await Client.PutJsonAsync($"/api/users/{owner.User.Id}/permissions", new
        {
            changes = new[] { PermissionCodes.OpportunityManage, PermissionCodes.OpportunityView }.Select(code => new { code, action = "reset", reason = "Integration test" }),
        }, superAdmin.AccessToken)).StatusCode.ShouldBe(HttpStatusCode.OK);

        await UpkeepAsync(_api.Services.GetRequiredService<IClock>().FromCompanyTime(day, 9 * 60), u => u.RemindAsync());

        using var scope = _api.Services.CreateScope();
        (await scope.ServiceProvider.GetRequiredService<IdIndetailsDbContext>().Notifications
            .AnyAsync(n => n.Kind == NotificationKinds.OpportunityStepDue && n.SubjectId == id)).ShouldBeFalse();
    }

    [Fact]
    public async Task A_lost_ones_contact_is_deleted_twelve_months_later_and_the_rest_stays()
    {
        var superAdmin = await SuperAdminAsync();
        async Task<long> ClosedAsync(DateTime closedAt, bool lost)
        {
            var id = (await ByHandAsync(superAdmin, stage: "contacted")).Summary.Id;
            await OkAsync<OpportunityResponse>(Client.PutJsonAsync($"{Board}/{id}/contact", new { name = "Rania", phone = "+961 3 000 000" }, superAdmin.AccessToken));
            if (lost) await MoveAsync(superAdmin, id, new { stage = "lost", lostReason = "no_reply", note = "They never answered." });
            using var scope = _api.Services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<IdIndetailsDbContext>().Opportunities.Where(o => o.Id == id)
                .ExecuteUpdateAsync(o => o.SetProperty(x => x.ClosedAt, lost ? closedAt : null));
            return id;
        }

        var now = DateTime.UtcNow;
        var old = await ClosedAsync(now.AddMonths(-12).AddDays(-1), lost: true);
        var recent = await ClosedAsync(now.AddMonths(-12).AddDays(1), lost: true);
        var open = await ClosedAsync(now, lost: false);
        var clock = _api.Services.GetRequiredService<IClock>();
        (await OfAsync(superAdmin, recent)).Contact!.DeletedOn.ShouldBe(clock.ToCompanyDate(now.AddMonths(-12).AddDays(1).AddMonths(12)));
        (await OfAsync(superAdmin, open)).Contact!.DeletedOn.ShouldBeNull();

        await UpkeepAsync(now, async u => (await u.DeleteOldContactsAsync()).ShouldBeGreaterThanOrEqualTo(1));

        var kept = await OfAsync(superAdmin, old);
        kept.Contact.ShouldBeNull();
        kept.Summary.Stage.ShouldBe(OpportunityStage.Lost);
        kept.History.ShouldContain(e => e.Text != null && e.Text.Contains("They never answered."));
        (await OfAsync(superAdmin, recent)).Contact!.Phone.ShouldBe("+961 3 000 000");
        (await OfAsync(superAdmin, open)).Contact!.Name.ShouldBe("Rania");
    }

    /// <summary>The company's clock, stopped at one instant.</summary>
    private sealed class ClockAt(IClock company, DateTime now) : IClock
    {
        public DateTime UtcNow => now;
        public DateOnly CompanyToday => company.ToCompanyDate(now);
        public DateOnly ToCompanyDate(DateTime utc) => company.ToCompanyDate(utc);
        public DateTime ToCompanyTime(DateTime utc) => company.ToCompanyTime(utc);
        public DateTime CompanyDayStartUtc(DateOnly day) => company.CompanyDayStartUtc(day);
        public DateTime FromCompanyTime(DateOnly day, int minutes) => company.FromCompanyTime(day, minutes);
    }

    // ---- Proton ----

    private async Task<(ProtonReplyResponse Reply, JsonNode Result)> AskAsync(
        AuthResponse who, string tool, object input, string said = "Please make that change.", string answer = "Here it is.")
    {
        _api.Anthropic.Reset();
        _api.Anthropic.Reply(FakeAnthropic.ToolUse(tool, input), FakeAnthropic.Text(answer));
        var reply = await OkAsync<ProtonReplyResponse>(Client.PostJsonAsync("/api/proton/messages", new { text = said }, who.AccessToken));
        return (reply, JsonNode.Parse(_api.Anthropic.ToolResults(1).Single()["content"]!.GetValue<string>())!);
    }

    private Task<HttpResponseMessage> ConfirmAsync(AuthResponse who, ProtonReplyResponse reply)
        => Client.PostJsonAsync($"/api/proton/actions/{reply.PendingAction.ShouldNotBeNull().Id}/confirm", new { reply.ConversationId }, who.AccessToken);

    [Fact]
    public async Task Proton_reads_the_board_without_a_contacts_email_or_phone_and_not_for_an_outsider()
    {
        var superAdmin = await SuperAdminAsync();
        var enquiry = await EnquiryAsync();
        var made = await AddAsync(superAdmin, new { details = FromRecord(Unique("House above Batroun")), websiteEnquiryId = enquiry.Id });

        var (one, detail) = await AskAsync(superAdmin, "get_opportunities", new { opportunity_id = made.Summary.Id }, "How is that house going?",
            $"{made.Summary.Name} is still at research.");
        detail["status"]!.GetValue<string>().ShouldBe("ok", detail.ToJsonString());
        detail["data"]!["contact"]!["name"]!.GetValue<string>().ShouldBe(enquiry.Name);
        detail["data"]!["contact"]!["contact_details"]!.GetValue<string>().ShouldBe("email and phone on file, on its page");
        var (_, list) = await AskAsync(superAdmin, "get_opportunities", new { search = made.Summary.Name }, "What are we trying to win?");
        list["data"]!["count"]!.GetValue<int>().ShouldBe(1);
        foreach (var text in new[] { detail.ToJsonString(), list.ToJsonString() })
        {
            text.ShouldNotContain(enquiry.Email);
            text.ShouldNotContain("111 111");
        }

        // an answer links the records it names
        one.Refs.ShouldContain(r => r.Type == ProtonRefType.Opportunity && r.Id == made.Summary.Id);
        var outsider = await GrantedAsync(superAdmin, PermissionCodes.ProtonUse);
        (await AskAsync(outsider, "get_opportunities", new { }, "What are we trying to win?")).Result["status"]!.GetValue<string>().ShouldBe("forbidden");
    }

    [Fact]
    public async Task Proton_adds_moves_changes_and_notes_one_through_cards_that_refuse_a_changed_opportunity()
    {
        var superAdmin = await SuperAdminAsync();
        var lead = await LeadAsync(Unique("Municipality of Byblos"));

        var (add, _) = await AskAsync(superAdmin, "propose_opportunity", new { name = "Town library", lead_id = lead.Id, next_step = "Read the brief", next_step_by = "2027-01-05" });
        add.PendingAction!.Preview.Changes.ShouldContain(new ProtonChange("Company", null, lead.Organisation!));
        add.PendingAction.Preview.Changes.ShouldContain(new ProtonChange("Where", null, "Jeddah, SA"));
        (await OkAsync<OpportunitiesResponse>(Client.GetAsync($"{Board}?leadId={lead.Id}", superAdmin.AccessToken))).Total.ShouldBe(0, "nothing changes before the yes");
        (await ConfirmAsync(superAdmin, add)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var id = (await OkAsync<OpportunitiesResponse>(Client.GetAsync($"{Board}?leadId={lead.Id}", superAdmin.AccessToken))).Items.Single().Id;
        (await AskAsync(superAdmin, "propose_opportunity", new { name = "Town library", lead_id = lead.Id })).Result["status"]!.GetValue<string>().ShouldNotBe("proposed");

        var (move, _) = await AskAsync(superAdmin, "propose_opportunity_move", new { opportunity_id = id, stage = "contacted", note = "Rang the mayor's office." });
        move.PendingAction!.Preview.Changes.ShouldContain(new ProtonChange("Stage", "research", "contacted"));
        (await ConfirmAsync(superAdmin, move)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var (change, _) = await AskAsync(superAdmin, "propose_opportunity_change", new { opportunity_id = id, next_step = "Meet them", next_step_by = "2027-01-12" });
        (await ConfirmAsync(superAdmin, change)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var (note, _) = await AskAsync(superAdmin, "propose_opportunity_note", new { opportunity_id = id, text = "They want a green roof.", contact_made = true });
        (await ConfirmAsync(superAdmin, note)).StatusCode.ShouldBe(HttpStatusCode.OK);

        var now = await OfAsync(superAdmin, id);
        (now.Summary.Stage, now.Summary.NextStep, now.Summary.NextStepOn).ShouldBe((OpportunityStage.Contacted, "Meet them", new DateOnly(2027, 1, 12)));
        now.History.Select(e => e.Kind).ShouldBe([OpportunityEventKind.ContactMade, OpportunityEventKind.NextStep, OpportunityEventKind.Moved, OpportunityEventKind.Created]);

        // a card proposed before someone else moved it is refused, and winning is never a card
        var (stale, _) = await AskAsync(superAdmin, "propose_opportunity_move", new { opportunity_id = id, stage = "proposal" });
        await MoveAsync(superAdmin, id, new { stage = "meeting" });
        await (await ConfirmAsync(superAdmin, stale)).ShouldFailWithAsync(422, ErrorCodes.ProtonActionStale);
        (await AskAsync(superAdmin, "propose_opportunity_move", new { opportunity_id = id, stage = "won" })).Result["status"]!.GetValue<string>().ShouldNotBe("proposed");

        var viewer = await GrantedAsync(superAdmin, PermissionCodes.ProtonUse, PermissionCodes.OpportunityView);
        (await AskAsync(viewer, "propose_opportunity_move", new { opportunity_id = id, stage = "proposal" })).Result["status"]!.GetValue<string>().ShouldBe("forbidden");
    }
}
