using ID_Indetails.api.Business.Social;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Exceptions.Base;
using ID_Indetails.api.Services.Social.Abstraction;

namespace ID_Indetails.IntegrationTests.Api;

/// <summary>Something the fake Meta made visible: a post, a story or a reel, with its text and the links of its pictures or its video in order.</summary>
public sealed record FakePublished(string Where, string? Caption, IReadOnlyList<string> Pictures);

/// <summary>
/// Meta for the tests: answers set by the test, everything it was asked kept, and switches to refuse, be unreachable
/// or lose an answer. Never the internet.
/// </summary>
public sealed class FakeMeta : IMetaClient
{
    public static readonly IReadOnlyList<string> EveryPermission =
        ["pages_show_list", "pages_manage_posts", "pages_read_engagement", "instagram_basic", "instagram_content_publish",
         "read_insights", "instagram_manage_insights", "ads_read", "ads_management", "leads_retrieval"];

    private readonly Dictionary<string, string> _photoLinks = [];
    private readonly Dictionary<string, MetaContainerRequest> _containers = [];
    private readonly HashSet<string> _publishedContainers = [];
    private readonly Dictionary<string, string> _videoLinks = [];
    private int _lastId;

    public MetaToken Token { get; set; } = new(true, EveryPermission, null);

    public MetaPage Page { get; set; } = new("111", "ID InDetails", true, new MetaInstagramAccount("222", "idindetails"));

    public MetaQuota Quota { get; set; } = new(0, 50);

    /// <summary>What a published post's figures are, by the platform's own id of it; any other post gets <see cref="PostFigures"/>.</summary>
    public Dictionary<string, MetaPostFigures> FiguresOf { get; } = [];

    /// <summary>
    /// A figure's parts: Instagram's under "metric/breakdown" (<c>reach/follow_type</c>), the Page's under its metric.
    /// Anything else has none.
    /// </summary>
    public Dictionary<string, IReadOnlyList<MetaPart>> PartsOf { get; } = [];

    public MetaPostFigures PostFigures { get; set; } = new(120, 300, 14, 3, 2, 5);

    public MetaAccountFigures PageFigures { get; set; } = new(1500, 800, null);

    public MetaAccountFigures InstagramFigures { get; set; } = new(2400, 1900, null);

    /// <summary>Figures Meta refuses when asked whether it gives them, by name, with its reason.</summary>
    public Dictionary<string, string> RefusedMetrics { get; } = [];

    /// <summary>Figures Meta takes the question for and gives nothing.</summary>
    public HashSet<string> EmptyMetrics { get; } = [];

    /// <summary>Every figure asked for: what it was asked of, its name, and whether with the Page's own token.</summary>
    public List<(string ObjectId, SocialMetricProbe Probe, bool AsPage)> MetricsAsked { get; } = [];

    /// <summary>What Instagram says of a container it hasn't published.</summary>
    public string ContainerStatus { get; set; } = "FINISHED";

    /// <summary>Answers as Meta does when it fails or can't be reached.</summary>
    public bool Down { get; set; }

    /// <summary>Meta refuses the app's ID or secret.</summary>
    public bool RefusesApp { get; set; }

    /// <summary>Meta refuses to open the Page.</summary>
    public bool RefusesPage { get; set; }

    /// <summary>Calls (by method name) Meta refuses outright.</summary>
    public HashSet<string> Refuses { get; } = [];

    /// <summary>Calls (by method name) that never reach Meta.</summary>
    public HashSet<string> Unreachable { get; } = [];

    /// <summary>Calls (by method name) Meta carries out, whose answer never comes back.</summary>
    public HashSet<string> LosesAnswerOf { get; } = [];

    public int Calls { get; private set; }

    /// <summary>The ad account.</summary>
    public MetaAdAccount AdAccount { get; set; } = new("act_333", "USD", true);

    /// <summary>Every campaign on the ad account, by id: those a test puts there (made in Ads Manager) and those Hourline made.</summary>
    public Dictionary<string, MetaAdCampaign> AdCampaigns { get; } = [];

    /// <summary>What Meta was asked to make, in order: campaigns, ad sets and ads, each made paused.</summary>
    public List<object> AdRequests { get; } = [];

    /// <summary>Every status change asked for, in order, as "id:STATUS".</summary>
    public List<string> AdStatusChanges { get; } = [];

    /// <summary>A campaign's days, by its id.</summary>
    public Dictionary<string, List<MetaAdDay>> AdDays { get; } = [];

