using System.ComponentModel;
using System.Text.Json;
using ID_Indetails.api.Business.Proton;
using ID_Indetails.api.Business.Social;
using ID_Indetails.api.Configuration.Options;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Controllers;
using ID_Indetails.api.DTO.Request.Social;
using ID_Indetails.api.DTO.Response.Social;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Proton.Actions;
using ID_Indetails.api.Proton.Files;
using ID_Indetails.api.Proton.Ui;
using ID_Indetails.api.Services.Common.Abstraction;
using ID_Indetails.api.Services.Company.Abstraction;
using ID_Indetails.api.Services.Files.Implementation;
using ID_Indetails.api.Services.Social.Abstraction;
using ID_Indetails.api.Services.Website.Abstraction;
using Microsoft.Extensions.Options;

namespace ID_Indetails.api.Proton.Tools;

/// <summary>How the Social media tools word what the API holds.</summary>
internal static class SocialWords
{
    public static string Of<T>(T value) where T : struct, Enum => JsonNamingPolicy.SnakeCaseLower.ConvertName(value.ToString());

    public static string Start(string text, int length = 160) => text.Length <= length ? text : text[..length].TrimEnd() + "…";

    /// <summary>What Higgsfield made an item from: "animated (push_in) from Villa front (#12)"; null for an item it didn't make.</summary>
    public static string? MadeFrom(SocialAssetOriginResponse? origin)
        => origin is null ? null : $"{Of(origin.Kind)} ({origin.Preset}) from {origin.Source.Name} (#{origin.Source.Id})";
}

public sealed record SocialPostsInput
{
    [Description("Only posts in this status: draft, awaiting_approval, scheduled, publishing, published, partly_published or failed. Leave out for all.")]
    public SocialPostStatus? Status { get; init; }

    [Description("Only one campaign's posts.")]
    public long? CampaignId { get; init; }

    [Description("Words to look for in the posts' text, such as a project's name. Leave out for all.")]
    public string? Search { get; init; }

    [Description("Only posts that go to this platform: facebook or instagram.")]
    public SocialPlatform? Platform { get; init; }

    [Description("With `to`: the posts that go or went out between two days (yyyy-MM-dd, company time, at most 62 days), as the calendar shows them.")]
    public DateOnly? From { get; init; }

    [Description("The last day, with `from`.")]
    public DateOnly? To { get; init; }
}

/// <param name="Places">Where it goes: "Instagram post (published)".</param>
/// <param name="When">When it goes or went out, or the time asked for, in company time; null when it has none.</param>
public sealed record SocialPostRow(long Id, string Status, string Text, IReadOnlyList<string> Places, string? When, int Pictures, bool ByProton);

public sealed record SocialHolidayRow(DateOnly Day, string Name);

/// <param name="Holidays">The company holidays in the span, when days were asked for.</param>
public sealed record SocialPostsList(int Count, IReadOnlyList<SocialPostRow> Posts, IReadOnlyList<SocialHolidayRow>? Holidays);

/// <summary>The company's social media posts: a list by status or campaign, or a span of days as the calendar shows it.</summary>
public sealed class GetSocialPostsTool(ISocialPostService posts, ISocialCalendarService calendar, IClock clock) : ProtonReadTool<SocialPostsInput>
{
    private const int Max = 50;

    public override string Name => "get_social_posts";

    public override string Description =>
        "The company's social media posts (the Social media area): each post's id, status, the start of its text, where it goes " +
        "and how each place stands, when it goes or went out, and how many pictures it has. Narrow by status or campaign, or give " +
        "`from` and `to` for what the calendar shows in those days, with the company holidays. Use get_social_post for one post in full.";

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.Of<SocialPostsController>(nameof(SocialPostsController.List));

    public override string? OnlyInDomain => DomainCodes.Social;

    protected override ProtonShown ShownOf(SocialPostsInput input, ProtonToolOutput output, ProtonToolContext context)
        => input switch
        {
            { From: not null } or { To: not null } => ProtonShown.Near("the calendar opens on its own days", ProtonResultPlace.OnPage(ProtonPage.SocialCalendar)),
            { CampaignId: { } campaign } => ProtonShown.On(ProtonResultPlace.Of(ProtonRefType.SocialCampaign, campaign, spot: ProtonSpot.CampaignPosts))
                .NearWhen(input is not { Status: null, Search: null, Platform: null }, ProtonShown.WithoutFilter),
            _ => ProtonShown.On(ProtonResultPlace.OnPage(ProtonPage.SocialPosts, spot: ProtonSpot.PostsList))
                .NearWhen(input is not { Status: null, Search: null, Platform: null }, ProtonShown.WithoutFilter),
        };

    protected override async Task<ProtonToolOutput> RunAsync(SocialPostsInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        if (input.From is { } from)
        {
            var query = new SocialCalendarQuery { From = from, To = input.To ?? from.AddDays(SocialPostFlow.MaxCalendarDays - 1) };
            await context.ValidateAsync(query, cancellationToken);
            var days = await calendar.GetAsync(query, cancellationToken);
            var planned = days.Items
                .Where(p => input.Status is null || p.Status == input.Status)
                .Select(p => new SocialPostRow(p.Id, SocialWords.Of(p.Status), p.Caption, PlacesOf(p.Targets), $"{p.Day:yyyy-MM-dd} {p.Time}", p.Pictures, p.ByProton))
                .ToList();
            return new ProtonToolOutput(
                new SocialPostsList(planned.Count, planned.Take(Max).ToList(), days.Holidays.Select(h => new SocialHolidayRow(h.Day, h.Name)).ToList()), []);
        }

        var list = await posts.ListAsync(new SocialPostsQuery { Status = input.Status, CampaignId = input.CampaignId, Search = input.Search, Platform = input.Platform, PageSize = Max }, cancellationToken);
        var rows = list.Items
            .Select(p => new SocialPostRow(
                p.Id, SocialWords.Of(p.Status), p.Caption, PlacesOf(p.Targets),
                (p.PublishedAt ?? p.ScheduledAt) is { } at ? clock.Local(at) : null, p.Pictures, p.ByProton))
            .ToList();
        return new ProtonToolOutput(new SocialPostsList(list.TotalCount, rows, null), []);
    }

    private static List<string> PlacesOf(IReadOnlyList<SocialPostTargetSummaryResponse> targets)
        => targets.Select(t => $"{SocialPostRules.Where(t.Platform, t.Placement)} ({SocialWords.Of(t.Status)})").ToList();
}

public sealed record SocialPostInput
{
    [Description("The post's id, from get_social_posts.")]
    public required long PostId { get; init; }
}

/// <param name="OwnText">The text this place carries when it isn't the post's.</param>
/// <param name="Problem">Why it failed or needs a look, in the app's words.</param>
public sealed record SocialPlaceRow(string Where, string Account, string Status, string? OwnText, string? Link, string? Problem);

/// <param name="LibraryId">The picture's or video's id in the library.</param>
/// <param name="Description">What it shows, for people who can't see it; null when it has none yet.</param>
/// <param name="Kind">photo or video.</param>
/// <param name="Video">For a video: how long it plays as it goes out, and how its file stands (as_is, to_fit, processing, ready or failed).</param>
/// <param name="MadeWithAi">What Higgsfield made it from, for one it made: "animated (push_in) from Villa front (#12)".</param>
public sealed record SocialPostPictureRow(long LibraryId, string Name, string? Description, bool EditedByHand, string Kind, string? Video, string? MadeWithAi);

