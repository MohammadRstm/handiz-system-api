using System.Globalization;
using System.Text;
using ID_Indetails.api.DTO.Response.Website;
using ID_Indetails.api.Enums;
using static ID_Indetails.api.Business.Website.WebsiteText;

namespace ID_Indetails.api.Business.Website;

/// <summary>
/// The careers pages: /careers lists the jobs taking applications, and /careers/{slug} is one of them, with its
/// JobPosting data for Google's job search. A job that is closed, or was never open, is a 404, so it leaves the search.
/// Both stay open while the website is under construction. The texts are the website's own (CareersPage.tsx,
/// JobPage.tsx and lib/jobs.ts).
/// </summary>
public static partial class WebsitePages
{
    private const string CareersTitle = $"Careers · {SiteName}";

    private const string CareersLead = "See the roles open now, or send us your CV for the next ones.";

    public static string JobPath(PublicJobSummary job) => $"/careers/{job.Slug}";

    private static string JobTitle(PublicJobSummary job) => $"{job.Title} · {CareersTitle}";

    /// <summary>"Beirut, Lebanon · On site · Full time".</summary>
    public static string JobFacts(PublicJobSummary job)
        => $"{job.City}, {job.Country} · {WorkplaceLabel(job.Workplace)} · {ContractLabel(job.ContractType)}";

    /// <summary>"$1,500–$2,500 a month · Apply by 31 January 2027"; empty when the job shows neither.</summary>
    public static string JobTerms(PublicJobSummary job)
    {
        var terms = new List<string>();
        if (job.Pay is not null && PayText(job.Pay) is { } pay)
        {
            terms.Add(pay);
        }

        if (job.ClosesOn is { } day)
        {
            terms.Add($"Apply by {day.ToString("d MMMM yyyy", CultureInfo.InvariantCulture)}");
        }

        return string.Join(" · ", terms);
    }

    private static Page Careers(PublicSite site, string origin)
    {
        var main = new StringBuilder($"<main><p>Careers</p><h1>Work with us.</h1><p>{CareersLead}</p><section><h2>Open positions</h2>");
        if (site.Jobs.Count > 0)
        {
            main.Append("<ul>");
            foreach (var job in site.Jobs)
            {
                main.Append($"<li><a href=\"{JobPath(job)}\">{Encode(job.Title)}</a><p>{Encode(JobFacts(job))}</p>")
                    .Append(JobTerms(job) is { Length: > 0 } terms ? $"<p>{Encode(terms)}</p>" : string.Empty)
                    .Append("</li>");
            }

            main.Append("</ul>");
        }
        else
        {
            main.Append("<p>There are no open positions right now. You can still send us your CV below.</p>");
        }

        main.Append("</section><section><p>Not seeing your role? Tell us what you do and send us your CV.</p></section></main>");

        var description = site.Jobs.Count == 0
            ? $"Work with {SiteName}. {CareersLead}"
            : $"Work with {SiteName}: {List(site.Jobs.Select(j => $"{j.Title} in {j.City}").ToList())}. Or send us your CV for the next roles.";
        var list = site.Jobs.Count == 0
            ? null
            : new SchemaItemList(site.Jobs.Select((j, i) => new SchemaListItem(i + 1, j.Title, origin + JobPath(j))).ToList());
        return new Page(
            200,
            CareersTitle,
            Summary(description),
            "/careers",
            main.ToString(),
            "CollectionPage",
            AboutCompany: true,
            MainEntity: list,
            Crumbs: [(SiteName, "/"), ("Careers", "/careers")]);
    }

    private static Page Job(PublicJob job, PublicSite site, string origin)
    {
        var summary = job.Summary;
        var path = JobPath(summary);
        var main = new StringBuilder("<main><p><a href=\"/careers\">All open positions</a></p><article><p>Careers</p>")
            .Append($"<h1>{Encode(summary.Title)}</h1><p>{Encode(JobFacts(summary))}</p>")
            .Append(JobTerms(summary) is { Length: > 0 } terms ? $"<p>{Encode(terms)}</p>" : string.Empty)
            .Append("<h2>The role</h2>").Append(Paragraphs(job.Description, stress: false))
            .Append(Requirements("<h2>What you need</h2>", job.MustHave))
            .Append(Requirements("<h2>Good to have</h2>", job.NiceToHave))
            .Append("</article></main>");

        var posting = JobPosting(job, origin + path, site, origin);
        return new Page(
            200,
            JobTitle(summary),
            Summary($"{JobFacts(summary)}. {job.Description}"),
            path,
            main.ToString(),
            MainEntity: new SchemaRef(posting.Id),
            Things: [posting],
            Crumbs: [(SiteName, "/"), ("Careers", "/careers"), (summary.Title, path)]);
    }

