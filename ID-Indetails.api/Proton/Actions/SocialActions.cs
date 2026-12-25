using System.ComponentModel;
using System.Globalization;
using ID_Indetails.api.Business.Social;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Controllers;
using ID_Indetails.api.DTO.Request.Social;
using ID_Indetails.api.DTO.Response.Social;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Exceptions.Base;
using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Proton.Ui;
using ID_Indetails.api.Services.Common.Abstraction;
using ID_Indetails.api.Services.Social.Abstraction;

namespace ID_Indetails.api.Proton.Actions;

public sealed record SocialPictureInput
{
    [Description("A picture already in the library: its id from get_social_library or a post's pictures.")]
    public long? LibraryId { get; init; }

    [Description("A published website picture: website_file_id from get_social_material. It is brought into the library when the draft is saved.")]
    public long? WebsiteFileId { get; init; }

    [Description("A picture among a Design project's files: its item id from get_project_files, with project_id set. Brought into the library when the draft is saved.")]
    public long? ProjectItemId { get; init; }

    [Description("What the picture shows, in a sentence, for people who can't see it.")]
    public string? Description { get; init; }
}

public sealed record SocialPlaceInput
{
    [Description("facebook or instagram.")]
    public required SocialPlatform Platform { get; init; }

    [Description("feed for a post, story for a story, reel for a reel (which takes exactly one video).")]
    public required SocialPlacement Placement { get; init; }

    [Description("This place's own text, when it should differ from the post's (Instagram wants hashtags, Facebook reads longer). Leave out to use the post's.")]
    public string? Text { get; init; }
}

public sealed record SocialDraftInput
{
    [Description("The post's text.")]
    public required string Text { get; init; }

    [Description("The kind of content, in a word or two (Projects, Process, Team), to keep a mix. Optional.")]
    public string? Kind { get; init; }

    [Description("Its pictures in order, or its one video from the library. Each names exactly one source. An Instagram post needs at least one picture; a story takes exactly one picture or video; a reel exactly one video, and a video goes nowhere else.")]
    public IReadOnlyList<SocialPictureInput> Pictures { get; init; } = [];

    [Description("Where it goes: at least one of facebook or instagram, as a feed post, a story or a reel.")]
    public required IReadOnlyList<SocialPlaceInput> Places { get; init; }

    [Description("The day it would like to go out (yyyy-MM-dd, company time), with `time`. Only a wish: someone who publishes sets the real time. Leave both out for none.")]
    public DateOnly? Day { get; init; }

    [Description("The time of day with `day`, as HH:mm in company time.")]
    public string? Time { get; init; }
}

/// <summary>A picture of a draft as stored on a card: exactly one source, and its description.</summary>
public sealed record SocialPictureSpec(long? AssetId, long? WebsiteFileId, long? ProjectItemId, string? AltText);

/// <summary>A draft as stored on a card: resolved to accounts, with its time as an instant.</summary>
public sealed record SocialDraftSpec(
    string Caption, string? Pillar, IReadOnlyList<SocialPictureSpec> Pictures, IReadOnlyList<SocialPostTargetRequest> Targets, DateTime? AskedFor);

/// <summary>
/// What Proton's social media cards share: turning what the model wrote into a draft the API takes, and the lines a card
/// shows for it. Drafts only: nothing here gives a post a time that holds, or sends it out.
/// </summary>
public sealed class SocialDrafts(ISocialPostService posts, ISocialProjectPicturesService pictures, IClock clock)
{
    public const string Note = "It is saved as a draft. Nothing goes out until someone who publishes sends it.";

