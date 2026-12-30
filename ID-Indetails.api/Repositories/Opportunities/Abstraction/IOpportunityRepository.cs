using ID_Indetails.api.Business.Opportunities;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Models;

namespace ID_Indetails.api.Repositories.Opportunities.Abstraction;

/// <summary>
/// What the board is narrowed to. <paramref name="Stage"/>, and a record it was made from, are looked for among open and
/// closed ones alike, whatever <paramref name="Show"/> says.
/// </summary>
public sealed record OpportunityFilter(
    OpportunityShow Show, OpportunityStage? Stage, OpportunitySource? Source, long? OwnerId, bool Late, bool WithoutNextStep,
    IReadOnlyList<string> Words, long? LeadId, long? WebsiteEnquiryId, long? SocialLeadId, DateOnly Today, int Page, int PageSize);

/// <summary>How many open opportunities a stage holds, and how many of them are late or have no next step.</summary>
public sealed record OpportunityStageCount(OpportunityStage Stage, int Count, int Late, int WithoutNextStep);

public interface IOpportunityRepository
{
    void Add(Opportunity opportunity);

    void Add(OpportunityEvent entry);

    void Remove(Opportunity opportunity);

    /// <summary>Without its history.</summary>
    Task<Opportunity?> GetAsync(long id, bool forUpdate = false, CancellationToken cancellationToken = default);

    /// <summary>
    /// A page of opportunities and how many match: the soonest next step first, those with none last, and closed ones
    /// after the open, the last closed first. Untracked.
    /// </summary>
    Task<(IReadOnlyList<Opportunity> Items, int Total)> ListAsync(OpportunityFilter filter, CancellationToken cancellationToken = default);

    /// <summary>Its history, newest first. Untracked.</summary>
    Task<IReadOnlyList<OpportunityEvent>> HistoryAsync(long opportunityId, CancellationToken cancellationToken = default);

    /// <summary>The other open opportunities for this company, by its name whatever the case. Untracked.</summary>
    Task<IReadOnlyList<Opportunity>> OpenForAsync(string organisation, long exceptId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<OpportunityStageCount>> OpenCountsAsync(DateOnly today, CancellationToken cancellationToken = default);

    /// <summary>The open ones whose next step is on <paramref name="day"/>. Untracked.</summary>
    Task<IReadOnlyList<Opportunity>> StepsOnAsync(DateOnly day, CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes the contact of every opportunity lost before <paramref name="before"/>, at once, and says how many had
    /// one. The opportunity and its history stay.
    /// </summary>
    Task<int> DeleteContactsLostBeforeAsync(DateTime before, CancellationToken cancellationToken = default);

    /// <summary>Every start and move since <paramref name="fromUtc"/>.</summary>
    Task<IReadOnlyList<OpportunityMove>> MovesSinceAsync(DateTime fromUtc, CancellationToken cancellationToken = default);
}