/// <param name="Problems">What stands in the way of it going out, in the app's words.</param>
/// <param name="Warnings">What is worth a look but stops nothing.</param>
/// <param name="TimeSet">When it goes out, or the time asked for while it is a draft or awaiting approval; company time.</param>
/// <param name="AiLabel">Whether Instagram is told it was made with AI: "on (automatic)", "on (set by Rana)" or "off (set by Rana)".</param>
public sealed record SocialPostDetail(
    long Id, string Status, string Text, string? Kind, IReadOnlyList<SocialPlaceRow> Places, IReadOnlyList<SocialPostPictureRow> Pictures,
    IReadOnlyList<string> Problems, IReadOnlyList<string> Warnings, string? TimeSet, string? WentOut,
    string? WrittenBy, string? SentForApprovalBy, string? ApprovedBy, string? Campaign, bool ByProton, string AiLabel);

/// <summary>One social media post in full.</summary>
public sealed class GetSocialPostTool(ISocialPostService posts, IClock clock) : ProtonReadTool<SocialPostInput>
{
    public override string Name => "get_social_post";

    public override string Description =>
        "One social media post in full: its whole text, each place it goes with its status, link and what went wrong, its pictures " +
        "(or its one video, with its length) with their library ids and descriptions and, for one made with AI, what it was made " +
        "from, the problems that stop it going out, its time, who wrote, sent and approved it, and whether Instagram's AI label is on.";

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.Of<SocialPostsController>(nameof(SocialPostsController.Get));

    public override string? OnlyInDomain => DomainCodes.Social;

    protected override ProtonShown ShownOf(SocialPostInput input, ProtonToolOutput output, ProtonToolContext context)
        => ProtonShown.On(ProtonResultPlace.Of(ProtonRefType.SocialPost, input.PostId));

    protected override async Task<ProtonToolOutput> RunAsync(SocialPostInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var post = await posts.GetAsync(input.PostId, cancellationToken);
        return new ProtonToolOutput(
            new SocialPostDetail(
                post.Id,
                SocialWords.Of(post.Status),
                post.Caption,
                post.Pillar,
                post.Targets.Select(t => new SocialPlaceRow(
                    SocialPostRules.Where(t.Platform, t.Placement), t.AccountName, SocialWords.Of(t.Status), t.Caption, t.Permalink, t.ErrorMessage)).ToList(),
                post.Media.Select(m => new SocialPostPictureRow(
                    m.AssetId, m.Name, m.AltText, m.FeedRender?.Edited == true || m.VerticalRender?.Edited == true || m.Video?.Cut is not null,
                    SocialWords.Of(m.Kind),
                    m.Video is { } video ? $"{SocialVideoRules.Clock(video.Seconds)}, {SocialWords.Of(video.State)}" : null,
                    SocialWords.MadeFrom(m.MadeFrom))).ToList(),
                post.Problems,
                post.Warnings,
                post.ScheduledAt is { } set ? clock.Local(set) : null,
                post.PublishedAt is { } wentOut ? clock.Local(wentOut) : null,
                post.CreatedBy?.Name,
                post.SubmittedBy?.Name,
                post.ApprovedBy?.Name,
                post.Campaign?.Name,
                post.ByProton,
                $"{(post.AiLabel.On ? "on" : "off")} ({(post.AiLabel.SetBy is { } setBy ? $"set by {setBy.Name}" : "automatic")})"),
            []);
    }
}

public sealed record SocialLibraryInput
{
    [Description("Words to look for in a picture's name, note or credit. Leave out for the newest.")]
    public string? Search { get; init; }
}

/// <param name="InUse">In a post that hasn't gone out, or the company's logo: it can't be removed.</param>
/// <param name="GoesOn">The day its files are deleted unless a post uses it; null while it is in use.</param>
/// <param name="Kind">photo or video.</param>
/// <param name="Length">A video's length, as minutes and seconds.</param>
/// <param name="MadeWithAi">What Higgsfield made it from, for one it made: "animated (push_in) from Villa front (#12)".</param>
public sealed record SocialLibraryRow(
    long Id, string Name, string Source, string Status, int? Width, int? Height, bool InUse, DateOnly? GoesOn, string? Note, string? Credit,
    string Kind, string? Length, string? MadeWithAi);

/// <summary>Something Higgsfield is making or made lately.</summary>
/// <param name="What">"animate (push_in, 5 s) from Villa front (#12)".</param>
/// <param name="Status">queued, running, done, failed or refused.</param>
/// <param name="Made">The library item it made, once done.</param>
/// <param name="Why">Why it failed or was refused.</param>
public sealed record SocialMakingRow(long Id, string What, string Status, long? Made, string? Why, string AskedBy, bool ByProton);

/// <summary>The month's Higgsfield spending, in USD.</summary>
public sealed record SocialMakingMonth(decimal Used, decimal Cap, decimal Left);

/// <summary>A prompt someone saved for Higgsfield, for the preset own with saved_prompt_id.</summary>
/// <param name="Kind">The recipe it is for: animate, transition, relight or stage.</param>
public sealed record SocialSavedPromptRow(long Id, string Kind, string Name, string Text);

/// <param name="Making">What Higgsfield is making now, and what it made or failed to make lately.</param>
/// <param name="CanMake">Whether Higgsfield is set up and the user may make media.</param>
/// <param name="HiggsfieldMonth">The month's spending; only for those who see prices.</param>
/// <param name="SavedPrompts">Prompts people saved for Higgsfield, each for one recipe.</param>
public sealed record SocialLibraryList(
    int Count, int KeptDays, IReadOnlyList<SocialLibraryRow> Pictures, IReadOnlyList<SocialMakingRow> Making, bool CanMake, SocialMakingMonth? HiggsfieldMonth,
    IReadOnlyList<SocialSavedPromptRow> SavedPrompts);

/// <summary>
/// The library of pictures and videos the company's posts are made from, never the files themselves, with what
/// Higgsfield is making from them.
/// </summary>
public sealed class GetSocialLibraryTool(ISocialAssetService library, ISocialGenerationService generations, ISocialPromptService prompts)
    : ProtonReadTool<SocialLibraryInput>
{
    private const int Max = 50;

    /// <summary>How many of Higgsfield's latest jobs are listed.</summary>
    private const int MaxMaking = 15;

    public override string Name => "get_social_library";

    public override string Description =>
        "The Social media area's library, the pictures and videos posts are made from: each one's id, name, kind (photo or video), " +
        "where it came from (upload, website, project, or generated: made with AI by Higgsfield, with the picture it was made from), " +
        "its size in pixels, a video's length, whether a post uses it and the day it is deleted otherwise, its note and credit. " +
        "Also what Higgsfield is making now or made lately, whether the user can make media, and, for those who see prices, this " +
        "month's Higgsfield spending against its cap, and the prompts people saved for Higgsfield. Propose making media with " +
        "propose_social_media_make. Use look_at_social_pictures " +
        "to see what pictures and videos show.";

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.Of<SocialAssetsController>(nameof(SocialAssetsController.List));

    public override string? OnlyInDomain => DomainCodes.Social;

    protected override ProtonShown ShownOf(SocialLibraryInput input, ProtonToolOutput output, ProtonToolContext context)
        => ProtonShown.On(ProtonResultPlace.OnPage(ProtonPage.SocialLibrary)).NearWhen(input.Search is not null, ProtonShown.WithoutFilter);

    protected override async Task<ProtonToolOutput> RunAsync(SocialLibraryInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var query = new SocialAssetsQuery { Search = string.IsNullOrWhiteSpace(input.Search) ? null : input.Search.Trim(), PageSize = Max };
        await context.ValidateAsync(query, cancellationToken);
        var list = await library.ListAsync(query, cancellationToken);
        var making = await generations.ListAsync(cancellationToken);
        var saved = await prompts.ListAsync(new SocialPromptQuery(), cancellationToken);
        return new ProtonToolOutput(
            new SocialLibraryList(
                list.TotalCount,
                list.RetentionDays,
                list.Items.Select(a => new SocialLibraryRow(
                    a.Id, a.Name, SocialWords.Of(a.Source), SocialWords.Of(a.Status), a.Width, a.Height, a.InUse, a.DeletesOn, a.Note, a.Credit,
                    SocialWords.Of(a.Kind), a.DurationSeconds is { } seconds ? SocialVideoRules.Clock(seconds) : null, SocialWords.MadeFrom(a.MadeFrom))).ToList(),
                making.Items.Take(MaxMaking).Select(g => new SocialMakingRow(
                    g.Id,
                    $"{SocialWords.Of(g.Kind)} ({g.Preset}{(g.DurationSeconds is { } length ? $", {length} s" : "")}) from {g.Source.Name} (#{g.Source.Id})"
                        + (g.Second is { } second ? $" to {second.Name} (#{second.Id})" : ""),
                    SocialWords.Of(g.Status),
                    g.ResultAssetId,
                    g.Error,
                    g.RequestedBy.Name,
                    g.ByProton)).ToList(),
                making.Available && making.CanMake,
                making.Month is { } month ? new SocialMakingMonth(month.UsedUsd, month.CapUsd, Math.Max(0, month.CapUsd - month.UsedUsd)) : null,
                saved.Select(p => new SocialSavedPromptRow(p.Id, SocialWords.Of(p.Kind), p.Name, p.Text)).ToList()),
            []);
    }
}