    /// <summary>A campaign's days split one way, by "campaignId/breakdowns".</summary>
    public Dictionary<string, List<MetaAdPart>> AdParts { get; } = [];

    public List<MetaLeadForm> LeadForms { get; } = [];

    /// <summary>The leads of each form, by its id.</summary>
    public Dictionary<string, List<MetaLead>> Leads { get; } = [];

    public List<MetaTargetingOption> Targeting { get; } = [];

    /// <summary>Everything made visible, in order.</summary>
    public List<FakePublished> Published { get; } = [];

    /// <summary>Every picture sent to the Page.</summary>
    public List<MetaPagePhotoRequest> PagePhotos { get; } = [];

    /// <summary>Every container Instagram was asked to prepare.</summary>
    public List<MetaContainerRequest> Containers { get; } = [];

    public void Reset()
    {
        Token = new(true, EveryPermission, null);
        Page = new("111", "ID InDetails", true, new MetaInstagramAccount("222", "idindetails"));
        Quota = new(0, 50);
        ContainerStatus = "FINISHED";
        FiguresOf.Clear();
        PartsOf.Clear();
        RefusedMetrics.Clear();
        EmptyMetrics.Clear();
        MetricsAsked.Clear();
        PostFigures = new(120, 300, 14, 3, 2, 5);
        PageFigures = new(1500, 800, null);
        InstagramFigures = new(2400, 1900, null);
        Down = false;
        RefusesApp = false;
        RefusesPage = false;
        Refuses.Clear();
        Unreachable.Clear();
        LosesAnswerOf.Clear();
        Calls = 0;
        Published.Clear();
        PagePhotos.Clear();
        Containers.Clear();
        AdAccount = new("act_333", "USD", true);
        AdCampaigns.Clear();
        AdRequests.Clear();
        AdStatusChanges.Clear();
        AdDays.Clear();
        AdParts.Clear();
        LeadForms.Clear();
        Leads.Clear();
        Targeting.Clear();
    }

    /// <summary>An id no other run of the tests used: ad campaigns and leads are read in once by Meta's id.</summary>
    public static string NewAdId() => Random.Shared.NextInt64(100_000_000_000, 999_999_999_999).ToString();

    public Task<MetaToken> InspectTokenAsync(CancellationToken cancellationToken = default)
        => Answer(RefusesApp, Token);

    public Task<MetaPage> GetPageAsync(CancellationToken cancellationToken = default)
        => Answer(RefusesPage, Page);

    public Task<MetaQuota> GetInstagramQuotaAsync(string instagramAccountId, CancellationToken cancellationToken = default)
        => Answer(false, Quota);

    public Task<string> GetPageTokenAsync(CancellationToken cancellationToken = default)
        => Do(nameof(GetPageTokenAsync), () => "page-token");

    public Task<MetaPagePhoto> AddPagePhotoAsync(string pageToken, MetaPagePhotoRequest request, CancellationToken cancellationToken = default)
        => Do(nameof(AddPagePhotoAsync), () =>
        {
            PagePhotos.Add(request);
            var id = NewId();
            _photoLinks[id] = request.Url;
            if (request.Published)
            {
                Published.Add(new FakePublished("facebook:post", request.Caption, [request.Url]));
            }

            return new MetaPagePhoto(id, request.Published ? $"{Page.Id}_{id}" : null);
        });

    public Task<string> AddPagePostAsync(string pageToken, string message, IReadOnlyList<string> photoIds, CancellationToken cancellationToken = default)
        => Do(nameof(AddPagePostAsync), () =>
        {
            Published.Add(new FakePublished("facebook:post", message, photoIds.Select(id => _photoLinks[id]).ToList()));
            return $"{Page.Id}_{NewId()}";
        });

    public Task<string> AddPagePhotoStoryAsync(string pageToken, string photoId, CancellationToken cancellationToken = default)
        => Do(nameof(AddPagePhotoStoryAsync), () =>
        {
            Published.Add(new FakePublished("facebook:story", null, [_photoLinks[photoId]]));
            return NewId();
        });

    public Task<string?> GetPagePostLinkAsync(string pageToken, string postId, CancellationToken cancellationToken = default)
        => Do<string?>(nameof(GetPagePostLinkAsync), () => $"https://facebook.test/{postId}");

    public Task<string> StartPageVideoAsync(string pageToken, bool story, CancellationToken cancellationToken = default)
        => Do(nameof(StartPageVideoAsync), NewId);

    public Task UploadPageVideoAsync(string pageToken, string videoId, string fileUrl, CancellationToken cancellationToken = default)
        => Do(nameof(UploadPageVideoAsync), () => _videoLinks[videoId] = fileUrl);

