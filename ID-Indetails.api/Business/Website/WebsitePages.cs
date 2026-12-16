using System.Globalization;
using System.Text;
using ID_Indetails.api.DTO.Response.Website;
using static ID_Indetails.api.Business.Website.WebsiteText;

namespace ID_Indetails.api.Business.Website;

/// <summary>Everything the website shows, as its public API reads it.</summary>
/// <param name="Jobs">The jobs taking applications, newest first, as the careers page lists them.</param>
public sealed record PublicSite(
    IReadOnlyList<PublicWebsiteProject> Projects,
    IReadOnlyList<PublicWebsiteOffering> Services,
    IReadOnlyList<PublicWebsiteLocation> Studios,
    string? Email,
    IReadOnlyList<PublicWebsiteSocialLink> SocialLinks,
    string? FaviconUrl,
    bool UnderConstruction,
    IReadOnlyList<PublicJobSummary> Jobs)
{
    /// <summary>The project a page without its own photo shows in link previews: the strip's first, else the first.</summary>
    public PublicWebsiteProject? Featured
        => Projects.Where(p => p.ShowInConveyor).OrderBy(p => p.ConveyorOrder).FirstOrDefault() ?? Projects.FirstOrDefault();

    /// <summary>The company's mark: the favicon chosen in the Website area, else the website's own.</summary>
    public string Logo => FaviconUrl ?? WebsitePages.DefaultLogo;

    public IReadOnlyList<string> StudioCities => Studios.Select(s => s.City).Distinct().ToList();

    public IReadOnlyList<string> ProjectCountries => Projects.Select(p => p.Location.Country).Distinct().ToList();

    /// <summary>Where the company works: its projects' countries, then its studios'.</summary>
    public IReadOnlyList<string> Countries => ProjectCountries.Concat(Studios.Select(s => s.Country)).Distinct().ToList();
}

public enum WebsitePageKind
{
    Home,
    Project,
    Studio,
    Careers,
    Job,
    Contact,
    Privacy,
    NotFound,
}

/// <summary>Which page an address of the website is, read the way the website reads it (useSiteRoute.ts).</summary>
public sealed record WebsiteRoute(WebsitePageKind Kind, string? Slug = null)
{
    private const int MaxPathLength = 512;
    private const string ProjectsPath = "/projects";
    private const string CareersPath = "/careers";

    /// <summary>
    /// /, /projects/{slug}, /studio, /careers, /careers/{slug}, /contact and /privacy, with or without a final slash;
    /// /projects is the home page's grid.
    /// </summary>
    public static WebsiteRoute Of(string? path)
    {
        if (string.IsNullOrEmpty(path) || path[0] != '/' || path.Length > MaxPathLength)
        {
            return new(WebsitePageKind.NotFound);
        }

        var trimmed = path.TrimEnd('/');
        foreach (var (prefix, kind) in new[] { (ProjectsPath, WebsitePageKind.Project), (CareersPath, WebsitePageKind.Job) })
        {
            if (trimmed.StartsWith(prefix + "/", StringComparison.Ordinal))
            {
                var slug = trimmed[(prefix.Length + 1)..];
                return slug.Contains('/') ? new(WebsitePageKind.NotFound) : new(kind, slug);
            }
        }

        return trimmed switch
        {
            "" or ProjectsPath => new(WebsitePageKind.Home),
            "/studio" => new(WebsitePageKind.Studio),
            CareersPath => new(WebsitePageKind.Careers),
            "/contact" => new(WebsitePageKind.Contact),
            "/privacy" => new(WebsitePageKind.Privacy),
            _ => new(WebsitePageKind.NotFound),
        };
    }
}