    public async Task<SocialDraftSpec> SpecAsync(SocialDraftInput input, long? projectId, CancellationToken cancellationToken)
    {
        if (input.Places.Count == 0)
        {
            throw new ProtonToolInputException("Say where the post goes: facebook or instagram, as a feed post, a story or a reel.");
        }

        var accounts = (await posts.OptionsAsync(cancellationToken)).Accounts;
        var targets = input.Places.Select(place =>
        {
            var account = accounts.Where(a => a.Platform == place.Platform).OrderBy(a => a.Status == SocialAccountStatus.Ok ? 0 : 1).FirstOrDefault()
                ?? throw new ProtonToolInputException($"No {SocialPostRules.Where(place.Platform, place.Placement).Split(' ')[0]} account is connected, so a draft can't be made for it yet.");
            return new SocialPostTargetRequest
            {
                AccountId = account.Id, Placement = place.Placement, Caption = string.IsNullOrWhiteSpace(place.Text) ? null : place.Text.Trim(),
            };
        }).ToList();

        var chosen = input.Pictures.Select(p =>
        {
            if (new[] { p.LibraryId, p.WebsiteFileId, p.ProjectItemId }.Count(id => id is not null) != 1)
            {
                throw new ProtonToolInputException("Each picture names exactly one of library_id, website_file_id or project_item_id.");
            }

            if (p.ProjectItemId is not null && projectId is null)
            {
                throw new ProtonToolInputException("A project file needs project_id: the project its files are in.");
            }

            return new SocialPictureSpec(p.LibraryId, p.WebsiteFileId, p.ProjectItemId, string.IsNullOrWhiteSpace(p.Description) ? null : p.Description.Trim());
        }).ToList();

        return new SocialDraftSpec(input.Text.Trim(), string.IsNullOrWhiteSpace(input.Kind) ? null : input.Kind.Trim(), chosen, targets, AskedFor(input.Day, input.Time));
    }

    /// <summary>The time asked for, from a company day and time of day; both or neither.</summary>
    public DateTime? AskedFor(DateOnly? day, string? time)
    {
        if (day is null && string.IsNullOrWhiteSpace(time))
        {
            return null;
        }

        if (day is not { } on || !TimeOnly.TryParseExact(time, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var at))
        {
            throw new ProtonToolInputException("Give both the day (yyyy-MM-dd) and the time (HH:mm), or neither.");
        }

        return clock.FromCompanyTime(on, (at.Hour * 60) + at.Minute);
    }

    /// <summary>The request as far as it is known before anything is brought in: what the API's own validator checks.</summary>
    public static SocialPostRequest Known(SocialDraftSpec draft, long? campaignId = null) => new()
    {
        Caption = draft.Caption,
        Pillar = draft.Pillar,
        Media = draft.Pictures.Where(p => p.AssetId is not null).Select(p => new SocialPostMediaRequest { AssetId = p.AssetId!.Value, AltText = p.AltText }).ToList(),
        Targets = draft.Targets,
        CampaignId = campaignId,
    };

    /// <summary>The whole request, once the pictures that weren't in the library have been brought in.</summary>
    public async Task<SocialPostRequest> RequestAsync(SocialDraftSpec draft, long? projectId, long? campaignId, CancellationToken cancellationToken)
    {
        var assetIds = await pictures.EnsureInLibraryAsync(
            draft.Pictures.Select(p => new SocialPictureSource(p.AssetId, p.WebsiteFileId, p.ProjectItemId)).ToList(), projectId, cancellationToken);
        var media = draft.Pictures
            .Select((picture, index) => (AssetId: assetIds[index], picture.AltText))
            .Where(m => m.AssetId is not null)
            .DistinctBy(m => m.AssetId)
            .Select(m => new SocialPostMediaRequest { AssetId = m.AssetId!.Value, AltText = m.AltText })
            .ToList();
        return Known(draft, campaignId) with { Media = media };
    }

    /// <summary>What a card says of a draft.</summary>
    public IReadOnlyList<ProtonChange> Lines(SocialDraftSpec draft, SocialPostResponse? before = null)
    {
        var lines = new List<ProtonChange> { new("Text", before?.Caption is { Length: > 0 } old ? SocialWords.Start(old, 300) : null, SocialWords.Start(draft.Caption, 300)) };
        if (draft.Pillar is not null)
        {
            lines.Add(new ProtonChange("Kind of content", before?.Pillar, draft.Pillar));
        }

        lines.Add(new ProtonChange("Goes to", null, Places(draft)));
        foreach (var own in draft.Targets.Where(t => t.Caption is not null))
        {
            lines.Add(new ProtonChange($"Text on {Place(own)}", null, SocialWords.Start(own.Caption!, 300)));
        }

        lines.Add(new ProtonChange("Pictures", before is null ? null : before.Media.Count.ToString(CultureInfo.InvariantCulture), PicturesOf(draft)));
        if (draft.AskedFor is { } askedFor)
        {
            lines.Add(new ProtonChange("Time asked for", null, clock.Local(askedFor)));
        }

        return lines;
    }

