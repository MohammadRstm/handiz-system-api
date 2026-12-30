using ID_Indetails.api.DTO.Response.Common;
using ID_Indetails.api.Enums;

namespace ID_Indetails.api.DTO.Response.Opportunities;

/// <summary>An opportunity as the board shows it. <paramref name="Late"/> is an open one whose next step's day has passed.</summary>
public sealed record OpportunityRowResponse(
    long Id,
    string Name,
    string Organisation,
    LeadService? Service,
    string? Market,
    string? City,
    OpportunitySource Source,
    OpportunityStage Stage,
    DateTime StageSince,
    PersonRefResponse Owner,
    string? NextStep,
    DateOnly? NextStepOn,
    bool Late,
    OpportunityLostReason? LostReason,
    DateTime? ClosedAt);

public sealed record OpportunitiesResponse(IReadOnlyList<OpportunityRowResponse> Items, int Total, int Page, int PageSize);

/// <summary>How many opportunities are at, or reached, each stage.</summary>
public sealed record OpportunityStageCountsResponse(int Research, int Contacted, int Meeting, int Proposal, int Won);

/// <summary>
/// The board's figures. <paramref name="ReachedThisMonth"/> counts each opportunity once for every stage it moved forward
/// to since <paramref name="MonthStart"/>, whatever became of it since; <paramref name="Open"/> is where the open ones are now.
/// </summary>
public sealed record OpportunitySummaryResponse(
    OpportunityStageCountsResponse Open, int Late, int WithoutNextStep, DateOnly MonthStart, OpportunityStageCountsResponse ReachedThisMonth);

/// <summary>The lead, enquiry or ad lead it was made from, given only to someone who may see that record.</summary>
public sealed record OpportunityOriginResponse(OpportunitySource Kind, long Id);

/// <summary>The person to talk to. <paramref name="DeletedOn"/> is the day a lost opportunity's contact is deleted; null while it is kept.</summary>
public sealed record OpportunityContactResponse(string? Name, string? Role, string? Email, string? Phone, DateOnly? DeletedOn);

/// <summary>Another open opportunity for the same company.</summary>
public sealed record OpportunityRefResponse(long Id, string Name, OpportunityStage Stage);

/// <summary>A line of the history, newest first.</summary>
public sealed record OpportunityEventResponse(
    long Id, OpportunityEventKind Kind, OpportunityStage? FromStage, OpportunityStage? ToStage, string? Text, PersonRefResponse By, DateTime At);

/// <summary>
/// One opportunity. <paramref name="Client"/> is named only to someone who may see that client. The contact may be typed
/// when <paramref name="CanKeepContact"/> is true: once someone was contacted, or when they wrote first.
/// </summary>
public sealed record OpportunityResponse(
    OpportunityRowResponse Summary,
    string? IntroducedBy,
    OpportunityOriginResponse? MadeFrom,
    OpportunityContactResponse? Contact,
    bool CanKeepContact,
    OpportunityClientResponse? Client,
    IReadOnlyList<OpportunityRefResponse> SameCompany,
    IReadOnlyList<OpportunityEventResponse> History,
    PersonRefResponse CreatedBy,
    DateTime CreatedAt,
    DateTime UpdatedAt);

/// <summary>The client it became. The id and name are left out for someone who may not see that client.</summary>
public sealed record OpportunityClientResponse(long? Id, string? Name);

/// <summary>Who may own an opportunity: the active people who can see the board.</summary>
public sealed record OpportunityOwnersResponse(IReadOnlyList<PersonRefResponse> Items);