/// <summary>
/// Each page of the website as search engines, AI crawlers and link previews read it: its head (title, description,
/// canonical address, preview tags and schema.org data), its text and links, and its status: 404 for an address that is
/// no page, 503 while the website is under construction. The website's nginx puts these into the app's page, which then
/// draws the same content (docs/website.md, "Search engines"). The texts are the website's own, kept in step with it.
/// The careers pages are in WebsitePages.Careers.cs.
/// </summary>
public static partial class WebsitePages
{
    public const string SiteName = "ID-Indetails";

    /// <summary>The company's mark among the website's own files.</summary>
    public const string DefaultLogo = "/favicon.svg";

    public const string HomeTitle = $"{SiteName} · Architecture, interior design and construction";

    /// <summary>The other spellings of the company's name, so search engines know them for the same company.</summary>
    public static readonly IReadOnlyList<string> AlternateNames = ["ID InDetails", "ID Indetails"];

    private const string Language = "en";
    private const int GallerySize = 960;

    /// <param name="job">The job a /careers/{slug} address names, when it is taking applications; null otherwise.</param>
    public static PublicWebsitePage Build(string? path, PublicSite site, string origin, PublicJob? job = null)
    {
        var route = WebsiteRoute.Of(path);
        var closed = site.UnderConstruction && !StaysOpen(route.Kind);
        var page = closed
            ? UnderConstruction()
            : route.Kind switch
            {
                WebsitePageKind.Home => Home(site, origin),
                WebsitePageKind.Project => site.Projects.FirstOrDefault(p => p.Slug == route.Slug) is { } project
                    ? Project(project, site, origin)
                    : NotFound(project: true),
                WebsitePageKind.Studio => Studio(site, origin),
                WebsitePageKind.Careers => Careers(site, origin),
                WebsitePageKind.Job => job is not null && job.Summary.Slug == route.Slug ? Job(job, site, origin) : JobClosed(),
                WebsitePageKind.Contact => Contact(site),
                WebsitePageKind.Privacy => Privacy(),
                _ => NotFound(project: false),
            };
        return new PublicWebsitePage(page.Status, Head(page, site, origin), Body(page, site));
    }

    /// <summary>The pages the website keeps open while it is under construction, as its App.tsx does.</summary>
    private static bool StaysOpen(WebsitePageKind kind)
        => kind is WebsitePageKind.Contact or WebsitePageKind.Privacy or WebsitePageKind.Careers or WebsitePageKind.Job;

    public static string ProjectTitle(PublicWebsiteProject project) => $"{project.Title} · {project.TypeLabel} in {Place(project.Location)} · {SiteName}";

    /// <summary>"City, Country", or the country alone.</summary>
    public static string Place(PublicPlace place) => place.City is null ? place.Country : $"{place.City}, {place.Country}";

    public static string ProjectPath(PublicWebsiteProject project) => $"/projects/{project.Slug}";

    public static string StatusLabel(string status) => status == "completed" ? "Completed" : "In progress";

    /// <param name="Path">The canonical address; null for a page that isn't one, which asks not to be indexed.</param>
    /// <param name="SchemaType">The schema.org kind of page.</param>
    /// <param name="Things">What else the page describes, beside the company, the website and the page.</param>
    /// <param name="Crumbs">Where the page sits, from the home page.</param>
    private sealed record Page(
        int Status,
        string Title,
        string Description,
        string? Path,
        string Main,
        string SchemaType = "WebPage",
        PublicImage? Image = null,
        bool AboutCompany = false,
        object? MainEntity = null,
        IReadOnlyList<object>? Things = null,
        IReadOnlyList<(string Name, string Path)>? Crumbs = null);

