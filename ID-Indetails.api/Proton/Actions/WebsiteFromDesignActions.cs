using System.ComponentModel;
using System.Globalization;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Controllers;
using ID_Indetails.api.DTO.Request.Website;
using ID_Indetails.api.DTO.Response.Projects;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Exceptions.Base;
using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Proton.Ui;
using ID_Indetails.api.Services.Files.Abstraction;
using ID_Indetails.api.Services.Portal.Abstraction;
using ID_Indetails.api.Services.Projects.Abstraction;
using ID_Indetails.api.Services.Website.Abstraction;

namespace ID_Indetails.api.Proton.Actions;

/*
 * Puts one of the company's projects on its public website in one card. Proton reads
 * the project, its files and above all its presentation PDF, then proposes the whole website project: its text, type,
 * place, concept and pictures taken from the project itself (its photo and the images among its files). Confirmed with
 * the title shown on the card to check, it creates the website project linked to the project (so its status and year follow it), copies the
 * chosen pictures in, and publishes it. In the Website family, like the other website actions.
 */

/// <param name="ItemId">An image file's item id among the project's files; null for the project's own photo.</param>
public sealed record WebsitePictureSource(long? ItemId, string Name);

public sealed record WebsiteFromDesignArgs(
    long ProjectId, WebsiteProjectRequest Request, WebsitePictureSource Card, WebsitePictureSource Page, IReadOnlyList<WebsitePictureSource> Gallery);

public sealed record WebsiteFromDesignInput : ProtonActionInput
{
    [Description("The project's id, from find.")]
    public required long ProjectId { get; init; }

    [Description("The title the website shows, usually the project's name.")]
    public required string Title { get; init; }

    [Description("Its kind as the website shows it: villa, residential, hotel, resort, restaurant, office, interior, " +
        "masterplan… or one of the website's existing types (get_website_projects).")]
    public required string Type { get; init; }

    [Description("in_progress or completed. Leave out to follow the project's own status.")]
    public WebsiteProjectStatus? Status { get; init; }

    [Description("The year shown. Leave out to follow the project (completion, else target, else start year).")]
    public int? Year { get; init; }

    [Description("The client's name as the website may show it; leave out to keep it private.")]
    public string? Client { get; init; }

    [Description("A city of the country, as the website lists them.")]
    public string? City { get; init; }

    public string? Country { get; init; }

    [Description("What the website says about it: 2 to 4 sentences, written from the project's description and its presentation file.")]
    public required string Description { get; init; }

    [Description("The design concept: one paragraph from the presentation file's concept, in your words.")]
    public string? ConceptDescription { get; init; }

    [Description("The card picture (shown tall in the project lists): an image file's item_id from get_project_files. Leave out for the project's photo.")]
    public long? CardItemId { get; init; }

    [Description("The page picture (shown wide across the top of its page): an image file's item_id. Leave out for the project's photo.")]
    public long? PageItemId { get; init; }

    [Description("Up to 8 more image files' item_id for the page's gallery, the best first. Images only, never the PDF.")]
    public IReadOnlyList<long>? GalleryItemIds { get; init; }

    [Description("Show it on the website at once (true, the default) or add it as a draft (false).")]
    public bool? Published { get; init; }
}

