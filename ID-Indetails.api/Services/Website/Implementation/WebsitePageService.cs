using ID_Indetails.api.Business.Website;
using ID_Indetails.api.Configuration.Options;
using ID_Indetails.api.DTO.Response.Website;
using ID_Indetails.api.Exceptions.Base;
using ID_Indetails.api.Repositories.Website.Abstraction;
using ID_Indetails.api.Services.Talent.Abstraction;
using ID_Indetails.api.Services.Website.Abstraction;
using Microsoft.Extensions.Options;

namespace ID_Indetails.api.Services.Website.Implementation;

/// <summary>
/// The website's pages, sitemap and llms.txt, built from exactly what its public API serves (the careers pages' jobs
/// included), so crawlers read what visitors see. Addresses are on Website:PublicUrl, never on the address a request
/// came in on.
/// </summary>
public sealed class WebsitePageService(
    IPublicWebsiteService website,
    IPublicCareersService careers,
    IWebsiteRepository repository,
    IOptions<WebsiteOptions> options) : IWebsitePageService
{
    private string Origin => options.Value.Origin;

    public async Task<PublicWebsitePage> PageAsync(string? path, CancellationToken cancellationToken = default)
    {
        var site = await SiteAsync(cancellationToken);
        var route = WebsiteRoute.Of(path);
        var job = route.Kind == WebsitePageKind.Job ? await OpenJobAsync(route.Slug!, cancellationToken) : null;
        return WebsitePages.Build(path, site, Origin, job);
    }

    public async Task<string> SitemapAsync(CancellationToken cancellationToken = default)
    {
        var site = await SiteAsync(cancellationToken);
        var changed = (await repository.ProjectsAsync(publishedOnly: true, cancellationToken)).ToDictionary(p => p.Slug, p => p.UpdatedAt ?? p.CreatedAt);
        return WebsiteSitemap.Build(site, changed, Origin);
    }

    public async Task<string> LlmsTextAsync(CancellationToken cancellationToken = default)
        => WebsiteLlmsText.Build(await SiteAsync(cancellationToken), Origin);

    private async Task<PublicSite> SiteAsync(CancellationToken cancellationToken)
    {
        // one after another: the reads share one database context
        var projects = await website.ProjectsAsync(cancellationToken);
        var services = await website.ServicesAsync(cancellationToken);
        var studios = await website.LocationsAsync(cancellationToken);
        var contact = await website.ContactAsync(cancellationToken);
        var social = await website.SocialLinksAsync(cancellationToken);
        var settings = await website.SettingsAsync(cancellationToken);
        var jobs = await careers.JobsAsync(cancellationToken);
        return new PublicSite(projects, services, studios, contact.Email, social, settings.FaviconUrl, settings.UnderConstruction, jobs.Jobs);
    }

    /// <summary>The job, while it takes applications; null for one that is closed or was never open, which is a 404 page.</summary>
    private async Task<PublicJob?> OpenJobAsync(string slug, CancellationToken cancellationToken)
    {
        try
        {
            return await careers.JobAsync(slug, cancellationToken);
        }
        catch (NotFoundException)
        {
            return null;
        }
    }
}