public sealed record SocialOverviewInput;

/// <param name="Note">What has to be fixed while the status isn't ok.</param>
public sealed record SocialAccountRow(string Platform, string Name, string Status, string? Note);

/// <param name="About">The project it is about, as the user may see it.</param>
public sealed record SocialCampaignRow(long Id, string Name, string? About, int Posts, int Drafts, int Waiting, int Out, bool ByProton);

/// <summary>A published website project nobody has planned posts for yet.</summary>
public sealed record SocialIdeaRow(long WebsiteProjectId, string Title, string Type, int? Year, int Pictures);

/// <param name="Connected">False until the connection to Facebook and Instagram is set up on the server.</param>
/// <param name="Problems">What stands in the way of publishing beyond one account, as of the last check.</param>
/// <param name="ClosingLine">The line the company adds at the end of a post's text, when it has one.</param>
/// <param name="NotPlannedYet">Website projects with no campaign yet.</param>
/// <param name="HolidaysAhead">The company holidays in the coming weeks.</param>
public sealed record SocialOverview(
    bool Connected, IReadOnlyList<SocialAccountRow> Accounts, IReadOnlyList<string> Problems, string? ClosingLine, bool HasLogo,
    IReadOnlyList<SocialCampaignRow> Campaigns, IReadOnlyList<SocialIdeaRow> NotPlannedYet, IReadOnlyList<SocialHolidayRow> HolidaysAhead);

/// <summary>Where the Social media area stands: its accounts, campaigns and what could be posted about next.</summary>
public sealed class GetSocialOverviewTool(
    ISocialConnectionService connection, ISocialSettingsService settings, ISocialCampaignService campaigns) : ProtonReadTool<SocialOverviewInput>
{
    private const int Max = 30;

    public override string Name => "get_social_overview";

    public override string Description =>
        "Where the company's social media stands: the connected Facebook Page and Instagram account and whether they can be " +
        "published to, the campaigns with how many of their posts are drafts, waiting or out, the website projects nobody has " +
        "planned posts for yet, the company holidays coming up, and the closing line the company adds to its posts.";

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.Of<SocialController>(nameof(SocialController.Connection));

    public override string? OnlyInDomain => DomainCodes.Social;

    protected override ProtonShown ShownOf(SocialOverviewInput input, ProtonToolOutput output, ProtonToolContext context)
        => ProtonShown.Near("spread over the accounts, campaigns and calendar pages", ProtonResultPlace.OnPage(ProtonPage.SocialAccounts));

    protected override async Task<ProtonToolOutput> RunAsync(SocialOverviewInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var accounts = await connection.GetAsync(cancellationToken);
        var branding = await settings.GetAsync(cancellationToken);
        var list = await campaigns.ListAsync(cancellationToken);
        var ideas = await campaigns.IdeasAsync(cancellationToken);
        return new ProtonToolOutput(
            new SocialOverview(
                accounts.Configured,
                accounts.Accounts.Select(a => new SocialAccountRow(SocialWords.Of(a.Platform), a.Name, SocialWords.Of(a.Status), a.StatusNote)).ToList(),
                accounts.Problems,
                branding.CaptionSignOff,
                branding.Logo is not null,
                list.Items.Take(Max).Select(Row).ToList(),
                ideas.WebsiteProjects.Select(p => new SocialIdeaRow(p.WebsiteProjectId, p.Title, p.Type, p.Year, p.Pictures)).ToList(),
                ideas.Holidays.Select(h => new SocialHolidayRow(h.Day, h.Name)).ToList()),
            []);
    }

    internal static SocialCampaignRow Row(SocialCampaignSummaryResponse c)
        => new(c.Id, c.Name, c.WebsiteProject?.Title ?? c.Project?.Title, c.Posts, c.Drafts, c.Waiting, c.Out, c.ByProton);
}

public sealed record SocialCampaignInput
{
    [Description("The campaign's id, from get_social_overview.")]
    public required long CampaignId { get; init; }
}

public sealed record SocialCampaignDetail(long Id, string Name, string? Brief, string? About, bool ByProton, IReadOnlyList<SocialPostRow> Posts);

/// <summary>One campaign with its brief and its posts in the order they go out.</summary>
public sealed class GetSocialCampaignTool(ISocialCampaignService campaigns, IClock clock) : ProtonReadTool<SocialCampaignInput>
{
    public override string Name => "get_social_campaign";

    public override string Description =>
        "One social media campaign: its brief, the project it is about, and its posts in the order they go out, each with its id, " +
        "status, the start of its text, where it goes and its time.";

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.Of<SocialCampaignsController>(nameof(SocialCampaignsController.Get));

    public override string? OnlyInDomain => DomainCodes.Social;

    protected override ProtonShown ShownOf(SocialCampaignInput input, ProtonToolOutput output, ProtonToolContext context)
        => ProtonShown.On(ProtonResultPlace.Of(ProtonRefType.SocialCampaign, input.CampaignId));

    protected override async Task<ProtonToolOutput> RunAsync(SocialCampaignInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var campaign = await campaigns.GetAsync(input.CampaignId, cancellationToken);
        return new ProtonToolOutput(
            new SocialCampaignDetail(
                campaign.Id,
                campaign.Name,
                campaign.Brief,
                campaign.WebsiteProject?.Title ?? campaign.Project?.Title,
                campaign.ByProton,
                campaign.Posts.Select(p => new SocialPostRow(
                    p.Id, SocialWords.Of(p.Status), p.Caption,
                    p.Targets.Select(t => $"{SocialPostRules.Where(t.Platform, t.Placement)} ({SocialWords.Of(t.Status)})").ToList(),
                    (p.PublishedAt ?? p.ScheduledAt) is { } at ? clock.Local(at) : null, p.Pictures, p.ByProton)).ToList()),
            []);
    }
}

public sealed record SocialMaterialInput
{
    [Description("The website project's id, from get_social_overview or get_website_projects.")]
    public required long WebsiteProjectId { get; init; }
}

/// <param name="WebsiteFileId">What to give propose_social_post or propose_social_campaign to use this picture.</param>
/// <param name="Shows">Where the website shows it: card, page, gallery or concept.</param>
/// <param name="LibraryId">Its id in the library, once it was brought in.</param>
public sealed record SocialMaterialPicture(long WebsiteFileId, string Shows, string? Description, bool InLibrary);

