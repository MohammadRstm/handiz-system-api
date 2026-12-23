using System.ComponentModel;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Controllers;
using ID_Indetails.api.DTO.Request.Social;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Exceptions.Base;
using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Proton.Ui;
using ID_Indetails.api.Services.Social.Abstraction;

namespace ID_Indetails.api.Proton.Actions;

/*
 * The Social media area's own bookkeeping that reaches no platform: a campaign's name, brief and what it is about, which
 * campaign a post belongs to, a library item's name, note and credit, and removing a campaign, a draft post or a library
 * item. Nothing here schedules, approves, sends or takes back a post: those stay with a person who publishes.
 */

public enum ProtonSocialCampaignStep
{
    Update,
    SetPostCampaign,
}

/// <param name="Before">The campaign's or post's last change when proposed: a later one refuses the change.</param>
public sealed record SocialCampaignChangeArgs(
    ProtonSocialCampaignStep Step, long? CampaignId, long? PostId, SocialCampaignRequest? Campaign, SetSocialPostCampaignRequest? PostCampaign, DateTime Before);

public sealed record SocialCampaignChangeInput : ProtonActionInput
{
    [Description("update: a campaign's name, brief or what it is about; set_post_campaign: put a post in a campaign, or take it out.")]
    public required ProtonSocialCampaignStep Step { get; init; }

    [Description("update: the campaign. set_post_campaign: the campaign to put the post in; leave out to take it out of its campaign.")]
    public long? CampaignId { get; init; }

    [Description("set_post_campaign: the post.")]
    public long? PostId { get; init; }

    [Description("update: its new name. Leave out to keep it.")]
    public string? Name { get; init; }

    [Description("update: its new brief, in the user's words; an empty text clears it. Leave out to keep it.")]
    public string? Brief { get; init; }

    [Description("update: the published website project it is about. Leave out to keep it.")]
    public long? WebsiteProjectId { get; init; }

    [Description("update: the system project it is about, one the user can open. Leave out to keep it.")]
    public long? ProjectId { get; init; }

    [Description("update: true to say it is about no website project or system project any more.")]
    public bool? Unlink { get; init; }
}