    /// <summary>A job that no longer takes applications, or an address that was never one: a 404, as the website says it.</summary>
    private static Page JobClosed()
    {
        const string text = "It no longer takes applications, or its link has changed. See the roles open now, or send us your CV for the next ones.";
        return new Page(
            404,
            $"Job closed · {SiteName}",
            text,
            null,
            $"<main><p>Careers</p><h1>This job is closed</h1><p>{text}</p><p><a href=\"/careers\">See open positions</a></p></main>");
    }

    private static SchemaJobPosting JobPosting(PublicJob job, string url, PublicSite site, string origin)
    {
        var summary = job.Summary;
        var remote = summary.Workplace == JobWorkplace.Remote;
        return new SchemaJobPosting(
            $"{url}#job",
            summary.Title,
            JobDescription(job),
            summary.OpenedAt.ToString("yyyy-MM-ddTHH:mm:ss'Z'", CultureInfo.InvariantCulture),
            summary.ClosesOn?.ToString("yyyy-MM-dd'T23:59:59'", CultureInfo.InvariantCulture),
            EmploymentType(summary.ContractType),
            new SchemaEmployer(CompanyRef(origin).Id, SiteName, $"{origin}/", origin + site.Logo),
            remote
                ? null
                : new SchemaPlace($"{summary.City}, {summary.Country}", new SchemaAddress(null, summary.City, CountryOf(summary.CountryCode, summary.Country)), null),
            remote ? "TELECOMMUTE" : null,
            remote ? new SchemaCountry(summary.Country) : null,
            summary.Pay is { } pay && (pay.Min ?? pay.Max) is not null ? Salary(pay) : null,
            DirectApply: true,
            url);
    }

    /// <summary>The job's text as the HTML Google asks for: its paragraphs, then its requirements as lists.</summary>
    private static string JobDescription(PublicJob job)
        => Paragraphs(job.Description, stress: false)
            + Requirements("<p>What you need:</p>", job.MustHave)
            + Requirements("<p>Good to have:</p>", job.NiceToHave);

    private static string Requirements(string heading, IReadOnlyList<string> lines)
        => lines.Count == 0 ? string.Empty : $"{heading}<ul>{string.Concat(lines.Select(line => $"<li>{Encode(line)}</li>"))}</ul>";

    private static SchemaSalary Salary(PublicJobPay pay)
        => new(pay.Currency, pay is { Min: { } min, Max: { } max } && min != max
            ? new SchemaQuantity(null, min, max, "MONTH")
            : new SchemaQuantity(pay.Min ?? pay.Max, null, null, "MONTH"));

    /// <summary>"$1,500–$2,500 a month", "From $1,500 a month", "Up to $2,500 a month"; null when neither end is given.</summary>
    private static string? PayText(PublicJobPay pay) => (pay.Min, pay.Max) switch
    {
        ({ } min, { } max) when min == max => $"{Money(min, pay.Currency)} a month",
        ({ } min, { } max) => $"{Money(min, pay.Currency)}–{Money(max, pay.Currency)} a month",
        ({ } min, null) => $"From {Money(min, pay.Currency)} a month",
        (null, { } max) => $"Up to {Money(max, pay.Currency)} a month",
        _ => null,
    };

    /// <summary>"$1,500", "€1,500", "LBP 1,500": a whole amount, the way the website's browser writes it in English.</summary>
    private static string Money(decimal amount, string currency)
    {
        var number = Math.Round(amount, MidpointRounding.AwayFromZero).ToString("#,0", CultureInfo.InvariantCulture);
        return currency switch
        {
            "USD" => $"${number}",
            "EUR" => $"€{number}",
            "GBP" => $"£{number}",
            _ => $"{currency} {number}",
        };
    }

    private static string WorkplaceLabel(JobWorkplace workplace) => workplace switch
    {
        JobWorkplace.OnSite => "On site",
        JobWorkplace.Hybrid => "Hybrid",
        JobWorkplace.Remote => "Remote",
        _ => throw new ArgumentOutOfRangeException(nameof(workplace)),
    };

    private static string ContractLabel(JobContractType contract) => contract switch
    {
        JobContractType.FullTime => "Full time",
        JobContractType.PartTime => "Part time",
        JobContractType.Contract => "Contract",
        JobContractType.Internship => "Internship",
        _ => throw new ArgumentOutOfRangeException(nameof(contract)),
    };

    private static string EmploymentType(JobContractType contract) => contract switch
    {
        JobContractType.FullTime => "FULL_TIME",
        JobContractType.PartTime => "PART_TIME",
        JobContractType.Contract => "CONTRACTOR",
        JobContractType.Internship => "INTERN",
        _ => throw new ArgumentOutOfRangeException(nameof(contract)),
    };
}