/// <summary>What a published website project says about itself, all of it public already.</summary>
public sealed record SocialMaterial(
    long WebsiteProjectId, string Title, string Type, int? Year, string? Place, string? Description, string? Concept,
    IReadOnlyList<SocialMaterialPicture> Pictures);

/// <summary>A published website project's own words and pictures, to plan posts from.</summary>
public sealed class GetSocialMaterialTool(IWebsiteProjectService website, ISocialAssetService library) : ProtonReadTool<SocialMaterialInput>
{
    public override string Name => "get_social_material";

    public override string Description =>
        "What a published website project offers for social media posts: its description and concept as the website words them, " +
        "its type, year and place, and its pictures with the id to use each in a post and whether the library already has it. " +
        "Everything here is public on the website already.";

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.Of<SocialAssetsController>(nameof(SocialAssetsController.WebsitePictures));

    public override string? OnlyInDomain => DomainCodes.Social;

    protected override ProtonShown ShownOf(SocialMaterialInput input, ProtonToolOutput output, ProtonToolContext context)
        => ProtonShown.On(ProtonResultPlace.Of(ProtonRefType.WebsiteProject, input.WebsiteProjectId));

    protected override async Task<ProtonToolOutput> RunAsync(SocialMaterialInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var project = (await website.ListAsync(cancellationToken)).Projects.FirstOrDefault(p => p.Id == input.WebsiteProjectId && p.Published)
            ?? throw new ProtonToolInputException("That isn't a published website project.");
        var pictures = (await library.WebsitePicturesAsync(cancellationToken)).FirstOrDefault(p => p.WebsiteProjectId == project.Id)?.Pictures ?? [];
        return new ProtonToolOutput(
            new SocialMaterial(
                project.Id,
                project.Title,
                project.Type,
                project.ShownYear,
                string.Join(", ", new[] { project.City, project.Country }.Where(s => !string.IsNullOrWhiteSpace(s))) is { Length: > 0 } place ? place : null,
                project.Description,
                project.ConceptDescription,
                pictures.Select(p => new SocialMaterialPicture(p.FileId, p.Kind, p.Alt, p.Imported)).ToList()),
            [new ProtonRef(ProtonRefType.WebsiteProject, project.Id, project.Title, DomainCodes.Website)]);
    }
}

public sealed record LookAtSocialPicturesInput
{
    [Description("Up to 4 library item ids, pictures or videos, from get_social_library or a post's pictures.")]
    public required IReadOnlyList<long> LibraryIds { get; init; }
}

public sealed record SocialPicturesSeen(IReadOnlyList<string> Pictures, IReadOnlyList<string> NotRead);

/// <summary>
/// Shows the model library pictures, and pictures taken through library videos, so it can say what they show, suggest
/// descriptions and check what Higgsfield made against its source. Like read_project_file, it sends them to the model
/// provider, so it runs only while the company's "Proton reads files" switch is on, and a video larger than Proton reads
/// a file is left out.
/// </summary>
public sealed class LookAtSocialPicturesTool(
    ISocialAssetService library, ICompanySettingsService company, ProtonVideoFrames frames, IOptions<ProtonOptions> options)
    : ProtonReadTool<LookAtSocialPicturesInput>
{
    private const int MaxPictures = 4;

    /// <summary>Pictures taken through each video: a library clip is short, and four of them stay cheap to look at.</summary>
    private const int FramesPerVideo = 6;

    /// <summary>The longest side a picture is sent at: enough to read a sign or see a face, and cheap to look at.</summary>
    private const int Edge = 1568;

    public override string Name => "look_at_social_pictures";

    public override string Description =>
        "Look at up to 4 pictures or videos of the Social media library yourself, to say what they show, judge whether they suit a post, " +
        "notice what to check before posting (faces, number plates, a house number) and write the description read out to people " +
        "who can't see them. A video is seen as a few pictures taken through it, without its sound. Look at what Higgsfield made beside " +
        "the picture it was made from: if the building's lines bend, windows multiply or materials change, say so and don't use it. " +
        "Works only while the company lets Proton read files.";

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.Of<SocialAssetsController>(nameof(SocialAssetsController.Get));

    public override string? OnlyInDomain => DomainCodes.Social;

    public override bool Heavy => true;

    public override int? TimeoutSeconds => 90;

    protected override ProtonShown ShownOf(LookAtSocialPicturesInput input, ProtonToolOutput output, ProtonToolContext context)
        => input.LibraryIds is [var first, ..]
            ? ProtonShown.On(ProtonResultPlace.Of(ProtonRefType.SocialLibraryItem, first)).NearWhen(input.LibraryIds.Count > 1, "each opens on its own")
            : ProtonShown.On(ProtonResultPlace.OnPage(ProtonPage.SocialLibrary));

    protected override async Task<ProtonToolOutput> RunAsync(LookAtSocialPicturesInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        // off, the tool stays listed but refuses: nothing is sent to the model provider
        if (!(await company.GetAsync(cancellationToken)).ProtonReadsFiles)
        {
            throw new ProtonToolInputException(
                "Reading files is turned off for this company: someone who manages the company settings can turn it on in Company settings, under Proton.");
        }

        var ids = input.LibraryIds.Distinct().ToList();
        if (ids.Count is 0 or > MaxPictures)
        {
            throw new ProtonToolInputException($"Give 1 to {MaxPictures} library picture ids.");
        }

        var seen = new List<ProtonAttachment>();
        var names = new List<string>();
        var notRead = new List<string>();
        foreach (var id in ids)
        {
            var picture = await library.ReadWorkingCopyAsync(id, cancellationToken);
            if (picture is null)
            {
                await VideoAsync(id, seen, names, notRead, cancellationToken);
                continue;
            }

            if (Pictures.IsTooLarge(picture.Data))
            {
                notRead.Add($"Picture {id} is too large to look at.");
                continue;
            }

            var shrunk = Pictures.Shrink(picture.Data, Edge);
            var label = $"Library picture {id}: {picture.Name}";
            seen.Add(new ProtonAttachment(ProtonAttachmentKind.Image, shrunk is null ? picture.ContentType : Pictures.WebpMimeType, shrunk ?? picture.Data, label));
            names.Add(label);
        }

        return new ProtonToolOutput(new SocialPicturesSeen(names, notRead), []) { Attachments = seen };
    }

    private async Task VideoAsync(long id, List<ProtonAttachment> seen, List<string> names, List<string> notRead, CancellationToken cancellationToken)
    {
        var maxBytes = options.Value.Files.MaxBytes;
        var video = await library.ReadWorkingVideoAsync(id, maxBytes, cancellationToken);
        if (video is null)
        {
            notRead.Add($"Item {id} has no file to look at (it is still being prepared, or its files have left storage).");
            return;
        }

        if (video.Data is null)
        {
            notRead.Add($"Video {id} is {video.Bytes / 1_000_000.0:0.#} MB, more than the {maxBytes / 1_000_000.0:0.#} MB Proton reads.");
            return;
        }

        try
        {
            var taken = await frames.TakeAsync(video.Data, video.Name, FramesPerVideo, cancellationToken);
            var label = $"Library video {id}: {video.Name}";
            seen.AddRange(taken.Pictures.Select((p, i) => new ProtonAttachment(ProtonAttachmentKind.Image, "image/jpeg", p, $"{label}, picture {i + 1} of {taken.Pictures.Count}")));
            names.Add($"{label} ({taken.Pictures.Count} pictures through it, no sound)");
        }
        catch (ProtonToolInputException e)
        {
            // one video ffmpeg can't read, or reading videos isn't set up here: the others are still looked at
            notRead.Add($"Video {id}: {e.Message}");
        }
    }
}

