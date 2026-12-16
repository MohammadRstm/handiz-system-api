using ID_Indetails.api.Enums;

namespace ID_Indetails.api.Models;

/// <summary>
/// One time Proton asked a person whether it may tell them something (decided 15 December 2026: it asks before it
/// speaks). The row is what keeps it from asking about the same things again, on any device, and holds no figures:
/// only which rules had fired on which records.
/// </summary>
public class ProtonOffer
{
    public long Id { get; set; }

    public long UserId { get; set; }

    public ProtonOfferMoment Moment { get; set; }

    /// <summary>The project a <see cref="ProtonOfferMoment.Page"/> offer, or one about a single project, is about.</summary>
    public long? ProjectId { get; set; }

    /// <summary>What the offer covered, as item keys (<c>p12:overdue_invoice</c>) separated by commas: told once, not offered again for a while.</summary>
    public string Items { get; set; } = string.Empty;

    /// <summary>The question shown to the person. Names a project at most, never a figure.</summary>
    public string Text { get; set; } = string.Empty;

    /// <summary>What is asked of Proton, as the person's question, when they say yes.</summary>
    public string Ask { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; }

    public DateTime? AnsweredAt { get; set; }

    /// <summary>Null while the offer is still showing.</summary>
    public ProtonOfferAnswer? Answer { get; set; }

    public User User { get; set; } = null!;

    public Project? Project { get; set; }
}