    /// <summary>One line for a draft among several: "Instagram post, Facebook post · 2 pictures · the start of its text".</summary>
    public string Line(SocialDraftSpec draft) => $"{Places(draft)} · {PicturesOf(draft)} · {SocialWords.Start(draft.Caption, 140)}";

    public string When(SocialDraftSpec draft) => draft.AskedFor is { } askedFor ? $" · {clock.Local(askedFor)}" : string.Empty;

    /// <summary>An instant as the company's clocks show it.</summary>
    public string Local(DateTime at) => clock.Local(at);

    private string Places(SocialDraftSpec draft) => string.Join(", ", draft.Targets.Select(Place));

    private string Place(SocialPostTargetRequest target) => _where.GetValueOrDefault((target.AccountId, target.Placement)) ?? target.Placement.ToString();

    /// <summary>Filled by <see cref="NameAsync"/>: an account's platform, so a place can be named without its id.</summary>
    private readonly Dictionary<(long, SocialPlacement), string> _where = [];

    /// <summary>Learns the drafts' accounts, so their places can be named in words.</summary>
    public async Task NameAsync(IEnumerable<SocialDraftSpec> drafts, CancellationToken cancellationToken)
    {
        var platforms = (await posts.OptionsAsync(cancellationToken)).Accounts.ToDictionary(a => a.Id, a => a.Platform);
        foreach (var target in drafts.SelectMany(d => d.Targets))
        {
            if (platforms.TryGetValue(target.AccountId, out var platform))
            {
                _where[(target.AccountId, target.Placement)] = SocialPostRules.Where(platform, target.Placement);
            }
        }
    }

    private static string PicturesOf(SocialDraftSpec draft)
    {
        var count = draft.Pictures.Count;
        var brought = draft.Pictures.Count(p => p.AssetId is null);
        return count == 0 ? "none"
            : $"{count} picture{(count == 1 ? "" : "s")}{(brought > 0 ? $" ({brought} brought into the library)" : "")}";
    }
}

public sealed record SocialPostActionInput : ProtonActionInput
{
    [Description("An existing draft's id, to change it. Leave out to write a new draft.")]
    public long? PostId { get; init; }

    [Description("The campaign a new draft belongs to, if any.")]
    public long? CampaignId { get; init; }

    [Description("The Design project whose files the pictures' project_item_id come from, when any picture names one.")]
    public long? ProjectId { get; init; }

    [Description("The draft: its text, pictures, where it goes and the time asked for.")]
    public required SocialDraftInput Post { get; init; }
}

public sealed record SocialPostArgs(long? PostId, long? CampaignId, long? ProjectId, SocialDraftSpec Draft, DateTime? Before);

/// <summary>Writes a draft post, or changes one. Never gives it a time that holds and never sends it.</summary>
public sealed class ProposeSocialPostTool(ISocialPostService posts, SocialDrafts drafts) : ProtonActionTool<SocialPostActionInput, SocialPostArgs>
{
    public override string Name => "propose_social_post";

    public override string Description =>
        "Propose saving a social media post as a draft, or changing a draft (post_id): its text, pictures with their descriptions, " +
        "where it goes (Facebook or Instagram, as a post, a story or a reel, each with its own text if wanted) and the time it would like to go out. " +
        "A draft only: someone who publishes approves and sends it. Use propose_social_campaign for several posts about one project.";

    public override ProtonActionRisk Risk => ProtonActionRisk.Medium;