public sealed record SocialAnalyticsInput
{
    [Description("The span by its name, instead of from and to.")]
    public ProtonPeriod? Period { get; init; }

    [Description("The first day (yyyy-MM-dd, company time). Leave all three out for the last 30 days.")]
    public DateOnly? From { get; init; }

    [Description("The last day, at most 366 days after the first.")]
    public DateOnly? To { get; init; }

    [Description("One platform only: facebook or instagram. Leave out for both, side by side.")]
    public SocialPlatform? Platform { get; init; }

    public SocialAnalyticsQuery Query(ProtonToolContext context)
    {
        var named = Period is null ? null : context.Period(Period, From, To, ProtonPeriod.Last30Days);
        return new SocialAnalyticsQuery { From = named?.From ?? From, To = named?.To ?? To, Platform = Platform };
    }
}

/// <summary>A figure over the span beside the span of the same length before it.</summary>
/// <param name="ChangePercent">How it moved against the span before, in hundredths; null with nothing to compare.</param>
public sealed record SocialFigureMoved(decimal? Value, decimal? Before, decimal? Change, decimal? ChangePercent);

/// <param name="ReachIs">"period": the platform's own count of people over the span. "daily_average": the average day; people overlap, so days are never added up.</param>
/// <param name="InteractionRate">The median, over the span's posts, of interactions for every hundred people reached.</param>
/// <param name="RateSample">How many posts the rate stands on.</param>
/// <param name="RateConfidence">not_enough (under 5 posts: say there isn't enough yet), early_signal, or reliable.</param>
public sealed record SocialPlatformOverview(
    string Platform, string Name, SocialFigureMoved Followers, SocialFigureMoved Reach, string ReachIs, SocialFigureMoved Views,
    SocialFigureMoved Interactions, SocialFigureMoved InteractionRate, int RateSample, string RateConfidence, SocialFigureMoved PostsOut);

/// <param name="Standing">settling (out under 2 days), unknown (too few posts like it), below, usual or above.</param>
/// <param name="AgainstUsual">Its reach as a multiple of what posts of its format reached at its age.</param>
/// <param name="UsualSample">How many posts say what usual is.</param>
/// <param name="Boosted">It ran as an ad: its reach includes paid, and it is left out of comparisons.</param>
public sealed record SocialPostStanding(
    long PostId, string Where, string Format, DateOnly WentOut, int AgeDays, string Text, string? Pillar, string? Campaign, bool Boosted,
    long? Reach, long? Views, long? Interactions, decimal? InteractionRate, string Standing, decimal? AgainstUsual, long? UsualReach, int UsualSample);

/// <param name="LastRead">When the figures were last read from the platforms, company time; null before the first reading.</param>
/// <param name="Stale">They were last read more than two days ago: say so.</param>
public sealed record SocialOverviewReport(
    DateOnly From, DateOnly To, DateOnly BeforeFrom, DateOnly BeforeTo, string? LastRead, bool Stale,
    IReadOnlyList<SocialPlatformOverview> Platforms, SocialPostStanding? Best, SocialPostStanding? Weakest);

/// <summary>How the company's social media did over a span, beside the span before it.</summary>
public sealed class GetSocialAnalyticsTool(ISocialAnalyticsWorkspaceService workspace, IClock clock) : ProtonReadTool<SocialAnalyticsInput>
{
    public override string Name => "get_social_analytics";

    public override string Description =>
        "How the company's social media did over a span of days (the last 30 by default) beside the span of the same length before it, " +
        "for each platform: followers, reach, views, interactions, interaction rate and posts out, each with how it moved; and the post " +
        "that did best and the one that did worst against what is usual for their kind. Platforms are never added together. The " +
        "figures are Facebook's and Instagram's own, read once a day: say when they were last read. For formats, pillars and single " +
        "posts use get_social_content_performance.";

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.Of<SocialAnalyticsController>(nameof(SocialAnalyticsController.Overview));

    public override string? OnlyInDomain => DomainCodes.Social;

    protected override ProtonShown ShownOf(SocialAnalyticsInput input, ProtonToolOutput output, ProtonToolContext context)
        => SocialAnalyticsPlaces.On(
            input, output.Data is SocialOverviewReport report ? new DayRange(report.From, report.To) : null, ProtonPageTab.Overview, ProtonSpot.SocialFigures);

    protected override async Task<ProtonToolOutput> RunAsync(SocialAnalyticsInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var query = input.Query(context);
        await context.ValidateAsync(query, cancellationToken);
        var report = await workspace.GetOverviewAsync(query, cancellationToken);
        return new ProtonToolOutput(
            new SocialOverviewReport(
                report.From, report.To, report.PreviousFrom, report.PreviousTo,
                report.LastReadAt is { } read ? clock.Local(read) : null,
                report.Stale,
                report.Platforms.Select(p => new SocialPlatformOverview(
                    SocialWords.Of(p.Platform), p.Name, Moved(p.Followers), Moved(p.Reach), SocialWords.Of(p.ReachKind), Moved(p.Views),
                    Moved(p.Interactions), Moved(p.InteractionRate), p.RateSample, SocialWords.Of(p.RateConfidence), Moved(p.Posts))).ToList(),
                report.Best is null ? null : SocialStandings.Of(report.Best),
                report.Weakest is null ? null : SocialStandings.Of(report.Weakest)),
            []);
    }

    private static SocialFigureMoved Moved(SocialKpiResponse kpi) => new(kpi.Value, kpi.Previous, kpi.Change, kpi.ChangePercent);
}

/// <summary>Where the analytics lookups show: each on its tab of the Social analytics page.</summary>
internal static class SocialAnalyticsPlaces
{
    /// <summary>A tab of the analytics page on the report's own days, for the platform it was asked for.</summary>
    public static ProtonShown On(SocialAnalyticsInput input, DayRange? days, ProtonPageTab tab, ProtonSpot? spot = null)
        => ProtonShown.On(ProtonResultPlace.ForDays(ProtonPage.SocialAnalytics, days, tab: tab, spot: spot, option: input.Platform switch
        {
            SocialPlatform.Facebook => ProtonOpenOption.Facebook,
            SocialPlatform.Instagram => ProtonOpenOption.Instagram,
            _ => null,
        }));
}

internal static class SocialStandings
{
    public static SocialPostStanding Of(SocialPostCardResponse p)
        => new(p.PostId, SocialPostRules.Where(p.Platform, p.Placement), SocialWords.Of(p.Format), p.Day, p.AgeDays, SocialWords.Start(p.Caption, 100),
            p.Pillar, p.CampaignName, p.Boosted, p.Figures?.Reach, p.Figures?.Views, p.Figures?.Interactions, p.InteractionRate,
            SocialWords.Of(p.Standing), p.AgainstUsual, p.UsualReach, p.UsualSample);
}

/// <param name="Posts">How many went out, boosted or not.</param>
/// <param name="MedianReach">The middle reach of the posts compared; never a sum.</param>
/// <param name="Sample">How many posts the medians stand on (boosted ones and those out under 2 days are left out).</param>
/// <param name="Confidence">not_enough (under 5: not a finding yet), early_signal, or reliable.</param>
public sealed record SocialKindPerformance(
    string Platform, string Kind, int Posts, long? MedianReach, long? MedianViews, decimal? InteractionRate, int Sample, string Confidence);