    private static Page Home(PublicSite site, string origin)
    {
        var main = new StringBuilder($"<main><h1>{SiteName} architecture projects</h1><h2>All projects</h2>");
        if (site.Projects.Count > 0)
        {
            main.Append("<ul>");
            foreach (var project in site.Projects)
            {
                main.Append($"<li><article><h3><a href=\"{ProjectPath(project)}\">{Encode(project.Title)}</a></h3>")
                    .Append($"<p>{Encode(Facts(project))}</p><p>{Encode(Summary(project.Description, 300))}</p></article></li>");
            }

            main.Append("</ul>");
        }

        main.Append("</main>");
        var list = site.Projects.Count == 0
            ? null
            : new SchemaItemList(site.Projects.Select((p, i) => new SchemaListItem(i + 1, Plain(p.Title), origin + ProjectPath(p))).ToList());
        return new Page(200, HomeTitle, Summary(HomeDescription(site)), "/", main.ToString(), "CollectionPage", AboutCompany: true, MainEntity: list);
    }

    private static string HomeDescription(PublicSite site)
    {
        var text = new StringBuilder($"Architecture, interiors and construction by {SiteName}");
        if (site.StudioCities.Count > 0)
        {
            text.Append($", from studios in {List(site.StudioCities)}");
        }

        text.Append('.');
        if (site.ProjectCountries.Count > 0)
        {
            text.Append($" Projects in {List(site.ProjectCountries)}.");
        }

        return text.ToString();
    }

    private static Page Project(PublicWebsiteProject project, PublicSite site, string origin)
    {
        var path = ProjectPath(project);
        var main = new StringBuilder("<main><article>")
            .Append($"<p>{Encode($"{project.TypeLabel} · {Place(project.Location)}")}</p>")
            .Append($"<h1>{Encode(project.Title)}</h1>")
            .Append(Picture(project.Hero, size: null))
            .Append("<h2>Description</h2>").Append(Paragraphs(project.Description))
            .Append("<dl>")
            .Append($"<dt>Status</dt><dd>{StatusLabel(project.Status)}</dd>")
            .Append(project.Client.Length > 0 ? $"<dt>Client</dt><dd>{Encode(project.Client)}</dd>" : string.Empty)
            .Append($"<dt>Location</dt><dd>{Encode(Place(project.Location))}</dd>")
            .Append($"<dt>{(project.Status == "completed" ? "Year" : "Expected")}</dt><dd>{project.Year}</dd>")
            .Append($"<dt>Type</dt><dd>{Encode(project.TypeLabel)}</dd>")
            .Append("</dl>");
        if (project.ConceptDescription is not null || project.ConceptImages.Count > 0)
        {
            main.Append("<h2>Concept</h2>").Append(project.ConceptDescription is null ? string.Empty : Paragraphs(project.ConceptDescription));
            main.AppendJoin(string.Empty, project.ConceptImages.Select(image => Picture(image, GallerySize)));
        }

        if (project.Gallery.Count > 0)
        {
            main.Append("<h2>Photos</h2>").AppendJoin(string.Empty, project.Gallery.Select(image => Picture(image, GallerySize)));
        }

        main.Append($"<aside><h2>Planning {Encode(ATypeOf(project))} of your own?</h2><a href=\"/contact\">Contact us</a></aside>");
        var index = site.Projects.ToList().IndexOf(project);
        if (site.Projects.Count > 1)
        {
            var previous = site.Projects[(index - 1 + site.Projects.Count) % site.Projects.Count];
            var next = site.Projects[(index + 1) % site.Projects.Count];
            main.Append("<nav aria-label=\"More projects\">")
                .Append($"<a href=\"{ProjectPath(previous)}\">Previous project: {Encode(previous.Title)}</a> ")
                .Append($"<a href=\"{ProjectPath(next)}\">Next project: {Encode(next.Title)}</a></nav>");
        }

        main.Append("</article></main>");

        var url = origin + path;
        var company = CompanyRef(origin);
        var location = project.Location;
        var work = new SchemaWork(
            $"{url}#project",
            Plain(project.Title),
            url,
            Plain(project.Description),
            project.TypeLabel,
            project.Year.ToString(CultureInfo.InvariantCulture),
            StatusLabel(project.Status),
            company,
            new SchemaPlace(
                Place(location),
                new SchemaAddress(null, location.City, CountryOf(location.CountryCode, location.Country)),
                location.Approximate ? null : new SchemaGeo(location.Lat, location.Lng)),
            new[] { project.Hero }.Concat(project.Gallery).Concat(project.ConceptImages)
                .Select(image => new SchemaImage(origin + image.Src, Plain(image.Alt), company, company, SiteName))
                .ToList());
        return new Page(
            200,
            ProjectTitle(project),
            Summary(project.Description),
            path,
            main.ToString(),
            Image: project.Hero,
            MainEntity: new SchemaRef(work.Id),
            Things: [work],
            Crumbs: [(SiteName, "/"), (Plain(project.Title), path)]);
    }

