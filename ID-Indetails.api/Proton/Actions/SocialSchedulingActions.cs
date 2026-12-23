using System.ComponentModel;
using ID_Indetails.api.Business.Social;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Controllers;
using ID_Indetails.api.DTO.Request.Social;
using ID_Indetails.api.DTO.Response.Social;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Proton.Ui;
using ID_Indetails.api.Services.Social.Abstraction;

namespace ID_Indetails.api.Proton.Actions;

/// <summary>
/// What Proton's two scheduling tools say. They are the only actions that run with no card (decided by the company's
/// owner, docs/business-rules-review.md S11): the area's own admins and the super admins are told at once instead. A
/// post scheduled this way goes out only once one of them approves it; any of them can also move it back to drafts.
/// </summary>
public static class SocialScheduling
{
    public const string Note =
        "They are scheduled at once, and go out only once a social media admin or a super admin approves them. Those people are told.";

    public const string Reach = "Tells the social media admins and the super admins.";

    /// <summary>What was done, for the model to pass on: what has its time, what doesn't and why, and who was told.</summary>
    public static string Say(string? lead, int scheduled, IReadOnlyList<SocialNotScheduledResponse> notScheduled)
    {
        var parts = new List<string>();
        if (!string.IsNullOrEmpty(lead))
        {
            parts.Add(lead);
        }

        parts.Add(scheduled == 0
            ? "No post was scheduled."
            : $"{scheduled} post{(scheduled == 1 ? " is" : "s are")} scheduled, waiting for approval. Nothing goes out until a social media admin " +
              "or a super admin approves it; they were told, and if nobody approves a post by its time, it doesn't go out.");
        if (notScheduled.Count > 0)
        {
            parts.Add($"Not scheduled: {string.Join(" ", notScheduled.Select(n => $"post {n.PostId}: {n.Reason}"))}");
        }

        return string.Join(" ", parts);
    }
}

public sealed record SocialScheduleItemInput
{
    [Description("The post's id: a draft, or one awaiting approval.")]
    public required long PostId { get; init; }

    [Description("The day it goes out (yyyy-MM-dd, company time).")]
    public required DateOnly Day { get; init; }

    [Description("The time of day it goes out, as HH:mm in company time.")]
    public required string Time { get; init; }
}

public sealed record SocialScheduleActionInput : ProtonActionInput
{
    [Description("The posts to schedule and when each goes out, 1 to 12.")]
    public required IReadOnlyList<SocialScheduleItemInput> Posts { get; init; }
}

/// <summary>Gives existing posts their time at once, with a notice instead of a card.</summary>
public sealed class ScheduleSocialPostsTool(ISocialPostService posts, ISocialNoticeService notices, SocialDrafts drafts)
    : ProtonActionTool<SocialScheduleActionInput, ScheduleSocialPostsWithNoticeRequest>
{
    public override string Name => "schedule_social_posts";

    public override string Description =>
        "Schedule 1 to 12 existing social media posts (drafts, or posts awaiting approval) for a day and time: they keep their time but go out only once a social media admin or a super admin approves them; until then they wait, and one nobody approves by its time doesn't go out. " +
        "It happens at once, with no card to confirm. The social media admins and the super admins are told, and any of them " +
        "approves the posts or moves them back to drafts. A post that can't be scheduled (a problem in its checks, a time too " +
        "soon, one a publisher already approved) stays as it is and is named with why. Only when the user asks for posts to be scheduled.";

    public override ProtonActionRisk Risk => ProtonActionRisk.Medium;

    public override bool RunsAtOnce => true;

    public override string? OnlyInDomain => DomainCodes.Social;

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.OfWrite<SocialPostsController>(nameof(SocialPostsController.ScheduleWithNotice));

    protected override async Task<(ScheduleSocialPostsWithNoticeRequest, ProtonPreview, ProtonRef?)> ProposeAsync(
        SocialScheduleActionInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        if (input.Posts.Count is 0 or > SocialPostFlow.MaxNoticePosts)
        {
            throw new ProtonToolInputException($"Schedule 1 to {SocialPostFlow.MaxNoticePosts} posts at a time.");
        }

        var items = new List<SocialNoticeScheduleItem>(input.Posts.Count);
        var lines = new List<ProtonChange>(input.Posts.Count);
        foreach (var item in input.Posts)
        {
            // a post that isn't there, or that the user can't see, stops the request before anything is scheduled
            var post = await posts.GetAsync(item.PostId, cancellationToken);
            var at = drafts.AskedFor(item.Day, item.Time)!.Value;
            items.Add(new SocialNoticeScheduleItem { PostId = post.Id, ScheduledAt = at });
            lines.Add(new ProtonChange($"Post {post.Id}", null, $"{drafts.Local(at)} · {SocialWords.Start(post.Caption, 120)}"));
        }

        return (new ScheduleSocialPostsWithNoticeRequest { Posts = items },
            new ProtonPreview(
                $"Schedule {items.Count} post{(items.Count == 1 ? "" : "s")}", lines, SocialScheduling.Note,
                Area: DomainCodes.Social, Reach: SocialScheduling.Reach),
            null);
    }

    // the calendar, where the scheduled posts now sit
    protected override ProtonResultPlace PlaceOf(ScheduleSocialPostsWithNoticeRequest args, ProtonActionDone done)
        => ProtonResultPlace.OnPage(ProtonPage.SocialCalendar);

    protected override object RequestOf(ScheduleSocialPostsWithNoticeRequest args) => args;

    protected override async Task<ProtonActionDone> ExecuteAsync(
        ScheduleSocialPostsWithNoticeRequest args, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var outcome = await notices.ScheduleAsync(args, cancellationToken);
        return new ProtonActionDone(
            SocialScheduling.Say(null, outcome.Scheduled.Count, outcome.NotScheduled),
            "social_post", outcome.Scheduled.Count > 0 ? outcome.Scheduled[0] : args.Posts[0].PostId, []);
    }
}

