using ID_Indetails.api.Enums;

namespace ID_Indetails.api.DTO.Request.Opportunities;

/// <summary>What the board is narrowed to: the open opportunities unless <see cref="Show"/> or <see cref="Stage"/> asks for others.</summary>
public sealed record OpportunitiesQuery
{
    public OpportunityShow Show { get; init; } = OpportunityShow.Open;

    public OpportunityStage? Stage { get; init; }

    public OpportunitySource? Source { get; init; }

    public long? OwnerId { get; init; }

    /// <summary>Only open ones whose next step's day has passed.</summary>
    public bool Late { get; init; }

    /// <summary>Only open ones with no next step.</summary>
    public bool WithoutNextStep { get; init; }

    /// <summary>Words of the name, the company, the city or who introduced it; every word must match.</summary>
    public string? Search { get; init; }

    /// <summary>The one made from this lead, enquiry or ad lead, open or closed.</summary>
    public long? LeadId { get; init; }

    public long? WebsiteEnquiryId { get; init; }

    public long? SocialLeadId { get; init; }

    public int Page { get; init; } = 1;

    public int PageSize { get; init; } = 100;
}

/// <summary>What the work is and how it was found, all of it each time.</summary>
public sealed record OpportunityDetailsRequest
{
    public string Name { get; init; } = string.Empty;

    /// <summary>The company, or the person, the work is for.</summary>
    public string Organisation { get; init; } = string.Empty;

    public LeadService? Service { get; init; }

    /// <summary>A two-letter country code.</summary>
    public string? Market { get; init; }

    public string? City { get; init; }

    /// <summary>
    /// How it was found, for one added by hand. Leave it out for one made from a lead, an enquiry or an ad lead: that
    /// record sets it.
    /// </summary>
    public OpportunitySource? Source { get; init; }

    public string? IntroducedBy { get; init; }
}

/// <summary>What happens next, and by when. An empty text means nothing is planned.</summary>
public sealed record OpportunityNextStepRequest
{
    public string? Text { get; init; }

    public DateOnly? On { get; init; }
}

/// <summary>
/// A new opportunity, by hand or from one lead, enquiry or ad lead. From an enquiry or an ad lead it keeps the contact
/// the person sent; from a lead it shortlists the lead.
/// </summary>
public sealed record CreateOpportunityRequest
{
    public OpportunityDetailsRequest Details { get; init; } = new();

    public long? LeadId { get; init; }

    public long? WebsiteEnquiryId { get; init; }

    public long? SocialLeadId { get; init; }

    /// <summary>Whoever adds it, when left out.</summary>
    public long? OwnerId { get; init; }

    /// <summary>One of the open stages.</summary>
    public OpportunityStage Stage { get; init; } = OpportunityStage.Research;

    public OpportunityNextStepRequest? NextStep { get; init; }
}

/// <summary>Changes the parts given, each whole: the details, the owner or the next step. A part left out is unchanged.</summary>
public sealed record UpdateOpportunityRequest
{
    public OpportunityDetailsRequest? Details { get; init; }

    public long? OwnerId { get; init; }

    public OpportunityNextStepRequest? NextStep { get; init; }
}

/// <summary>Moves it to another stage, with what was said and what happens next. Closing it clears the next step.</summary>
public sealed record MoveOpportunityRequest
{
    public OpportunityStage Stage { get; init; }

    /// <summary>Why, when it is lost.</summary>
    public OpportunityLostReason? LostReason { get; init; }

    public string? Note { get; init; }

    public OpportunityNextStepRequest? NextStep { get; init; }
}

public sealed record AddOpportunityNoteRequest
{
    public string Text { get; init; } = string.Empty;

    /// <summary>The note says that someone of the company was in touch with them.</summary>
    public bool ContactMade { get; init; }
}

/// <summary>The person to talk to, all of it each time. Everything left empty takes the contact off.</summary>
public sealed record OpportunityContactRequest
{
    public string? Name { get; init; }

    public string? Role { get; init; }

    public string? Email { get; init; }

    public string? Phone { get; init; }
}

public sealed record WinOpportunityRequest
{
    /// <summary>The client it became, new or already there.</summary>
    public long ClientId { get; init; }
}
