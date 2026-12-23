using ID_Indetails.api.DTO.Request.Social;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Proton.Actions;
using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Proton.Ui;
using static ID_Indetails.UnitTests.Proton.ResultPlaces.ResultPlaces;

namespace ID_Indetails.UnitTests.Proton.ResultPlaces;

/// <summary>
/// Social media: a service area with no business domain, so every result opens a page of the area (never open_record,
/// which social admins may not hold): drafts and submitted posts on the posts page, campaigns on the campaigns page,
/// media on the library, boosts on the ads page, scheduled posts on the calendar.
/// </summary>
public sealed class SocialResultPlaceCases : IResultPlaceCases
{
    private static readonly SocialDraftSpec Draft = new("A new villa", null, [], [], null);

    private static ProtonResultPlace Posts => ProtonResultPlace.OnPage(ProtonPage.SocialPosts);

    private static ProtonResultPlace Campaigns => ProtonResultPlace.OnPage(ProtonPage.SocialCampaigns);

    // a post or campaign that is still there: its list, pointing at it
    private static ProtonResultPlace PostAt(long id) => ProtonResultPlace.OnPage(ProtonPage.SocialPosts, spot: ProtonSpot.PostsList, rowId: id);

    private static ProtonResultPlace CampaignAt(long id) => ProtonResultPlace.OnPage(ProtonPage.SocialCampaigns, spot: ProtonSpot.CampaignsList, rowId: id);

    private static ProtonResultPlace Library => ProtonResultPlace.OnPage(ProtonPage.SocialLibrary);

    private static ProtonResultPlace Ads => ProtonResultPlace.OnPage(ProtonPage.SocialAds);

    private static SocialContactArgs Contact(ProtonSocialContact kind)
        => new(kind, 5, SocialLeadStatus.Contacted, null, null, new SocialContactState(SocialLeadStatus.New, null, null));

    public IEnumerable<ResultPlaceCase> Cases =>
    [
        new("propose_social_post", new SocialPostArgs(null, null, null, Draft, null), Done("social_post", 4), PostAt(4), "a new draft"),
        new("propose_social_post", new SocialPostArgs(4, null, null, Draft, DateTime.UtcNow), Done("social_post", 4), PostAt(4), "a changed draft"),
        new("propose_social_campaign", new SocialCampaignArgs(new SocialCampaignRequest { Name = "Villa" }, [Draft]), Done("social_campaign", 3), CampaignAt(3)),
        new("propose_social_submit", new SocialSubmitArgs(4, new SubmitSocialPostRequest(), DateTime.UtcNow), Done("social_post", 4), PostAt(4)),
        new("propose_social_boost", new SocialBoostArgs(new BoostSocialPostRequest { TargetId = 2 }), Done("social_ad", 8), Ads),
        new("propose_social_ad_step", new SocialAdStepArgs(ProtonSocialAdStep.Pause, 8, "Boost", SocialAdStatus.Active), Done("social_ad", 8), Ads),
        new("propose_social_contact_status", Contact(ProtonSocialContact.Lead), Done("social_lead", 5),
            ProtonResultPlace.OnPage(ProtonPage.SocialLeads), "a lead"),
        new("propose_social_contact_status", Contact(ProtonSocialContact.Enquiry), Done("social_enquiry", 5),
            ProtonResultPlace.OnPage(ProtonPage.SocialEnquiries), "an enquiry"),
        new("propose_social_media_make",
            new SocialMakeArgs(new CreateSocialGenerationRequest { Kind = SocialGenerationKind.Animate, SourceAssetId = 1, Preset = "orbit" }),
            Done("social_generation", 6), Library),
        new("make_social_media",
            new MakeSocialMediaArgs(new CreateSocialGenerationRequest { Kind = SocialGenerationKind.Animate, SourceAssetId = 1, Preset = "orbit" }, 1, 5m),
            Done("social_generation", 6), Library),
        new("propose_social_campaign_change",
            new SocialCampaignChangeArgs(ProtonSocialCampaignStep.Update, 3, null, new SocialCampaignRequest { Name = "Villa" }, null, DateTime.UtcNow),
            Done("social_campaign", 3), CampaignAt(3), "a changed campaign"),
        new("propose_social_campaign_change",
            new SocialCampaignChangeArgs(ProtonSocialCampaignStep.SetPostCampaign, 3, 4, null, new SetSocialPostCampaignRequest { CampaignId = 3 }, DateTime.UtcNow),
            Done("social_post", 4), PostAt(4), "a post moved into a campaign"),
        new("propose_social_library_item", new SocialLibraryItemArgs(7, new UpdateSocialAssetRequest { Name = "Lobby" }, new UpdateSocialAssetRequest { Name = "IMG_1" }),
            Done("social_asset", 7), Library),
        new("propose_delete_social_item", new SocialDeleteArgs(ProtonSocialItem.Campaign, 3, "Villa", DateTime.UtcNow), Done("social_campaign", 3), Campaigns, "a campaign"),
        new("propose_delete_social_item", new SocialDeleteArgs(ProtonSocialItem.Post, 4, "A new villa", DateTime.UtcNow), Done("social_post", 4), Posts, "a draft post"),
        new("propose_delete_social_item", new SocialDeleteArgs(ProtonSocialItem.LibraryItem, 7, "Lobby", null), Done("social_asset", 7), Library, "a library item"),
        new("schedule_social_posts",
            new ScheduleSocialPostsWithNoticeRequest { Posts = [new SocialNoticeScheduleItem { PostId = 4, ScheduledAt = DateTime.UtcNow }] },
            Done("social_post", 4), ProtonResultPlace.OnPage(ProtonPage.SocialCalendar)),
        new("schedule_social_campaign", new SocialScheduledCampaignArgs(null, new SocialCampaignRequest { Name = "Villa" }, "Villa", null, [Draft]),
            Done("social_campaign", 3), CampaignAt(3)),
    ];
}