    public Task<string> FinishPageVideoAsync(string pageToken, string videoId, bool story, string? description, CancellationToken cancellationToken = default)
        => Do(nameof(FinishPageVideoAsync), () =>
        {
            Published.Add(new FakePublished(story ? "facebook:story" : "facebook:reel", story ? null : description, [_videoLinks[videoId]]));
            return story ? NewId() : videoId;
        });

    public Task<string?> GetPageVideoLinkAsync(string pageToken, string videoId, CancellationToken cancellationToken = default)
        => Do<string?>(nameof(GetPageVideoLinkAsync), () => $"https://facebook.test/reel/{videoId}");

    public Task<string> AddInstagramContainerAsync(string instagramAccountId, MetaContainerRequest request, CancellationToken cancellationToken = default)
        => Do(nameof(AddInstagramContainerAsync), () =>
        {
            Containers.Add(request);
            var id = NewId();
            _containers[id] = request;
            return id;
        });

    public Task<string> GetInstagramContainerStatusAsync(string containerId, CancellationToken cancellationToken = default)
        => Do(nameof(GetInstagramContainerStatusAsync), () => _publishedContainers.Contains(containerId) ? "PUBLISHED" : ContainerStatus);

    public Task<string> PublishInstagramContainerAsync(string instagramAccountId, string containerId, CancellationToken cancellationToken = default)
        => Do(nameof(PublishInstagramContainerAsync), () =>
        {
            var container = _containers[containerId];
            var pictures = container.Children is null
                ? [container.VideoUrl ?? container.ImageUrl!]
                : container.Children.Select(child => _containers[child].ImageUrl!).ToList();
            Published.Add(new FakePublished(
                container.Reel ? "instagram:reel" : container.Story ? "instagram:story" : "instagram:post", container.Caption, pictures));
            _publishedContainers.Add(containerId);
            return NewId();
        });

    public Task<string?> GetInstagramMediaLinkAsync(string mediaId, CancellationToken cancellationToken = default)
        => Do<string?>(nameof(GetInstagramMediaLinkAsync), () => $"https://instagram.test/p/{mediaId}");

    public Task<MetaPostFigures> GetPagePostFiguresAsync(string pageToken, string postId, SocialItemFormat format, CancellationToken cancellationToken = default)
        => Do(nameof(GetPagePostFiguresAsync), () => FiguresOf.GetValueOrDefault(postId, PostFigures));

    public Task<MetaPostFigures> GetInstagramMediaFiguresAsync(string mediaId, SocialItemFormat format, CancellationToken cancellationToken = default)
        => Do(nameof(GetInstagramMediaFiguresAsync), () => FiguresOf.GetValueOrDefault(mediaId, PostFigures));

    public Task<MetaAccountFigures> GetPageFiguresAsync(string pageToken, CancellationToken cancellationToken = default)
        => Do(nameof(GetPageFiguresAsync), () => PageFigures);

    public Task<MetaAccountFigures> GetInstagramAccountFiguresAsync(string instagramAccountId, CancellationToken cancellationToken = default)
        => Do(nameof(GetInstagramAccountFiguresAsync), () => InstagramFigures);

    public Task<IReadOnlyList<MetaPart>> GetInstagramPartsAsync(
        string instagramAccountId, string metric, string breakdown, string query, CancellationToken cancellationToken = default)
        => Do(nameof(GetInstagramPartsAsync), () => PartsOf.GetValueOrDefault($"{metric}/{breakdown}", []));

    public Task<IReadOnlyList<MetaPart>> GetPagePartsAsync(string pageToken, string metric, CancellationToken cancellationToken = default)
        => Do(nameof(GetPagePartsAsync), () => PartsOf.GetValueOrDefault(metric, []));

    public Task<SocialMetricAnswer> AskMetricAsync(string objectId, SocialMetricProbe probe, string? pageToken = null, CancellationToken cancellationToken = default)
        => Do(nameof(AskMetricAsync), () =>
        {
            MetricsAsked.Add((objectId, probe, pageToken is not null));
            return RefusedMetrics.TryGetValue(probe.Metric, out var reason) ? new SocialMetricAnswer(SocialMetricStatus.Refused, reason)
                : new SocialMetricAnswer(EmptyMetrics.Contains(probe.Metric) ? SocialMetricStatus.Empty : SocialMetricStatus.Answers);
        });

    public Task<MetaAdAccount> GetAdAccountAsync(string accountPath, CancellationToken cancellationToken = default)
        => Do(nameof(GetAdAccountAsync), () => AdAccount);

