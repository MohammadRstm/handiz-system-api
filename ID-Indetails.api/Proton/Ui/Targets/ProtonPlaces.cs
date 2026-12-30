using ID_Indetails.api.Constants;
using ID_Indetails.api.Controllers;
using ID_Indetails.api.Exceptions.Base;
using ID_Indetails.api.Proton.Tools;

namespace ID_Indetails.api.Proton.Ui.Targets;

/// <summary>Why a place in the app doesn't open for someone.</summary>
/// <param name="Reason">What the model is told.</param>
/// <param name="ByAccess">
/// It exists, and more access would open it. Otherwise it isn't theirs to have (an employee's page, for an admin), they
/// have it elsewhere, or this app doesn't show it.
/// </param>
public sealed record ProtonClosed(string Reason, bool ByAccess)
{
    /// <summary>The refusal the model gets: <c>forbidden</c> only where it is about their access.</summary>
    public Exception Refusal() => ByAccess ? new ForbiddenException(ErrorCodes.Forbidden, Reason) : new ProtonToolInputException(Reason);
}

/// <summary>
/// Whether a page, window or record of the catalog is open to the person asking (25 December 2026). The open tools ask
/// it when they run, and <see cref="ProtonReach"/> asks it of every target beforehand, so what the model is told is open
/// and what opens can't differ. It decides nothing of its own: each answer is the policies of the target's endpoints,
/// evaluated for this person by the app's own authorization, and the page's rules as its entry in the catalog has them.
/// </summary>
public static class ProtonPlaces
{
    /// <summary>The service areas, as their refusals name them.</summary>
    public static readonly IReadOnlyDictionary<string, string> ServiceAreas = new Dictionary<string, string>
    {
        [DomainCodes.Website] = "Website",
        [DomainCodes.Social] = "Social media",
        [DomainCodes.Talent] = "Talent",
        [DomainCodes.Leads] = "Leads",
    };

    /// <summary>
    /// Who has each settings section: whoever may change something in it, as the app's settingsSections.ts shows them;
    /// none for the sections everyone has (the theme, Contact the developer, and the Social media area's media).
    /// </summary>
    public static readonly IReadOnlyDictionary<ProtonSettingsSection, string[]> SettingsSections = new Dictionary<ProtonSettingsSection, string[]>
    {
        [ProtonSettingsSection.General] = [],
        [ProtonSettingsSection.Time] = [PermissionCodes.DomainSettingsManage, PermissionCodes.WorkingTimeManage],
        [ProtonSettingsSection.Finance] = [PermissionCodes.BillingSettingsManage, PermissionCodes.ExchangeRateManage, PermissionCodes.CompanySettingsManage, PermissionCodes.WorkingTimeManage],
        [ProtonSettingsSection.Projects] = [PermissionCodes.DomainSettingsManage],
        [ProtonSettingsSection.Notifications] = [PermissionCodes.DomainSettingsManage],
        [ProtonSettingsSection.Teams] = [PermissionCodes.TeamManage],
        [ProtonSettingsSection.Admins] = [PermissionCodes.EmployeeInvite, PermissionCodes.EmployeeInviteSuperAdmin, PermissionCodes.PermissionManage],
        [ProtonSettingsSection.Data] = [PermissionCodes.WorkEntryViewAll],
        [ProtonSettingsSection.Labels] = [PermissionCodes.CompanySettingsManage],
        [ProtonSettingsSection.Contact] = [],
        [ProtonSettingsSection.Types] = [PermissionCodes.CompanySettingsManage],
        [ProtonSettingsSection.Media] = [],
    };

    /// <summary>The settings sections a service area's Settings page has (the media section is the Social media area's own).</summary>
    private static readonly IReadOnlySet<ProtonSettingsSection> ServiceSections = new HashSet<ProtonSettingsSection>
    {
        ProtonSettingsSection.General, ProtonSettingsSection.Contact, ProtonSettingsSection.Media,
    };

