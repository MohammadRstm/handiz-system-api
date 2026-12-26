using ID_Indetails.api.Business.Website;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Controllers;
using ID_Indetails.api.Exceptions.Base;
using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Services.Website.Abstraction;

namespace ID_Indetails.api.Proton.Ui.Targets;

/// <summary>
/// The Website area: the company's public website, its projects and content. A service, so nothing here carries a
/// business. Saving there changes the public website, which opening never does.
/// </summary>
public static class WebsiteTargets
{
    /// <summary>
    /// What its content pages read, behind the projects page's permission (the content GET can't be named:
    /// ControllerBase has methods of that name too).
    /// </summary>
    public static ProtonEndpoint WebsiteRead => ProtonEndpoint.Of<WebsiteController>(nameof(WebsiteController.Projects));

    public static readonly ProtonTargetArea Area = new(
        "Website",
        "the company's own public website (not a business or a client's)",
        new Dictionary<ProtonPage, ProtonPageSpec>
        {
            [ProtonPage.WebsiteProjects] = new("the website's projects", "the projects shown on the website, not Design's projects",
                WebsiteRead, DomainCodes.Website, Company: true),
            [ProtonPage.WebsiteAnalytics] = new("the website's analytics", "the website's visits",
                ProtonEndpoint.Of<WebsiteAnalyticsController>(nameof(WebsiteAnalyticsController.Report)), DomainCodes.Website, Company: true)
            {
                Days = new ProtonPageDays(WebsiteAnalyticsRules.FirstDay, WebsiteAnalyticsRules.MaxDays),
            },
            [ProtonPage.WebsiteServices] = new("the website's services", "the services the website lists",
                WebsiteRead, DomainCodes.Website, Company: true),
            [ProtonPage.WebsiteLocations] = new("the website's locations", "the places the website lists",
                WebsiteRead, DomainCodes.Website, Company: true),
            [ProtonPage.WebsiteContact] = new("the website's contact and social links", "the website's email and its links to social accounts",
                WebsiteRead, DomainCodes.Website, Company: true),
            [ProtonPage.WebsiteSite] = new("the website's site settings", "favicon, under construction, watermark check",
                WebsiteRead, DomainCodes.Website, Company: true),
            [ProtonPage.WebsiteStaff] = new("the website's staff", "the Website area's admins",
                ProtonEndpoint.Of<EmployeesController>(nameof(EmployeesController.List)), DomainCodes.Website, Company: true),
            [ProtonPage.WebsiteSettings] = new("the Website area's settings", "the Website area's settings page, not the site's",
                null, DomainCodes.Website, Company: true),
        },
        new Dictionary<ProtonSurface, ProtonSurfaceSpec>
        {
            [ProtonSurface.NewWebsiteProject] = new("the new website project form", "add a project to the website",
                ProtonEndpoint.OfWrite<WebsiteController>(nameof(WebsiteController.CreateProject)), OnlyIn: DomainCodes.Website),
            [ProtonSurface.EditWebsiteProject] = new("the website project's form", "one website project, to look at or change",
                ProtonEndpoint.OfWrite<WebsiteController>(nameof(WebsiteController.UpdateProject)), ProtonRefType.WebsiteProject, DomainCodes.Website),
            [ProtonSurface.NewWebsiteService] = new("the new service form", "add a service to the website",
                ProtonEndpoint.OfWrite<WebsiteController>(nameof(WebsiteController.AddService)), OnlyIn: DomainCodes.Website),
            [ProtonSurface.NewWebsiteLocation] = new("the new location form", "add a location to the website",
                ProtonEndpoint.OfWrite<WebsiteController>(nameof(WebsiteController.AddLocation)), OnlyIn: DomainCodes.Website),
            [ProtonSurface.NewWebsiteSocialLink] = new("the new social link form", "add a link to a social account to the website",
                ProtonEndpoint.OfWrite<WebsiteController>(nameof(WebsiteController.AddSocialLink)), OnlyIn: DomainCodes.Website),
            [ProtonSurface.InviteWebsiteStaff] = new("the website's invite form", "invite an admin to the Website area",
                ProtonEndpoint.OfWrite<InvitationsController>(nameof(InvitationsController.Create)), OnlyIn: DomainCodes.Website, EmailsSomeone: true),
        },
        new Dictionary<ProtonRefType, ProtonRecordKind>
        {
            [ProtonRefType.WebsiteProject] = new("website project", "one project on the company's public website",
                ProtonRecords.WebsiteProjectGet, WebsiteRead, Area: DomainCodes.Website),
            [ProtonRefType.WebsiteService] = new("website service", "one service listed on the public website, not a Design service",
                WebsiteRead, WebsiteRead, Area: DomainCodes.Website),
            [ProtonRefType.WebsiteLocation] = new("website location", "one office listed on the public website, not a project site",
                WebsiteRead, WebsiteRead, Area: DomainCodes.Website),
            [ProtonRefType.WebsiteSocialLink] = new("website social link", "one footer link on the public website to the company's own social profile, not a post",
                WebsiteRead, WebsiteRead, Area: DomainCodes.Website),
        });
}

/// <summary>
/// Reads the Website area's services, offices and social links through the content service, as the content pages do:
/// the website's content is one small read, so each is found in it and searched by name.
/// </summary>
public sealed class WebsiteRecordReader(IWebsiteContentService content) : IProtonRecordReader
{
    public bool Reads(ProtonRefType type) => type is ProtonRefType.WebsiteService or ProtonRefType.WebsiteLocation or ProtonRefType.WebsiteSocialLink;

    public async Task<ProtonOpenable> ReadAsync(ProtonRefType type, long id, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var rows = Rows(type, await content.GetAsync(cancellationToken)).Where(r => r.Id == id).ToList();
        var row = rows.Count == 1 ? rows[0] : throw new NotFoundException("That isn't on the website.");
        var record = new ProtonRef(type, row.Id, row.Name, DomainCodes.Website);
        return new ProtonOpenable(record, ProtonUiCommand.Open(record));
    }

    public async Task<IReadOnlyList<FoundRecord>> SearchAsync(
        ProtonRefType type, string text, int max, ProtonToolContext context, CancellationToken cancellationToken) =>
        Rows(type, await content.GetAsync(cancellationToken))
            .Where(r => r.Name.Contains(text.Trim(), StringComparison.OrdinalIgnoreCase))
            .Take(max)
            .Select(r => new FoundRecord(type, r.Id, r.Name, DomainCodes.Website, null))
            .ToList();

    private static IEnumerable<(long Id, string Name)> Rows(ProtonRefType type, DTO.Response.Website.WebsiteContentResponse all) => type switch
    {
        ProtonRefType.WebsiteService => all.Services.Select(s => (s.Id, s.Title)),
        ProtonRefType.WebsiteLocation => all.Locations.Select(l => (l.Id, $"{l.City}, {l.Country}")),
        ProtonRefType.WebsiteSocialLink => all.SocialLinks.Select(l => (l.Id, l.Label)),
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, "Not a Website record."),
    };
}

/// <summary>The item the Website area's windows open on, checked as their pages check it. None is checked yet.</summary>
public sealed class WebsiteSurfaceRules : IProtonSurfaceRules
{
    public bool Checks(ProtonSurface surface) => false;

    public Task<long?> ItemAsync(OpenSurfaceInput input, ProtonRef? record, ProtonToolContext context, CancellationToken cancellationToken) =>
        Task.FromResult<long?>(null);
}