    public Task<IReadOnlyList<MetaAdCampaign>> ListAdCampaignsAsync(string accountPath, CancellationToken cancellationToken = default)
        => Do<IReadOnlyList<MetaAdCampaign>>(nameof(ListAdCampaignsAsync), () => AdCampaigns.Values.ToList());

    public Task<IReadOnlyList<MetaAdDay>> GetAdCampaignDaysAsync(string campaignId, DateOnly from, DateOnly to, CancellationToken cancellationToken = default)
        => Do<IReadOnlyList<MetaAdDay>>(nameof(GetAdCampaignDaysAsync), () => AdDays.GetValueOrDefault(campaignId) ?? []);

    public Task<IReadOnlyList<MetaAdPart>> GetAdCampaignPartsAsync(
        string campaignId, string breakdowns, DateOnly from, DateOnly to, CancellationToken cancellationToken = default)
        => Do<IReadOnlyList<MetaAdPart>>(nameof(GetAdCampaignPartsAsync), () => AdParts.GetValueOrDefault($"{campaignId}/{breakdowns}") ?? []);

    public Task<string> CreateAdCampaignAsync(string accountPath, MetaCampaignRequest request, CancellationToken cancellationToken = default)
        => Do(nameof(CreateAdCampaignAsync), () =>
        {
            AdRequests.Add(request);
            var id = NewAdId();
            AdCampaigns[id] = new MetaAdCampaign(id, request.Name, request.Objective, "PAUSED", null, null, null, null);
            return id;
        });

    public Task<string> CreateAdSetAsync(string accountPath, MetaAdSetRequest request, CancellationToken cancellationToken = default)
        => Do(nameof(CreateAdSetAsync), () =>
        {
            AdRequests.Add(request);
            return NewAdId();
        });

    public Task<string> CreateAdAsync(string accountPath, MetaAdRequest request, CancellationToken cancellationToken = default)
        => Do(nameof(CreateAdAsync), () =>
        {
            AdRequests.Add(request);
            return NewAdId();
        });

    public Task SetAdStatusAsync(string objectId, string status, CancellationToken cancellationToken = default)
        => Do(nameof(SetAdStatusAsync), () =>
        {
            AdStatusChanges.Add($"{objectId}:{status}");
            if (AdCampaigns.TryGetValue(objectId, out var campaign))
            {
                AdCampaigns[objectId] = campaign with { EffectiveStatus = status };
            }

            return true;
        });

    public Task<IReadOnlyList<MetaTargetingOption>> SearchAdTargetingAsync(string kind, string query, CancellationToken cancellationToken = default)
        => Do<IReadOnlyList<MetaTargetingOption>>(nameof(SearchAdTargetingAsync), () =>
            Targeting.Where(o => (kind == "interest") == (o.Kind == "interest") && o.Name.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList());

    public Task<IReadOnlyList<MetaLeadForm>> ListLeadFormsAsync(string pageToken, CancellationToken cancellationToken = default)
        => Do<IReadOnlyList<MetaLeadForm>>(nameof(ListLeadFormsAsync), () => LeadForms.ToList());

    public Task<IReadOnlyList<MetaLead>> ListLeadsAsync(string pageToken, string formId, DateTime since, CancellationToken cancellationToken = default)
        => Do<IReadOnlyList<MetaLead>>(nameof(ListLeadsAsync), () => (Leads.GetValueOrDefault(formId) ?? []).Where(l => l.SentAt > since).ToList());

    private string NewId() => (++_lastId + 9000).ToString();

    private Task<T> Answer<T>(bool refused, T answer)
    {
        Calls++;
        return Down ? throw NoAnswer()
            : refused ? throw new MetaRefusedException(400, 100, "Refused by the fake.")
            : Task.FromResult(answer);
    }

    private Task<T> Do<T>(string call, Func<T> act)
    {
        Calls++;
        if (Down || Unreachable.Contains(call))
        {
            throw NoAnswer();
        }

        if (Refuses.Contains(call))
        {
            throw new MetaRefusedException(400, 100, "Refused by the fake.", "The picture's shape isn't supported.");
        }

        var answer = act();
        return LosesAnswerOf.Contains(call) ? throw NoAnswer(new OutcomeUnknownException("Simulated: Meta stopped answering.")) : Task.FromResult(answer);
    }

    private static ServiceUnavailableException NoAnswer(Exception? cause = null)
        => new(ErrorCodes.SocialUnavailable, SocialRules.UnavailableMessage, cause);
}
