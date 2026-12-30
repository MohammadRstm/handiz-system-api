using ID_Indetails.api.Business.Common;
using ID_Indetails.api.Business.Social;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Enums;

namespace ID_Indetails.api.Business.Opportunities;

/// <summary>A move in an opportunity's history, or its start, when <paramref name="From"/> is null.</summary>
public sealed record OpportunityMove(long OpportunityId, OpportunityStage? From, OpportunityStage To);

/// <summary>
/// The opportunity board's rules (docs/lead-search.md, "Opportunities"): how work moves between stages, when a
/// person's details may be kept, and what counts as late or as having reached a stage.
/// </summary>
public static class OpportunityRules
{
    public const int MaxNameLength = 160;
    public const int MaxIntroducedByLength = 120;
    public const int MaxNextStepLength = 300;
    public const int MaxNoteLength = 900;
    /// <summary>A note with the reason it was lost, or a next step with its day, in front of or after it.</summary>
    public const int MaxEventTextLength = 1000;
    public const int MaxContactNameLength = 200;
    public const int MaxContactRoleLength = 120;
    public const int MaxContactEmailLength = 254;
    public const int MaxContactPhoneLength = 50;

    /// <summary>A next step's reminder goes out from this hour of its day, company time.</summary>
    public const int RemindFromHour = 9;

    /// <summary>A lost opportunity's contact is deleted this long after it was lost, as an enquiry is.</summary>
    public const int KeepLostContactMonths = 12;

    public static bool IsOpen(OpportunityStage stage) => stage is not (OpportunityStage.Won or OpportunityStage.Lost);

    /// <summary>It was made from a record in Hourline, so how it was found is known and never typed.</summary>
    public static bool IsFromRecord(OpportunitySource source)
        => source is OpportunitySource.LeadSearch or OpportunitySource.Enquiry or OpportunitySource.LeadAd;

    /// <summary>The person wrote to the company first, so their details came from them.</summary>
    public static bool TheyWroteFirst(OpportunitySource source) => source is OpportunitySource.Enquiry or OpportunitySource.LeadAd;

    /// <summary>An open opportunity whose next step's day has passed.</summary>
    public static bool IsLate(OpportunityStage stage, DateOnly? nextStepOn, DateOnly today) => IsOpen(stage) && nextStepOn < today;

    /// <summary>The source of an opportunity added by hand: one a person can know, since a record's own is set from the record.</summary>
    public static RuleDenial? CheckTypedSource(OpportunitySource? source) => source switch
    {
        null => RuleDenial.Invalid(ErrorCodes.ValidationFailed, "details.source", "Say how it was found."),
        { } s when IsFromRecord(s) => RuleDenial.Invalid(ErrorCodes.ValidationFailed, "details.source",
            "Only an opportunity made from a lead, an enquiry or an ad lead has that source."),
        _ => null,
    };

    /// <summary>
    /// An open opportunity moves to any other open stage, forward or back, or is lost with a reason. A closed one is
    /// opened again first. Winning needs the client it became, so it is never a plain move.
    /// </summary>
    public static RuleDenial? CheckMove(OpportunityStage from, OpportunityStage to, OpportunityLostReason? lostReason)
    {
        if (to == from) return Refused("It is already at that stage.");
        if (to == OpportunityStage.Won) return Refused("Mark it as won with the client it became.");
        if (!IsOpen(from) && !IsOpen(to)) return Refused("Open it again first.");
        if (to == OpportunityStage.Lost && lostReason is null)
        {
            return RuleDenial.Invalid(ErrorCodes.ValidationFailed, "lostReason", "Say why it was lost.");
        }

        return to != OpportunityStage.Lost && lostReason is not null
            ? RuleDenial.Invalid(ErrorCodes.ValidationFailed, "lostReason", "Only a lost opportunity has a reason.")
            : null;
    }

    public static RuleDenial? CheckWin(OpportunityStage from) => IsOpen(from) ? null : Refused("Open it again first.");

