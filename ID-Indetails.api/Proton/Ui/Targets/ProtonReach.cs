using ID_Indetails.api.Constants;
using ID_Indetails.api.Proton.Tools;

namespace ID_Indetails.api.Proton.Ui.Targets;

/// <summary>
/// What one person can open in the app, worked out before their question is asked (25 December 2026): the open tools
/// describe and offer only this, so Proton never suggests a page it would then be refused. Every entry is
/// <see cref="ProtonPlaces"/>' answer for them, the same check the tools make again when they run.
/// </summary>
public sealed class ProtonReach
{
    /// <summary>The pages open to them, each with the tabs that are.</summary>
    public required IReadOnlyDictionary<ProtonPage, IReadOnlyList<ProtonPageTab>> Pages { get; init; }

    public required IReadOnlySet<ProtonSurface> Surfaces { get; init; }

    public required IReadOnlySet<ProtonRefType> Records { get; init; }

    /// <summary>The businesses they see and this app shows.</summary>
    public required IReadOnlyList<string> Businesses { get; init; }

    /// <summary>The tabs of a project open to them, each with the businesses whose projects open on it.</summary>
    public required IReadOnlyDictionary<ProtonProjectSection, IReadOnlyList<string>> Sections { get; init; }

    /// <summary>The parts of a project's tabs open to them.</summary>
    public required IReadOnlySet<ProtonProjectPart> Parts { get; init; }

    public required IReadOnlySet<ProtonSpot> Spots { get; init; }

    /// <summary>Their pages that can show one person's part, for those who may see it.</summary>
    public required IReadOnlySet<ProtonPage> ByPerson { get; init; }

    public required IReadOnlySet<ProtonSettingsSection> Settings { get; init; }

    public required IReadOnlySet<ProtonCompanyTab> CompanyTabs { get; init; }

    /// <summary>The pages that exist but that their access doesn't include: not the ones that aren't theirs to have.</summary>
    public IReadOnlyList<ProtonPage> ClosedPages { get; init; } = [];

    /// <summary>The forms and windows that exist but that their access doesn't include.</summary>
    public IReadOnlyList<ProtonSurface> ClosedSurfaces { get; init; } = [];

    /// <summary>The kinds of record find looks through, but not for them.</summary>
    public IReadOnlyList<ProtonRefType> ClosedSearches { get; init; } = [];

    /// <summary>The whole catalog: how the tools describe themselves when no one is asking.</summary>
    public static ProtonReach Everything { get; } = new()
    {
        Pages = ProtonTargets.Pages.ToDictionary(p => p.Key, p => (IReadOnlyList<ProtonPageTab>)p.Value.Tabs.Keys.ToList()),
        Surfaces = ProtonTargets.Surfaces.Keys.ToHashSet(),
        Records = ProtonTargets.Records.Keys.ToHashSet(),
        Businesses = DomainCodes.Businesses,
        Sections = Enum.GetValues<ProtonProjectSection>().ToDictionary(s => s, _ => (IReadOnlyList<string>)DomainCodes.Businesses),
        Parts = Enum.GetValues<ProtonProjectPart>().ToHashSet(),
        Spots = ProtonSpots.All.Keys.ToHashSet(),
        ByPerson = ProtonTargets.Pages.Where(p => p.Value.TakesPerson is not null).Select(p => p.Key).ToHashSet(),
        Settings = Enum.GetValues<ProtonSettingsSection>().ToHashSet(),
        CompanyTabs = Enum.GetValues<ProtonCompanyTab>().ToHashSet(),
    };

    /// <summary>
    /// What the person asking can open. It reads no data: each policy is evaluated once (the context keeps the answers),
    /// from the access the app itself keeps for them. A super admin holds everything, so nothing is evaluated for them.
    /// </summary>
    public static Task<ProtonReach> OfAsync(ProtonToolContext context)
        => context.Access.IsSuperAdmin ? Task.FromResult(OfSuperAdmin(context)) : CheckedAsync(context);