/// <summary>Changes a campaign, or which campaign a post is in. Nothing is scheduled or sent.</summary>
public sealed class ProposeSocialCampaignChangeTool(ISocialCampaignService campaigns, ISocialPostService posts)
    : ProtonActionTool<SocialCampaignChangeInput, SocialCampaignChangeArgs>
{
    public override string Name => "propose_social_campaign_change";

    public override string Description =>
        "Propose changing a social media campaign (update: its name, brief, or the website project or system project it is " +
        "about) or which campaign a post is in (set_post_campaign, or out of any). Its posts are not touched: nothing is " +
        "scheduled, approved or sent. The user checks the card to confirm.";

    public override ProtonActionRisk Risk => ProtonActionRisk.Low;

    public override string? OnlyInDomain => DomainCodes.Social;

    private static readonly IReadOnlyDictionary<ProtonSocialCampaignStep, ProtonEndpoint> Steps = new Dictionary<ProtonSocialCampaignStep, ProtonEndpoint>
    {
        [ProtonSocialCampaignStep.Update] = ProtonEndpoint.OfWrite<SocialCampaignsController>(nameof(SocialCampaignsController.Update)),
        [ProtonSocialCampaignStep.SetPostCampaign] = ProtonEndpoint.OfWrite<SocialCampaignsController>(nameof(SocialCampaignsController.SetPostCampaign)),
    };

    public override ProtonEndpoint Endpoint => Steps[ProtonSocialCampaignStep.Update];

    public override IReadOnlyList<ProtonEndpoint> StepEndpoints { get; } = Steps.Values.ToList();

    protected override ProtonEndpoint StepOf(SocialCampaignChangeArgs args) => Steps[args.Step];

    protected override async Task<(SocialCampaignChangeArgs, ProtonPreview, ProtonRef?)> ProposeAsync(
        SocialCampaignChangeInput input, ProtonToolContext context, CancellationToken cancellationToken)
        => input.Step == ProtonSocialCampaignStep.Update
            ? await UpdateAsync(input, cancellationToken)
            : await SetPostCampaignAsync(input, cancellationToken);

    private async Task<(SocialCampaignChangeArgs, ProtonPreview, ProtonRef?)> UpdateAsync(SocialCampaignChangeInput input, CancellationToken cancellationToken)
    {
        var campaign = await campaigns.GetAsync(input.CampaignId ?? throw new ProtonToolInputException("Which campaign? Give its campaign_id."), cancellationToken);
        var unlink = input.Unlink == true;
        var request = new SocialCampaignRequest
        {
            Name = input.Name?.Trim() ?? campaign.Name,
            Brief = input.Brief is null ? campaign.Brief : string.IsNullOrWhiteSpace(input.Brief) ? null : input.Brief.Trim(),
            WebsiteProjectId = unlink ? null : input.WebsiteProjectId ?? campaign.WebsiteProject?.Id,
            ProjectId = unlink ? null : input.ProjectId ?? campaign.Project?.Id,
        };
        var changes = new List<ProtonChange>();
        if (request.Name != campaign.Name)
        {
            changes.Add(new ProtonChange("Name", campaign.Name, request.Name));
        }

        if (request.Brief != campaign.Brief)
        {
            changes.Add(new ProtonChange("Brief", campaign.Brief is null ? "none" : SocialWords.Start(campaign.Brief, 400), request.Brief is null ? "none" : SocialWords.Start(request.Brief, 400)));
        }

        // a new project is named only once the service has checked it (on confirming); its id is what the user gave
        if (request.WebsiteProjectId != campaign.WebsiteProject?.Id)
        {
            changes.Add(new ProtonChange("Website project", campaign.WebsiteProject?.Title ?? "none", request.WebsiteProjectId is { } w ? $"website project {w}" : "none"));
        }

        if (request.ProjectId != campaign.Project?.Id)
        {
            changes.Add(new ProtonChange("Project", campaign.Project?.Title ?? "none", request.ProjectId is { } p ? $"project {p}" : "none"));
        }

        if (changes.Count == 0)
        {
            throw new ProtonToolInputException("That changes nothing in the campaign.");
        }

        return (new SocialCampaignChangeArgs(ProtonSocialCampaignStep.Update, campaign.Id, null, request, null, campaign.UpdatedAt),
            new ProtonPreview($"Change the campaign {campaign.Name}", changes, "Its posts stay as they are.", Area: DomainCodes.Social),
            null);
    }

    private async Task<(SocialCampaignChangeArgs, ProtonPreview, ProtonRef?)> SetPostCampaignAsync(SocialCampaignChangeInput input, CancellationToken cancellationToken)
    {
        var post = await posts.GetAsync(input.PostId ?? throw new ProtonToolInputException("Which post? Give its post_id."), cancellationToken);
        var campaign = input.CampaignId is { } id ? await campaigns.GetAsync(id, cancellationToken) : null;
        if (campaign?.Id == post.Campaign?.Id)
        {
            throw new ProtonToolInputException(campaign is null ? "The post is in no campaign already." : "The post is in that campaign already.");
        }

        return (new SocialCampaignChangeArgs(
                ProtonSocialCampaignStep.SetPostCampaign, campaign?.Id, post.Id, null, new SetSocialPostCampaignRequest { CampaignId = campaign?.Id }, post.UpdatedAt),
            new ProtonPreview(
                campaign is null ? "Take a post out of its campaign" : $"Put a post in the campaign {campaign.Name}",
                [new ProtonChange("Post", null, SocialWords.Start(post.Caption)), new ProtonChange("Campaign", post.Campaign?.Name ?? "none", campaign?.Name ?? "none")],
                "Nothing about the post changes but its campaign.",
                Area: DomainCodes.Social),
            null);
    }

    // a changed campaign shows on the campaigns page; a post moved into or out of one, on the posts page
    protected override ProtonResultPlace PlaceOf(SocialCampaignChangeArgs args, ProtonActionDone done)
        => args.Step == ProtonSocialCampaignStep.Update
            ? ProtonResultPlace.InList(ProtonPage.SocialCampaigns, ProtonSpot.CampaignsList, done)
            : ProtonResultPlace.InList(ProtonPage.SocialPosts, ProtonSpot.PostsList, done);

    protected override object? RequestOf(SocialCampaignChangeArgs args) => (object?)args.Campaign ?? args.PostCampaign;

    protected override async Task<ProtonActionDone> ExecuteAsync(SocialCampaignChangeArgs args, ProtonToolContext context, CancellationToken cancellationToken)
    {
        if (args.Step == ProtonSocialCampaignStep.Update)
        {
            var id = args.CampaignId!.Value;
            if ((await campaigns.GetAsync(id, cancellationToken)).UpdatedAt != args.Before)
            {
                throw new BusinessRuleException(ErrorCodes.ProtonActionStale, "The campaign changed since Proton proposed this. Ask again.");
            }

            var saved = await campaigns.UpdateAsync(id, args.Campaign!, cancellationToken);
            return new ProtonActionDone($"Saved the campaign {saved.Name}.", "social_campaign", id, []);
        }

        var postId = args.PostId!.Value;
        if ((await posts.GetAsync(postId, cancellationToken)).UpdatedAt != args.Before)
        {
            throw new BusinessRuleException(ErrorCodes.ProtonActionStale, "The post changed since Proton proposed this. Ask again.");
        }

        var post = await campaigns.SetPostCampaignAsync(postId, args.PostCampaign!, cancellationToken);
        return new ProtonActionDone(post.Campaign is { } c ? $"Put the post in the campaign {c.Name}." : "Took the post out of its campaign.", "social_post", postId, []);
    }
}