/// <summary>
/// Puts a project on the public website, filled from the project and its presentation file, with its pictures copied
/// from the project. Confirmed with the title shown on the card to check.
/// </summary>
public sealed class ProposeWebsiteFromDesignTool(
    IWebsiteProjectService website, IProjectService projects, IPortalContentService files, IFileService uploads) : ProtonActionTool<WebsiteFromDesignInput, WebsiteFromDesignArgs>
{
    public const string ToolName = "propose_website_from_design";

    private const int MaxGallery = 8;

    public override string Name => ToolName;

    public override string Description =>
        "Propose putting one of the company's projects (usually Design) on the public website, all at once: its text, " +
        "type, place, concept and pictures from the project itself, published once the user checks the title on the card. First read " +
        "the project, list its files with get_project_files, and read its presentation PDF (usually titled presentation, " +
        "concept or booklet) with read_project_file to write the description and concept and find the type, place and " +
        "year. Pick the pictures among the project's image files (renders, photos): a strong exterior view for the page " +
        "picture, one that crops well tall for the card. Not for a project already on the website: change that one with " +
        "propose_website_project.";

    public override ProtonActionRisk Risk => ProtonActionRisk.Medium;

    public override ProtonEndpoint Endpoint { get; } = ProtonEndpoint.OfWrite<WebsiteController>(nameof(WebsiteController.CreateProject));

    protected override async Task<(WebsiteFromDesignArgs, ProtonPreview, ProtonRef?)> ProposeAsync(
        WebsiteFromDesignInput input, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var project = await projects.GetAsync(input.ProjectId, cancellationToken);
        var existing = (await website.ListAsync(cancellationToken)).Projects.FirstOrDefault(p => p.LinkedProject?.Id == project.Id);
        if (existing is not null)
        {
            throw new ProtonToolInputException(
                $"{project.Title} is already on the website as \"{existing.Title}\" (website project {existing.Id}). Change that one with propose_website_project.");
        }

        // the pictures: images among the project's own files, or its photo
        var images = await WebsiteCopies.ImagesAsync(files, project, cancellationToken);
        var card = WebsiteCopies.Source(project, images, input.CardItemId, "card picture");
        var page = WebsiteCopies.Source(project, images, input.PageItemId, "page picture");
        var gallery = (input.GalleryItemIds ?? []).Distinct().Take(MaxGallery).Select(id => WebsiteCopies.Source(project, images, id, "gallery")).ToList();

        var request = new WebsiteProjectRequest
        {
            Title = input.Title.Trim(), Type = input.Type.Trim(), Status = input.Status, Year = input.Year,
            Client = WebsiteText.Clean(input.Client), City = WebsiteText.Clean(input.City), Country = WebsiteText.Clean(input.Country),
            Description = WebsiteText.Clean(input.Description), ConceptDescription = WebsiteText.Clean(input.ConceptDescription),
            ProjectId = project.Id, HeroAlt = input.Title.Trim(), Published = input.Published ?? true,
        };

        var lines = WebsiteText.Lines(null, request).Where(l => l.Label != "On the website").ToList();
        if (request.Status is null) lines.Insert(2, new ProtonChange("Status", null, "follows the project"));
        if (request.Year is null) lines.Insert(3, new ProtonChange("Year", null, "follows the project"));
        if (request.ConceptDescription is not null) lines.Add(new ProtonChange("Concept", null, ProtonText.Cut(request.ConceptDescription, 200)!));
        lines.Add(new ProtonChange("Card picture", null, card.Name));
        lines.Add(new ProtonChange("Page picture", null, page.Name));
        if (gallery.Count > 0)
        {
            lines.Add(new ProtonChange("Gallery", null, $"{gallery.Count.ToString(CultureInfo.InvariantCulture)} pictures: {string.Join(", ", gallery.Select(g => g.Name))}"));
        }

        lines.Add(new ProtonChange("Linked to", null, project.Title));
        lines.Add(new ProtonChange("On the website", null, request.Published ? "published" : "draft"));

        return (new WebsiteFromDesignArgs(project.Id, request, card, page, gallery),
            new ProtonPreview($"Put {request.Title} on the website", lines,
                request.Published
                    ? "It shows on the public website as soon as you confirm, with these pictures copied from the project."
                    : "It is added as a draft with these pictures: the website doesn't show it yet.",
                Confirm: ProtonConfirm.Typed, Phrase: request.Title, Area: DomainCodes.Website),
            new ProtonRef(ProtonRefType.Project, project.Id, project.Title, project.Domain));
    }

    protected override object? RequestOf(WebsiteFromDesignArgs args) => args.Request;

    protected override ProtonResultPlace PlaceOf(WebsiteFromDesignArgs args, ProtonActionDone done) => ProtonResultPlace.OnPage(ProtonPage.WebsiteProjects);

    protected override async Task<ProtonActionDone> ExecuteAsync(WebsiteFromDesignArgs args, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var project = await projects.GetAsync(args.ProjectId, cancellationToken);
        var card = await WebsiteCopies.CopyAsync(files, uploads, project, args.Card, cancellationToken);
        // its own copy even when it is the same picture: a file is attached to one thing only
        var page = await WebsiteCopies.CopyAsync(files, uploads, project, args.Page, cancellationToken);
        var created = await website.CreateAsync(args.Request with { ThumbnailFileId = card, HeroFileId = page }, cancellationToken);

        var added = 0;
        try
        {
            foreach (var picture in args.Gallery)
            {
                var file = await WebsiteCopies.CopyAsync(files, uploads, project, picture, cancellationToken);
                await website.AddImageAsync(created.Id, new WebsiteImageRequest { FileId = file, Alt = picture.Name }, cancellationToken);
                added++;
            }
        }
        catch (AppException refused)
        {
            throw new PartlyDoneException(refused,
                $"{created.Title} was {(created.Published ? "published" : "added as a draft")} on the website, with {added} of its {args.Gallery.Count} gallery pictures.");
        }

        var shown = created.Published ? "Published" : "Added as a draft:";
        return new ProtonActionDone($"{shown} {created.Title} on the website, with {2 + args.Gallery.Count} pictures from the project.", "website_project", created.Id,
            [new ProtonRef(ProtonRefType.WebsiteProject, created.Id, created.Title, DomainCodes.Website)]);
    }
}

