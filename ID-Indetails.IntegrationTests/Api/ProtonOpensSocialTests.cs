using System.Text.Json.Nodes;
using ID_Indetails.api.Business.Social;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Data;
using ID_Indetails.api.DTO.Response.Auth;
using ID_Indetails.api.DTO.Response.Proton;
using ID_Indetails.api.DTO.Response.Social;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Models;
using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Proton.Ui;
using ID_Indetails.api.Services.Social.Abstraction;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;

namespace ID_Indetails.IntegrationTests.Api;

/// <summary>The Proton social media studio with the ad account on, so ads read in from Meta can be opened.</summary>
public sealed class ProtonOpensSocialApiFactory : ProtonSocialApiFactory
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Social:Ads:Enabled", "true");
        builder.UseSetting("Social:Ads:AdAccountId", "333");
        builder.UseSetting("Social:Ads:ReadingEnabled", "false");
    }
}

/// <summary>
/// Proton opens the Social media area's own records for its staff (16 December 2026): a campaign and a post, found by
/// name and opened by id, each read through its own page's endpoint first. Its staff see no projects, and the pages
/// every area has open in their own area. Every test class shares one database, so each test follows its own rows.
/// </summary>
public class ProtonOpensSocialTests : IClassFixture<ProtonOpensSocialApiFactory>
{
    private readonly ProtonOpensSocialApiFactory _api;
    private readonly AuthTestSteps _steps;
    private readonly SocialTestSteps _social;

    public ProtonOpensSocialTests(ProtonOpensSocialApiFactory api)
    {
        _api = api;
        _steps = new AuthTestSteps(api);
        _social = new SocialTestSteps(api, _steps);
        ((MemoryCache)api.Services.GetRequiredService<IMemoryCache>()).Clear();
        api.Meta.Reset();
    }

    private HttpClient Client => _steps.Client;

    private static string Unique(string text) => $"{text} {Guid.NewGuid().ToString("N")[..6]}";