/// <param name="Before">The item's name, note and credit when proposed: if any changed since, the change is refused.</param>
public sealed record SocialLibraryItemArgs(long Id, UpdateSocialAssetRequest Request, UpdateSocialAssetRequest Before);

public sealed record SocialLibraryItemInput : ProtonActionInput
{
    [Description("The library item's id (get_social_library).")]
    public required long Id { get; init; }

    [Description("Its new name. Leave out to keep it.")]
    public string? Name { get; init; }

    [Description("Its note, in the user's words; an empty text clears it. Leave out to keep it.")]
    public string? Note { get; init; }

    [Description("Who to credit for it (a photographer, a studio); an empty text clears it. Leave out to keep it.")]
    public string? Credit { get; init; }
}

/// <summary>Changes a library item's name, note and credit. The picture or video itself is never touched.</summary>
public sealed class ProposeSocialLibraryItemTool(ISocialAssetService assets) : ProtonActionTool<SocialLibraryItemInput, SocialLibraryItemArgs>
{
    public override string Name => "propose_social_library_item";

    public override string Description =>
        "Propose changing a social media library item's name, note or credit (who to credit for the picture). The picture or " +
        "video itself is not changed. The user checks the card to confirm.";

    public override ProtonActionRisk Risk => ProtonActionRisk.Low;

    public override string? OnlyInDomain => DomainCodes.Social;

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.OfWrite<SocialAssetsController>(nameof(SocialAssetsController.Update));

    protected override async Task<(SocialLibraryItemArgs, ProtonPreview, ProtonRef?)> ProposeAsync(
        SocialLibraryItemInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var before = await CurrentAsync(input.Id, cancellationToken);
        var request = new UpdateSocialAssetRequest
        {
            Name = input.Name?.Trim() ?? before.Name,
            Note = input.Note is null ? before.Note : Cleared(input.Note),
            Credit = input.Credit is null ? before.Credit : Cleared(input.Credit),
        };
        var changes = new List<ProtonChange>();
        Add(changes, "Name", before.Name, request.Name);
        Add(changes, "Note", before.Note, request.Note);
        Add(changes, "Credit", before.Credit, request.Credit);
        if (changes.Count == 0)
        {
            throw new ProtonToolInputException("That changes nothing in the item.");
        }

        return (new SocialLibraryItemArgs(input.Id, request, before),
            new ProtonPreview($"Change the library item {before.Name}", changes, "The picture or video itself stays as it is.", Area: DomainCodes.Social),
            null);
    }

    // the library, where the item shows
    protected override ProtonResultPlace PlaceOf(SocialLibraryItemArgs args, ProtonActionDone done)
        => ProtonResultPlace.OnPage(ProtonPage.SocialLibrary);

