using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using ID_Indetails.api.Business.Website;
using ID_Indetails.api.DTO.Response.Website;
using ID_Indetails.api.Enums;
using Shouldly;

namespace ID_Indetails.UnitTests.Business;

public class WebsitePagesTests
{
    private const string Origin = "https://id-indetails.com";

    [Theory]
    [InlineData("/", WebsitePageKind.Home, null)]
    [InlineData("/projects", WebsitePageKind.Home, null)]
    [InlineData("/projects/", WebsitePageKind.Home, null)]
    [InlineData("/projects/villa-rizk", WebsitePageKind.Project, "villa-rizk")]
    [InlineData("/projects/villa-rizk/", WebsitePageKind.Project, "villa-rizk")]
    [InlineData("/projects/villa-rizk/photos", WebsitePageKind.NotFound, null)]
    [InlineData("/studio", WebsitePageKind.Studio, null)]
    [InlineData("/careers", WebsitePageKind.Careers, null)]
    [InlineData("/careers/", WebsitePageKind.Careers, null)]
    [InlineData("/careers/architect", WebsitePageKind.Job, "architect")]
    [InlineData("/careers/architect/", WebsitePageKind.Job, "architect")]
    [InlineData("/careers/architect/apply", WebsitePageKind.NotFound, null)]
    [InlineData("/contact/", WebsitePageKind.Contact, null)]
    [InlineData("/privacy", WebsitePageKind.Privacy, null)]
    [InlineData("/about", WebsitePageKind.NotFound, null)]
    [InlineData("studio", WebsitePageKind.NotFound, null)]
    [InlineData("", WebsitePageKind.NotFound, null)]
    [InlineData(null, WebsitePageKind.NotFound, null)]
    public void Addresses_are_read_the_way_the_website_reads_them(string? path, WebsitePageKind kind, string? slug)
        => WebsiteRoute.Of(path).ShouldBe(new WebsiteRoute(kind, slug));

    [Fact]
    public void A_project_page_has_its_title_as_heading_and_says_what_and_where_it_is()
    {
        var page = WebsitePages.Build("/projects/villa-rizk", Site(Project()), Origin);

        page.Status.ShouldBe(200);
        page.Head.ShouldContain("<title>Villa Rizk · Villa in Beirut, Lebanon · ID-Indetails</title>");
        page.Head.ShouldContain($"<link rel=\"canonical\" href=\"{Origin}/projects/villa-rizk\">");
        page.Head.ShouldContain($"<meta property=\"og:image\" content=\"{Origin}/api/public/website/files/2\">");
        page.Head.ShouldNotContain("noindex");
        page.Body.ShouldContain("<h1>Villa Rizk</h1>");
        page.Body.ShouldContain("<p>A family villa with <strong>38 rooms</strong>.</p><p>Built in stone.</p>");
        page.Body.ShouldContain("alt=\"The villa at dusk\"");
    }

    [Fact]
    public void A_project_is_described_to_search_engines_with_its_photos_and_place()
    {
        var graph = Graph(WebsitePages.Build("/projects/villa-rizk", Site(Project()), Origin).Head);

        var work = Thing(graph, "CreativeWork");
        work.GetProperty("name").GetString().ShouldBe("Villa Rizk");
        work.GetProperty("description").GetString().ShouldBe("A family villa with 38 rooms. Built in stone.");
        work.GetProperty("creator").GetProperty("@id").GetString().ShouldBe($"{Origin}/#organization");
        work.GetProperty("locationCreated").GetProperty("address").GetProperty("addressCountry").GetString().ShouldBe("LB");
        work.GetProperty("image").EnumerateArray().Select(i => i.GetProperty("contentUrl").GetString())
            .ShouldBe([$"{Origin}/api/public/website/files/2", $"{Origin}/api/public/website/files/3"]);
        Thing(graph, "BreadcrumbList").GetProperty("itemListElement").GetArrayLength().ShouldBe(2);
    }

    [Fact]
    public void An_approximate_position_is_not_given_as_the_project_s_own()
    {
        var project = Project() with { Location = new PublicPlace("Beirut", "Lebanon", "LB", 33.89m, 35.5m, Approximate: true) };

        var work = Thing(Graph(WebsitePages.Build("/projects/villa-rizk", Site(project), Origin).Head), "CreativeWork");

        work.GetProperty("locationCreated").TryGetProperty("geo", out _).ShouldBeFalse();
    }