    /// <summary>
    /// A person's details, or a contact made, only once someone has been contacted, unless they wrote first. A lost one
    /// counts as the stage it was lost from: lost straight from Research, nobody was in touch.
    /// </summary>
    public static RuleDenial? CheckContact(OpportunityStage stage, OpportunityStage? lostFrom, OpportunitySource source)
        => (stage == OpportunityStage.Lost ? lostFrom : stage) is not (null or OpportunityStage.Research) || TheyWroteFirst(source)
            ? null
            : ContactTooEarly;

    public static RuleDenial ContactTooEarly
        => RuleDenial.BusinessRule(ErrorCodes.OpportunityContactTooEarly, "Move it to Contacted first: nobody has been in touch with them yet.");

    public static RuleDenial? CheckNextStep(OpportunityStage stage)
        => IsOpen(stage) ? null : RuleDenial.BusinessRule(ErrorCodes.OpportunityClosed, "It is closed: open it again to set a next step.");

    /// <summary>The day whose next steps are reminded of now: today once the morning has come, none before.</summary>
    public static DateOnly? DayToRemind(DateTime companyNow) => companyNow.Hour >= RemindFromHour ? DateOnly.FromDateTime(companyNow) : null;

    /// <summary>Once per opportunity and day, whatever the step says; a step moved to another day is reminded of again.</summary>
    public static string ReminderKey(long id, DateOnly on) => $"opportunity-step-{id}-{on:yyyy-MM-dd}";

    /// <summary>When its contact is deleted: only a lost one's is. A won one's became a client's, and an open one's is in use.</summary>
    public static DateTime? ContactDeletedAt(OpportunityStage stage, DateTime? closedAt)
        => stage == OpportunityStage.Lost ? closedAt?.AddMonths(KeepLostContactMonths) : null;

    /// <summary>One lost before this has had its contact kept long enough.</summary>
    public static DateTime DeleteContactsLostBefore(DateTime now) => now.AddMonths(-KeepLostContactMonths);

    /// <summary>
    /// How many opportunities reached each stage among <paramref name="moves"/>: each counts once a stage, and only for
    /// moving forward to it. Moving back, or opening a closed one again, reaches nothing new. Lost is not a stage reached.
    /// </summary>
    public static IReadOnlyDictionary<OpportunityStage, int> Reached(IEnumerable<OpportunityMove> moves)
        => moves.Where(m => m.To != OpportunityStage.Lost && (m.From is null || m.From < m.To))
            .DistinctBy(m => (m.OpportunityId, m.To))
            .GroupBy(m => m.To)
            .ToDictionary(g => g.Key, g => g.Count());

    /// <summary>How a client that an opportunity became found the company. <paramref name="enquirySource"/> is the enquiry's own tag.</summary>
    public static ClientSource ClientSourceOf(OpportunitySource source, string? enquirySource) => source switch
    {
        OpportunitySource.Enquiry => SocialEnquiryRules.SourceOf(enquirySource),
        OpportunitySource.LeadAd => ClientSource.LeadAd,
        OpportunitySource.Referral => ClientSource.Referral,
        _ => ClientSource.Other,
    };

    public static string Words(OpportunityLostReason reason) => reason switch
    {
        OpportunityLostReason.ArchitectAppointed => "An architect was already appointed.",
        OpportunityLostReason.Price => "Price.",
        OpportunityLostReason.NoReply => "No reply.",
        OpportunityLostReason.NotAFit => "Not a fit.",
        OpportunityLostReason.Cancelled => "The project was cancelled.",
        _ => "Another reason.",
    };

    /// <summary>A move's line in the history: why it was lost, when it was, then the note.</summary>
    public static string? MoveText(OpportunityLostReason? lostReason, string? note)
        => string.Join(' ', new[] { lostReason is { } reason ? Words(reason) : null, note }.OfType<string>()) is { Length: > 0 } text ? text : null;

    public static string? NextStepText(string? step, DateOnly? on)
        => step is null ? null : on is { } day ? $"{step} (by {day:yyyy-MM-dd})" : step;

    private static RuleDenial Refused(string message) => RuleDenial.BusinessRule(ErrorCodes.OpportunityMoveRefused, message);
}