    public override string? OnlyInDomain => DomainCodes.Social;

    private static readonly ProtonEndpoint Create = ProtonEndpoint.OfWrite<SocialPostsController>(nameof(SocialPostsController.Create));
    private static readonly ProtonEndpoint Update = ProtonEndpoint.OfWrite<SocialPostsController>(nameof(SocialPostsController.Update));

    public override ProtonEndpoint Endpoint => Create;

    public override IReadOnlyList<ProtonEndpoint> StepEndpoints { get; } = [Create, Update];

    protected override ProtonEndpoint StepOf(SocialPostArgs args) => args.PostId is null ? Create : Update;

    protected override async Task<(SocialPostArgs, ProtonPreview, ProtonRef?)> ProposeAsync(
        SocialPostActionInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var draft = await drafts.SpecAsync(input.Post, input.ProjectId, cancellationToken);
        await drafts.NameAsync([draft], cancellationToken);
        SocialPostResponse? current = null;
        if (input.PostId is { } id)
        {
            current = await posts.GetAsync(id, cancellationToken);
            if (current.Status != SocialPostStatus.Draft)
            {
                throw new ProtonToolInputException("Only a draft can be changed here: this post is past that. Open it for the user instead.");
            }
        }

        return (new SocialPostArgs(current?.Id, current is null ? input.CampaignId : null, input.ProjectId, draft, current?.UpdatedAt),
            new ProtonPreview(
                current is null ? "Save a draft social media post" : "Change a draft social media post",
                drafts.Lines(draft, current),
                SocialDrafts.Note,
                Area: DomainCodes.Social),
            null);
    }

    // the posts page, where the new or changed draft shows
    protected override ProtonResultPlace PlaceOf(SocialPostArgs args, ProtonActionDone done)
        => ProtonResultPlace.InList(ProtonPage.SocialPosts, ProtonSpot.PostsList, done);

    protected override object RequestOf(SocialPostArgs args) => SocialDrafts.Known(args.Draft, args.CampaignId);

    protected override async Task<ProtonActionDone> ExecuteAsync(SocialPostArgs args, ProtonToolContext context, CancellationToken cancellationToken)
    {
        if (args.PostId is { } id)
        {
            var current = await posts.GetAsync(id, cancellationToken);
            if (current.Status != SocialPostStatus.Draft || current.UpdatedAt != args.Before)
            {
                throw new BusinessRuleException(ErrorCodes.ProtonActionStale, "The post changed since Proton proposed this. Ask again.");
            }

            var request = await drafts.RequestAsync(args.Draft, args.ProjectId, null, cancellationToken);
            await posts.UpdateAsync(id, request, cancellationToken);
            return new ProtonActionDone("Saved the changes to the draft.", "social_post", id, []);
        }

        var created = await posts.CreateAsync(
            await drafts.RequestAsync(args.Draft, args.ProjectId, args.CampaignId, cancellationToken), byProton: true, args.Draft.AskedFor, cancellationToken);
        return new ProtonActionDone("Saved the draft. It is in Social media, under Posts, for someone who publishes to send.", "social_post", created.Id, []);
    }
}

public sealed record SocialCampaignActionInput : ProtonActionInput
{
    [Description("The campaign's name, such as the project's.")]
    public required string Name { get; init; }

    [Description("What its posts are to say and to whom, in a few lines.")]
    public string? Brief { get; init; }

    [Description("The published website project it is about, if any.")]
    public long? WebsiteProjectId { get; init; }

    [Description("The system project it is about, if any: one the user can open. Also the project its pictures' project_item_id come from.")]
    public long? ProjectId { get; init; }

    [Description("Its draft posts in the order they would go out, 1 to 12. Spread them over days or weeks; vary what each shows.")]
    public required IReadOnlyList<SocialDraftInput> Posts { get; init; }
}

public sealed record SocialCampaignArgs(SocialCampaignRequest Campaign, IReadOnlyList<SocialDraftSpec> Posts);

