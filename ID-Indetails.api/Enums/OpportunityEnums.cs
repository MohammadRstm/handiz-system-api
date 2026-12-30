namespace ID_Indetails.api.Enums;

/// <summary>Where a piece of work the company is trying to win stands. The open stages come in the order work moves through them.</summary>
public enum OpportunityStage
{
    /// <summary>Found and being looked into: nobody has been contacted.</summary>
    Research,
    Contacted,
    Meeting,
    Proposal,
    /// <summary>It became a client.</summary>
    Won,
    Lost,
}

/// <summary>How an opportunity was found. The first three are set by the record it was made from, never by hand.</summary>
public enum OpportunitySource
{
    LeadSearch,
    /// <summary>A message sent through the public website's contact form.</summary>
    Enquiry,
    /// <summary>Someone who filled in one of the company's ad forms.</summary>
    LeadAd,
    Referral,
    PastClient,
    Partner,
    Event,
    Other,
}

public enum OpportunityLostReason
{
    ArchitectAppointed,
    Price,
    NoReply,
    NotAFit,
    Cancelled,
    Other,
}

/// <summary>What a line of an opportunity's history records.</summary>
public enum OpportunityEventKind
{
    Created,
    Moved,
    Owner,
    NextStep,
    /// <summary>Someone of the company was in touch with them.</summary>
    ContactMade,
    Note,
}

/// <summary>Which opportunities a list shows.</summary>
public enum OpportunityShow
{
    Open,
    Closed,
    All,
}
