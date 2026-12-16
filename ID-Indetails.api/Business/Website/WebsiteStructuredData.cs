using System.Text.Json;
using System.Text.Json.Serialization;

namespace ID_Indetails.api.Business.Website;

// What the website's pages say about themselves to search engines, as schema.org JSON-LD (https://schema.org). Property
// names are schema.org's, and empty ones are left out. Things point at each other by "@id", so the company is described
// once a page and referred to everywhere else.

public sealed record SchemaRef([property: JsonPropertyName("@id")] string Id);

public sealed record SchemaGraph([property: JsonPropertyName("@graph")] IReadOnlyList<object> Graph)
{
    [JsonPropertyName("@context"), JsonPropertyOrder(-1)]
    public string Context => "https://schema.org";
}

public sealed record SchemaOrganization(
    [property: JsonPropertyName("@id")] string Id,
    string Name,
    IReadOnlyList<string> AlternateName,
    string Url,
    string Logo,
    string? Email,
    IReadOnlyList<string>? SameAs,
    IReadOnlyList<SchemaStudio>? Department,
    IReadOnlyList<string>? KnowsAbout)
{
    [JsonPropertyName("@type"), JsonPropertyOrder(-1)]
    public string Type => "Organization";
}

/// <summary>A studio the company works from, with its address and phone.</summary>
public sealed record SchemaStudio(
    [property: JsonPropertyName("@id")] string Id,
    string Name,
    string Url,
    string Image,
    string? Telephone,
    string? Email,
    SchemaAddress Address,
    SchemaGeo Geo)
{
    [JsonPropertyName("@type"), JsonPropertyOrder(-1)]
    public string Type => "LocalBusiness";
}

/// <param name="AddressCountry">ISO 3166-1 alpha-2 ("LB").</param>
public sealed record SchemaAddress(string? StreetAddress, string? AddressLocality, string AddressCountry)
{
    [JsonPropertyName("@type"), JsonPropertyOrder(-1)]
    public string Type => "PostalAddress";
}

public sealed record SchemaGeo(decimal Latitude, decimal Longitude)
{
    [JsonPropertyName("@type"), JsonPropertyOrder(-1)]
    public string Type => "GeoCoordinates";
}

public sealed record SchemaWebSite([property: JsonPropertyName("@id")] string Id, string Name, string Url, SchemaRef Publisher, string InLanguage)
{
    [JsonPropertyName("@type"), JsonPropertyOrder(-1)]
    public string Type => "WebSite";
}

/// <param name="Type">"WebPage", or the kind of page: "CollectionPage", "AboutPage", "ContactPage".</param>
public sealed record SchemaPage(
    [property: JsonPropertyName("@type"), JsonPropertyOrder(-1)] string Type,
    [property: JsonPropertyName("@id")] string Id,
    string Url,
    string Name,
    string Description,
    SchemaRef IsPartOf,
    string InLanguage,
    SchemaRef? About = null,
    SchemaRef? Breadcrumb = null,
    string? PrimaryImageOfPage = null,
    object? MainEntity = null);

public sealed record SchemaBreadcrumbs([property: JsonPropertyName("@id")] string Id, IReadOnlyList<SchemaListItem> ItemListElement)
{
    [JsonPropertyName("@type"), JsonPropertyOrder(-1)]
    public string Type => "BreadcrumbList";
}

public sealed record SchemaItemList(IReadOnlyList<SchemaListItem> ItemListElement)
{
    [JsonPropertyName("@type"), JsonPropertyOrder(-1)]
    public string Type => "ItemList";
}

/// <param name="Item">The thing's address.</param>
public sealed record SchemaListItem(int Position, string Name, string Item)
{
    [JsonPropertyName("@type"), JsonPropertyOrder(-1)]
    public string Type => "ListItem";
}