/// <param name="Strongest">The posts furthest above their usual, best first.</param>
/// <param name="Weakest">The posts furthest below their usual, worst first.</param>
/// <param name="NotCompared">Posts with no standing yet: still settling, boosted, or too few posts like them.</param>
public sealed record SocialContentReport(
    DateOnly From, DateOnly To, string? LastRead, bool Stale, int PostsOut,
    IReadOnlyList<SocialKindPerformance> Formats, IReadOnlyList<SocialKindPerformance> Pillars,
    IReadOnlyList<SocialPostStanding> Strongest, IReadOnlyList<SocialPostStanding> Weakest, int NotCompared);

/// <summary>What kind of content works: formats and pillars compared, and the posts furthest from their usual.</summary>
public sealed class GetSocialContentPerformanceTool(ISocialAnalyticsWorkspaceService workspace, IClock clock) : ProtonReadTool<SocialAnalyticsInput>
{
    private const int Max = 5;

    public override string Name => "get_social_content_performance";

    public override string Description =>
        "What kind of content works over a span of days (the last 30 by default): each format and each pillar on each platform with " +
        "its median reach, median views and interaction rate, the number of posts behind it and how far that can be trusted; and the " +
        "posts furthest above and below what posts of their format usually reached at the same age. Say the sample and the confidence " +
        "with every comparison, and say there isn't enough yet when the confidence is not_enough.";

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.Of<SocialAnalyticsController>(nameof(SocialAnalyticsController.ContentPerformance));

    public override string? OnlyInDomain => DomainCodes.Social;

    protected override ProtonShown ShownOf(SocialAnalyticsInput input, ProtonToolOutput output, ProtonToolContext context)
        => SocialAnalyticsPlaces.On(
            input, output.Data is SocialContentReport report ? new DayRange(report.From, report.To) : null, ProtonPageTab.Content, ProtonSpot.SocialPostResults);

    protected override async Task<ProtonToolOutput> RunAsync(SocialAnalyticsInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var query = input.Query(context);
        await context.ValidateAsync(query, cancellationToken);
        var report = await workspace.GetContentAsync(query, cancellationToken);
        var ranked = report.Posts.Where(p => p.AgainstUsual is not null).OrderByDescending(p => p.AgainstUsual).ToList();
        return new ProtonToolOutput(
            new SocialContentReport(
                report.From, report.To,
                report.LastReadAt is { } read ? clock.Local(read) : null,
                report.Stale,
                report.Posts.Count,
                report.Formats.Select(f => new SocialKindPerformance(
                    SocialWords.Of(f.Platform), SocialWords.Of(f.Format), f.Posts, f.MedianReach, f.MedianViews, f.InteractionRate, f.Sample,
                    SocialWords.Of(f.Confidence))).ToList(),
                report.Pillars.Select(p => new SocialKindPerformance(
                    SocialWords.Of(p.Platform), p.Pillar ?? "(no pillar)", p.Posts, p.MedianReach, p.MedianViews, p.InteractionRate, p.Sample,
                    SocialWords.Of(p.Confidence))).ToList(),
                ranked.Where(p => p.Standing == SocialStanding.Above).Take(Max).Select(SocialStandings.Of).ToList(),
                ranked.Where(p => p.Standing == SocialStanding.Below).Reverse().Take(Max).Select(SocialStandings.Of).ToList(),
                report.Posts.Count - ranked.Count),
            []);
    }
}

/// <param name="Share">Its share, in hundredths, of the parts the platform listed (its top places, never everyone).</param>
public sealed record SocialAudiencePart(string Key, long People, decimal Share);

public sealed record SocialAudienceAges(string Band, long Women, long Men, long Unknown, decimal Share);

/// <param name="Audience">followers, engaged (people who interacted) or reached.</param>
/// <param name="Countries">Two-letter country codes, largest first.</param>
public sealed record SocialAudienceGroup(
    string Audience, IReadOnlyList<SocialAudiencePart> Countries, IReadOnlyList<SocialAudiencePart> Cities, IReadOnlyList<SocialAudienceAges> Ages);

/// <param name="AverageDailyReach">Followers and non-followers reached on the average day; never a total.</param>
/// <param name="NonFollowerShare">The share that were not followers, in hundredths.</param>
public sealed record SocialFollowerSplit(long? Followers, long? NonFollowers, decimal? NonFollowerShare);

/// <param name="SnapshotDay">The day the audience was read (once a week); null when none was taken yet.</param>
/// <param name="FollowersNeeded">The platform describes an audience only from this many followers.</param>
/// <param name="AverageDailyReach">Null where the platform doesn't split by followers (Facebook) or nothing was read.</param>
public sealed record SocialAccountAudience(
    string Platform, string Name, long? Followers, int FollowersNeeded, DateOnly? SnapshotDay, IReadOnlyList<SocialAudienceGroup> Groups,
    int? DaysRead, SocialFollowerSplit? AverageDailyReach, SocialFollowerSplit? Views, IReadOnlyList<SocialAudiencePart>? ViewsByKind);

public sealed record SocialAudienceReport(DateOnly From, DateOnly To, string? LastRead, bool Stale, IReadOnlyList<SocialAccountAudience> Accounts);

/// <summary>Who the company's accounts reach.</summary>
public sealed class GetSocialAudienceTool(ISocialAudienceService audience, IClock clock) : ProtonReadTool<SocialAnalyticsInput>
{
    public override string Name => "get_social_audience";

    public override string Description =>
        "Who the company's Facebook and Instagram accounts reach: for followers, the people reached and the people who engaged, the top " +
        "countries and cities and the ages by gender, as of the latest weekly snapshot; and, over a span of days (the last 30 by " +
        "default), followers against non-followers in reach and views, and views by kind of content. Shares are of the places the " +
        "platform listed, not of everyone. An account with no groups has no snapshot yet: say so, with its followers and the number needed.";

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.Of<SocialAnalyticsController>(nameof(SocialAnalyticsController.Audience));

    public override string? OnlyInDomain => DomainCodes.Social;

    protected override ProtonShown ShownOf(SocialAnalyticsInput input, ProtonToolOutput output, ProtonToolContext context)
        => SocialAnalyticsPlaces.On(
            input, output.Data is SocialAudienceReport report ? new DayRange(report.From, report.To) : null, ProtonPageTab.Audience, ProtonSpot.SocialDiscovery);

    protected override async Task<ProtonToolOutput> RunAsync(SocialAnalyticsInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var query = input.Query(context);
        await context.ValidateAsync(query, cancellationToken);
        var report = await audience.GetAudienceAsync(query, cancellationToken);
        return new ProtonToolOutput(
            new SocialAudienceReport(
                report.From, report.To, report.LastReadAt is { } read ? clock.Local(read) : null, report.Stale,
                report.Accounts.Select(a => new SocialAccountAudience(
                    SocialWords.Of(a.Platform), a.Name, a.Followers, a.FollowersNeeded, a.SnapshotDay,
                    a.Groups.Select(g => new SocialAudienceGroup(
                        SocialWords.Of(g.Audience), g.Countries.Select(Part).ToList(), g.Cities.Select(Part).ToList(),
                        g.Ages.Select(b => new SocialAudienceAges(b.Band, b.Women, b.Men, b.Unknown, b.Share)).ToList())).ToList(),
                    a.Discovery?.DaysRead,
                    a.Discovery is { } reach ? Split(reach.Reach) : null,
                    a.Discovery is { } views ? Split(views.Views) : null,
                    a.Discovery?.ViewsByType.Select(Part).ToList())).ToList()),
            []);
    }

    private static SocialAudiencePart Part(SocialShareResponse share) => new(share.Key, share.Value, share.Share);

    private static SocialFollowerSplit Split(SocialFollowSplitResponse split) => new(split.Followers, split.NonFollowers, split.NonFollowerShare);
}

