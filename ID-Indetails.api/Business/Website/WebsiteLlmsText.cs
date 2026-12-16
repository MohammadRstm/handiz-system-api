using System.Text;
using static ID_Indetails.api.Business.Website.WebsiteText;

namespace ID_Indetails.api.Business.Website;

/// <summary>
/// The company and its work in brief, as Markdown for AI assistants (https://llmstxt.org): what it does, where its
/// studios are, how to reach it, each project and each job taking applications, with a link. Only what the website
/// itself shows; while it is under construction, the projects and the Studio page are left out as they are on the website.
/// </summary>
public static class WebsiteLlmsText
{
    public static string Build(PublicSite site, string origin)
    {
        var name = WebsitePages.SiteName;
        var text = new StringBuilder($"# {name}\n\n> {name} is an architecture studio");
        if (site.Services.Count > 0)
        {
            text.Append($" offering {List(site.Services.Select(s => Plain(s.Title)).ToList())}");
        }

        if (site.Studios.Count > 0)
        {
            text.Append($", with studios in {List(site.Studios.Select(s => $"{s.City}, {s.Country}").Distinct().ToList())}");
        }

        text.Append($". Also written {List(WebsitePages.AlternateNames)}.\n\n## Company\n\n- Website: {origin}/\n");
        if (site.Email is not null)
        {
            text.Append($"- Email: {site.Email}\n");
        }

        foreach (var studio in site.Studios)
        {
            var details = new[] { studio.Address, studio.Phone }.Where(d => d.Length > 0).ToList();
            text.Append($"- Studio in {studio.City}, {studio.Country}{(details.Count > 0 ? $": {string.Join(", ", details)}" : string.Empty)}\n");
        }

        foreach (var link in site.SocialLinks)
        {
            text.Append($"- {Plain(link.Label)}: {link.Url}\n");
        }

        if (site.Services.Count > 0)
        {
            text.Append("\n## Services\n\n");
            foreach (var service in site.Services)
            {
                text.Append($"- {Plain(service.Title)}: {Plain(service.Description)}\n");
            }
        }

        if (!site.UnderConstruction && site.Projects.Count > 0)
        {
            text.Append("\n## Projects\n\n");
            foreach (var project in site.Projects)
            {
                text.Append($"- [{Link(project.Title)}]({origin}{WebsitePages.ProjectPath(project)}): ")
                    .Append($"{project.TypeLabel} in {WebsitePages.Place(project.Location)}, {project.Year}, ")
                    .Append($"{WebsitePages.StatusLabel(project.Status).ToLowerInvariant()}. {Summary(project.Description, 300)}\n");
            }
        }

        if (site.Jobs.Count > 0)
        {
            text.Append("\n## Open positions\n\n");
            foreach (var job in site.Jobs)
            {
                var terms = WebsitePages.JobTerms(job);
                text.Append($"- [{Link(job.Title)}]({origin}{WebsitePages.JobPath(job)}): {WebsitePages.JobFacts(job)}")
                    .Append(terms.Length > 0 ? $" · {terms}\n" : "\n");
            }
        }

        text.Append("\n## Pages\n\n");
        if (!site.UnderConstruction)
        {
            text.Append($"- [Projects]({origin}/): every project, on a globe and in a list\n");
            text.Append($"- [Studio and services]({origin}/studio): what the studio does\n");
        }

        text.Append($"- [Careers]({origin}/careers): the open positions, and a form to send a CV\n");
        text.Append($"- [Contact]({origin}/contact): email, phones and studio addresses\n");
        return text.ToString();
    }

    /// <summary>A link's text, with no bracket that would end it early.</summary>
    private static string Link(string title) => Plain(title).Replace("[", "(").Replace("]", ")");
}