    [Fact]
    public void The_company_is_described_with_its_logo_studios_and_profiles()
    {
        var organization = Thing(Graph(WebsitePages.Build("/", Site(Project()), Origin).Head), "Organization");

        organization.GetProperty("@id").GetString().ShouldBe($"{Origin}/#organization");
        organization.GetProperty("logo").GetString().ShouldBe($"{Origin}/favicon.svg");
        organization.GetProperty("email").GetString().ShouldBe("contact@example.com");
        organization.GetProperty("sameAs").EnumerateArray().Select(s => s.GetString()).ShouldBe(["https://www.instagram.com/example"]);
        var studio = organization.GetProperty("department").EnumerateArray().Single();
        studio.GetProperty("@type").GetString().ShouldBe("LocalBusiness");
        studio.GetProperty("telephone").GetString().ShouldBe("+961 1 234 567");
        studio.GetProperty("address").GetProperty("addressLocality").GetString().ShouldBe("Beirut");
    }

    [Fact]
    public void The_home_page_lists_every_project_with_a_link()
    {
        var page = WebsitePages.Build("/", Site(Project(), Project("Le Gray", "le-gray")), Origin);

        page.Status.ShouldBe(200);
        page.Head.ShouldContain($"<link rel=\"canonical\" href=\"{Origin}/\">");
        page.Body.ShouldContain("<a href=\"/projects/villa-rizk\">Villa Rizk</a>");
        page.Body.ShouldContain("<a href=\"/projects/le-gray\">Le Gray</a>");
    }

    [Fact]
    public void The_projects_address_is_the_home_page()
        => WebsitePages.Build("/projects", Site(Project()), Origin).Head.ShouldContain($"<link rel=\"canonical\" href=\"{Origin}/\">");