/// <summary>Plans a campaign: the campaign and its draft posts, saved together. Nothing of it is scheduled or sent.</summary>
public sealed class ProposeSocialCampaignTool(ISocialCampaignService campaigns, ISocialPostService posts, SocialDrafts drafts)
    : ProtonActionTool<SocialCampaignActionInput, SocialCampaignArgs>
{
    public override string Name => "propose_social_campaign";

    public override string Description =>
        "Propose a social media campaign about a project: its name and brief, and 1 to 12 draft posts in the order they would go " +
        "out, each with its text, pictures, places and the time asked for. Read the project first (get_social_material for a " +
        "website project) and look at its pictures when you can. Everything is saved as drafts for someone who publishes to review.";

    public override ProtonActionRisk Risk => ProtonActionRisk.Medium;

    public override string? OnlyInDomain => DomainCodes.Social;

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.OfWrite<SocialCampaignsController>(nameof(SocialCampaignsController.Create));

    protected override async Task<(SocialCampaignArgs, ProtonPreview, ProtonRef?)> ProposeAsync(
        SocialCampaignActionInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        if (input.Posts.Count is 0 or > SocialCampaignRules.MaxPlannedPosts)
        {
            throw new ProtonToolInputException($"A plan holds 1 to {SocialCampaignRules.MaxPlannedPosts} draft posts.");
        }

        var specs = new List<SocialDraftSpec>(input.Posts.Count);
        foreach (var post in input.Posts)
        {
            var spec = await drafts.SpecAsync(post, input.ProjectId, cancellationToken);
            // each draft passes the API's own checks before any of the plan is saved
            await context.ValidateAsync(SocialDrafts.Known(spec), cancellationToken);
            specs.Add(spec);
        }

        await drafts.NameAsync(specs, cancellationToken);
        var campaign = new SocialCampaignRequest
        {
            Name = input.Name.Trim(), Brief = string.IsNullOrWhiteSpace(input.Brief) ? null : input.Brief.Trim(),
            WebsiteProjectId = input.WebsiteProjectId, ProjectId = input.ProjectId,
        };
        var lines = new List<ProtonChange>();
        if (campaign.Brief is not null)
        {
            lines.Add(new ProtonChange("Brief", null, SocialWords.Start(campaign.Brief, 400)));
        }

        lines.AddRange(specs.Select((spec, index) => new ProtonChange($"Post {index + 1}{drafts.When(spec)}", null, drafts.Line(spec))));
        return (new SocialCampaignArgs(campaign, specs),
            new ProtonPreview(
                $"Plan the campaign {campaign.Name}: {specs.Count} draft post{(specs.Count == 1 ? "" : "s")}",
                lines,
                "The campaign and its posts are saved as drafts. Nothing goes out until someone who publishes sends each one.",
                Area: DomainCodes.Social),
            null);
    }

    // the campaigns page, where the new campaign is
    protected override ProtonResultPlace PlaceOf(SocialCampaignArgs args, ProtonActionDone done)
        => ProtonResultPlace.InList(ProtonPage.SocialCampaigns, ProtonSpot.CampaignsList, done);

    protected override object RequestOf(SocialCampaignArgs args) => args.Campaign;

    protected override async Task<ProtonActionDone> ExecuteAsync(SocialCampaignArgs args, ProtonToolContext context, CancellationToken cancellationToken)
    {
        // every picture is brought in before anything is saved, so a file that can't be read stops the plan whole
        var requests = new List<(SocialPostRequest Request, DateTime? AskedFor)>(args.Posts.Count);
        foreach (var spec in args.Posts)
        {
            requests.Add((await drafts.RequestAsync(spec, args.Campaign.ProjectId, null, cancellationToken), spec.AskedFor));
        }

        var campaign = await campaigns.CreateAsync(args.Campaign, byProton: true, cancellationToken);
        var saved = 0;
        try
        {
            foreach (var (request, askedFor) in requests)
            {
                await posts.CreateAsync(request with { CampaignId = campaign.Id }, byProton: true, askedFor, cancellationToken);
                saved++;
            }
        }
        catch (AppException refused)
        {
            throw new PartlyDoneException(refused, $"The campaign {campaign.Name} was saved with {saved} of its {requests.Count} draft posts.");
        }

        return new ProtonActionDone(
            $"Saved the campaign {campaign.Name} with {requests.Count} draft post{(requests.Count == 1 ? "" : "s")}. They are in Social media, for someone who publishes to review.",
            "social_campaign", campaign.Id, []);
    }
}