public sealed record SocialScheduledCampaignInput : ProtonActionInput
{
    [Description("An existing campaign's id, to add posts to it. Leave out to open a new campaign, and give `name`.")]
    public long? CampaignId { get; init; }

    [Description("The new campaign's name, such as the project's. Not used with campaign_id.")]
    public string? Name { get; init; }

    [Description("What the new campaign's posts are to say and to whom, in a few lines. Not used with campaign_id.")]
    public string? Brief { get; init; }

    [Description("The published website project a new campaign is about, if any.")]
    public long? WebsiteProjectId { get; init; }

    [Description("The system project a new campaign is about, if any: one the user can open. Also the project the pictures' project_item_id come from.")]
    public long? ProjectId { get; init; }

    [Description("Its posts in the order they go out, 1 to 12, each with its day and time: a post without them stays a draft. Spread them over the days asked for; vary what each shows.")]
    public required IReadOnlyList<SocialDraftInput> Posts { get; init; }
}

/// <param name="CampaignId">The existing campaign the posts are added to; null opens <paramref name="Campaign"/>.</param>
public sealed record SocialScheduledCampaignArgs(long? CampaignId, SocialCampaignRequest? Campaign, string Name, long? ProjectId, IReadOnlyList<SocialDraftSpec> Posts);