/// <summary>A project of the company: the work, where it is, when, and its photos.</summary>
public sealed record SchemaWork(
    [property: JsonPropertyName("@id")] string Id,
    string Name,
    string Url,
    string Description,
    string Genre,
    string DateCreated,
    string CreativeWorkStatus,
    SchemaRef Creator,
    SchemaPlace LocationCreated,
    IReadOnlyList<SchemaImage> Image)
{
    [JsonPropertyName("@type"), JsonPropertyOrder(-1)]
    public string Type => "CreativeWork";
}

/// <param name="Geo">Only a position typed in, never one picked near the city.</param>
public sealed record SchemaPlace(string Name, SchemaAddress Address, SchemaGeo? Geo)
{
    [JsonPropertyName("@type"), JsonPropertyOrder(-1)]
    public string Type => "Place";
}

/// <summary>A photo, credited to the company that holds its copyright.</summary>
public sealed record SchemaImage(string ContentUrl, string Caption, SchemaRef Creator, SchemaRef CopyrightHolder, string CreditText)
{
    [JsonPropertyName("@type"), JsonPropertyOrder(-1)]
    public string Type => "ImageObject";
}

public sealed record SchemaService(string Name, string Description, SchemaRef Provider, IReadOnlyList<SchemaCountry>? AreaServed)
{
    [JsonPropertyName("@type"), JsonPropertyOrder(-1)]
    public string Type => "Service";
}

public sealed record SchemaCountry(string Name)
{
    [JsonPropertyName("@type"), JsonPropertyOrder(-1)]
    public string Type => "Country";
}

/// <summary>
/// A job taking applications, as Google's job search reads it
/// (https://developers.google.com/search/docs/appearance/structured-data/job-posting). A remote job names the country
/// people can apply from instead of a place of work.
/// </summary>
/// <param name="Description">The job's text as HTML: its paragraphs, then its requirements as lists.</param>
/// <param name="ValidThrough">The end of its last day for applications; null when it has none.</param>
/// <param name="EmploymentType">FULL_TIME, PART_TIME, CONTRACTOR or INTERN.</param>
/// <param name="JobLocationType">TELECOMMUTE for a remote job.</param>
public sealed record SchemaJobPosting(
    [property: JsonPropertyName("@id")] string Id,
    string Title,
    string Description,
    string DatePosted,
    string? ValidThrough,
    string EmploymentType,
    SchemaEmployer HiringOrganization,
    SchemaPlace? JobLocation,
    string? JobLocationType,
    SchemaCountry? ApplicantLocationRequirements,
    SchemaSalary? BaseSalary,
    bool DirectApply,
    string Url)
{
    [JsonPropertyName("@type"), JsonPropertyOrder(-1)]
    public string Type => "JobPosting";
}

/// <summary>The company as a job's employer: the page's Organization (same @id), named in full, as Google asks.</summary>
public sealed record SchemaEmployer([property: JsonPropertyName("@id")] string Id, string Name, string SameAs, string Logo)
{
    [JsonPropertyName("@type"), JsonPropertyOrder(-1)]
    public string Type => "Organization";
}

public sealed record SchemaSalary(string Currency, SchemaQuantity Value)
{
    [JsonPropertyName("@type"), JsonPropertyOrder(-1)]
    public string Type => "MonetaryAmount";
}

/// <summary>An amount, or a range, a <paramref name="UnitText"/> ("MONTH").</summary>
public sealed record SchemaQuantity(decimal? Value, decimal? MinValue, decimal? MaxValue, string UnitText)
{
    [JsonPropertyName("@type"), JsonPropertyOrder(-1)]
    public string Type => "QuantitativeValue";
}

public static class SchemaJson
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>
    /// The graph as a script element. The default JSON encoder writes &lt;, &gt; and &amp; as \u escapes, so no text
    /// typed in the Website area can close the script.
    /// </summary>
    public static string Script(SchemaGraph graph) => $"<script type=\"application/ld+json\">{JsonSerializer.Serialize(graph, Options)}</script>";
}
