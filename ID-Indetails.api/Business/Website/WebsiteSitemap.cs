using System.Globalization;
using System.Xml.Linq;

namespace ID_Indetails.api.Business.Website;

/// <summary>
/// The website's pages for search engines (https://www.sitemaps.org), with each project's photos for Google Images.
/// Privacy is left out, and while the website is under construction only the pages it keeps open are listed: Careers,
/// each job taking applications, and Contact.
/// </summary>
public static class WebsiteSitemap
{
    private static readonly XNamespace Sitemap = "http://www.sitemaps.org/schemas/sitemap/0.9";
    private static readonly XNamespace Image = "http://www.google.com/schemas/sitemap-image/1.1";

    /// <param name="changed">When each project was last edited, by slug.</param>
    public static string Build(PublicSite site, IReadOnlyDictionary<string, DateTime> changed, string origin)
    {
        var urls = new List<XElement>();
        if (!site.UnderConstruction)
        {
            var projects = site.Projects.Where(p => changed.ContainsKey(p.Slug)).Select(p => changed[p.Slug]).ToList();
            urls.Add(Url(origin + "/", projects.Count > 0 ? projects.Max() : null));
            urls.Add(Url(origin + "/studio", null));
        }

        urls.Add(Url(origin + "/careers", site.Jobs.Count > 0 ? site.Jobs.Max(j => j.OpenedAt) : null));
        urls.Add(Url(origin + "/contact", null));
        if (!site.UnderConstruction)
        {
            foreach (var project in site.Projects)
            {
                var url = Url(origin + WebsitePages.ProjectPath(project), changed.TryGetValue(project.Slug, out var at) ? at : null);
                url.Add(new[] { project.Hero }.Concat(project.Gallery).Concat(project.ConceptImages)
                    .Select(image => new XElement(Image + "image", new XElement(Image + "loc", origin + image.Src))));
                urls.Add(url);
            }
        }

        urls.AddRange(site.Jobs.Select(job => Url(origin + WebsitePages.JobPath(job), job.OpenedAt)));

        var root = new XElement(Sitemap + "urlset", new XAttribute(XNamespace.Xmlns + "image", Image), urls);
        return $"<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n{root}";
    }

    private static XElement Url(string location, DateTime? changed)
    {
        var url = new XElement(Sitemap + "url", new XElement(Sitemap + "loc", location));
        if (changed is { } at)
        {
            url.Add(new XElement(Sitemap + "lastmod", at.ToString("yyyy-MM-ddTHH:mm:ss'Z'", CultureInfo.InvariantCulture)));
        }

        return url;
    }
}