    private static Page Studio(PublicSite site, string origin)
    {
        var cities = List(site.StudioCities);
        var lead = "We work from the first sketch to the last detail: architecture, interiors and landscape, shaped by each site’s climate, light and craft."
            + (cities.Length > 0 ? $" Our studios are in {cities}." : string.Empty);
        var main = new StringBuilder("<main><p>Studio</p><h1>An architecture studio designing homes, hotels and residences around the world.</h1>")
            .Append($"<p>{Encode(lead)}</p>");
        if (site.Services.Count > 0)
        {
            main.Append("<section><h2>What we do</h2><ol>")
                .AppendJoin(string.Empty, site.Services.Select(s => $"<li><h3>{Encode(s.Title)}</h3><p>{Encode(s.Description)}</p></li>"))
                .Append("</ol></section>");
        }

        main.Append("<aside><h2>Have a project in mind?</h2><a href=\"/contact\">Contact us</a></aside></main>");

        var description = site.Services.Count == 0
            ? lead
            : $"{SiteName}: {List(site.Services.Select(s => s.Title).ToList())}{(cities.Length > 0 ? $", from studios in {cities}" : string.Empty)}.";
        var areas = site.Countries.Select(country => new SchemaCountry(country)).ToList();
        var services = site.Services
            .Select(s => (object)new SchemaService(s.Title, Plain(s.Description), CompanyRef(origin), areas.Count > 0 ? areas : null))
            .ToList();
        return new Page(
            200,
            $"Studio and services · {SiteName}",
            Summary(description),
            "/studio",
            main.ToString(),
            "AboutPage",
            AboutCompany: true,
            Things: services,
            Crumbs: [(SiteName, "/"), ("Studio", "/studio")]);
    }

    private static Page Contact(PublicSite site)
    {
        var main = new StringBuilder("<main><p>Contact</p><h1>Let’s talk about your project.</h1><p>Tell us what you are planning, where, and when.</p>");
        if (site.Email is not null)
        {
            main.Append($"<h2>Email</h2><p><a href=\"mailto:{Encode(site.Email)}\">{Encode(site.Email)}</a></p>");
        }

        var withPhone = site.Studios.Where(s => s.Phone.Length > 0).ToList();
        if (withPhone.Count > 0)
        {
            main.Append("<h2>Phone</h2><ul>")
                .AppendJoin(string.Empty, withPhone.Select(s => $"<li>{Encode(s.City)} {Phone(s.Phone)}</li>"))
                .Append("</ul>");
        }

        if (site.Studios.Count > 0)
        {
            main.Append("<section><h2>Our studios</h2>");
            foreach (var studio in site.Studios)
            {
                main.Append($"<article><h3>{Encode($"{studio.City}, {studio.Country}")}</h3>")
                    .Append(studio.Address.Length > 0 ? $"<p>{Encode(studio.Address)}</p>" : string.Empty)
                    .Append(studio.Phone.Length > 0 ? $"<p>{Phone(studio.Phone)}</p>" : string.Empty)
                    .Append("</article>");
            }

            main.Append("</section>");
        }

        main.Append("</main>");

        var description = new StringBuilder($"Tell {SiteName} about your project");
        if (site.Email is not null)
        {
            description.Append($": write to {site.Email}");
        }

        if (site.StudioCities.Count > 0)
        {
            description.Append($"{(site.Email is null ? ":" : ", or")} call or visit our studios in {List(site.StudioCities)}");
        }

        description.Append('.');
        return new Page(
            200,
            $"Contact · {SiteName}",
            Summary(description.ToString()),
            "/contact",
            main.ToString(),
            "ContactPage",
            AboutCompany: true,
            Crumbs: [(SiteName, "/"), ("Contact", "/contact")]);
    }

