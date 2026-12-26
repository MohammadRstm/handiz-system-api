using ID_Indetails.api.Business.Proton;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Proton.Ui;

namespace ID_Indetails.api.Proton.Actions;

/// <summary>
/// Where the result of a change shows in the app (16 December 2026). Once the change is done (on its card's Confirm, a
/// yes in the user's own words, or at once) the app opens it, so the person sees the result there: a new client in the
/// clients list, a new post on Social media's posts page, a payment on its project's payments tab. It is said in the
/// words of <c>open_record</c>, <c>open_page</c> and <c>open_surface</c>, and opened through them, so it opens only a
/// place this user could open by asking for it. <see cref="Nowhere"/> says why a change has no place to show. A lookup
/// says where its figures show in the same words (<see cref="ProtonShown"/>).
/// </summary>
public abstract record ProtonResultPlace
{
    private ProtonResultPlace()
    {
    }

    /// <summary>A record's own page: a project (on a tab, and a part of it), a client, a person, a website project.</summary>
    public sealed record Record(OpenRecordInput Open) : ProtonResultPlace;

    /// <summary>A page: on a tab, in a business, filtered to a client's projects, or on one lead or job.</summary>
    public sealed record Page(OpenPageInput Open) : ProtonResultPlace;

    /// <summary>A window on its own page: an invoice, a BOQ in its editor, a chat, a settings section.</summary>
    public sealed record Surface(OpenSurfaceInput Open) : ProtonResultPlace;

    /// <summary>The result shows nowhere the app can open, and why, in words.</summary>
    public sealed record Nowhere(string Why) : ProtonResultPlace;

    /// <summary>
    /// The first of these places that opens for this user, for a result that shows in a different place depending on
    /// who they are: an employee's own page, else the list an admin keeps.
    /// </summary>
    public sealed record FirstOf(IReadOnlyList<ProtonResultPlace> Places) : ProtonResultPlace
    {
        public bool Equals(FirstOf? other) => other is not null && Places.SequenceEqual(other.Places);

        public override int GetHashCode() => Places.Aggregate(0, (hash, place) => HashCode.Combine(hash, place));
    }

    /// <inheritdoc cref="FirstOf"/>
    public static ProtonResultPlace Either(params ProtonResultPlace[] places) => new FirstOf(places);

    /// <summary>A record's page, optionally on one of a project's tabs and a part of it, scrolled to <paramref name="spot"/>.</summary>
    public static ProtonResultPlace Of(ProtonRef record, ProtonProjectSection? section = null, ProtonProjectPart? part = null, ProtonSpot? spot = null)
        => Of(record.Type, record.Id, section, part, spot);

    /// <inheritdoc cref="Of(ProtonRef, ProtonProjectSection?, ProtonProjectPart?, ProtonSpot?)"/>
    public static ProtonResultPlace Of(ProtonRefType type, long id, ProtonProjectSection? section = null, ProtonProjectPart? part = null, ProtonSpot? spot = null)
        => new Record(new OpenRecordInput { Type = type, Id = id, Section = section, Part = part, Spot = spot });

    /// <summary>
    /// A page, in the business <paramref name="domain"/> (a code: design or execution) or the user's own when null,
    /// scrolled to <paramref name="spot"/> and pointing at its row <paramref name="rowId"/>.
    /// </summary>
    public static ProtonResultPlace OnPage(ProtonPage page, string? domain = null, ProtonPageTab? tab = null, ProtonSpot? spot = null, long? rowId = null)
        => new Page(new OpenPageInput { Page = page, Domain = DomainOf(domain), Tab = tab, Spot = spot, RowId = rowId });

    /// <summary>
    /// A list on a page (22 December 2026), scrolled to and pointing at the result's own row when it is one of the
    /// list's kind: a new client in the clients list. A row the page hasn't loaded opens on its own page instead.
    /// </summary>
    public static ProtonResultPlace InList(ProtonPage page, ProtonSpot spot, ProtonActionDone done, string? domain = null)
        => OnPage(page, domain, spot: spot,
            rowId: ProtonSpots.All[spot].Rows is { } kind && Ui.Targets.ProtonTargets.Name(kind) == done.ResultType ? done.ResultId : null);