/// <summary>
/// Opens a campaign (or adds to one that exists), writes its posts and gives each its time, at once: what "plan a week
/// of posts for this project" asks for. A notice goes out instead of a card.
/// </summary>
public sealed class ScheduleSocialCampaignTool(ISocialCampaignService campaigns, ISocialNoticeService notices, SocialDrafts drafts)
    : ProtonActionTool<SocialScheduledCampaignInput, SocialScheduledCampaignArgs>
{
    public override string Name => "schedule_social_campaign";

    public override string Description =>
        "Open a social media campaign about a project and schedule its posts, or add scheduled posts to a campaign that exists " +
        "(campaign_id): 1 to 12 posts, each with its text, pictures, places, and the day and time it goes out. It happens at once, " +
        "with no card to confirm: they keep their time but go out only once a social media admin or a super admin approves them; until then they wait, and one nobody approves by its time doesn't go out. The social media admins and the super admins are told, and any of them approves the " +
        "posts or moves them back to drafts. A post that doesn't pass its checks stays a draft and is named with why. Read the project first " +
        "(get_social_material for a website project) and look at its pictures when you can. Before adding to a campaign that exists, " +
        "read it (get_social_campaign) and the posts of the last two months (get_social_posts with from and to), so the new posts " +
        "show something new or repeat what worked. Only when the user asks for posts to be scheduled; to leave them for review, use " +
        "propose_social_campaign.";

    public override ProtonActionRisk Risk => ProtonActionRisk.Medium;

    public override bool RunsAtOnce => true;

    public override string? OnlyInDomain => DomainCodes.Social;

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.OfWrite<SocialCampaignsController>(nameof(SocialCampaignsController.CreateScheduled));

    protected override async Task<(SocialScheduledCampaignArgs, ProtonPreview, ProtonRef?)> ProposeAsync(
        SocialScheduledCampaignInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        if (input.Posts.Count is 0 or > SocialCampaignRules.MaxPlannedPosts)
        {
            throw new ProtonToolInputException($"A plan holds 1 to {SocialCampaignRules.MaxPlannedPosts} posts.");
        }

        SocialCampaignRequest? opened = null;
        string name;
        var projectId = input.ProjectId;
        if (input.CampaignId is { } existing)
        {
            // refuses a campaign that isn't there
            name = (await campaigns.GetAsync(existing, cancellationToken)).Name;
        }
        else if (string.IsNullOrWhiteSpace(input.Name))
        {
            throw new ProtonToolInputException("Give the new campaign's name, or the campaign_id of one that exists.");
        }
        else
        {
            opened = new SocialCampaignRequest
            {
                Name = input.Name.Trim(), Brief = string.IsNullOrWhiteSpace(input.Brief) ? null : input.Brief.Trim(),
                WebsiteProjectId = input.WebsiteProjectId, ProjectId = input.ProjectId,
            };
            name = opened.Name;
        }

        var specs = new List<SocialDraftSpec>(input.Posts.Count);
        foreach (var post in input.Posts)
        {
            var spec = await drafts.SpecAsync(post, projectId, cancellationToken);
            // each post passes the API's own checks before anything is saved
            await context.ValidateAsync(SocialDrafts.Known(spec), cancellationToken);
            specs.Add(spec);
        }

        await drafts.NameAsync(specs, cancellationToken);
        var lines = specs.Select((spec, index) => new ProtonChange($"Post {index + 1}{drafts.When(spec)}", null, drafts.Line(spec))).ToList();
        return (new SocialScheduledCampaignArgs(input.CampaignId, opened, name, projectId, specs),
            new ProtonPreview(
                input.CampaignId is null
                    ? $"Open the campaign {name} and schedule {specs.Count} post{(specs.Count == 1 ? "" : "s")}"
                    : $"Add {specs.Count} scheduled post{(specs.Count == 1 ? "" : "s")} to the campaign {name}",
                lines, SocialScheduling.Note, Area: DomainCodes.Social, Reach: SocialScheduling.Reach),
            null);
    }

    // the campaigns page, where the campaign and its scheduled posts are
    protected override ProtonResultPlace PlaceOf(SocialScheduledCampaignArgs args, ProtonActionDone done)
        => ProtonResultPlace.InList(ProtonPage.SocialCampaigns, ProtonSpot.CampaignsList, done);

    protected override object? RequestOf(SocialScheduledCampaignArgs args) => args.Campaign;

    protected override async Task<ProtonActionDone> ExecuteAsync(SocialScheduledCampaignArgs args, ProtonToolContext context, CancellationToken cancellationToken)
    {
        // every picture is brought in before anything is saved, so a file that can't be read stops the plan whole
        var posts = new List<SocialScheduledPostRequest>(args.Posts.Count);
        foreach (var spec in args.Posts)
        {
            posts.Add(new SocialScheduledPostRequest
            {
                Post = await drafts.RequestAsync(spec, args.ProjectId, args.CampaignId, cancellationToken), ScheduledAt = spec.AskedFor,
            });
        }

        var outcome = args.CampaignId is { } existing
            ? await notices.AddToCampaignAsync(existing, new SocialScheduledPostsRequest { Posts = posts }, byProton: true, cancellationToken)
            : await notices.CreateCampaignAsync(new SocialScheduledCampaignRequest { Campaign = args.Campaign!, Posts = posts }, byProton: true, cancellationToken);
        var lead = args.CampaignId is null ? $"Opened the campaign {outcome.Name}." : $"Added to the campaign {outcome.Name}.";
        return new ProtonActionDone(SocialScheduling.Say(lead, outcome.Scheduled.Count, outcome.NotScheduled), "social_campaign", outcome.CampaignId, []);
    }
}