    private static Page Privacy()
    {
        const string lead = $"What the {SiteName} website collects, why, and the choices you have.";
        return new Page(
            200,
            $"Privacy · {SiteName}",
            lead,
            "/privacy",
            $"<main><p>Privacy</p><h1>How this website uses your information.</h1><p>{Encode(lead)}</p></main>",
            Crumbs: [(SiteName, "/"), ("Privacy", "/privacy")]);
    }

    private static Page NotFound(bool project)
    {
        var heading = project ? "Project not found" : "Page not found";
        var text = project
            ? "This project may have been renamed or removed. All of our work is on the home page."
            : "There is no page at this address. All of our work is on the home page.";
        return new Page(404, $"{heading} · {SiteName}", text, null, $"<main><h1>{heading}</h1><p>{text}</p><p><a href=\"/\">See all projects</a></p></main>");
    }

    private static Page UnderConstruction()
    {
        const string text = "Our new website is on its way. In the meantime, we would love to hear about your project.";
        return new Page(503, $"Under construction · {SiteName}", text, null, $"<main><h1>Under construction</h1><p>{text}</p><a href=\"/contact\">Contact us</a></main>");
    }

    private static string Head(Page page, PublicSite site, string origin)
    {
        var head = new List<string> { $"<title>{Encode(page.Title)}</title>", Meta("name", "description", page.Description) };
        if (page.Path is null)
        {
            head.Add("<meta name=\"robots\" content=\"noindex\">");
            return string.Join('\n', head);
        }

        var url = origin + page.Path;
        var image = page.Image ?? site.Featured?.Hero;
        var imageUrl = origin + (image?.Src ?? site.Logo);
        head.Add($"<link rel=\"canonical\" href=\"{Encode(url)}\">");
        head.Add(Meta("property", "og:site_name", SiteName));
        head.Add(Meta("property", "og:type", "website"));
        head.Add(Meta("property", "og:title", page.Title));
        head.Add(Meta("property", "og:description", page.Description));
        head.Add(Meta("property", "og:url", url));
        head.Add(Meta("property", "og:image", imageUrl));
        if (image is not null)
        {
            head.Add(Meta("property", "og:image:alt", Plain(image.Alt)));
        }

        head.Add(Meta("name", "twitter:card", "summary_large_image"));
        head.Add(SchemaJson.Script(Graph(page, url, imageUrl, site, origin)));
        return string.Join('\n', head);
    }

    private static SchemaGraph Graph(Page page, string url, string imageUrl, PublicSite site, string origin)
    {
        var company = CompanyRef(origin);
        var website = new SchemaRef($"{origin}/#website");
        var crumbs = page.Crumbs is null
            ? null
            : new SchemaBreadcrumbs($"{url}#breadcrumbs", page.Crumbs.Select((c, i) => new SchemaListItem(i + 1, c.Name, origin + c.Path)).ToList());
        var things = new List<object>
        {
            Organization(site, origin),
            new SchemaWebSite(website.Id, SiteName, $"{origin}/", company, Language),
            new SchemaPage(
                page.SchemaType,
                $"{url}#webpage",
                url,
                page.Title,
                page.Description,
                website,
                Language,
                About: page.AboutCompany ? company : null,
                Breadcrumb: crumbs is null ? null : new SchemaRef(crumbs.Id),
                PrimaryImageOfPage: imageUrl,
                MainEntity: page.MainEntity),
        };
        if (crumbs is not null)
        {
            things.Add(crumbs);
        }

        things.AddRange(page.Things ?? []);
        return new SchemaGraph(things);
    }