    /// <summary>What each tab of the company overview needs beyond the page; a tab not here needs nothing more.</summary>
    private static readonly IReadOnlyDictionary<ProtonCompanyTab, (string Permission, string For)> CompanyTabs = new Dictionary<ProtonCompanyTab, (string, string)>
    {
        [ProtonCompanyTab.Meetings] = (PermissionCodes.MeetingManage, "those who manage meetings"),
        [ProtonCompanyTab.Forecast] = (PermissionCodes.FinancialView, "those who see the money"),
        [ProtonCompanyTab.Pipeline] = (PermissionCodes.FinancialView, "those who see the money"),
    };

    /// <summary>Pages an employee has only in Design: site staff work from My sites and their daily log instead.</summary>
    private static readonly IReadOnlySet<ProtonPage> EmployeeDesignPages = new HashSet<ProtonPage> { ProtonPage.Projects, ProtonPage.Meetings, ProtonPage.MyWork };

    /// <summary>Site staff have no meetings page: they add a meeting on the site's own Meetings tab.</summary>
    public const string MeetingOnSite =
        "Site staff add a meeting on the site's Meetings tab, not in a form opened from here: open the site there with open_record, or propose the meeting on a card.";

    /// <summary>The tabs a site's page has: the rest are a Design project's.</summary>
    internal static readonly IReadOnlySet<ProtonProjectSection> SiteSections = new HashSet<ProtonProjectSection>
    {
        ProtonProjectSection.Financials, ProtonProjectSection.Insights, ProtonProjectSection.Requirements, ProtonProjectSection.Meetings,
    };

    private static readonly ProtonEndpoint Requirements = ProtonEndpoint.Of<RequirementsController>(nameof(RequirementsController.List));
    private static readonly ProtonEndpoint Timeline = ProtonEndpoint.Of<WorkInsightsController>(nameof(WorkInsightsController.Timeline));
    private static readonly ProtonEndpoint ProjectWork = ProtonEndpoint.Of<WorkInsightsController>(nameof(WorkInsightsController.ProjectWork));
    private static readonly ProtonEndpoint Meetings = ProtonEndpoint.Of<MeetingsController>(nameof(MeetingsController.List));
    private static readonly ProtonEndpoint Insights = ProtonEndpoint.Of<FinanceInsightsController>(nameof(FinanceInsightsController.Project));
    private static readonly ProtonEndpoint Boa = ProtonEndpoint.Of<BoaController>(nameof(BoaController.List));

    /// <summary>An employee outside Design (site staff), who has no projects or meetings page, no My work and no new meeting form.</summary>
    public static bool EmployeeOutsideDesign(ProtonToolContext context, string? domain)
        => context.Access.Role == RoleCodes.Employee && domain != DomainCodes.Design;

    /// <summary>Why the page opens for them in no business or area; null when it opens in one.</summary>
    public static Task<ProtonClosed?> PageAsync(ProtonPage page, ProtonToolContext context)
    {
        var spec = ProtonTargets.Pages[page];
        return AnywhereAsync(DomainsOf(spec.Company, spec.OnlyIn, spec.Everywhere, context), domain => PageAsync(page, domain, context));
    }