/// <param name="Hours">The block of hours, company time: "18:00-21:00".</param>
/// <param name="Posts">Everything that went out in the block over the year.</param>
/// <param name="Sample">How many of them could be compared.</param>
/// <param name="AgainstUsual">The middle post's reach as a multiple of the usual for its format at its age; 1 is usual.</param>
/// <param name="Confidence">not_enough (under 5: not a finding), early_signal, or reliable.</param>
public sealed record SocialPostingSlot(string Weekday, string Hours, int Posts, int Sample, decimal? AgainstUsual, string Confidence);

/// <param name="NetFollowers">How followers moved that week; null when they weren't read on both sides of it.</param>
public sealed record SocialPostingWeek(DateOnly WeekStart, int Posts, long? NetFollowers);

/// <param name="Windows">The blocks worth recommending, best first. Empty: not enough posts yet to recommend any.</param>
/// <param name="OtherSlots">Every other block something went out in, for context only.</param>
/// <param name="LongestGapDays">The most days between one posting day and the next in the span.</param>
public sealed record SocialAccountPublishing(
    string Platform, string Name, int PostsCompared, IReadOnlyList<SocialPostingSlot> Windows, IReadOnlyList<SocialPostingSlot> OtherSlots,
    int PostsInSpan, decimal PostsPerWeek, int? LongestGapDays, IReadOnlyList<SocialPostingWeek> Weeks);

/// <param name="SlotsFrom">The blocks stand on the posts from this day to <paramref name="To"/>.</param>
public sealed record SocialPublishingReport(
    DateOnly From, DateOnly To, DateOnly SlotsFrom, string? LastRead, bool Stale, IReadOnlyList<SocialAccountPublishing> Accounts);

/// <summary>When the company's posts did well and how steadily it posts.</summary>
public sealed class GetSocialPublishingTimesTool(ISocialAudienceService audience, IClock clock) : ProtonReadTool<SocialAnalyticsInput>
{
    public override string Name => "get_social_publishing_times";

    public override string Description =>
        "When to post and how steadily the company posts, for each account: the recommended windows (blocks of hours on a weekday, " +
        "company time, where the company's own posts of the last year did at least as well as usual for their format at their age, " +
        "best first, each with its sample and confidence), every other block something went out in, and over a span of days (the last " +
        "30 by default) the posts a week, the longest gap and each week's posts beside how followers moved. With no windows there " +
        "aren't enough posts yet to recommend a time: say so. A week's posts and followers are set side by side, not cause and effect.";

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.Of<SocialAnalyticsController>(nameof(SocialAnalyticsController.Publishing));

    public override string? OnlyInDomain => DomainCodes.Social;

    protected override ProtonShown ShownOf(SocialAnalyticsInput input, ProtonToolOutput output, ProtonToolContext context)
        => SocialAnalyticsPlaces.On(
            input, output.Data is SocialPublishingReport report ? new DayRange(report.From, report.To) : null, ProtonPageTab.Publishing,
            ProtonSpot.SocialPublishingFigures);

    protected override async Task<ProtonToolOutput> RunAsync(SocialAnalyticsInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var query = input.Query(context);
        await context.ValidateAsync(query, cancellationToken);
        var report = await audience.GetPublishingAsync(query, cancellationToken);
        SocialPostingSlot Slot(SocialSlotResponse s) => new(
            s.Weekday.ToString(), $"{s.Hour:00}:00-{s.Hour + report.SlotHours:00}:00", s.Posts, s.Sample, s.MedianAgainstUsual, SocialWords.Of(s.Confidence));
        return new ProtonToolOutput(
            new SocialPublishingReport(
                report.From, report.To, report.SlotsFrom, report.LastReadAt is { } read ? clock.Local(read) : null, report.Stale,
                report.Accounts.Select(a => new SocialAccountPublishing(
                    SocialWords.Of(a.Platform), a.Name, a.Compared,
                    a.Windows.Select(Slot).ToList(),
                    a.Slots.Where(s => !a.Windows.Contains(s)).Select(Slot).ToList(),
                    a.Consistency.Posts, a.Consistency.PostsPerWeek, a.Consistency.LongestGapDays,
                    a.Consistency.Weeks.Select(w => new SocialPostingWeek(w.WeekStart, w.Posts, w.NetFollowers)).ToList())).ToList()),
            []);
    }
}

/// <param name="Name">Null for the posts that are in no campaign.</param>
/// <param name="MedianAgainstUsual">The middle post's reach as a multiple of the usual for its format at its age; 1 is usual.</param>
public sealed record SocialCampaignResultLine(
    long? CampaignId, string? Name, int PostsOut, int Boosted, DateOnly? FirstDay, DateOnly? LastDay, long? MedianReach, long? Interactions,
    decimal? InteractionRatePercent, decimal? MedianAgainstUsual, int Sample, string Confidence, long? BestPostId);

public sealed record SocialCampaignResultsReport(DateOnly From, DateOnly To, string? LastRead, bool Stale, IReadOnlyList<SocialCampaignResultLine> Campaigns);

/// <summary>Which content campaigns earned their effort.</summary>
public sealed class GetSocialCampaignResultsTool(ISocialAnalyticsWorkspaceService workspace, IClock clock) : ProtonReadTool<SocialAnalyticsInput>
{
    public override string Name => "get_social_campaign_results";

    public override string Description =>
        "How each content campaign's posts did over a span of days (the last 30 by default): posts out, how many ran as ads, the " +
        "middle post's reach, interactions added up, the interaction rate, and the middle post's reach against the usual for its " +
        "format at its age (1 is usual), with the sample that stands on and its confidence, and the best post's id. The last row " +
        "with no name gathers the posts in no campaign. Boosted posts and posts out under 2 days are left out of the medians. " +
        "These are organic figures: what the ads spent is get_social_paid_media's.";

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.Of<SocialAnalyticsController>(nameof(SocialAnalyticsController.Campaigns));

    public override string? OnlyInDomain => DomainCodes.Social;

    protected override ProtonShown ShownOf(SocialAnalyticsInput input, ProtonToolOutput output, ProtonToolContext context)
        => SocialAnalyticsPlaces.On(
            input, output.Data is SocialCampaignResultsReport report ? new DayRange(report.From, report.To) : null, ProtonPageTab.Campaigns);

    protected override async Task<ProtonToolOutput> RunAsync(SocialAnalyticsInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var query = input.Query(context);
        await context.ValidateAsync(query, cancellationToken);
        var report = await workspace.GetCampaignsAsync(query, cancellationToken);
        return new ProtonToolOutput(
            new SocialCampaignResultsReport(
                report.From, report.To, report.LastReadAt is { } read ? clock.Local(read) : null, report.Stale,
                report.Campaigns.Select(c => new SocialCampaignResultLine(
                    c.CampaignId, c.Name, c.PostsOut, c.Boosted, c.FirstDay, c.LastDay, c.MedianReach, c.Interactions, c.InteractionRate,
                    c.MedianAgainstUsual, c.Sample, SocialWords.Of(c.Confidence), c.Best?.PostId)).ToList()),
            []);
    }
}

/// <param name="Link">The campaign's name, "bio link", or "total".</param>
/// <param name="AgreedRevenueUsd">Null when the person asking may not see money.</param>
public sealed record SocialOutcomeLine(
    long? CampaignId, string Link, int PostsOut, long? PostReachAddedUp, int? WebsiteVisits, int? Visitors, int? ContactFormSendsByGoogle,
    int EnquiriesKept, int Clients, decimal? AgreedRevenueUsd);

public sealed record SocialOutcomesReport(
    DateOnly From, DateOnly To, string? VisitsLastRead, bool RevenueShown, IReadOnlyList<SocialOutcomeLine> Links, SocialOutcomeLine Total,
    int EnquiriesFromUnknownLinks, int ClientsFromUnknownLinks);