    protected override object RequestOf(SocialLibraryItemArgs args) => args.Request;

    protected override async Task<ProtonActionDone> ExecuteAsync(SocialLibraryItemArgs args, ProtonToolContext context, CancellationToken cancellationToken)
    {
        if (await CurrentAsync(args.Id, cancellationToken) != args.Before)
        {
            throw new BusinessRuleException(ErrorCodes.ProtonActionStale, "The item changed since Proton proposed this. Ask again.");
        }

        var saved = await assets.UpdateAsync(args.Id, args.Request, cancellationToken);
        return new ProtonActionDone($"Saved the library item {saved.Name}.", "social_asset", args.Id, []);
    }

    private async Task<UpdateSocialAssetRequest> CurrentAsync(long id, CancellationToken cancellationToken)
    {
        var item = (await assets.GetAsync(id, cancellationToken)).Asset;
        return new UpdateSocialAssetRequest { Name = item.Name, Note = item.Note, Credit = item.Credit };
    }

    private static string? Cleared(string text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static void Add(List<ProtonChange> changes, string label, string? before, string? after)
    {
        if (before != after)
        {
            changes.Add(new ProtonChange(label, before ?? "none", after ?? "none"));
        }
    }
}

public enum ProtonSocialItem
{
    Campaign,
    Post,
    LibraryItem,
}

/// <param name="Before">The item's last change when proposed (null for a library item, which has none): a later one refuses the removal.</param>
public sealed record SocialDeleteArgs(ProtonSocialItem Kind, long Id, string Label, DateTime? Before);

public sealed record SocialDeleteInput : ProtonActionInput
{
    [Description("campaign (its posts stay, in no campaign), post (a draft only) or library_item (its files are deleted).")]
    public required ProtonSocialItem Kind { get; init; }

