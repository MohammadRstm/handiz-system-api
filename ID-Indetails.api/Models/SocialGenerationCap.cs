namespace ID_Indetails.api.Models;

/// <summary>
/// Higgsfield's monthly cap, as someone set it from a month on (docs/social-media.md, "Spending and the cap"). Rows are
/// added, never edited: a month's cap is the newest row starting on or before it, else <c>Social:Higgsfield:MonthlyCapUsd</c>.
/// </summary>
public class SocialGenerationCap
{
    public long Id { get; set; }

    /// <summary>First day of the company-time-zone month it applies from.</summary>
    public DateOnly Month { get; set; }

    /// <summary>The most Higgsfield may spend in a month from then on, in USD. 0 stops anything new being made.</summary>
    public decimal AmountUsd { get; set; }

    public string? Note { get; set; }

    public long SetById { get; set; }

    public DateTime SetAt { get; set; }

    public User SetBy { get; set; } = null!;
}