/// <summary>What social media led to outside the platforms: visits, enquiries, clients and revenue per tagged link.</summary>
public sealed class GetSocialOutcomesTool(ISocialOutcomesService outcomes, IClock clock) : ProtonReadTool<SocialAnalyticsInput>
{
    public override string Name => "get_social_outcomes";

    public override string Description =>
        "What social media led to over a span of days (the last 30 by default), for each content campaign with a tagged link, " +
        "the bio link, and in total: posts out and their reach added up (someone who saw two posts counts twice), the website " +
        "visits its links brought as Google Analytics counts them (a floor: only visitors who accepted analytics; null when the " +
        "visits were never read), how often Google saw the contact form sent in those visits, the enquiries the app kept that " +
        "arrived by its links, the clients those became, and those clients' agreed revenue in USD net of TVA across all their " +
        "projects (only for someone who may see money). Each step is counted by a different system in its own way: give them " +
        "side by side and never work out a conversion rate from one step to the next. Enquiries from unknown links arrived by a " +
        "link the app didn't tag: unknown, never \"not from social media\". The app's own boosts send people to a chat or a " +
        "form, not the website, so they bring no visits here.";

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.Of<SocialAnalyticsController>(nameof(SocialAnalyticsController.Outcomes));

    public override string? OnlyInDomain => DomainCodes.Social;

    protected override ProtonShown ShownOf(SocialAnalyticsInput input, ProtonToolOutput output, ProtonToolContext context)
        => SocialAnalyticsPlaces.On(
            input, output.Data is SocialOutcomesReport report ? new DayRange(report.From, report.To) : null, ProtonPageTab.Campaigns, ProtonSpot.SocialOutcomes);

    protected override async Task<ProtonToolOutput> RunAsync(SocialAnalyticsInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var query = input.Query(context);
        await context.ValidateAsync(query, cancellationToken);
        var report = await outcomes.GetAsync(query, cancellationToken);
        return new ProtonToolOutput(
            new SocialOutcomesReport(
                report.From, report.To, report.VisitsReadAt is { } read ? clock.Local(read) : null, report.SeesRevenue,
                report.Lines.Select(l => Line(l, l.BioLink ? "bio link" : l.Name ?? "a removed campaign")).ToList(), Line(report.Total, "total"),
                report.UntracedEnquiries, report.UntracedClients),
            []);
    }

    private static SocialOutcomeLine Line(SocialOutcomeLineResponse l, string link)
        => new(l.CampaignId, link, l.PostsOut, l.PostReach, l.Sessions, l.Visitors, l.ContactSends, l.Enquiries, l.Clients, l.AgreedRevenue);
}

/// <param name="Kind">trend, strategy, underperformance, boost or schedule.</param>
/// <param name="Tone">good (good news), try (something to try) or look (something to look at), as the page groups them.</param>
/// <param name="Sample">The posts behind it; null when it stands on the account's days.</param>
public sealed record SocialFindingLine(
    string Kind, string Tone, string Code, string Platform, string What, string Why, string Do, IReadOnlyList<SocialFindingFigureResponse> Figures, int? Sample,
    string? Confidence, long? PostId);

public sealed record SocialFindingsReport(DateOnly From, DateOnly To, string? LastRead, bool Stale, IReadOnlyList<SocialFindingLine> Findings);

/// <summary>The Overview's findings, the same ones the page shows.</summary>
public sealed class GetSocialFindingsTool(ISocialFindingsService findings, IClock clock) : ProtonReadTool<SocialAnalyticsInput>
{
    public override string Name => "get_social_findings";

    public override string Description =>
        "Up to five findings about the company's social media over a span of days (the last 30 by default), the same ones the " +
        "Analytics page shows: a reach that moved against the span before, a format that reaches further than another, the post " +
        "furthest under its usual, a post worth boosting, and the best window to post in or a long gap. Each says what happened, " +
        "why it matters and what to do, with the figures it stands on, the posts behind it (sample) and its confidence. They are " +
        "worked out by fixed rules, so give them as they are: add no cause and no figure of your own. An empty list means the " +
        "figures can't carry a finding yet: say so.";

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.Of<SocialAnalyticsController>(nameof(SocialAnalyticsController.Findings));

    public override string? OnlyInDomain => DomainCodes.Social;

    protected override ProtonShown ShownOf(SocialAnalyticsInput input, ProtonToolOutput output, ProtonToolContext context)
        => SocialAnalyticsPlaces.On(
            input, output.Data is SocialFindingsReport report ? new DayRange(report.From, report.To) : null, ProtonPageTab.Overview, ProtonSpot.SocialFindings);

    protected override async Task<ProtonToolOutput> RunAsync(SocialAnalyticsInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var query = input.Query(context);
        await context.ValidateAsync(query, cancellationToken);
        var report = await findings.GetAsync(query, cancellationToken);
        return new ProtonToolOutput(
            new SocialFindingsReport(
                report.From, report.To, report.LastReadAt is { } read ? clock.Local(read) : null, report.Stale,
                report.Findings.Select(f => new SocialFindingLine(
                    SocialWords.Of(f.Kind), SocialWords.Of(f.Tone), f.Code, SocialWords.Of(f.Platform), f.What, f.Why, f.Do, f.Figures, f.Sample,
                    f.Confidence is { } confidence ? SocialWords.Of(confidence) : null, f.PostId)).ToList()),
            []);
    }
}

public sealed record SocialTaggedLinksInput
{
    [Description("The content campaign the link is for. Leave out for the link in an account's bio.")]
    public long? CampaignId { get; init; }

    [Description("The page of the company's website as a path, like /projects/villa-x. Leave out for the home page.")]
    public string? Path { get; init; }
}

public sealed record SocialTaggedLinkLine(string Platform, bool Paid, string Url);

public sealed record SocialTaggedLinksReport(string? Campaign, string Path, IReadOnlyList<SocialTaggedLinkLine> Links);

/// <summary>The links to the website that the app tags, so visits can be traced to a platform and campaign.</summary>
public sealed class GetSocialTaggedLinksTool(ISocialLinksService links) : ProtonReadTool<SocialTaggedLinksInput>
{
    public override string Name => "get_social_tagged_links";

    public override string Description =>
        "The links to a page of the company's website, tagged so its visits can be traced back: one for Facebook and one for " +
        "Instagram, each as an ordinary (organic) link and as one for a paid ad. Give a campaign to tag the link for it; with none " +
        "it is the link for an account's bio. Use the link exactly as given whenever a caption, story or bio should send people " +
        "to the website: an untagged link's visits can't be told apart. A link in an Instagram caption can't be tapped, so there " +
        "say \"link in bio\" instead.";

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.Of<SocialLinksController>(nameof(SocialLinksController.Tagged));

    public override string? OnlyInDomain => DomainCodes.Social;

    protected override ProtonShown ShownOf(SocialTaggedLinksInput input, ProtonToolOutput output, ProtonToolContext context)
        => ProtonShown.On(ProtonResultPlace.OnSurface(ProtonSurface.SocialTaggedLinks));

    protected override async Task<ProtonToolOutput> RunAsync(SocialTaggedLinksInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var query = new SocialTaggedLinksQuery { CampaignId = input.CampaignId, Path = input.Path };
        await context.ValidateAsync(query, cancellationToken);
        var answer = await links.TaggedAsync(query, cancellationToken);
        return new ProtonToolOutput(
            new SocialTaggedLinksReport(
                answer.CampaignName, answer.Path, answer.Links.Select(l => new SocialTaggedLinkLine(SocialWords.Of(l.Platform), l.Paid, l.Url)).ToList()),
            []);
    }
}
