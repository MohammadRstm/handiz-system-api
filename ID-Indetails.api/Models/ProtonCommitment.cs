using ID_Indetails.api.Enums;

namespace ID_Indetails.api.Models;

/// <summary>
/// Something a person asked Proton to keep track of for them (decided 15 December 2026): a promise of theirs, something
/// they wait for from someone, or a reminder. It is their own note, seen by nobody else, and holds no pay and no
/// secret (<c>Business/Proton/ProtonCommitmentRules.cs</c>). Proton brings it up when it falls due and until it is closed.
/// </summary>
public class ProtonCommitment
{
    public long Id { get; set; }

    /// <summary>Whose it is.</summary>
    public long UserId { get; set; }

    public ProtonCommitmentKind Kind { get; set; }

    /// <summary>What it is, in the person's meaning, as one short sentence.</summary>
    public string Text { get; set; } = string.Empty;

    /// <summary>When it is due, or when to be reminded (UTC). Null for one with no time: it is only listed.</summary>
    public DateTime? DueAt { get; set; }

    public long? ProjectId { get; set; }

    public long? ClientId { get; set; }

    /// <summary>The colleague it is about: who is waited on, or who it was promised to.</summary>
    public long? PersonId { get; set; }

    public ProtonCommitmentStatus Status { get; set; }

    public DateTime CreatedAt { get; set; }

    /// <summary>When it was marked done or dropped.</summary>
    public DateTime? ClosedAt { get; set; }

    /// <summary>When its owner was last told it is due, so they are told once and then once a day while it stays open.</summary>
    public DateTime? LastRaisedAt { get; set; }

    public User User { get; set; } = null!;

    public Project? Project { get; set; }

    public Client? Client { get; set; }

    public User? Person { get; set; }
}
