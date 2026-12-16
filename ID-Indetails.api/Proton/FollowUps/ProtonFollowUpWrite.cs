using ID_Indetails.api.Enums;
using ID_Indetails.api.Proton.Tools;

namespace ID_Indetails.api.Proton.FollowUps;

/// <summary>
/// What a follow-up tool asks to have written. A tool runs read-only, so it only says what to write; the toolbox
/// writes it afterwards, as it stores a proposal, and only on a message the user typed or said themselves.
/// </summary>
public abstract record ProtonFollowUpWrite;

/// <param name="Due">A day and the minutes after midnight, in company time.</param>
/// <param name="Project">What it is about: records this person's own access found in this conversation.</param>
public sealed record KeepFollowUp(
    ProtonCommitmentKind Kind, string Text, (DateOnly Day, int Minutes)? Due, ProtonRef? Project, ProtonRef? Client, ProtonRef? Person) : ProtonFollowUpWrite;

public sealed record ChangeFollowUp(long Id, string? Text, (DateOnly Day, int Minutes)? Due, bool NoTime) : ProtonFollowUpWrite;

public sealed record CloseFollowUp(long Id, ProtonCommitmentStatus Outcome) : ProtonFollowUpWrite;

/// <summary>Cancels a change the person confirmed for a later time, before it runs.</summary>
public sealed record CancelScheduledChange(Guid ActionId) : ProtonFollowUpWrite;