    [Description("The campaign's, draft post's or library item's id.")]
    public required long Id { get; init; }
}

/// <summary>Removes a campaign, a draft post or a library item, for good. Strong: there is no restoring any of them.</summary>
public sealed class ProposeDeleteSocialItemTool(ISocialCampaignService campaigns, ISocialPostService posts, ISocialAssetService assets)
    : ProtonActionTool<SocialDeleteInput, SocialDeleteArgs>
{
    public override string Name => "propose_delete_social_item";

    public override string Description =>
        "Propose deleting, for good, a social media campaign (its posts stay, in no campaign), a draft post (only a draft: " +
        "one past that is refused) or a library item (its files are deleted; one a post uses is refused). Only when the user " +
        "asks for it. The user checks the card, which names what goes, to confirm.";

    public override ProtonActionRisk Risk => ProtonActionRisk.Medium;

    public override string? OnlyInDomain => DomainCodes.Social;

    private static readonly IReadOnlyDictionary<ProtonSocialItem, ProtonEndpoint> Kinds = new Dictionary<ProtonSocialItem, ProtonEndpoint>
    {
        [ProtonSocialItem.Post] = ProtonEndpoint.OfWrite<SocialPostsController>(nameof(SocialPostsController.Delete)),
        [ProtonSocialItem.Campaign] = ProtonEndpoint.OfWrite<SocialCampaignsController>(nameof(SocialCampaignsController.Delete)),
        [ProtonSocialItem.LibraryItem] = ProtonEndpoint.OfWrite<SocialAssetsController>(nameof(SocialAssetsController.Delete)),
    };

    public override ProtonEndpoint Endpoint => Kinds[ProtonSocialItem.Post];

    public override IReadOnlyList<ProtonEndpoint> StepEndpoints { get; } = Kinds.Values.ToList();

    protected override ProtonEndpoint StepOf(SocialDeleteArgs args) => Kinds[args.Kind];

    protected override async Task<(SocialDeleteArgs, ProtonPreview, ProtonRef?)> ProposeAsync(
        SocialDeleteInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var (label, before, lines, note) = input.Kind switch
        {
            ProtonSocialItem.Campaign => await CampaignAsync(input.Id, cancellationToken),
            ProtonSocialItem.Post => await PostAsync(input.Id, cancellationToken),
            _ => await LibraryItemAsync(input.Id, cancellationToken),
        };
        var what = input.Kind switch
        {
            ProtonSocialItem.Campaign => $"the campaign {label}",
            ProtonSocialItem.Post => "a draft post",
            _ => $"the library item {label}",
        };
        return (new SocialDeleteArgs(input.Kind, input.Id, label, before),
            new ProtonPreview($"Delete {what}", lines, note, Confirm: ProtonConfirm.Typed, Phrase: label, Area: DomainCodes.Social, Irreversible: true),
            null);
    }

    private async Task<(string, DateTime?, IReadOnlyList<ProtonChange>, string)> CampaignAsync(long id, CancellationToken cancellationToken)
    {
        var campaign = await campaigns.GetAsync(id, cancellationToken);
        return (campaign.Name, campaign.UpdatedAt,
            [new ProtonChange("Campaign", campaign.Name, "deleted"), new ProtonChange("Its posts", null, $"{campaign.Posts.Count} kept, in no campaign")],
            "Its posts stay as they are, in no campaign. The campaign can't be brought back.");
    }

    private async Task<(string, DateTime?, IReadOnlyList<ProtonChange>, string)> PostAsync(long id, CancellationToken cancellationToken)
    {
        var post = await posts.GetAsync(id, cancellationToken);
        if (post.Status != SocialPostStatus.Draft)
        {
            throw new ProtonToolInputException("Only a draft is deleted here: this post is past that. Open it for the user instead.");
        }

        var label = SocialWords.Start(post.Caption, 60);
        return (label, post.UpdatedAt, [new ProtonChange("Draft post", SocialWords.Start(post.Caption), "deleted")],
            "The draft can't be brought back. Its pictures stay in the library.");
    }

    private async Task<(string, DateTime?, IReadOnlyList<ProtonChange>, string)> LibraryItemAsync(long id, CancellationToken cancellationToken)
    {
        var item = (await assets.GetAsync(id, cancellationToken)).Asset;
        if (item.InUse)
        {
            throw new ProtonToolInputException("A post uses this item, so it can't be deleted while that post keeps it.");
        }

        return (item.Name, null, [new ProtonChange("Library item", item.Name, "deleted, with its files")], "Its files are deleted from storage and can't be brought back.");
    }

    // the list it was removed from
    protected override ProtonResultPlace PlaceOf(SocialDeleteArgs args, ProtonActionDone done)
        => ProtonResultPlace.OnPage(args.Kind switch
        {
            ProtonSocialItem.Campaign => ProtonPage.SocialCampaigns,
            ProtonSocialItem.Post => ProtonPage.SocialPosts,
            _ => ProtonPage.SocialLibrary,
        });

    protected override object? RequestOf(SocialDeleteArgs args) => null;

    protected override async Task<ProtonActionDone> ExecuteAsync(SocialDeleteArgs args, ProtonToolContext context, CancellationToken cancellationToken)
    {
        switch (args.Kind)
        {
            case ProtonSocialItem.Campaign:
                Fresh((await campaigns.GetAsync(args.Id, cancellationToken)).UpdatedAt, args.Before);
                await campaigns.DeleteAsync(args.Id, cancellationToken);
                return new ProtonActionDone($"Deleted the campaign {args.Label}. Its posts are kept, in no campaign.", "social_campaign", args.Id, []);
            case ProtonSocialItem.Post:
                var post = await posts.GetAsync(args.Id, cancellationToken);
                Fresh(post.Status == SocialPostStatus.Draft ? post.UpdatedAt : null, args.Before);
                await posts.DeleteAsync(args.Id, cancellationToken);
                return new ProtonActionDone("Deleted the draft post.", "social_post", args.Id, []);
            default:
                await assets.DeleteAsync(args.Id, cancellationToken);
                return new ProtonActionDone($"Deleted the library item {args.Label} and its files.", "social_asset", args.Id, []);
        }
    }

    private static void Fresh(DateTime? now, DateTime? before)
    {
        if (now != before)
        {
            throw new BusinessRuleException(ErrorCodes.ProtonActionStale, "It changed since Proton proposed this. Ask again.");
        }
    }
}
