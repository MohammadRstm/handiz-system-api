using ID_Indetails.api.Authorization;
using ID_Indetails.api.Business.Auth;
using ID_Indetails.api.Business.Clients;
using ID_Indetails.api.Business.Finance.Intelligence;
using ID_Indetails.api.Business.Projects;
using ID_Indetails.api.Configuration.Options;
using ID_Indetails.api.Constants;
using ID_Indetails.api.DTO.Request.LeadSearch;
using ID_Indetails.api.DTO.Response.Insights;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Models;
using ID_Indetails.api.Repositories.Boqs.Abstraction;
using ID_Indetails.api.Repositories.MoneySummaries.Abstraction;
using ID_Indetails.api.Services.Auth.Abstraction;
using ID_Indetails.api.Services.Common.Abstraction;
using ID_Indetails.api.Services.Insights.Abstraction;
using ID_Indetails.api.Services.LeadSearch.Abstraction;
using ID_Indetails.api.Services.MoneySummaries.Abstraction;
using ID_Indetails.api.Services.Opportunities.Abstraction;
using Microsoft.Extensions.Options;

namespace ID_Indetails.api.Services.Insights.Implementation;

/// <summary>
/// The company's pipeline. Billing comes from each business's money rollup (the same figures as Financials), prices sent
/// from the BOQs, leads from Lead Search, opportunities from the board's own counts, and the arithmetic from <see cref="PipelineRules"/>.
/// </summary>
public sealed class PipelineService(
    ICurrentUser currentUser,
    IPermissionService permissions,
    IMoneySummaryRepository summaries,
    IMoneyRollupService rollups,
    IBoqRepository boqs,
    ILeadService leads,
    IOpportunityService opportunities,
    IClock clock,
    IOptions<ProtonOptions> options) : IPipelineService
{
    private const int LeadPage = 100;

    private static string Business(string domain) => domain == DomainCodes.Design ? "Design" : "Execution";

    public async Task<PipelineResponse> PipelineAsync(CancellationToken cancellationToken = default)
    {
        var access = (await permissions.GetAccessAsync(currentUser.Id, cancellationToken))
            .Require(PermissionCodes.FinancialView)
            .Require(PermissionCodes.CompanyView);
        var o = options.Value.Insights;
        var settings = new PipelineRules.Settings(o.PipelineDueSoonDays, o.PipelineChaseQuoteDays, o.PipelineTopItems);
        var today = clock.CompanyToday;
        var leftOut = new List<string>();

        var businesses = new List<PipelineBusinessResponse>();
        foreach (var domain in DomainCodes.Businesses)
        {
            if (!access.CanSee(domain))
            {
                leftOut.Add($"{Business(domain)}: you can't see that business.");
                continue;
            }

            businesses.Add(await BusinessAsync(domain, today, settings, leftOut, cancellationToken));
        }

        PipelineLeadsResponse? leadsPart = null;
        if (access.Has(PermissionCodes.LeadSearchView) && access.CanSee(DomainCodes.Leads))
        {
            leadsPart = PipelineLeadsResponse.Of(PipelineRules.LeadsOf(await LeadsAsync(cancellationToken), today, settings));
        }
        else
        {
            leftOut.Add("Leads: only people who can see Lead Search get them.");
        }

        PipelineOpportunitiesResponse? board = null;
        if (access.Has(PermissionCodes.OpportunityView) && access.CanSee(DomainCodes.Leads))
        {
            board = PipelineOpportunitiesResponse.Of(await opportunities.SummaryAsync(cancellationToken));
        }
        else
        {
            leftOut.Add("Opportunities: only people who can see the opportunity board get them.");
        }

        var totals = new PipelineTotalsResponse(
            businesses.Sum(b => b.Quoted.Revenue),
            businesses.Sum(b => b.Quoted.ClientTotal),
            businesses.Sum(b => b.Quoted.ToChase),
            businesses.Sum(b => b.Agreed.ToBill),
            businesses.Sum(b => b.Agreed.Outstanding),
            businesses.Sum(b => b.Agreed.Overdue),
            businesses.Sum(b => b.Agreed.DueSoon));

        return new PipelineResponse(today, settings.DueSoonDays, settings.ChaseQuoteDays, leadsPart, board, businesses, totals,
            new InsightBasisResponse(
                "Leads come from Lead Search, opportunities from the opportunity board. Quoted: Execution's client BOQs and VOs sent and not yet agreed, at the site's rates. " +
                "Agreed: the open client projects' agreed amount not yet invoiced, and every open invoice not yet paid, as Financials counts them.",
                [
                    "Opportunities are the open ones, counted and never priced. One made from a lead can be among the leads too, so never add the two up.",
                    "A site with its client BOQ agreed has no client draft waiting; a site with none agreed counts only its latest sent client draft.",
                    "A draft counts at its total as it stands now, priced at the site's supervision and TVA rates.",
                    $"Due soon: an invoice due, or a lead's deadline, within {settings.DueSoonDays} days. A price is worth chasing after {settings.ChaseQuoteDays} days.",
                    "Quoted revenue leaves TVA out; what is billed (to bill, owed, overdue) includes it, as clients are billed.",
                    "Open projects are those active or on hold. Design has no quotes: its price is typed in when the project is set up.",
                ],
                leftOut));
    }

    private async Task<PipelineBusinessResponse> BusinessAsync(string domain, DateOnly today, PipelineRules.Settings settings, List<string> leftOut,
        CancellationToken cancellationToken)
    {
        var projects = await summaries.DomainProjectsAsync(domain, cancellationToken);
        var rollup = await rollups.LoadAsync(projects, cancellationToken);
        var open = projects.Where(p => p.BillingType == BillingType.Client && p.Status is ProjectStatus.Active or ProjectStatus.Hold).ToList();

        var agreed = PipelineRules.AgreedOf(
            open.Select(p =>
            {
                var b = rollup.Billing([p]);
                return new PipelineRules.AgreedProject(p.Id, p.Title, ClientName(p), b.NotYetInvoiced, b.Outstanding, b.Overdue);
            }).ToList(),
            rollup.Invoices.Where(i => i.IsOpen).Select(i => new PipelineRules.OpenInvoice(i.DueOn, i.Balance)),
            today,
            settings);
        leftOut.AddRange(rollup.UnconvertedInvoices(issuedOnly: true)
            .Select(u => $"{u.Count} {Business(domain)} invoice(s) in {u.Currency} ({u.Amount:0.##}) with no exchange rate on their day."));

        if (domain != DomainCodes.Execution)
        {
            return new PipelineBusinessResponse(domain, PipelineQuotedResponse.Of(new PipelineRules.Quoted(0, 0, 0, 0, [])),
                PipelineAgreedResponse.Of(agreed), []);
        }

        var ids = open.Select(p => p.Id).ToList();
        var agreedClient = await boqs.ClientAgreedAsync(ids, cancellationToken);
        var drafts = (await boqs.SentDraftsAsync(ids, cancellationToken))
            .Select(d => new PipelineRules.SentDraft(d.Id, d.ProjectId, d.Kind, d.Number, d.Title, d.TotalUsd, d.PermitsUsd,
                clock.ToCompanyDate(d.FirstSentAt), clock.ToCompanyDate(d.LastSentAt)))
            .ToList();
        // a site priced by hand before BOQs existed is priced: a client draft sent there is a re-pricing, not new work
        var sites = open.ToDictionary(p => p.Id, p => new PipelineRules.Site(p.Id, p.Title, ClientName(p),
            p.SupervisionRate ?? ExecutionPricing.DefaultSupervisionRate, p.TvaRate, agreedClient.Contains(p.Id) || (p.ProjectFee ?? 0) > 0));
        var quoted = PipelineRules.QuotesOf(drafts, sites, today, settings);

        var sentClient = drafts.Where(d => d.Kind == BoqKind.Client).Select(d => d.ProjectId).ToHashSet();
        var unpriced = open
            .Where(p => !sites[p.Id].ClientBoqAgreed && !sentClient.Contains(p.Id))
            .OrderBy(p => p.Title)
            .Select(p => new PipelineUnpricedResponse(p.Id, p.Title, ClientName(p)))
            .ToList();

        return new PipelineBusinessResponse(domain, PipelineQuotedResponse.Of(quoted), PipelineAgreedResponse.Of(agreed), unpriced);
    }

    private async Task<IReadOnlyList<PipelineRules.Lead>> LeadsAsync(CancellationToken cancellationToken)
    {
        var found = new List<PipelineRules.Lead>();
        foreach (var status in new[] { LeadStatus.Shortlisted, LeadStatus.New })
        {
            var page = await leads.ListAsync(new LeadsQuery { Status = status, PageSize = LeadPage }, cancellationToken);
            found.AddRange(page.Items.Select(l => new PipelineRules.Lead(l.Id, l.Organisation, l.Market, l.Stage, l.Label, l.Status, l.Deadline, l.Score,
                l.ClientMatch == LeadClientMatch.Existing)));
        }

        return found;
    }

    private static string? ClientName(Project p) => p.Client is { } c ? ClientRules.DisplayName(c.Name, c.Organisation) : null;
}