    /// <summary>Why the page doesn't open for them in <paramref name="domain"/> (null for a page outside any business); null when it does.</summary>
    public static async Task<ProtonClosed?> PageAsync(ProtonPage page, string? domain, ProtonToolContext context)
    {
        var spec = ProtonTargets.Pages[page];
        if (NotShown(context, spec.OnlyIn ?? spec.About, spec.Company ? null : domain) is { } hidden)
        {
            return hidden;
        }

        if (spec.Endpoint is { } needed && !context.ShowsEndpoint(needed))
        {
            return NotHere(spec.Label);
        }

        if (spec.EmployeeOnly && context.Access.Role != RoleCodes.Employee)
        {
            return Not($"{spec.Label} is an employee's page.{(page == ProtonPage.MyProfile ? " An admin's own profile is company_profile." : "")}");
        }

        if (spec.Endpoint is { } endpoint && !await context.CanCallAsync(endpoint))
        {
            return Closed(spec.Label);
        }

        if (spec.Area is { } area && !context.Access.CanSee(area))
        {
            return Closed($"{spec.Label}, in the {ServiceAreas[area]} area");
        }

        if (spec.Refuses?.Invoke(context.Access) is { } reason)
        {
            return Not(reason);
        }

        if (!spec.Company && (domain is null || !context.Access.CanSee(domain)))
        {
            return Closed(In(spec.Label, domain));
        }

        return EmployeeDesignPages.Contains(page) && EmployeeOutsideDesign(context, domain)
            ? Not($"Site staff don't have {spec.Label}: they work from my_sites and daily_log.")
            : null;
    }

    /// <summary>Why one tab of a page they have doesn't open for them; null when it does.</summary>
    public static async Task<ProtonClosed?> TabAsync(ProtonPage page, ProtonPageTab tab, ProtonToolContext context)
    {
        var spec = ProtonTargets.Pages[page];
        var closed = (spec.Tabs[tab] is { } endpoint && !await context.CanCallAsync(endpoint))
            || (spec.TabNeeds.TryGetValue(tab, out var permission) && !context.Access.Has(permission));
        return closed ? Closed($"the {Words(tab)} tab of {spec.Label}") : null;
    }

    /// <summary>Why the form or window opens for them in no business or area; null when it opens in one.</summary>
    public static Task<ProtonClosed?> SurfaceAsync(ProtonSurface surface, ProtonToolContext context)
    {
        var spec = ProtonTargets.Surfaces[surface];
        return AnywhereAsync(DomainsOf(spec.Company, spec.OnlyIn, spec.Everywhere, context), domain => SurfaceAsync(surface, domain, context));
    }

    /// <summary>
    /// Why the form or window doesn't open for them in <paramref name="domain"/>, the business of its record or the one
    /// asked for; null when it does. What a record itself decides (an internal project, a completed one) is left to the
    /// window's own rules.
    /// </summary>
    public static async Task<ProtonClosed?> SurfaceAsync(ProtonSurface surface, string? domain, ProtonToolContext context)
    {
        var spec = ProtonTargets.Surfaces[surface];
        if (NotShown(context, spec.OnlyIn, spec.Company ? null : domain) is { } hidden)
        {
            return hidden;
        }

        if (spec.Endpoint is { } needed && !context.ShowsEndpoint(needed))
        {
            return NotHere(spec.Label);
        }

        if (spec.EmployeeOnly && context.Access.Role != RoleCodes.Employee)
        {
            return Not($"{spec.Label} is an employee's: admins and super admins log no hours and ask for no time off here.");
        }

        if (spec.Endpoint is { } endpoint && !await context.CanCallAsync(endpoint))
        {
            return Closed(spec.Label);
        }

        foreach (var read in spec.AlsoReads)
        {
            if (!await context.CanCallAsync(read))
            {
                return Closed(spec.Label);
            }
        }

        // a window on a record needs the record: none opens on one they can't see
        if (spec is { Record: { } kind, RecordOptional: false } && await RecordAsync(kind, context) is { } record)
        {
            return record with { Reason = Closed(spec.Label).Reason };
        }

        if (!spec.AlsoNeeds.All(context.Access.Has)
            || (domain is not null && spec.NeedsIn.TryGetValue(domain, out var permission) && !context.Access.Has(permission)))
        {
            return Closed(spec.Label);
        }

        if (!spec.Company && (domain is null || !context.Access.CanSee(domain)))
        {
            return Closed(In(spec.Label, domain));
        }

        return surface == ProtonSurface.NewMeeting && EmployeeOutsideDesign(context, domain) ? Not(MeetingOnSite) : null;
    }

    /// <summary>Why records of this kind don't open for them at all; null when one they can see does.</summary>
    public static async Task<ProtonClosed?> RecordAsync(ProtonRefType type, ProtonToolContext context)
    {
        var kind = ProtonTargets.Records[type];
        if (NotShown(context, OnlyIn(kind), null) is { } hidden)
        {
            return hidden;
        }

        var closed = !context.Access.CanSee(kind.Area)
            // a project and a client are always a business's
            || (type is ProtonRefType.Project or ProtonRefType.Client && context.Businesses.Count == 0)
            || !await context.CanCallAsync(ProtonRecords.EndpointOf(type));
        return closed ? Closed($"opening one {kind.Noun}") : null;
    }

    /// <summary>The one business or area whose records these are; null for a kind more than one has.</summary>
    internal static string? OnlyIn(ProtonRecordKind kind)
        => kind.Area ?? (kind.Surface is { } window ? ProtonTargets.Surfaces[window].OnlyIn : null);

    /// <summary>Whether this app shows the tab at all: the BOA's hangs on a permission of its own.</summary>
    internal static bool ShowsSection(ProtonProjectSection section, ProtonToolContext context)
        => section != ProtonProjectSection.Boa || context.ShowsEndpoint(Boa);

    /// <summary>
    /// The person's side of the project page's rules for its tabs, for the projects of <paramref name="domain"/>: why the
    /// tab doesn't open for them, null when it does. Whether this very project has it (a client, a portal) is
    /// open_record's to check.
    /// </summary>
    public static async Task<ProtonClosed?> SectionAsync(ProtonProjectSection section, string? domain, ProtonToolContext context)
    {
        if (!ShowsSection(section, context))
        {
            return NotHere($"a project's {Words(section)} tab");
        }

        var design = domain == DomainCodes.Design;
        if (!design && !SiteSections.Contains(section))
        {
            return Not($"A site has no {Words(section)} tab: only a Design project does.");
        }

        var access = context.Access;
        var money = access.Has(PermissionCodes.FinancialView);
        // a Design project's overview is the person's own work: those who see money or everyone's work have their own tabs
        if (section == ProtonProjectSection.Overview)
        {
            return access.Has(PermissionCodes.WorkEntryViewOwn) || (!money && !access.Has(PermissionCodes.WorkEntryViewAll))
                ? null
                : Not("The overview tab is a person's own work on the project: this user has the tabs with everyone's instead.");
        }

        var open = section switch
        {
            // everything a site shows is a part of its Financials tab, open to everyone who sees the site
            ProtonProjectSection.Financials => !design || money,
            // a Design client project's client payments and variation orders, for those who see its money
            ProtonProjectSection.Payments or ProtonProjectSection.Vos => money,
            ProtonProjectSection.Insights => await context.CanCallAsync(Insights),
            ProtonProjectSection.Analytics or ProtonProjectSection.Contributors => await context.CanCallAsync(ProjectWork),
            ProtonProjectSection.Requirements => await context.CanCallAsync(Requirements),
            ProtonProjectSection.Timeline => await context.CanCallAsync(Timeline),
            ProtonProjectSection.Meetings => await context.CanCallAsync(Meetings),
            ProtonProjectSection.Files => await context.CanCallAsync(ProtonPortalTab.Files),
            // whoever takes part in the discussion with the client has it, which only the project says
            ProtonProjectSection.Portal => true,
            // a Design project's BOA, for those who keep it
            ProtonProjectSection.Boa => await context.CanCallAsync(Boa),
            _ => false,
        };
        return open ? null : Closed($"a {(design ? "project" : "site")}'s {Words(section)} tab");
    }

    /// <summary>Why a part of a project's tab doesn't open for them, on any project; null when it does, on one that has it.</summary>
    public static async Task<ProtonClosed?> PartAsync(ProtonProjectPart part, ProtonToolContext context)
    {
        var open = part switch
        {
            ProtonProjectPart.Presentation or ProtonProjectPart.Model or ProtonProjectPart.Drawing
                => await context.CanCallAsync(ProtonPortalTab.Files) || await context.CanCallAsync(ProtonPortalTab.Content),
            ProtonProjectPart.Access => await context.CanCallAsync(ProtonPortalTab.Clients),
            // a site's money, on a site with a client; its BOQs are also its owner's, which only the site says
            ProtonProjectPart.Overview or ProtonProjectPart.Payments or ProtonProjectPart.Accounts or ProtonProjectPart.Supervision
                => context.Access.Has(PermissionCodes.FinancialView),
            _ => true,
        };
        return open ? null : Closed($"the {Words(part)} part");
    }

    /// <summary>Why a settings section isn't theirs to open; null when it is, in at least one of their areas.</summary>
    public static ProtonClosed? Settings(ProtonSettingsSection section, ProtonToolContext context)
    {
        var codes = SettingsSections[section];
        if ((codes.Length > 0 && !codes.Any(context.Access.Has))
            || (section == ProtonSettingsSection.Media && !context.Access.CanSee(DomainCodes.Social)))
        {
            return Closed($"the {Words(section)} settings section");
        }

        return section == ProtonSettingsSection.Teams && context.Access.Has(PermissionCodes.CompanyView)
            ? Not("This user manages departments on the company overview's teams tab: open company_overview_tab with tab teams.")
            : null;
    }

    /// <summary>Why an area's Settings page has no such section; null when it has: a service area's has few of them, a business's all but media.</summary>
    public static ProtonClosed? SettingsIn(string domain, ProtonSettingsSection section)
    {
        var has = section == ProtonSettingsSection.Media ? domain == DomainCodes.Social : DomainCodes.IsBusiness(domain) || ServiceSections.Contains(section);
        return has ? null
            : ServiceAreas.TryGetValue(domain, out var area)
                ? Not($"The {area} area's settings have general and contact only{(domain == DomainCodes.Social ? ", and media" : "")}.")
                : Not("Only the Social media area's settings have media.");
    }

    /// <summary>Why a tab of the company overview isn't theirs to open; null when it is.</summary>
    public static ProtonClosed? CompanyTab(ProtonCompanyTab tab, ProtonToolContext context)
        => CompanyTabs.TryGetValue(tab, out var needs) && !context.Access.Has(needs.Permission)
            ? new ProtonClosed($"The company overview's {Words(tab)} tab is for {needs.For}, and this user's access doesn't include it.", true)
            : null;

    /// <summary>Whether they see this part of a page or a record's page, wherever it opens for them.</summary>
    public static async Task<bool> SpotOpensAsync(ProtonSpot spot, ProtonToolContext context)
    {
        var spec = ProtonSpots.All[spot];
        if (!context.Shows(spec.OnlyIn) || !context.Access.CanSee(spec.OnlyIn) || (spec.Permission is { } permission && !context.Access.Has(permission)))
        {
            return false;
        }

        if (spec.Page is { } page)
        {
            var closed = spec.OnlyIn is { } only && !ProtonTargets.Pages[page].Company
                ? await PageAsync(page, only, context)
                : await PageAsync(page, context);
            return closed is null && (spec.Tab is not { } tab || await TabAsync(page, tab, context) is null);
        }

        if (await RecordAsync(spec.Record!.Value, context) is not null)
        {
            return false;
        }

        if (spec.Section is not { } section)
        {
            return true;
        }

        foreach (var domain in spec.OnlyIn is { } business ? [business] : context.Businesses)
        {
            if (await SectionAsync(section, domain, context) is null)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Where a page opens when no business was named: the person's own, or else the first of theirs it opens in, so a page
    /// they have elsewhere isn't refused. Null for a page outside any.
    /// </summary>
    public static Task<string?> WhereAsync(ProtonPage page, ProtonToolContext context)
    {
        var spec = ProtonTargets.Pages[page];
        return WhereAsync(DomainsOf(spec.Company, spec.OnlyIn, spec.Everywhere, context), context, domain => PageAsync(page, domain, context));
    }

    /// <summary>Where a form or window with no record opens when no business was named, as <see cref="WhereAsync(ProtonPage, ProtonToolContext)"/>.</summary>
    public static Task<string?> WhereAsync(ProtonSurface surface, ProtonSettingsSection? section, ProtonToolContext context)
    {
        var spec = ProtonTargets.Surfaces[surface];
        return WhereAsync(DomainsOf(spec.Company, spec.OnlyIn, spec.Everywhere, context), context,
            async domain => section is { } asked && domain is not null && SettingsIn(domain, asked) is { } none ? none : await SurfaceAsync(surface, domain, context));
    }

    private static async Task<string?> WhereAsync(IReadOnlyList<string?> domains, ProtonToolContext context, Func<string?, Task<ProtonClosed?>> closedIn)
    {
        // their own, then a business, then a service area
        var ownFirst = domains.OrderByDescending(d => d is null ? 0 : d == context.Access.Domain ? 2 : DomainCodes.IsBusiness(d) ? 1 : 0).ToList();
        foreach (var domain in ownFirst)
        {
            if (await closedIn(domain) is null)
            {
                return domain;
            }
        }

        return ownFirst[0];
    }

    /// <summary>What a refusal about someone's access says: it exists, and isn't theirs.</summary>
    public static ProtonClosed Closed(string what)
        => new($"{Capital(what)}: this is in the app, but this user's access doesn't include it. Say that; don't call it missing.", true);

    private static string In(string label, string? domain)
        => domain is null ? $"{label}, in the businesses" : $"{label}, in {ServiceAreas.GetValueOrDefault(domain, domain)}";

    private static ProtonClosed Not(string reason) => new(Capital(reason), false);

    /// <summary>A part of the app it doesn't show (<c>Proton:HiddenPermissions</c>): the same for everyone, whoever holds its permission.</summary>
    private static ProtonClosed NotHere(string what)
        => Not($"{what} isn't available here. Tell the user so, and don't try another way to open it.");

    /// <summary>A business this app doesn't show reads the same for everyone, whatever they may do in it.</summary>
    private static ProtonClosed? NotShown(ProtonToolContext context, string? onlyIn, string? domain)
        => new[] { onlyIn, domain }.FirstOrDefault(d => !context.Shows(d)) is { } hidden ? new ProtonClosed(ProtonHiddenDomains.Refusal(hidden), false) : null;

    /// <summary>
    /// The businesses or areas a target could open in for them; a lone null for one outside any, or when they see none.
    /// With only a business this app doesn't show, that one, so the refusal says so rather than naming their access.
    /// </summary>
    private static IReadOnlyList<string?> DomainsOf(bool company, string? onlyIn, bool everywhere, ProtonToolContext context)
    {
        if (company || onlyIn is not null)
        {
            return new[] { company ? null : onlyIn };
        }

        IReadOnlyList<string?> theirs = everywhere ? context.Access.VisibleDomains : context.Access.VisibleBusinesses;
        var shown = theirs.Where(context.Shows).ToList();
        return shown.Count > 0 ? shown : theirs.Count > 0 ? theirs : new string?[] { null };
    }

    /// <summary>Open in one of them is open; otherwise the reason about their access, where there is one.</summary>
    private static async Task<ProtonClosed?> AnywhereAsync(IReadOnlyList<string?> domains, Func<string?, Task<ProtonClosed?>> closedIn)
    {
        ProtonClosed? closed = null;
        foreach (var domain in domains)
        {
            if (await closedIn(domain) is not { } here)
            {
                return null;
            }

            closed = closed is { ByAccess: true } ? closed : here;
        }

        return closed;
    }

    private static string Words<T>(T value) where T : struct, Enum => ProtonTargets.Name(value).Replace('_', ' ');

    private static string Capital(string text) => text.Length == 0 ? text : $"{char.ToUpperInvariant(text[0])}{text[1..]}";
}
