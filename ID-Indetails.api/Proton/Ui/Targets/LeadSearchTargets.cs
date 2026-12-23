using ID_Indetails.api.Constants;
using ID_Indetails.api.Controllers;
using ID_Indetails.api.DTO.Request.LeadSearch;
using ID_Indetails.api.Exceptions.Base;
using ID_Indetails.api.Proton.Tools;
using ID_Indetails.api.Services.LeadSearch.Abstraction;

namespace ID_Indetails.api.Proton.Ui.Targets;

/// <summary>
/// The Leads area (Lead Search): companies and people who may need the company's work, found by search runs. A
/// service, so nothing here carries a business. Opening never starts a search or spends anything.
/// </summary>
public static class LeadSearchTargets
{
    public static readonly ProtonTargetArea Area = new(
        "Leads",
        "Lead Search: finds prospective clients on the web",
        new Dictionary<ProtonPage, ProtonPageSpec>
        {
            [ProtonPage.LeadSearchLeads] = new("the leads", "the leads Lead Search found, not ad leads (lead_id for one)",
                ProtonEndpoint.Of<LeadsController>(nameof(LeadsController.List)), DomainCodes.Leads, Company: true),
            [ProtonPage.LeadSearchSearches] = new("the lead searches", "each search run and what it cost",
                ProtonEndpoint.Of<LeadSearchesController>(nameof(LeadSearchesController.List)), DomainCodes.Leads, Company: true),
            [ProtonPage.LeadSearchSetup] = new("Lead Search's setup", "the company profile and objectives searches use",
                ProtonEndpoint.Of<LeadSearchSetupController>(nameof(LeadSearchSetupController.GetSettings)), DomainCodes.Leads, Company: true),
        },
        new Dictionary<ProtonSurface, ProtonSurfaceSpec>
        {
            [ProtonSurface.StartLeadSearch] = new("the new search window", "set up a new lead search; opening spends nothing",
                ProtonEndpoint.OfWrite<LeadSearchesController>(nameof(LeadSearchesController.Start)), OnlyIn: DomainCodes.Leads),
            [ProtonSurface.LeadDeeperLook] = new("the deeper look window", "a deeper look at one lead; opening spends nothing",
                ProtonEndpoint.OfWrite<LeadsController>(nameof(LeadsController.DeeperLook)), ProtonRefType.LeadSearchLead, DomainCodes.Leads),
            [ProtonSurface.EditLeadProfile] = new("the search profile form", "what the company does and where, for searches",
                ProtonEndpoint.OfWrite<LeadSearchSetupController>(nameof(LeadSearchSetupController.UpdateSettings)), OnlyIn: DomainCodes.Leads),
            [ProtonSurface.NewLeadSearchObjective] = new("the new objective form", "a new kind of lead to look for",
                ProtonEndpoint.OfWrite<LeadSearchSetupController>(nameof(LeadSearchSetupController.CreateObjective)), OnlyIn: DomainCodes.Leads),
        },
        new Dictionary<ProtonRefType, ProtonRecordKind>
        {
            [ProtonRefType.LeadSearchLead] = new("lead", "one prospective client Lead Search found, not an ad lead",
                ProtonEndpoint.Of<LeadsController>(nameof(LeadsController.Get)),
                ProtonEndpoint.Of<LeadsController>(nameof(LeadsController.List)), Area: DomainCodes.Leads),
            [ProtonRefType.LeadSearchRun] = new("lead search", "one search or deeper look: what it found and cost",
                ProtonEndpoint.Of<LeadSearchesController>(nameof(LeadSearchesController.Get)), IdsFrom: "get_lead_searches", Area: DomainCodes.Leads),
            [ProtonRefType.LeadSearchObjective] = new("search objective", "one kind of lead searches look for, not a goal",
                ProtonEndpoint.Of<LeadSearchSetupController>(nameof(LeadSearchSetupController.ListObjectives)),
                IdsFrom: "get_lead_search_setup", Area: DomainCodes.Leads),
        });
}

/// <summary>
/// Reads Lead Search's leads, searches and objectives through their services, as their pages do. Reading starts
/// nothing and spends nothing. A lead is found by organisation or address in the list the page shows.
/// </summary>
public sealed class LeadSearchRecordReader(ILeadService leads, ILeadSearchRunService runs, ILeadSearchSetupService setup) : IProtonRecordReader
{
    /// <summary>The most one page of the leads list holds.</summary>
    private const int LeadsPageSize = 100;

    public bool Reads(ProtonRefType type) => LeadSearchTargets.Area.Records.ContainsKey(type);

    public async Task<ProtonOpenable> ReadAsync(ProtonRefType type, long id, ProtonToolContext context, CancellationToken cancellationToken)
    {
        var name = type switch
        {
            ProtonRefType.LeadSearchLead => await LeadNameAsync(id, cancellationToken),
            ProtonRefType.LeadSearchRun => RunName((await runs.GetAsync(id, cancellationToken)).Run),
            ProtonRefType.LeadSearchObjective => (await setup.ListObjectivesAsync(cancellationToken)).Items.FirstOrDefault(o => o.Id == id)?.Code
                ?? throw new NotFoundException("That objective doesn't exist."),
            _ => throw new ArgumentOutOfRangeException(nameof(type), type, "Not a Lead Search record."),
        };
        var record = new ProtonRef(type, id, name, DomainCodes.Leads);
        return new ProtonOpenable(record, ProtonUiCommand.Open(record));
    }

    public async Task<IReadOnlyList<FoundRecord>> SearchAsync(
        ProtonRefType type, string text, int max, ProtonToolContext context, CancellationToken cancellationToken)
    {
        if (type != ProtonRefType.LeadSearchLead)
        {
            return [];
        }

        return (await leads.ListAsync(new LeadsQuery { PageSize = LeadsPageSize }, cancellationToken)).Items
            .Select(l => (Lead: l, Name: LeadName(l.Organisation, l.Url)))
            .Where(l => l.Name.Contains(text.Trim(), StringComparison.OrdinalIgnoreCase) || l.Lead.Url.Contains(text.Trim(), StringComparison.OrdinalIgnoreCase))
            .Take(max)
            .Select(l => new FoundRecord(ProtonRefType.LeadSearchLead, l.Lead.Id, l.Name, DomainCodes.Leads, l.Lead.Status.ToString()))
            .ToList();
    }

    private async Task<string> LeadNameAsync(long id, CancellationToken cancellationToken)
    {
        var lead = await leads.GetAsync(id, cancellationToken);
        return LeadName(lead.Organisation, lead.Url);
    }

    private static string LeadName(string? organisation, string url) => string.IsNullOrWhiteSpace(organisation) ? url : organisation;

    private static string RunName(DTO.Response.LeadSearch.LeadSearchRunResponse run) =>
        $"{(run.Kind == Enums.LeadSearchRunKind.DeeperLook ? "deeper look" : "search")} of {run.QueuedAt:d MMMM yyyy}";
}

/// <summary>The item the Lead Search area's windows open on, checked as their pages check it. None is checked yet.</summary>
public sealed class LeadSearchSurfaceRules : IProtonSurfaceRules
{
    public bool Checks(ProtonSurface surface) => false;

    public Task<long?> ItemAsync(OpenSurfaceInput input, ProtonRef? record, ProtonToolContext context, CancellationToken cancellationToken) =>
        Task.FromResult<long?>(null);
}