    /// <summary>
    /// A page of figures on the days <paramref name="days"/> (its own period when null), for one project or person where
    /// the page can show them alone.
    /// </summary>
    public static ProtonResultPlace ForDays(
        ProtonPage page, DayRange? days, string? domain = null, ProtonPageTab? tab = null, ProtonSpot? spot = null, long? projectId = null,
        long? personId = null, ProtonOpenOption? option = null)
        => new Page(new OpenPageInput
        {
            Page = page, Domain = DomainOf(domain), Tab = tab, Spot = spot, From = days?.From, To = days?.To, ProjectId = projectId, PersonId = personId,
            Option = option,
        });

    /// <summary>A page that shows a calendar month, or a whole year when <paramref name="month"/> is null.</summary>
    public static ProtonResultPlace ForMonth(ProtonPage page, int year, int? month = null, ProtonPageTab? tab = null, ProtonSpot? spot = null)
        => new Page(new OpenPageInput { Page = page, Year = year, Month = month, Tab = tab, Spot = spot });

    /// <summary>One of a Design project's tabs, on the days <paramref name="days"/> where it takes some (its contributors, its timeline).</summary>
    public static ProtonResultPlace OnTab(long projectId, ProtonProjectSection section, ProtonSpot? spot = null, DayRange? days = null)
        => new Record(new OpenRecordInput { Type = ProtonRefType.Project, Id = projectId, Section = section, Spot = spot, From = days?.From, To = days?.To });

    /// <summary>A part of a site's page, which is all on its Financials tab.</summary>
    public static ProtonResultPlace OnSite(long projectId, ProtonProjectPart part, ProtonSpot? spot = null)
        => Of(ProtonRefType.Project, projectId, ProtonProjectSection.Financials, part, spot);

    /// <summary>
    /// The same thing on a Design project's page and on a site's, by the business the project is in; the project's page
    /// itself while that isn't known.
    /// </summary>
    public static ProtonResultPlace OfProject(
        long id, string? domain, (ProtonProjectSection Section, ProtonSpot? Spot) design, (ProtonProjectPart Part, ProtonSpot? Spot) site)
        => domain switch
        {
            DomainCodes.Design => OnTab(id, design.Section, design.Spot),
            DomainCodes.Execution => OnSite(id, site.Part, site.Spot),
            _ => Of(ProtonRefType.Project, id),
        };

    /// <summary>A window, for the record <paramref name="id"/> when it needs one, on its item <paramref name="itemId"/>.</summary>
    public static ProtonResultPlace OnSurface(ProtonSurface surface, long? id = null, long? itemId = null, string? domain = null)
        => new Surface(new OpenSurfaceInput { Surface = surface, Id = id, ItemId = itemId, Domain = DomainOf(domain) });

    /// <summary>A section of Settings, in the business <paramref name="domain"/> (a code), or the user's own when null.</summary>
    public static ProtonResultPlace InSettings(ProtonSettingsSection section, string? domain = null)
        => new Surface(new OpenSurfaceInput { Surface = ProtonSurface.SettingsSection, Section = section, Domain = DomainOf(domain) });

    /// <summary>A tab of the company overview.</summary>
    public static ProtonResultPlace OnCompanyTab(ProtonCompanyTab tab)
        => new Surface(new OpenSurfaceInput { Surface = ProtonSurface.CompanyOverviewTab, Tab = tab });

    /// <summary>A business's code as open_page and open_surface take it; null for any other (the user's own business then).</summary>
    public static ProtonDomain? DomainOf(string? code) => code switch
    {
        DomainCodes.Design => ProtonDomain.Design,
        DomainCodes.Execution => ProtonDomain.Execution,
        _ => null,
    };

    /// <summary>
    /// The same place without its spot and row, for a user the part isn't shown to (or a row that is gone): the page
    /// itself still opens. Null when it has no spot.
    /// </summary>
    internal ProtonResultPlace? WithoutSpot => this switch
    {
        Record { Open.Spot: not null } record => new Record(record.Open with { Spot = null, RowId = null }),
        Page { Open.Spot: not null } page => new Page(page.Open with { Spot = null, RowId = null }),
        _ => null,
    };

    /// <summary>The tool that opens it and that tool's input; null for <see cref="Nowhere"/>.</summary>
    internal (string Tool, object Input)? Opener => this switch
    {
        Record record => (OpenRecordTool.ToolName, record.Open),
        Page page => (OpenPageTool.ToolName, page.Open),
        Surface surface => (OpenSurfaceTool.ToolName, surface.Open),
        _ => null,
    };
}