    [Theory]
    [InlineData("/projects/gone", "Project not found")]
    [InlineData("/nowhere", "Page not found")]
    public void An_address_that_is_no_page_is_a_404_that_asks_not_to_be_indexed(string path, string heading)
    {
        var page = WebsitePages.Build(path, Site(Project()), Origin);

        page.Status.ShouldBe(404);
        page.Head.ShouldContain("<meta name=\"robots\" content=\"noindex\">");
        page.Head.ShouldNotContain("canonical");
        page.Body.ShouldContain($"<h1>{heading}</h1>");
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/projects/villa-rizk")]
    [InlineData("/studio")]
    public void Under_construction_the_pages_are_a_503_that_asks_not_to_be_indexed(string path)
    {
        var page = WebsitePages.Build(path, Site(Project()) with { UnderConstruction = true }, Origin);

        page.Status.ShouldBe(503);
        page.Head.ShouldContain("noindex");
        page.Body.ShouldContain("<h1>Under construction</h1>");
        page.Body.ShouldNotContain("/studio");
    }

    [Theory]
    [InlineData("/contact")]
    [InlineData("/privacy")]
    public void Under_construction_contact_and_privacy_stay_open(string path)
    {
        var page = WebsitePages.Build(path, Site(Project()) with { UnderConstruction = true }, Origin);

        page.Status.ShouldBe(200);
        page.Body.ShouldNotContain("/studio");
    }

    [Fact]
    public void The_contact_page_gives_the_email_phones_and_addresses()
    {
        var page = WebsitePages.Build("/contact", Site(Project()), Origin);

        page.Body.ShouldContain("<a href=\"mailto:contact@example.com\">contact@example.com</a>");
        page.Body.ShouldContain("<a href=\"tel:+9611234567\">+961 1 234 567</a>");
        page.Body.ShouldContain("<p>Mar Mikhael, Beirut</p>");
        Graph(page.Head).ShouldContain(t => t.GetProperty("@type").GetString() == "ContactPage");
    }

    [Fact]
    public void The_studio_page_describes_each_service()
    {
        var page = WebsitePages.Build("/studio", Site(Project()), Origin);

        page.Body.ShouldContain("<h3>Interior design</h3>");
        var service = Thing(Graph(page.Head), "Service");
        service.GetProperty("name").GetString().ShouldBe("Interior design");
        service.GetProperty("areaServed").EnumerateArray().Select(a => a.GetProperty("name").GetString()).ShouldBe(["Lebanon"]);
    }

    [Fact]
    public void Text_typed_in_the_website_area_can_t_add_markup_or_end_the_structured_data()
    {
        var project = Project("Villa <script>alert(1)</script>", "villa") with
        {
            Description = "Ends here </script><script>alert(2)</script> & \"quoted\"",
            Hero = new PublicImage("/api/public/website/files/2", "\"><img src=x onerror=alert(3)>"),
        };

        var page = WebsitePages.Build("/projects/villa", Site(project), Origin);

        page.Body.ShouldNotContain("<script");
        page.Body.ShouldNotContain("<img src=x");
        page.Head.ShouldNotContain("<img src=x");
        Regex.Matches(page.Head, "<script").Count.ShouldBe(1);
        Regex.Matches(page.Head, "</script>").Count.ShouldBe(1);
        Thing(Graph(page.Head), "CreativeWork").GetProperty("name").GetString().ShouldBe("Villa <script>alert(1)</script>");
    }

    [Fact]
    public void Descriptions_are_cut_after_a_word_and_lose_their_stars()
    {
        WebsiteText.Summary("A **bold** start.").ShouldBe("A bold start.");
        var summary = WebsiteText.Summary(string.Join(' ', Enumerable.Repeat("stone", 60)));
        summary.Length.ShouldBeLessThanOrEqualTo(160);
        summary.ShouldEndWith("stone…");
    }

    [Fact]
    public void Paragraphs_keep_their_line_breaks_and_stress()
        => WebsiteText.Paragraphs("One\nline **two**\r\n\r\nThree <b>").ShouldBe("<p>One<br>line <strong>two</strong></p><p>Three &lt;b&gt;</p>");

    [Fact]
    public void The_sitemap_lists_the_pages_and_each_project_with_its_photos()
    {
        var changed = new Dictionary<string, DateTime> { ["villa-rizk"] = new(2026, 11, 2, 9, 30, 0, DateTimeKind.Utc) };

        var sitemap = XDocument.Parse(WebsiteSitemap.Build(Site(Project()), changed, Origin));

        XNamespace ns = "http://www.sitemaps.org/schemas/sitemap/0.9";
        XNamespace image = "http://www.google.com/schemas/sitemap-image/1.1";
        sitemap.Descendants(ns + "loc").Select(l => l.Value)
            .ShouldBe([$"{Origin}/", $"{Origin}/studio", $"{Origin}/careers", $"{Origin}/contact", $"{Origin}/projects/villa-rizk"]);
        var project = sitemap.Descendants(ns + "url").Last();
        project.Element(ns + "lastmod")!.Value.ShouldBe("2026-11-02T09:30:00Z");
        project.Descendants(image + "loc").Select(l => l.Value)
            .ShouldBe([$"{Origin}/api/public/website/files/2", $"{Origin}/api/public/website/files/3"]);
    }

    [Fact]
    public void Under_construction_the_sitemap_lists_only_the_pages_that_stay_open()
    {
        var site = Site(Project()) with { UnderConstruction = true, Jobs = [JobSummary()] };

        var sitemap = XDocument.Parse(WebsiteSitemap.Build(site, new Dictionary<string, DateTime>(), Origin));

        sitemap.Descendants().Where(e => e.Name.LocalName == "loc").Select(l => l.Value)
            .ShouldBe([$"{Origin}/careers", $"{Origin}/contact", $"{Origin}/careers/architect"]);
    }

    [Fact]
    public void The_llms_text_names_the_company_its_studios_and_projects()
    {
        var text = WebsiteLlmsText.Build(Site(Project()), Origin);

        text.ShouldStartWith("# ID-Indetails\n\n> ID-Indetails is an architecture studio offering Interior design, with studios in Beirut, Lebanon.");
        text.ShouldContain("- Studio in Beirut, Lebanon: Mar Mikhael, Beirut, +961 1 234 567");
        text.ShouldContain($"- [Villa Rizk]({Origin}/projects/villa-rizk): Villa in Beirut, Lebanon, 2024, completed.");
    }

    [Fact]
    public void Under_construction_the_llms_text_leaves_the_projects_out()
        => WebsiteLlmsText.Build(Site(Project()) with { UnderConstruction = true }, Origin).ShouldNotContain("/projects/");

    [Fact]
    public void The_careers_page_lists_each_open_job_with_its_facts_and_terms()
    {
        var site = Site(Project()) with { Jobs = [JobSummary(), JobSummary("site-engineer", "Site Engineer") with { Pay = null, ClosesOn = null }] };

        var page = WebsitePages.Build("/careers", site, Origin);

        page.Status.ShouldBe(200);
        page.Head.ShouldContain("<title>Careers · ID-Indetails</title>");
        page.Head.ShouldContain($"<link rel=\"canonical\" href=\"{Origin}/careers\">");
        page.Head.ShouldContain("content=\"Work with ID-Indetails: Architect in Beirut and Site Engineer in Beirut. Or send us your CV for the next roles.\"");
        page.Body.ShouldContain("<h1>Work with us.</h1>");
        page.Body.ShouldContain("<li><a href=\"/careers/architect\">Architect</a><p>Beirut, Lebanon · Hybrid · Full time</p><p>$1,500–$2,500 a month · Apply by 31 January 2027</p></li>");
        page.Body.ShouldContain("<li><a href=\"/careers/site-engineer\">Site Engineer</a><p>Beirut, Lebanon · Hybrid · Full time</p></li>");
        var list = Thing(Graph(page.Head), "CollectionPage").GetProperty("mainEntity").GetProperty("itemListElement");
        list.EnumerateArray().Select(i => i.GetProperty("item").GetString()).ShouldBe([$"{Origin}/careers/architect", $"{Origin}/careers/site-engineer"]);
    }

    [Fact]
    public void With_no_open_job_the_careers_page_still_asks_for_cvs()
    {
        var page = WebsitePages.Build("/careers", Site(Project()), Origin);

        page.Status.ShouldBe(200);
        page.Body.ShouldContain("<p>There are no open positions right now. You can still send us your CV below.</p>");
        page.Head.ShouldContain("content=\"Work with ID-Indetails. See the roles open now, or send us your CV for the next ones.\"");
    }

    [Fact]
    public void A_job_page_has_its_title_facts_text_and_requirements()
    {
        var page = WebsitePages.Build("/careers/architect", Site(Project()) with { Jobs = [JobSummary()] }, Origin, Job());

        page.Status.ShouldBe(200);
        page.Head.ShouldContain("<title>Architect · Careers · ID-Indetails</title>");
        page.Head.ShouldContain($"<link rel=\"canonical\" href=\"{Origin}/careers/architect\">");
        page.Body.ShouldContain("<h1>Architect</h1><p>Beirut, Lebanon · Hybrid · Full time</p><p>$1,500–$2,500 a month · Apply by 31 January 2027</p>");
        page.Body.ShouldContain("<h2>The role</h2><p>Designs villas.</p><p>Works with **the** site team.</p>");
        page.Body.ShouldContain("<h2>What you need</h2><ul><li>3 years of residential design</li></ul><h2>Good to have</h2><ul><li>Knows Revit</li></ul>");
        Thing(Graph(page.Head), "BreadcrumbList").GetProperty("itemListElement").GetArrayLength().ShouldBe(3);
    }

    [Fact]
    public void A_job_is_described_for_google_job_search()
    {
        var graph = Graph(WebsitePages.Build("/careers/architect", Site(Project()), Origin, Job()).Head);

        var posting = Thing(graph, "JobPosting");
        posting.GetProperty("title").GetString().ShouldBe("Architect");
        posting.GetProperty("description").GetString().ShouldBe(
            "<p>Designs villas.</p><p>Works with **the** site team.</p><p>What you need:</p><ul><li>3 years of residential design</li></ul>"
            + "<p>Good to have:</p><ul><li>Knows Revit</li></ul>");
        posting.GetProperty("datePosted").GetString().ShouldBe("2026-12-01T08:00:00Z");
        posting.GetProperty("validThrough").GetString().ShouldBe("2027-01-31T23:59:59");
        posting.GetProperty("employmentType").GetString().ShouldBe("FULL_TIME");
        var employer = posting.GetProperty("hiringOrganization");
        employer.GetProperty("@id").GetString().ShouldBe($"{Origin}/#organization");
        employer.GetProperty("name").GetString().ShouldBe("ID-Indetails");
        employer.GetProperty("sameAs").GetString().ShouldBe($"{Origin}/");
        var address = posting.GetProperty("jobLocation").GetProperty("address");
        address.GetProperty("addressLocality").GetString().ShouldBe("Beirut");
        address.GetProperty("addressCountry").GetString().ShouldBe("LB");
        posting.TryGetProperty("jobLocationType", out _).ShouldBeFalse();
        var salary = posting.GetProperty("baseSalary");
        salary.GetProperty("currency").GetString().ShouldBe("USD");
        salary.GetProperty("value").GetProperty("minValue").GetDecimal().ShouldBe(1500);
        salary.GetProperty("value").GetProperty("maxValue").GetDecimal().ShouldBe(2500);
        salary.GetProperty("value").GetProperty("unitText").GetString().ShouldBe("MONTH");
        posting.GetProperty("directApply").GetBoolean().ShouldBeTrue();
        posting.GetProperty("url").GetString().ShouldBe($"{Origin}/careers/architect");
        Thing(graph, "WebPage").GetProperty("mainEntity").GetProperty("@id").GetString().ShouldBe(posting.GetProperty("@id").GetString());
    }

    [Fact]
    public void A_remote_job_names_the_country_people_can_apply_from()
    {
        var job = Job() with { Summary = JobSummary(workplace: JobWorkplace.Remote) with { Pay = new PublicJobPay(2000, 2000, "USD"), ClosesOn = null } };

        var posting = Thing(Graph(WebsitePages.Build("/careers/architect", Site(Project()), Origin, job).Head), "JobPosting");

        posting.GetProperty("jobLocationType").GetString().ShouldBe("TELECOMMUTE");
        posting.GetProperty("applicantLocationRequirements").GetProperty("name").GetString().ShouldBe("Lebanon");
        posting.TryGetProperty("jobLocation", out _).ShouldBeFalse();
        posting.TryGetProperty("validThrough", out _).ShouldBeFalse();
        posting.GetProperty("baseSalary").GetProperty("value").GetProperty("value").GetDecimal().ShouldBe(2000);
    }

    [Theory]
    [InlineData(1500, 2500, "USD", "$1,500–$2,500 a month")]
    [InlineData(1500, 1500, "EUR", "€1,500 a month")]
    [InlineData(1500, null, "USD", "From $1,500 a month")]
    [InlineData(null, 2500, "LBP", "Up to LBP 2,500 a month")]
    public void Pay_reads_the_way_the_website_writes_it(int? min, int? max, string currency, string text)
        => WebsitePages.JobTerms(JobSummary() with { Pay = new PublicJobPay(min, max, currency), ClosesOn = null }).ShouldBe(text);

    [Fact]
    public void A_job_with_hidden_pay_has_no_salary()
    {
        var job = Job() with { Summary = JobSummary() with { Pay = null } };

        var page = WebsitePages.Build("/careers/architect", Site(Project()), Origin, job);

        Thing(Graph(page.Head), "JobPosting").TryGetProperty("baseSalary", out _).ShouldBeFalse();
        page.Body.ShouldContain("<p>Apply by 31 January 2027</p>");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_closed_or_unknown_job_is_a_404_that_asks_not_to_be_indexed(bool otherJobGiven)
    {
        var page = WebsitePages.Build("/careers/gone", Site(Project()), Origin, otherJobGiven ? Job() : null);

        page.Status.ShouldBe(404);
        page.Head.ShouldContain("<title>Job closed · ID-Indetails</title>");
        page.Head.ShouldContain("<meta name=\"robots\" content=\"noindex\">");
        page.Head.ShouldNotContain("JobPosting");
        page.Body.ShouldContain("<h1>This job is closed</h1>");
        page.Body.ShouldContain("<a href=\"/careers\">See open positions</a>");
    }

    [Theory]
    [InlineData("/careers")]
    [InlineData("/careers/architect")]
    public void Under_construction_the_careers_pages_stay_open(string path)
    {
        var page = WebsitePages.Build(path, Site(Project()) with { UnderConstruction = true, Jobs = [JobSummary()] }, Origin, Job());

        page.Status.ShouldBe(200);
        page.Head.ShouldNotContain("noindex");
        page.Body.ShouldNotContain("/studio");
    }

    [Fact]
    public void Every_page_links_to_careers()
        => WebsitePages.Build("/", Site(Project()), Origin).Body.ShouldContain("<a href=\"/careers\">Careers</a>");

    [Fact]
    public void Text_typed_for_a_job_can_t_add_markup_or_end_the_structured_data()
    {
        var job = new PublicJob(
            JobSummary(title: "Architect <script>alert(1)</script>"),
            "Ends here </script><script>alert(2)</script>",
            ["<img src=x onerror=alert(3)>"],
            [],
            JobPortfolioRule.Optional);

        var page = WebsitePages.Build("/careers/architect", Site(Project()), Origin, job);

        page.Body.ShouldNotContain("<script");
        page.Body.ShouldNotContain("<img src=x");
        Regex.Matches(page.Head, "<script").Count.ShouldBe(1);
        Regex.Matches(page.Head, "</script>").Count.ShouldBe(1);
        Thing(Graph(page.Head), "JobPosting").GetProperty("title").GetString().ShouldBe("Architect <script>alert(1)</script>");
    }

    [Fact]
    public void The_sitemap_lists_each_open_job_with_when_it_was_posted()
    {
        var sitemap = XDocument.Parse(WebsiteSitemap.Build(Site(Project()) with { Jobs = [JobSummary()] }, new Dictionary<string, DateTime>(), Origin));

        XNamespace ns = "http://www.sitemaps.org/schemas/sitemap/0.9";
        var job = sitemap.Descendants(ns + "url").Single(u => u.Element(ns + "loc")!.Value == $"{Origin}/careers/architect");
        job.Element(ns + "lastmod")!.Value.ShouldBe("2026-12-01T08:00:00Z");
        sitemap.Descendants(ns + "url").Single(u => u.Element(ns + "loc")!.Value == $"{Origin}/careers").Element(ns + "lastmod")!.Value
            .ShouldBe("2026-12-01T08:00:00Z");
    }

    [Fact]
    public void The_llms_text_lists_the_open_jobs_and_the_careers_page()
    {
        var text = WebsiteLlmsText.Build(Site(Project()) with { Jobs = [JobSummary()] }, Origin);

        text.ShouldContain($"## Open positions\n\n- [Architect]({Origin}/careers/architect): Beirut, Lebanon · Hybrid · Full time · $1,500–$2,500 a month · Apply by 31 January 2027\n");
        text.ShouldContain($"- [Careers]({Origin}/careers): ");
    }

    private static PublicWebsiteProject Project(string title = "Villa Rizk", string slug = "villa-rizk") => new(
        1,
        slug,
        title,
        "villa",
        "Villa",
        "completed",
        "The Rizk family",
        new PublicPlace("Beirut", "Lebanon", "LB", 33.8938m, 35.5018m, Approximate: false),
        2024,
        "A family villa with **38 rooms**.\n\nBuilt in stone.",
        "/api/public/website/files/1",
        new PublicImage("/api/public/website/files/2", "The villa at dusk"),
        [new PublicImage("/api/public/website/files/3", "The terrace")],
        null,
        [],
        ShowInConveyor: true,
        ConveyorOrder: 1);

    private static PublicSite Site(params PublicWebsiteProject[] projects) => new(
        projects,
        [new PublicWebsiteOffering(1, "Interior design", "Rooms shaped by light.")],
        [new PublicWebsiteLocation(1, "Beirut", "Lebanon", "LB", 33.9m, 35.5m, "Mar Mikhael, Beirut", "+961 1 234 567")],
        "contact@example.com",
        [new PublicWebsiteSocialLink(1, "Instagram", "https://www.instagram.com/example")],
        null,
        UnderConstruction: false,
        Jobs: []);

    private static PublicJobSummary JobSummary(string slug = "architect", string title = "Architect", JobWorkplace workplace = JobWorkplace.Hybrid)
        => new(
            slug,
            title,
            "Beirut",
            "Lebanon",
            "LB",
            workplace,
            JobContractType.FullTime,
            new PublicJobPay(1500, 2500, "USD"),
            new DateOnly(2027, 1, 31),
            new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc));

    private static PublicJob Job() => new(
        JobSummary(),
        "Designs villas.\n\nWorks with **the** site team.",
        ["3 years of residential design"],
        ["Knows Revit"],
        JobPortfolioRule.Optional);

    private static List<JsonElement> Graph(string head)
    {
        var json = Regex.Match(head, "<script type=\"application/ld\\+json\">(.*?)</script>", RegexOptions.Singleline).Groups[1].Value;
        using var document = JsonDocument.Parse(json);
        document.RootElement.GetProperty("@context").GetString().ShouldBe("https://schema.org");
        return document.RootElement.GetProperty("@graph").EnumerateArray().Select(t => t.Clone()).ToList();
    }

    private static JsonElement Thing(IEnumerable<JsonElement> graph, string type) => graph.Single(t => t.GetProperty("@type").GetString() == type);
}