    private static SchemaOrganization Organization(PublicSite site, string origin)
    {
        var logo = origin + site.Logo;
        var studios = site.Studios
            .Select(s => new SchemaStudio(
                $"{origin}/contact#studio-{s.Id}",
                $"{SiteName} {s.City}",
                $"{origin}/contact",
                logo,
                s.Phone.Length > 0 ? s.Phone : null,
                site.Email,
                new SchemaAddress(s.Address.Length > 0 ? s.Address : null, s.City, CountryOf(s.CountryCode, s.Country)),
                new SchemaGeo(s.Lat, s.Lng)))
            .ToList();
        var social = site.SocialLinks.Select(l => l.Url).ToList();
        var services = site.Services.Select(s => s.Title).ToList();
        return new SchemaOrganization(
            CompanyRef(origin).Id,
            SiteName,
            AlternateNames,
            $"{origin}/",
            logo,
            site.Email,
            social.Count > 0 ? social : null,
            studios.Count > 0 ? studios : null,
            services.Count > 0 ? services : null);
    }

    private static string Body(Page page, PublicSite site)
    {
        var closed = site.UnderConstruction;
        // Hidden by the website's styles: the app replaces it once it runs, and a browser without scripts shows it.
        var body = new StringBuilder($"<div class=\"page-text\"><header><a href=\"/\">{SiteName}</a>");
        if (!closed)
        {
            body.Append("<nav aria-label=\"Site\"><a href=\"/studio\">Studio</a> <a href=\"/careers\">Careers</a> <a href=\"/contact\">Contact</a></nav>");
        }

        body.Append("</header>").Append(page.Main).Append("<footer>");
        if (site.SocialLinks.Count > 0)
        {
            body.Append("<nav aria-label=\"Social media\"><ul>")
                .AppendJoin(string.Empty, site.SocialLinks.Select(l => $"<li><a href=\"{Encode(l.Url)}\" rel=\"noopener noreferrer\">{Encode(l.Label)}</a></li>"))
                .Append("</ul></nav>");
        }

        body.Append("<nav aria-label=\"Footer\"><ul>")
            .Append(closed ? string.Empty : "<li><a href=\"/studio\">Studio</a></li>")
            .Append("<li><a href=\"/careers\">Careers</a></li><li><a href=\"/contact\">Contact</a></li><li><a href=\"/privacy\">Privacy</a></li></ul></nav>")
            .Append($"<p>© {SiteName}</p></footer></div>");
        return body.ToString();
    }

    private static SchemaRef CompanyRef(string origin) => new($"{origin}/#organization");

    private static string Meta(string attribute, string key, string content) => $"<meta {attribute}=\"{key}\" content=\"{Encode(content)}\">";

    private static string Picture(PublicImage image, int? size)
        => $"<img src=\"{Encode(size is null ? image.Src : $"{image.Src}?size={size}")}\" alt=\"{Encode(Plain(image.Alt))}\" loading=\"lazy\">";

    private static string Phone(string phone)
        => $"<a href=\"tel:{new string(phone.Where(c => char.IsAsciiDigit(c) || c == '+').ToArray())}\">{Encode(phone)}</a>";

    private static string Facts(PublicWebsiteProject project)
        => $"{project.TypeLabel} · {Place(project.Location)} · {project.Year} · {StatusLabel(project.Status)}";

    /// <summary>"a villa", "an office".</summary>
    private static string ATypeOf(PublicWebsiteProject project)
        => $"{("aeiou".Contains(char.ToLowerInvariant(project.TypeLabel.FirstOrDefault())) ? "an" : "a")} {project.TypeLabel.ToLowerInvariant()}";

    private static string CountryOf(string code, string name) => code.Length > 0 ? code : name;
}
