using ID_Indetails.api.Enums;

namespace ID_Indetails.api.Models;

/// <summary>
/// A piece of work the company is trying to win: who for, where it stands, who owns it and what happens next. Its
/// history (<see cref="OpportunityEvent"/>) is only ever added to. It holds no money.
/// </summary>
public class Opportunity
{
    public long Id { get; set; }

    /// <summary>The work, in a few words: "Seafront hotel, Jeddah".</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>The company, or the person, the work is for.</summary>
    public string Organisation { get; set; } = string.Empty;

    public LeadService? Service { get; set; }

    /// <summary>A two-letter country code in capitals.</summary>
    public string? Market { get; set; }

    public string? City { get; set; }

    public OpportunitySource Source { get; set; }

    /// <summary>Who introduced the company, for a referral or a partner.</summary>
    public string? IntroducedBy { get; set; }

    /// <summary>The lead it was made from; at most one of this and the next two is set, and each makes one opportunity.</summary>
    public long? LeadId { get; set; }

    /// <summary>The enquiry it was made from. Enquiries are deleted after 12 months: the opportunity stays, without the link.</summary>
    public long? WebsiteEnquiryId { get; set; }

    public long? SocialLeadId { get; set; }

    /// <summary>The client it became: set when it is won, and cleared if it is opened again.</summary>
    public long? ClientId { get; set; }

    public OpportunityStage Stage { get; set; } = OpportunityStage.Research;

    public DateTime StageSince { get; set; }

    public long OwnerId { get; set; }

    public string? NextStep { get; set; }

    public DateOnly? NextStepOn { get; set; }

    /// <summary>Set exactly while it is lost.</summary>
    public OpportunityLostReason? LostReason { get; set; }

    // a person's details: typed by a person after first contact, or copied from what they sent the company themselves
    public string? ContactName { get; set; }

    public string? ContactRole { get; set; }

    public string? ContactEmail { get; set; }

    public string? ContactPhone { get; set; }

    /// <summary>When it was won or lost.</summary>
    public DateTime? ClosedAt { get; set; }

    public long CreatedById { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }

    public ICollection<OpportunityEvent> Events { get; set; } = [];
}

/// <summary>One line of an opportunity's history: a move, a new owner or next step, a contact or a note. Never edited.</summary>
public class OpportunityEvent
{
    public long Id { get; set; }

    public long OpportunityId { get; set; }

    public OpportunityEventKind Kind { get; set; }

    /// <summary>The stage it left, for a move.</summary>
    public OpportunityStage? FromStage { get; set; }

    /// <summary>The stage it reached, for a move or the start.</summary>
    public OpportunityStage? ToStage { get; set; }

    public string? Text { get; set; }

    public long ById { get; set; }

    public DateTime CreatedAt { get; set; }
}
