using ID_Indetails.api.DTO.Request.Opportunities;
using ID_Indetails.api.DTO.Response.Opportunities;

namespace ID_Indetails.api.Services.Opportunities.Abstraction;

/// <summary>
/// The opportunity board (docs/lead-search.md, "Opportunities"): the work the company is trying to win, from the first
/// look to won or lost. Nothing here contacts anyone.
/// </summary>
public interface IOpportunityService
{
    Task<OpportunitiesResponse> ListAsync(OpportunitiesQuery query, CancellationToken cancellationToken = default);

    Task<OpportunitySummaryResponse> SummaryAsync(CancellationToken cancellationToken = default);

    Task<OpportunityOwnersResponse> OwnersAsync(CancellationToken cancellationToken = default);

    Task<OpportunityResponse> GetAsync(long id, CancellationToken cancellationToken = default);

    Task<OpportunityResponse> CreateAsync(CreateOpportunityRequest request, CancellationToken cancellationToken = default);

    Task<OpportunityResponse> UpdateAsync(long id, UpdateOpportunityRequest request, CancellationToken cancellationToken = default);

    Task<OpportunityResponse> MoveAsync(long id, MoveOpportunityRequest request, CancellationToken cancellationToken = default);

    Task<OpportunityResponse> AddNoteAsync(long id, AddOpportunityNoteRequest request, CancellationToken cancellationToken = default);

    Task<OpportunityResponse> SetContactAsync(long id, OpportunityContactRequest request, CancellationToken cancellationToken = default);

    /// <summary>Won, with the client it became. The enquiry or ad lead it was made from becomes that client too.</summary>
    Task<OpportunityResponse> WinAsync(long id, WinOpportunityRequest request, CancellationToken cancellationToken = default);

    /// <summary>Deletes it with its history, for good. The record it was made from stays.</summary>
    Task DeleteAsync(long id, CancellationToken cancellationToken = default);
}