    private async Task<T> OkAsync<T>(Task<HttpResponseMessage> call)
    {
        var response = await call;
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync());
        return await response.ReadAsync<T>();
    }

    /// <summary>One tool call on its own typed question: what the app is told to open, if anything, and the tool's result.</summary>
    private async Task<(ProtonUiCommand? Opened, JsonNode Result)> CallAsync(AuthResponse who, string tool, object input)
    {
        _api.Anthropic.Reset();
        _api.Anthropic.Reply(FakeAnthropic.ToolUse(tool, input), FakeAnthropic.Text("Done."));
        var response = await Client.PostJsonAsync("/api/proton/messages", new { text = "Open it" }, who.AccessToken);
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync());
        var reply = await response.ReadAsync<ProtonReplyResponse>();
        return (reply.UiCommands.SingleOrDefault(), JsonNode.Parse(_api.Anthropic.ToolResults(1).Single()["content"]!.GetValue<string>())!);
    }

    private static string Status(JsonNode result) => result["status"]!.GetValue<string>();

    private async Task<(SocialCampaignResponse Campaign, SocialPostResponse Post)> CampaignAndPostAsync(AuthResponse superAdmin, AuthResponse staff, string name)
    {
        var connection = await OkAsync<SocialConnectionResponse>(Client.PostEmptyAsync("/api/social/connection/check", superAdmin.AccessToken));
        var account = connection.Accounts.Single(a => a is { Platform: SocialPlatform.Facebook, Status: SocialAccountStatus.Ok }).Id;
        var campaign = await OkAsync<SocialCampaignResponse>(Client.PostJsonAsync("/api/social/campaigns", new { name }, staff.AccessToken));
        var post = await OkAsync<SocialPostResponse>(Client.PostJsonAsync("/api/social/posts", new
        {
            caption = $"The courtyard of {name}, full of light at dusk.",
            media = Array.Empty<object>(),
            targets = new object[] { new { accountId = account, placement = "feed" } },
            campaignId = campaign.Id,
        }, staff.AccessToken));
        return (campaign, post);
    }

    /// <summary>The live failure of 16 December 2026: "open the campaign X" and "open the post Y" were refused.</summary>
    [Fact]
    public async Task A_social_media_admin_finds_and_opens_a_campaign_and_a_post_by_name()
    {
        var (superAdmin, staff) = await _social.PeopleAsync();
        var name = Unique("Summer launch");
        var (campaign, post) = await CampaignAndPostAsync(superAdmin, staff, name);

        var (_, found) = await CallAsync(staff, "find", new { text = name, types = new[] { "social_campaign" } });
        Status(found).ShouldBe("ok", found.ToJsonString());
        var match = found["data"]!["matches"]!.AsArray().Single()!;
        (match["type"]!.GetValue<string>(), match["id"]!.GetValue<long>()).ShouldBe(("social_campaign", campaign.Id));

        var (opened, result) = await CallAsync(staff, "open_record", new { type = "social_campaign", id = campaign.Id });
        Status(result).ShouldBe("ok", result.ToJsonString());
        opened.ShouldBe(new ProtonUiCommand(
            ProtonUiCommandType.OpenRecord, name, campaign.Id, DomainCodes.Social, Kind: ProtonRefType.SocialCampaign));

        var (_, posts) = await CallAsync(staff, "find", new { text = "courtyard", types = new[] { "social_post" } });
        posts["data"]!["matches"]!.AsArray().Select(m => m!["id"]!.GetValue<long>()).ShouldContain(post.Id);
        var (shown, _) = await CallAsync(staff, "open_record", new { type = "social_post", id = post.Id });
        (shown!.Type, shown.Kind, shown.Id, shown.Domain).ShouldBe((ProtonUiCommandType.OpenRecord, ProtonRefType.SocialPost, post.Id, DomainCodes.Social));
        shown.Label.ShouldStartWith($"The courtyard of {name}");

        // a post's own windows: the campaign's form, and the boost window, which spends nothing by opening
        (await CallAsync(staff, "open_surface", new { surface = "edit_social_campaign", id = campaign.Id })).Opened!.Surface.ShouldBe(ProtonSurface.EditSocialCampaign);
    }

    [Fact]
    public async Task A_record_of_an_area_the_user_does_not_have_or_that_does_not_exist_opens_nothing()
    {
        var (superAdmin, staff) = await _social.PeopleAsync();
        var (campaign, _) = await CampaignAndPostAsync(superAdmin, staff, Unique("Autumn"));
        var (_, _, designAdmin) = await _steps.InviteAndAcceptAsync(superAdmin, RoleCodes.Admin, DomainCodes.Design);

        var (none, refused) = await CallAsync(designAdmin, "open_record", new { type = "social_campaign", id = campaign.Id });
        none.ShouldBeNull();
        Status(refused).ShouldNotBe("ok");

        var (missing, notFound) = await CallAsync(staff, "open_record", new { type = "social_campaign", id = long.MaxValue });
        missing.ShouldBeNull();
        Status(notFound).ShouldNotBe("ok");

        // the area's staff see no projects: a project id opens nothing for them
        var (project, _) = await CallAsync(staff, "open_record", new { type = "project", id = 1 });
        project.ShouldBeNull();
    }

    [Fact]
    public async Task The_pages_and_windows_every_area_has_open_in_the_social_media_area_for_its_staff()
    {
        var (_, staff) = await _social.PeopleAsync();

        (await CallAsync(staff, "open_page", new { page = "messages" })).Opened.ShouldBe(new ProtonUiCommand(
            ProtonUiCommandType.OpenPage, "messages", Domain: DomainCodes.Social, Page: ProtonPage.Messages));
        (await CallAsync(staff, "open_page", new { page = "notifications" })).Opened!.Domain.ShouldBe(DomainCodes.Social);
        (await CallAsync(staff, "open_page", new { page = "social_settings" })).Opened!.Page.ShouldBe(ProtonPage.SocialSettings);
        (await CallAsync(staff, "open_surface", new { surface = "settings_section", section = "media" })).Opened!.Domain.ShouldBe(DomainCodes.Social);
        (await CallAsync(staff, "open_surface", new { surface = "my_access" })).Opened!.Domain.ShouldBe(DomainCodes.Social);

        // a business's settings section isn't in a service area's settings
        var (finance, refused) = await CallAsync(staff, "open_surface", new { surface = "settings_section", section = "finance" });
        finance.ShouldBeNull();
        Status(refused).ShouldNotBe("ok");
    }

    private const string Ads = "/api/social/ads";

    /// <summary>A lead of an ad form and an enquiry of the website's contact form, each with a name of its own.</summary>
    private async Task<(SocialLead Lead, WebsiteEnquiry Enquiry)> ContactsAsync()
    {
        using var scope = _api.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IdIndetailsDbContext>();
        var key = Guid.NewGuid().ToString("N");
        var lead = new SocialLead
        {
            ExternalId = key, FormId = "form-1", FormName = "Villa enquiries", FullName = Unique("Rania"), Phone = "+961 3 000000", Email = $"{key[..8]}@example.com",
            SentAt = DateTime.UtcNow, ReceivedAt = DateTime.UtcNow, Status = SocialLeadStatus.New,
        };
        var enquiry = new WebsiteEnquiry
        {
            Name = Unique("Karim"), Email = $"{key[8..16]}@example.com", Message = "We would like a house above Batroun.", ReceivedAt = DateTime.UtcNow,
            Status = SocialLeadStatus.New,
        };
        db.SocialLeads.Add(lead);
        db.WebsiteEnquiries.Add(enquiry);
        await db.SaveChangesAsync();
        return (lead, enquiry);
    }

    [Fact]
    public async Task A_lead_and_an_enquiry_are_found_and_opened_by_those_who_hold_their_page_and_by_nobody_else()
    {
        var (superAdmin, staff) = await _social.PeopleAsync();
        var (lead, enquiry) = await ContactsAsync();

        var (_, leads) = await CallAsync(superAdmin, "find", new { text = lead.FullName, types = new[] { "social_lead" } });
        leads["data"]!["matches"]!.AsArray().Select(m => m!["id"]!.GetValue<long>()).ShouldContain(lead.Id);
        var (openedLead, _) = await CallAsync(superAdmin, "open_record", new { type = "social_lead", id = lead.Id });
        openedLead.ShouldBe(new ProtonUiCommand(ProtonUiCommandType.OpenRecord, lead.FullName!, lead.Id, DomainCodes.Social, Kind: ProtonRefType.SocialLead));

        var (_, enquiries) = await CallAsync(staff, "find", new { text = enquiry.Name, types = new[] { "social_enquiry" } });
        enquiries["data"]!["matches"]!.AsArray().Select(m => m!["id"]!.GetValue<long>()).ShouldContain(enquiry.Id);
        var (openedEnquiry, _) = await CallAsync(staff, "open_record", new { type = "social_enquiry", id = enquiry.Id });
        openedEnquiry.ShouldBe(new ProtonUiCommand(ProtonUiCommandType.OpenRecord, enquiry.Name, enquiry.Id, DomainCodes.Social, Kind: ProtonRefType.SocialEnquiry));

        // the area's staff hold the enquiries by default, never the leads
        var (refused, refusal) = await CallAsync(staff, "open_record", new { type = "social_lead", id = lead.Id });
        refused.ShouldBeNull();
        Status(refusal).ShouldNotBe("ok");
        (await CallAsync(superAdmin, "open_record", new { type = "social_lead", id = long.MaxValue })).Opened.ShouldBeNull();
        (await CallAsync(staff, "open_record", new { type = "social_enquiry", id = long.MaxValue })).Opened.ShouldBeNull();
    }

    [Fact]
    public async Task A_library_item_is_found_and_opened_and_a_window_to_make_from_it_opens_only_on_a_ready_picture()
    {
        var (_, staff) = await _social.PeopleAsync();
        var name = Unique("pool").Replace(' ', '-') + ".jpg";
        var waiting = await _social.UploadAsync(staff, name, SocialTestSteps.Jpeg(3000, 2000));

        // still being prepared: it is opened, but Higgsfield makes from a ready picture only
        var (opened, _) = await CallAsync(staff, "open_record", new { type = "social_library_item", id = waiting.Id });
        (opened!.Type, opened.Kind, opened.Id).ShouldBe((ProtonUiCommandType.OpenRecord, ProtonRefType.SocialLibraryItem, waiting.Id));
        var (early, tooEarly) = await CallAsync(staff, "open_surface", new { surface = "make_social_media", id = waiting.Id });
        early.ShouldBeNull();
        Status(tooEarly).ShouldNotBe("ok");

        await _social.PrepareAllAsync();
        var (_, found) = await CallAsync(staff, "find", new { text = waiting.Name, types = new[] { "social_library_item" } });
        found["data"]!["matches"]!.AsArray().Select(m => m!["id"]!.GetValue<long>()).ShouldContain(waiting.Id);
        var (make, _) = await CallAsync(staff, "open_surface", new { surface = "make_social_media", id = waiting.Id });
        (make!.Surface, make.Id, make.Domain).ShouldBe((ProtonSurface.MakeSocialMedia, waiting.Id, DomainCodes.Social));
    }

    [Fact]
    public async Task An_ad_read_in_from_Meta_is_opened_by_whoever_runs_the_ads_and_refused_to_the_areas_staff()
    {
        var (superAdmin, staff) = await _social.PeopleAsync();
        var id = FakeMeta.NewAdId();
        _api.Meta.AdCampaigns[id] = new MetaAdCampaign(id, $"Spring leads {id}", "OUTCOME_LEADS", "ACTIVE", 12m, null, new DateTime(2003, 1, 1, 0, 0, 0, DateTimeKind.Utc), null);
        _api.Meta.AdDays[id] = [new MetaAdDay(new DateOnly(2003, 1, 10), 12.5m, 900, 1400, 30, 0, 2)];
        await using (var scope = _api.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<ISocialAdsReader>().ReadAdsAsync();
        }

        var report = await OkAsync<SocialAdsResponse>(Client.GetAsync($"{Ads}?from=2003-01-01&to=2003-01-31&search={id}", superAdmin.AccessToken));
        var ad = report.Campaigns.ShouldHaveSingleItem();
        var (opened, _) = await CallAsync(superAdmin, "open_record", new { type = "social_ad", id = ad.Id });
        opened.ShouldBe(new ProtonUiCommand(ProtonUiCommandType.OpenRecord, ad.Name, ad.Id, DomainCodes.Social, Kind: ProtonRefType.SocialAd));

        var (refused, refusal) = await CallAsync(staff, "open_record", new { type = "social_ad", id = ad.Id });
        refused.ShouldBeNull();
        Status(refusal).ShouldNotBe("ok");
    }

    [Fact]
    public async Task The_campaign_windows_open_for_the_areas_staff_and_a_campaign_that_is_missing_opens_nothing()
    {
        var (superAdmin, staff) = await _social.PeopleAsync();
        var (campaign, _) = await CampaignAndPostAsync(superAdmin, staff, Unique("Winter"));

        (await CallAsync(staff, "open_surface", new { surface = "new_social_campaign" })).Opened!.Surface.ShouldBe(ProtonSurface.NewSocialCampaign);
        (await CallAsync(staff, "open_surface", new { surface = "social_consent_letter" })).Opened!.Surface.ShouldBe(ProtonSurface.SocialConsentLetter);
        (await CallAsync(staff, "open_surface", new { surface = "bring_website_pictures" })).Opened!.Surface.ShouldBe(ProtonSurface.BringWebsitePictures);

        // a campaign's links to the website, and the bio's when none is named
        var (links, _) = await CallAsync(staff, "open_surface", new { surface = "social_tagged_links", id = campaign.Id });
        (links!.Surface, links.Id).ShouldBe((ProtonSurface.SocialTaggedLinks, campaign.Id));
        var (bio, _) = await CallAsync(staff, "open_surface", new { surface = "social_tagged_links" });
        (bio!.Surface, bio.Id).ShouldBe((ProtonSurface.SocialTaggedLinks, (long?)null));

        var (missing, refusal) = await CallAsync(staff, "open_surface", new { surface = "edit_social_campaign", id = long.MaxValue });
        missing.ShouldBeNull();
        Status(refusal).ShouldNotBe("ok");
    }

    [Fact]
    public async Task The_ad_and_planning_windows_open_for_those_who_hold_their_permission_and_a_boost_only_on_a_post_that_went_out()
    {
        var (superAdmin, staff) = await _social.PeopleAsync();
        var (_, draft) = await CampaignAndPostAsync(superAdmin, staff, Unique("Spring"));

        (await CallAsync(superAdmin, "open_surface", new { surface = "social_ad_caps" })).Opened!.Surface.ShouldBe(ProtonSurface.SocialAdCaps);
        (await CallAsync(superAdmin, "open_surface", new { surface = "plan_social_posts" })).Opened!.Surface.ShouldBe(ProtonSurface.PlanSocialPosts);

        // the area's staff neither run the ads nor plan with Proton by default
        foreach (var surface in new[] { "social_ad_caps", "plan_social_posts" })
        {
            var (none, refusal) = await CallAsync(staff, "open_surface", new { surface });
            none.ShouldBeNull(surface);
            Status(refusal).ShouldNotBe("ok", surface);
        }

        var (noBoost, notYet) = await CallAsync(staff, "open_surface", new { surface = "boost_social_post", id = draft.Id });
        noBoost.ShouldBeNull();
        Status(notYet).ShouldNotBe("ok");

        // a draft has gone nowhere: even someone who runs the ads is told so, and nothing is spent
        var (stillDraft, reason) = await CallAsync(superAdmin, "open_surface", new { surface = "boost_social_post", id = draft.Id });
        stillDraft.ShouldBeNull();
        Status(reason).ShouldNotBe("ok");
        _api.Meta.AdRequests.ShouldBeEmpty();
    }

    [Fact]
    public async Task Project_pictures_are_Designs_to_open_so_the_areas_own_staff_have_no_such_window()
    {
        var (_, staff) = await _social.PeopleAsync();

        var (none, refusal) = await CallAsync(staff, "open_surface", new { surface = "add_project_pictures" });

        none.ShouldBeNull();
        Status(refusal).ShouldNotBe("ok");
    }
}