    /// <summary>
    /// Everything but what is an employee's own and what this app doesn't show: a super admin's access is every other
    /// permission, whatever is set by hand. It is only what Proton is told: the tools still check each place they open.
    /// </summary>
    private static ProtonReach OfSuperAdmin(ProtonToolContext context)
    {
        bool Shown(bool company, string? onlyIn, bool everywhere, ProtonEndpoint? endpoint)
            => context.Shows(onlyIn) && ShowsEndpoint(endpoint) && (company || onlyIn is not null || everywhere || context.Businesses.Count > 0);
        bool ShowsEndpoint(ProtonEndpoint? endpoint) => endpoint is null || context.ShowsEndpoint(endpoint);

        var pages = ProtonTargets.Pages
            .Where(p => !p.Value.EmployeeOnly && p.Value.Refuses?.Invoke(context.Access) is null && Shown(p.Value.Company, p.Value.OnlyIn, p.Value.Everywhere, p.Value.Endpoint))
            .ToDictionary(p => p.Key, p => (IReadOnlyList<ProtonPageTab>)p.Value.Tabs.Where(t => ShowsEndpoint(t.Value)).Select(t => t.Key).ToList());
        var records = ProtonTargets.Records.Where(r => context.Shows(ProtonPlaces.OnlyIn(r.Value))).Select(r => r.Key).ToHashSet();
        var surfaces = ProtonTargets.Surfaces
            .Where(s => !s.Value.EmployeeOnly && Shown(s.Value.Company, s.Value.OnlyIn, s.Value.Everywhere, s.Value.Endpoint)
                && (s.Value.Record is not { } kind || s.Value.RecordOptional || records.Contains(kind)))
            .Select(s => s.Key).ToHashSet();
        // a Design project's overview is a person's own work: they have the tabs with everyone's instead
        var sections = Enum.GetValues<ProtonProjectSection>()
            .Where(s => s != ProtonProjectSection.Overview && ProtonPlaces.ShowsSection(s, context))
            .Select(s => (Section: s, Businesses: context.Businesses.Where(d => d == DomainCodes.Design || ProtonPlaces.SiteSections.Contains(s)).ToList()))
            .Where(s => s.Businesses.Count > 0)
            .ToDictionary(s => s.Section, s => (IReadOnlyList<string>)s.Businesses);
        return new ProtonReach
        {
            Pages = pages,
            Surfaces = surfaces,
            Records = records,
            Businesses = context.Businesses,
            Sections = sections,
            Parts = PartsOf(sections).ToHashSet(),
            Spots = ProtonSpots.All.Where(s => context.Shows(s.Value.OnlyIn) && (s.Value.Page is { } page
                    ? pages.TryGetValue(page, out var tabs) && (s.Value.Tab is not { } tab || tabs.Contains(tab))
                    : records.Contains(s.Value.Record!.Value)
                        && (s.Value.Section is not { } section
                            || (sections.TryGetValue(section, out var businesses) && (s.Value.OnlyIn is not { } only || businesses.Contains(only))))))
                .Select(s => s.Key).ToHashSet(),
            ByPerson = ByPersonOf(pages, context),
            Settings = SettingsOf(context),
            CompanyTabs = CompanyTabsOf(surfaces, context),
        };
    }

