using ID_Indetails.api.Business.Social;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Controllers;
using ID_Indetails.api.DTO.Request.Social;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Services.Social.Abstraction;

namespace ID_Indetails.api.Proton.Ui.Targets;

/// <summary>
/// The Social media area: the company's posts on Facebook and Instagram, their campaigns, the library they are made
/// from, the ads, and who wrote or filled in a form. A service like the website, so nothing here carries a business.
/// Opening never posts, approves or boosts anything: a post goes out only once someone with social:publish approves it.
/// </summary>
public static class SocialTargets
{
    private static ProtonEndpoint PostGet => ProtonEndpoint.Of<SocialPostsController>(nameof(SocialPostsController.Get));

    public static readonly ProtonTargetArea Area = new(
        "Social media",
        "the company's posts on Facebook and Instagram",
        new Dictionary<ProtonPage, ProtonPageSpec>
        {
            [ProtonPage.SocialCalendar] = new("the social media calendar", "the posts by day, where Plan with Proton starts",
                ProtonEndpoint.Of<SocialCalendarController>(nameof(SocialCalendarController.Get)), DomainCodes.Social, Company: true),
            [ProtonPage.SocialPosts] = new("the social media posts", "the list of posts; one post is open_record social_post",
                ProtonEndpoint.Of<SocialPostsController>(nameof(SocialPostsController.List)), DomainCodes.Social, Company: true),
            [ProtonPage.SocialLibrary] = new("the social media library", "the pictures and videos posts are made from",
                ProtonEndpoint.Of<SocialAssetsController>(nameof(SocialAssetsController.List)), DomainCodes.Social, Company: true),
            [ProtonPage.SocialCampaigns] = new("the social media campaigns", "the list of campaigns; one campaign is open_record social_campaign",
                ProtonEndpoint.Of<SocialCampaignsController>(nameof(SocialCampaignsController.List)), DomainCodes.Social, Company: true),
            [ProtonPage.SocialAccounts] = new("the social media accounts", "the connected Facebook Page and Instagram account",
                ProtonEndpoint.Of<SocialController>(nameof(SocialController.Connection)), DomainCodes.Social, Company: true),
            [ProtonPage.SocialAnalytics] = new("the social media analytics", "how the posts did, optionally a tab",
                ProtonEndpoint.Of<SocialAnalyticsController>(nameof(SocialAnalyticsController.Get)), DomainCodes.Social, Company: true)
            {
                Tabs = new Dictionary<ProtonPageTab, ProtonEndpoint?>
                {
                    [ProtonPageTab.Overview] = null,
                    [ProtonPageTab.Content] = null,
                    [ProtonPageTab.Audience] = null,
                    [ProtonPageTab.Publishing] = null,
                    [ProtonPageTab.Campaigns] = null,
                    // what the ads spent (social_ads:manage too, as the page)
                    [ProtonPageTab.Paid] = ProtonEndpoint.Of<SocialAnalyticsController>(nameof(SocialAnalyticsController.Paid)),
                },
                Days = new ProtonPageDays(MaxDays: SocialAnalyticsRules.MaxRangeDays),
                Options = new HashSet<ProtonOpenOption> { ProtonOpenOption.Facebook, ProtonOpenOption.Instagram },
            },
            [ProtonPage.SocialAds] = new("the social media ads", "what the boosts spent and brought; one is open_record social_ad",
                ProtonEndpoint.Of<SocialAdsController>(nameof(SocialAdsController.Get)), DomainCodes.Social, Company: true)
            {
                // the page's own picker covers a year at most
                Days = new ProtonPageDays(MaxDays: SocialAnalyticsRules.MaxRangeDays),
            },
            [ProtonPage.SocialLeads] = new("the social media leads", "who filled in the ad forms, not Lead Search's leads",
                ProtonEndpoint.Of<SocialLeadsController>(nameof(SocialLeadsController.List)), DomainCodes.Social, Company: true),
            [ProtonPage.SocialEnquiries] = new("the website's enquiries", "who wrote through the website's contact form",
                ProtonEndpoint.Of<SocialEnquiriesController>(nameof(SocialEnquiriesController.List)), DomainCodes.Social, Company: true),
            [ProtonPage.SocialStaff] = new("the social media staff", "the Social media area's admins",
                ProtonEndpoint.Of<EmployeesController>(nameof(EmployeesController.List)), DomainCodes.Social, Company: true),
            [ProtonPage.SocialSettings] = new("the Social media area's settings", "the area's settings page (media storage, branding); same page as settings_section media",
                null, DomainCodes.Social, Company: true),
        },
        new Dictionary<ProtonSurface, ProtonSurfaceSpec>
        {
            // opening the form posts nothing; a post goes out only once someone approves it
            [ProtonSurface.NewSocialPost] = new("the new post form", "write a new post, optionally on a day",
                ProtonEndpoint.OfWrite<SocialPostsController>(nameof(SocialPostsController.Create)), OnlyIn: DomainCodes.Social) { TakesDay = true },
            [ProtonSurface.NewSocialCampaign] = new("the new campaign form", "start a campaign: a named run of posts about one thing",
                ProtonEndpoint.OfWrite<SocialCampaignsController>(nameof(SocialCampaignsController.Create)), OnlyIn: DomainCodes.Social),
            [ProtonSurface.EditSocialCampaign] = new("the campaign's form", "change a campaign's name, brief or what it is about",
                ProtonEndpoint.OfWrite<SocialCampaignsController>(nameof(SocialCampaignsController.Update)), ProtonRefType.SocialCampaign, DomainCodes.Social),
            [ProtonSurface.PlanSocialPosts] = new("Plan with Proton", "the Calendar's window to have Proton plan posts; opening plans nothing",
                ProtonEndpoint.OfWrite<SocialPlanRunsController>(nameof(SocialPlanRunsController.Start)), OnlyIn: DomainCodes.Social),
            [ProtonSurface.BoostSocialPost] = new("the boost window", "boost a published post with a Meta ad; opening spends nothing",
                ProtonEndpoint.OfWrite<SocialAdsController>(nameof(SocialAdsController.Boost)), ProtonRefType.SocialPost, DomainCodes.Social),
            [ProtonSurface.SocialAdCaps] = new("the spending caps", "the ads page's per-boost and monthly caps, not the Higgsfield caps",
                ProtonEndpoint.OfWrite<SocialAdsController>(nameof(SocialAdsController.UpdateCaps)), OnlyIn: DomainCodes.Social),
            [ProtonSurface.SocialTaggedLinks] = new("the tagged links", "a campaign's tagged links to the website, or the bio's without one",
                ProtonEndpoint.Of<SocialLinksController>(nameof(SocialLinksController.Tagged)), ProtonRefType.SocialCampaign, DomainCodes.Social) { RecordOptional = true },
            [ProtonSurface.SocialConsentLetter] = new("the permission letter", "the letter asking a client to let the company post their project",
                ProtonEndpoint.OfWrite<SocialController>(nameof(SocialController.PermissionLetter)), OnlyIn: DomainCodes.Social),
            [ProtonSurface.BringWebsitePictures] = new("the website pictures window", "bring a website project's pictures into the library",
                ProtonEndpoint.OfWrite<SocialAssetsController>(nameof(SocialAssetsController.ImportWebsitePictures)), OnlyIn: DomainCodes.Social),
            [ProtonSurface.AddProjectPictures] = new("the project pictures window", "bring a Design project's pictures into the library, not the website's",
                ProtonEndpoint.OfWrite<SocialAssetsController>(nameof(SocialAssetsController.ImportProjectPictures)), OnlyIn: DomainCodes.Social),
            [ProtonSurface.MakeSocialMedia] = new("Make with Higgsfield", "make a video or picture from a library picture; opening spends nothing",
                ProtonEndpoint.OfWrite<SocialGenerationsController>(nameof(SocialGenerationsController.Create)), ProtonRefType.SocialLibraryItem, DomainCodes.Social),
            [ProtonSurface.InviteSocialStaff] = new("the social media invite form", "invite someone to the Social media area's staff",
                ProtonEndpoint.OfWrite<InvitationsController>(nameof(InvitationsController.Create)), OnlyIn: DomainCodes.Social, EmailsSomeone: true),
        },
        new Dictionary<ProtonRefType, ProtonRecordKind>
        {
            [ProtonRefType.SocialPost] = new("social media post", "one post: its text, pictures, places and status, not a campaign",
                PostGet, ProtonEndpoint.Of<SocialPostsController>(nameof(SocialPostsController.List)), Area: DomainCodes.Social),
            [ProtonRefType.SocialCampaign] = new("social media campaign", "one campaign with its posts",
                ProtonEndpoint.Of<SocialCampaignsController>(nameof(SocialCampaignsController.Get)),
                ProtonEndpoint.Of<SocialCampaignsController>(nameof(SocialCampaignsController.List)), Area: DomainCodes.Social),
            [ProtonRefType.SocialAd] = new("ad", "one Meta ad (a boost): what it spent and brought",
                ProtonEndpoint.Of<SocialAdsController>(nameof(SocialAdsController.Campaign)),
                ProtonEndpoint.Of<SocialAdsController>(nameof(SocialAdsController.Get)), Area: DomainCodes.Social),
            [ProtonRefType.SocialLead] = new("ad lead", "one person who filled in an ad's form, not a Lead Search lead",
                ProtonEndpoint.Of<SocialLeadsController>(nameof(SocialLeadsController.Get)),
                ProtonEndpoint.Of<SocialLeadsController>(nameof(SocialLeadsController.List)), Area: DomainCodes.Social),
            [ProtonRefType.SocialEnquiry] = new("enquiry", "one message sent through the website's contact form",
                ProtonEndpoint.Of<SocialEnquiriesController>(nameof(SocialEnquiriesController.Get)),
                ProtonEndpoint.Of<SocialEnquiriesController>(nameof(SocialEnquiriesController.List)), Area: DomainCodes.Social),
            [ProtonRefType.SocialLibraryItem] = new("library item", "one picture or video in the library",
                ProtonEndpoint.Of<SocialAssetsController>(nameof(SocialAssetsController.Get)),
                ProtonEndpoint.Of<SocialAssetsController>(nameof(SocialAssetsController.List)), Area: DomainCodes.Social),
        });
}