/// <summary>
/// A company project's pictures as the website takes them: the images among its files (read with the same access as the
/// file's link) or its photo, copied in as the user's own upload so the website's own checks (type, size, owner) apply.
/// </summary>
internal static class WebsiteCopies
{
    public const long MaxPictureBytes = 30 * 1024 * 1024;

    /// <summary>The project's image files by item id: a Design project's files only, as the website takes them.</summary>
    public static async Task<IReadOnlyDictionary<long, string>> ImagesAsync(IPortalContentService files, ProjectResponse project, CancellationToken cancellationToken)
        => project.Domain == DomainCodes.Design
            ? (await files.GetAsync(project.Id, cancellationToken)).Items.Where(i => !i.Removed && i.CanBeHero).ToDictionary(i => i.Id, i => i.Title)
            : new Dictionary<long, string>();

    /// <summary>One of <paramref name="images"/>, or the project's photo when no item is named.</summary>
    public static WebsitePictureSource Source(ProjectResponse project, IReadOnlyDictionary<long, string> images, long? itemId, string what)
    {
        if (itemId is { } id)
        {
            return images.TryGetValue(id, out var title)
                ? new WebsitePictureSource(id, title)
                : throw new ProtonToolInputException($"File {id} isn't one of {project.Title}'s pictures: use the item_id of a JPEG, PNG or WebP image from get_project_files.");
        }

        return project.PhotoFileId is not null
            ? new WebsitePictureSource(null, "the project's photo")
            : throw new ProtonToolInputException($"{project.Title} has no photo: choose the {what} among its image files (get_project_files).");
    }

    /// <summary>A copy of one of the project's pictures, uploaded as the user's own file so the website can take it.</summary>
    public static async Task<long> CopyAsync(
        IPortalContentService files, IFileService uploads, ProjectResponse project, WebsitePictureSource source, CancellationToken cancellationToken)
    {
        byte[] bytes;
        string name;
        if (source.ItemId is { } itemId)
        {
            var file = await files.ReadAsync(project.Id, itemId, MaxPictureBytes, cancellationToken);
            bytes = file.Data ?? throw new BusinessRuleException(ErrorCodes.FileTypeNotAllowed, $"{file.Title} is too large to copy to the website.");
            name = file.FileName;
        }
        else
        {
            var photo = await uploads.OpenAsync(project.PhotoFileId ?? throw new NotFoundException("The project has no photo."), null, cancellationToken);
            await using var content = photo.Content;
            using var buffer = new MemoryStream();
            await content.CopyToAsync(buffer, cancellationToken);
            bytes = buffer.ToArray();
            name = photo.Name;
        }

        using var stream = new MemoryStream(bytes);
        return (await uploads.UploadAsync(stream, name, bytes.Length, cancellationToken)).Id;
    }
}