    /// <summary>Every place checked in turn, for anyone: <see cref="OfAsync"/>'s answer, which a super admin's shortcut must equal.</summary>
    public static async Task<ProtonReach> CheckedAsync(ProtonToolContext context)
    {
        var pages = new Dictionary<ProtonPage, IReadOnlyList<ProtonPageTab>>();
        var closedPages = new List<ProtonPage>();
        foreach (var (page, spec) in ProtonTargets.Pages)
        {
            if (await ProtonPlaces.PageAsync(page, context) is { } closed)
            {
                if (closed.ByAccess)
                {
                    closedPages.Add(page);
                }

                continue;
            }

            pages[page] = await OpenAsync(spec.Tabs.Keys, async tab => await ProtonPlaces.TabAsync(page, tab, context) is null);
        }

        var surfaces = new HashSet<ProtonSurface>();
        var closedSurfaces = new List<ProtonSurface>();
        foreach (var surface in ProtonTargets.Surfaces.Keys)
        {
            var closed = await ProtonPlaces.SurfaceAsync(surface, context);
            if (closed is null)
            {
                surfaces.Add(surface);
            }
            else if (closed.ByAccess)
            {
                closedSurfaces.Add(surface);
            }
        }

        var records = await OpenAsync(ProtonTargets.Records.Keys, async type => await ProtonPlaces.RecordAsync(type, context) is null);
        var sections = records.Contains(ProtonRefType.Project) ? await SectionsAsync(context) : new Dictionary<ProtonProjectSection, IReadOnlyList<string>>();
        return new ProtonReach
        {
            Pages = pages,
            ClosedPages = closedPages,
            Surfaces = surfaces,
            ClosedSurfaces = closedSurfaces,
            Records = records.ToHashSet(),
            ClosedSearches = await OpenAsync(
                FindTool.Searched.Where(type => context.Shows(ProtonPlaces.OnlyIn(ProtonTargets.Records[type]))),
                async type => !await FindTool.SearchesAsync(type, context)),
            Businesses = context.Businesses,
            Sections = sections,
            Parts = (await OpenAsync(PartsOf(sections), async part => await ProtonPlaces.PartAsync(part, context) is null)).ToHashSet(),
            Spots = (await OpenAsync(ProtonSpots.All.Keys, spot => ProtonPlaces.SpotOpensAsync(spot, context))).ToHashSet(),
            ByPerson = ByPersonOf(pages, context),
            Settings = SettingsOf(context),
            CompanyTabs = CompanyTabsOf(surfaces, context),
        };
    }

    private static HashSet<ProtonPage> ByPersonOf(IReadOnlyDictionary<ProtonPage, IReadOnlyList<ProtonPageTab>> pages, ProtonToolContext context)
        => pages.Keys.Where(p => ProtonTargets.Pages[p].TakesPerson is { } needs && context.Access.Has(needs)).ToHashSet();

    private static HashSet<ProtonSettingsSection> SettingsOf(ProtonToolContext context)
        => Enum.GetValues<ProtonSettingsSection>()
            .Where(s => ProtonPlaces.Settings(s, context) is null && context.Access.VisibleDomains.Where(context.Shows).Any(d => ProtonPlaces.SettingsIn(d, s) is null))
            .ToHashSet();

    private static HashSet<ProtonCompanyTab> CompanyTabsOf(IReadOnlySet<ProtonSurface> surfaces, ProtonToolContext context)
        => surfaces.Contains(ProtonSurface.CompanyOverviewTab)
            ? Enum.GetValues<ProtonCompanyTab>().Where(t => ProtonPlaces.CompanyTab(t, context) is null).ToHashSet()
            : [];

    private static async Task<IReadOnlyDictionary<ProtonProjectSection, IReadOnlyList<string>>> SectionsAsync(ProtonToolContext context)
    {
        var sections = new Dictionary<ProtonProjectSection, IReadOnlyList<string>>();
        foreach (var section in Enum.GetValues<ProtonProjectSection>())
        {
            if (await OpenAsync(context.Businesses, async domain => await ProtonPlaces.SectionAsync(section, domain, context) is null) is { Count: > 0 } businesses)
            {
                sections[section] = businesses;
            }
        }

        return sections;
    }

    /// <summary>The parts of the tabs that open: the files and portal tabs' own, and a site's financials tab's.</summary>
    private static IEnumerable<ProtonProjectPart> PartsOf(IReadOnlyDictionary<ProtonProjectSection, IReadOnlyList<string>> sections)
    {
        var parts = new HashSet<ProtonProjectPart>();
        if (sections.ContainsKey(ProtonProjectSection.Files) || sections.ContainsKey(ProtonProjectSection.Portal))
        {
            parts.UnionWith(OpenRecordTool.FileParts);
        }

        if (sections.ContainsKey(ProtonProjectSection.Portal))
        {
            parts.UnionWith(OpenRecordTool.PortalParts);
        }

        if (sections.TryGetValue(ProtonProjectSection.Financials, out var businesses) && businesses.Contains(DomainCodes.Execution))
        {
            parts.UnionWith(OpenRecordTool.SiteParts);
        }

        return parts;
    }

    private static async Task<IReadOnlyList<T>> OpenAsync<T>(IEnumerable<T> all, Func<T, Task<bool>> isOpen)
    {
        var open = new List<T>();
        foreach (var one in all)
        {
            if (await isOpen(one))
            {
                open.Add(one);
            }
        }

        return open;
    }
}