/// <summary>Reads the Social media area's records through their own services, as their pages and windows do.</summary>
public sealed class SocialRecordReader(
    ISocialPostService posts,
    ISocialCampaignService campaigns,
    ISocialAdsService ads,
    ISocialLeadsService leads,
    ISocialEnquiriesService enquiries,
    ISocialAssetService assets) : IProtonRecordReader
{
    /// <summary>How much of a post's text names it.</summary>
    private const int PostNameLength = 60;

    public bool Reads(ProtonRefType type) => SocialTargets.Area.Records.ContainsKey(type);

    public async Task<ProtonOpenable> ReadAsync(ProtonRefType type, long id, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var record = type switch
        {
            ProtonRefType.SocialPost => Ref(type, id, PostName((await posts.GetAsync(id, cancellationToken)).Caption)),
            ProtonRefType.SocialCampaign => Ref(type, id, (await campaigns.GetAsync(id, cancellationToken)).Name),
            ProtonRefType.SocialAd => Ref(type, id, (await ads.GetCampaignAsync(id, cancellationToken)).Campaign.Name),
            ProtonRefType.SocialLead => Ref(type, id, (await leads.GetAsync(id, cancellationToken)).FullName ?? "the lead"),
            ProtonRefType.SocialEnquiry => Ref(type, id, (await enquiries.GetAsync(id, cancellationToken)).Name),
            ProtonRefType.SocialLibraryItem => Ref(type, id, (await assets.GetAsync(id, cancellationToken)).Asset.Name),
            _ => throw new ArgumentOutOfRangeException(nameof(type), type, "Not a Social media record."),
        };
        return new ProtonOpenable(record, ProtonUiCommand.Open(record));
    }

    public async Task<IReadOnlyList<FoundRecord>> SearchAsync(
        ProtonRefType type, string text, int max, ProtonToolContext context, CancellationToken cancellationToken)
    {
        IEnumerable<(long Id, string Name, string? Detail)> found = type switch
        {
            ProtonRefType.SocialPost => (await posts.ListAsync(new SocialPostsQuery { Search = text, PageSize = max }, cancellationToken))
                .Items.Select(p => (p.Id, PostName(p.Caption), (string?)p.Status.ToString())),
            // the campaigns page lists them all: matched here by name, as its search box does
            ProtonRefType.SocialCampaign => (await campaigns.ListAsync(cancellationToken)).Items
                .Where(c => Holds(c.Name, text)).Select(c => (c.Id, c.Name, (string?)null)),
            ProtonRefType.SocialAd => (await ads.GetAsync(new SocialAdsQuery { Search = text }, cancellationToken))
                .Campaigns.Select(c => (c.Id, c.Name, (string?)c.Status.ToString())),
            ProtonRefType.SocialLead => (await leads.ListAsync(new SocialLeadsQuery { Search = text, PageSize = max }, cancellationToken))
                .Items.Select(l => (l.Id, l.FullName ?? "the lead", (string?)l.Status.ToString())),
            ProtonRefType.SocialEnquiry => (await enquiries.ListAsync(new SocialEnquiriesQuery { Search = text, PageSize = max }, cancellationToken))
                .Items.Select(e => (e.Id, e.Name, (string?)e.Status.ToString())),
            ProtonRefType.SocialLibraryItem => (await assets.ListAsync(new SocialAssetsQuery { Search = text, PageSize = max }, cancellationToken))
                .Items.Select(a => (a.Id, a.Name, (string?)a.Kind.ToString())),
            _ => [],
        };
        return found.Take(max).Select(f => new FoundRecord(type, f.Id, f.Name, DomainCodes.Social, f.Detail)).ToList();
    }

    private static ProtonRef Ref(ProtonRefType type, long id, string name) => new(type, id, name, DomainCodes.Social);

    /// <summary>A post has no name: the start of its text names it ("New villa in Byblos…").</summary>
    private static string PostName(string caption)
    {
        var text = caption.ReplaceLineEndings(" ").Trim();
        return text.Length == 0 ? "a post with no text yet" : text.Length <= PostNameLength ? text : $"{text[..PostNameLength].TrimEnd()}…";
    }

    private static bool Holds(string name, string text) => name.Contains(text.Trim(), StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// The post or picture a Social media window opens on, checked as its page offers it: a boost is for a post that went
/// out, Make with Higgsfield for a ready library picture, and project pictures are Design's, so for those who see it.
/// Opening any of them posts, spends and makes nothing.
/// </summary>
public sealed class SocialSurfaceRules(ISocialPostService posts, ISocialAssetService assets) : IProtonSurfaceRules
{
    public bool Checks(ProtonSurface surface) =>
        surface is ProtonSurface.BoostSocialPost or ProtonSurface.MakeSocialMedia or ProtonSurface.AddProjectPictures;

    public async Task<long?> ItemAsync(OpenSurfaceInput input, ProtonRef? record, ProtonToolContext context, CancellationToken cancellationToken)
    {
        switch (input.Surface)
        {
            case ProtonSurface.BoostSocialPost:
                // the post's own Boost button: a place of it went out (a Facebook or Instagram post or reel, never a story)
                var post = await posts.GetAsync(record!.Id, cancellationToken);
                if (!post.Targets.Any(t => t is { Status: SocialTargetStatus.Published, Placement: not SocialPlacement.Story }))
                {
                    throw new ProtonToolInputException("Only a Facebook or Instagram post or reel that has gone out can be boosted.");
                }

                return null;
            case ProtonSurface.MakeSocialMedia:
                // Higgsfield makes from a ready picture, never from a video
                var asset = (await assets.GetAsync(record!.Id, cancellationToken)).Asset;
                if (asset is not { Kind: SocialAssetKind.Photo, Status: SocialAssetStatus.Ready })
                {
                    throw new ProtonToolInputException("Higgsfield makes from a ready picture of the library, not a video.");
                }

                return null;
            case ProtonSurface.AddProjectPictures:
                // a project's pictures are Design's to open: the area's own staff don't see Design, so have no such window
                return context.Access.VisibleDomains.Contains(DomainCodes.Design)
                    ? null
                    : throw new ProtonToolInputException("A Design project's pictures are for those who see Design.");
            default:
                return null;
        }
    }
}