public sealed record SocialSubmitActionInput : ProtonActionInput
{
    [Description("The draft's id.")]
    public required long PostId { get; init; }

    [Description("The day it would like to go out (yyyy-MM-dd, company time), with `time`. Leave both out to keep what the draft has, or for none.")]
    public DateOnly? Day { get; init; }

    [Description("The time of day with `day`, as HH:mm in company time.")]
    public string? Time { get; init; }
}

public sealed record SocialSubmitArgs(long PostId, SubmitSocialPostRequest Request, DateTime Before);

/// <summary>Sends a draft to whoever publishes. It doesn't approve, schedule or send anything.</summary>
public sealed class ProposeSocialSubmitTool(ISocialPostService posts, SocialDrafts drafts) : ProtonActionTool<SocialSubmitActionInput, SocialSubmitArgs>
{
    public override string Name => "propose_social_submit";

    public override string Description =>
        "Propose sending a draft social media post for approval, with the time its writer would like it to go out, if any. " +
        "Whoever publishes then sets its time or sends it. Proton never schedules or publishes a post itself.";

    public override ProtonActionRisk Risk => ProtonActionRisk.Medium;

    public override string? OnlyInDomain => DomainCodes.Social;

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.OfWrite<SocialPostsController>(nameof(SocialPostsController.Submit));

    protected override async Task<(SocialSubmitArgs, ProtonPreview, ProtonRef?)> ProposeAsync(
        SocialSubmitActionInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var post = await posts.GetAsync(input.PostId, cancellationToken);
        if (!post.CanSubmit)
        {
            throw new ProtonToolInputException("This post can't be sent for approval now: it isn't a draft, or the user doesn't write posts.");
        }

        if (post.Problems.Count > 0)
        {
            throw new ProtonToolInputException($"It can't be sent yet. {string.Join(' ', post.Problems)}");
        }

        var askedFor = drafts.AskedFor(input.Day, input.Time) ?? post.ScheduledAt;
        var lines = new List<ProtonChange>
        {
            new("Post", null, SocialWords.Start(post.Caption, 300)),
            new("Goes to", null, string.Join(", ", post.Targets.Select(t => SocialPostRules.Where(t.Platform, t.Placement)))),
        };
        if (askedFor is { } time)
        {
            lines.Add(new ProtonChange("Time asked for", null, drafts.Local(time)));
        }

        return (new SocialSubmitArgs(post.Id, new SubmitSocialPostRequest { ScheduledAt = askedFor }, post.UpdatedAt),
            new ProtonPreview(
                "Send a post for approval", lines, "Whoever publishes is told, and sets its time or sends it.",
                Area: DomainCodes.Social, Reach: "Tells everyone who publishes."),
            null);
    }

    // the posts page, where the post now waits for approval
    protected override ProtonResultPlace PlaceOf(SocialSubmitArgs args, ProtonActionDone done)
        => ProtonResultPlace.InList(ProtonPage.SocialPosts, ProtonSpot.PostsList, done);

    protected override object RequestOf(SocialSubmitArgs args) => args.Request;

    protected override async Task<ProtonActionDone> ExecuteAsync(SocialSubmitArgs args, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var current = await posts.GetAsync(args.PostId, cancellationToken);
        if (current.UpdatedAt != args.Before || !current.CanSubmit)
        {
            throw new BusinessRuleException(ErrorCodes.ProtonActionStale, "The post changed since Proton proposed this. Ask again.");
        }

        await posts.SubmitAsync(args.PostId, args.Request, cancellationToken);
        return new ProtonActionDone("Sent the post for approval.", "social_post", args.PostId, []);
    }
}
