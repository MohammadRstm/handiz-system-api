using ID_Indetails.api.Business.Opportunities;
using ID_Indetails.api.Data;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Models;
using ID_Indetails.api.Repositories.Opportunities.Abstraction;
using Microsoft.EntityFrameworkCore;

namespace ID_Indetails.api.Repositories.Opportunities.Implementation;

public sealed class OpportunityRepository(IdIndetailsDbContext db) : IOpportunityRepository
{
    private static readonly OpportunityStage[] Closed = [OpportunityStage.Won, OpportunityStage.Lost];

    public void Add(Opportunity opportunity) => db.Opportunities.Add(opportunity);

    public void Add(OpportunityEvent entry) => db.OpportunityEvents.Add(entry);

    public void Remove(Opportunity opportunity) => db.Opportunities.Remove(opportunity);

    public Task<Opportunity?> GetAsync(long id, bool forUpdate = false, CancellationToken cancellationToken = default)
        => (forUpdate ? db.Opportunities : db.Opportunities.AsNoTracking()).SingleOrDefaultAsync(o => o.Id == id, cancellationToken);

    public async Task<(IReadOnlyList<Opportunity> Items, int Total)> ListAsync(OpportunityFilter filter, CancellationToken cancellationToken = default)
    {
        var opportunities = db.Opportunities.AsNoTracking();
        if (filter.LeadId is { } lead) opportunities = opportunities.Where(o => o.LeadId == lead);
        if (filter.WebsiteEnquiryId is { } enquiry) opportunities = opportunities.Where(o => o.WebsiteEnquiryId == enquiry);
        if (filter.SocialLeadId is { } adLead) opportunities = opportunities.Where(o => o.SocialLeadId == adLead);
        if (filter.Source is { } source) opportunities = opportunities.Where(o => o.Source == source);
        if (filter.OwnerId is { } owner) opportunities = opportunities.Where(o => o.OwnerId == owner);

        var ofRecord = filter.LeadId is not null || filter.WebsiteEnquiryId is not null || filter.SocialLeadId is not null;
        if (filter.Stage is { } stage) opportunities = opportunities.Where(o => o.Stage == stage);
        else if (filter.Show == OpportunityShow.Closed) opportunities = opportunities.Where(o => Closed.Contains(o.Stage));
        else if (filter.Show == OpportunityShow.Open && !ofRecord) opportunities = opportunities.Where(o => !Closed.Contains(o.Stage));

        if (filter.Late) opportunities = opportunities.Where(o => !Closed.Contains(o.Stage) && o.NextStepOn < filter.Today);
        if (filter.WithoutNextStep) opportunities = opportunities.Where(o => !Closed.Contains(o.Stage) && o.NextStep == null);
        foreach (var word in filter.Words)
        {
            opportunities = opportunities.Where(o => o.Name.Contains(word) || o.Organisation.Contains(word)
                || (o.City != null && o.City.Contains(word)) || (o.IntroducedBy != null && o.IntroducedBy.Contains(word)));
        }

        var total = await opportunities.CountAsync(cancellationToken);
        var items = await opportunities
            .OrderBy(o => Closed.Contains(o.Stage)).ThenByDescending(o => o.ClosedAt)
            .ThenBy(o => o.NextStepOn == null).ThenBy(o => o.NextStepOn).ThenBy(o => o.StageSince).ThenBy(o => o.Id)
            .Skip((filter.Page - 1) * filter.PageSize).Take(filter.PageSize)
            .ToListAsync(cancellationToken);
        return (items, total);
    }

    public async Task<IReadOnlyList<OpportunityEvent>> HistoryAsync(long opportunityId, CancellationToken cancellationToken = default)
        => await db.OpportunityEvents.AsNoTracking()
            .Where(e => e.OpportunityId == opportunityId)
            .OrderByDescending(e => e.CreatedAt).ThenByDescending(e => e.Id)
            .ToListAsync(cancellationToken);

    // the columns compare without case, so "Acme" and "ACME" are the same company
    public async Task<IReadOnlyList<Opportunity>> OpenForAsync(string organisation, long exceptId, CancellationToken cancellationToken = default)
        => await db.Opportunities.AsNoTracking()
            .Where(o => o.Id != exceptId && o.Organisation == organisation && !Closed.Contains(o.Stage))
            .OrderBy(o => o.Id)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<OpportunityStageCount>> OpenCountsAsync(DateOnly today, CancellationToken cancellationToken = default)
        => await db.Opportunities.AsNoTracking()
            .Where(o => !Closed.Contains(o.Stage))
            .GroupBy(o => o.Stage)
            .Select(g => new OpportunityStageCount(
                g.Key, g.Count(), g.Count(o => o.NextStepOn != null && o.NextStepOn < today), g.Count(o => o.NextStep == null)))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Opportunity>> StepsOnAsync(DateOnly day, CancellationToken cancellationToken = default)
        => await db.Opportunities.AsNoTracking()
            .Where(o => !Closed.Contains(o.Stage) && o.NextStepOn == day)
            .OrderBy(o => o.Id)
            .ToListAsync(cancellationToken);

    public Task<int> DeleteContactsLostBeforeAsync(DateTime before, CancellationToken cancellationToken = default)
        => db.Opportunities
            .Where(o => o.Stage == OpportunityStage.Lost && o.ClosedAt < before
                && (o.ContactName != null || o.ContactRole != null || o.ContactEmail != null || o.ContactPhone != null))
            .ExecuteUpdateAsync(o => o
                .SetProperty(x => x.ContactName, (string?)null)
                .SetProperty(x => x.ContactRole, (string?)null)
                .SetProperty(x => x.ContactEmail, (string?)null)
                .SetProperty(x => x.ContactPhone, (string?)null), cancellationToken);

    public async Task<IReadOnlyList<OpportunityMove>> MovesSinceAsync(DateTime fromUtc, CancellationToken cancellationToken = default)
        => await db.OpportunityEvents.AsNoTracking()
            .Where(e => e.ToStage != null && e.CreatedAt >= fromUtc)
            .Select(e => new OpportunityMove(e.OpportunityId, e.FromStage, e.ToStage!.Value))
            .ToListAsync(cancellationToken);
}
