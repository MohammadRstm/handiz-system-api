using ID_Indetails.api.Business.Opportunities;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Enums;
using Shouldly;
using static ID_Indetails.api.Enums.OpportunityStage;

namespace ID_Indetails.UnitTests.Business;

/// <summary>The opportunity board's rules (docs/lead-search.md, "Opportunities").</summary>
public sealed class OpportunityRulesTests
{
    [Theory]
    [InlineData(Research, Contacted)]
    [InlineData(Research, Proposal)]
    [InlineData(Proposal, Research)]
    [InlineData(Meeting, Contacted)]
    [InlineData(Lost, Research)]
    [InlineData(Won, Proposal)]
    public void An_open_one_moves_to_any_open_stage_and_a_closed_one_is_opened_again(OpportunityStage from, OpportunityStage to)
        => OpportunityRules.CheckMove(from, to, null).ShouldBeNull();

    [Theory]
    [InlineData(Contacted, Contacted)]
    [InlineData(Lost, Lost)]
    [InlineData(Proposal, Won)]
    [InlineData(Lost, Won)]
    [InlineData(Won, Lost)]
    public void The_same_stage_winning_and_one_closed_stage_to_the_other_are_no_plain_move(OpportunityStage from, OpportunityStage to)
        => OpportunityRules.CheckMove(from, to, to == Lost ? OpportunityLostReason.Price : null)!.Code.ShouldBe(ErrorCodes.OpportunityMoveRefused);

    [Fact]
    public void Losing_one_needs_a_reason_and_nothing_else_takes_one()
    {
        OpportunityRules.CheckMove(Meeting, Lost, OpportunityLostReason.NoReply).ShouldBeNull();
        OpportunityRules.CheckMove(Meeting, Lost, null)!.Code.ShouldBe(ErrorCodes.ValidationFailed);
        OpportunityRules.CheckMove(Meeting, Proposal, OpportunityLostReason.NoReply)!.Code.ShouldBe(ErrorCodes.ValidationFailed);
    }

    [Fact]
    public void Only_an_open_one_is_won_or_given_a_next_step()
    {
        foreach (var stage in Enum.GetValues<OpportunityStage>())
        {
            var open = stage is not (Won or Lost);
            OpportunityRules.IsOpen(stage).ShouldBe(open);
            (OpportunityRules.CheckWin(stage) is null).ShouldBe(open);
            (OpportunityRules.CheckNextStep(stage) is null).ShouldBe(open);
        }
    }

    [Fact]
    public void A_contact_is_kept_once_someone_was_contacted_or_when_they_wrote_first()
    {
        OpportunityRules.CheckContact(Research, null, OpportunitySource.LeadSearch)!.Code.ShouldBe(ErrorCodes.OpportunityContactTooEarly);
        OpportunityRules.CheckContact(Research, null, OpportunitySource.Referral)!.Code.ShouldBe(ErrorCodes.OpportunityContactTooEarly);
        OpportunityRules.CheckContact(Contacted, null, OpportunitySource.LeadSearch).ShouldBeNull();
        OpportunityRules.CheckContact(Research, null, OpportunitySource.Enquiry).ShouldBeNull();
        OpportunityRules.CheckContact(Research, null, OpportunitySource.LeadAd).ShouldBeNull();
    }

    [Fact]
    public void A_lost_one_keeps_a_contact_only_if_someone_was_contacted_before_it_was_lost()
    {
        OpportunityRules.CheckContact(Lost, Research, OpportunitySource.LeadSearch)!.Code.ShouldBe(ErrorCodes.OpportunityContactTooEarly);
        OpportunityRules.CheckContact(Lost, Contacted, OpportunitySource.LeadSearch).ShouldBeNull();
        OpportunityRules.CheckContact(Lost, Research, OpportunitySource.Enquiry).ShouldBeNull();
        // opened again and moved on since, so where it was once lost from no longer matters
        OpportunityRules.CheckContact(Meeting, Research, OpportunitySource.LeadSearch).ShouldBeNull();
    }

    [Fact]
    public void A_source_typed_by_hand_is_never_one_a_record_sets()
    {
        foreach (var source in Enum.GetValues<OpportunitySource>())
        {
            var ofRecord = source is OpportunitySource.LeadSearch or OpportunitySource.Enquiry or OpportunitySource.LeadAd;
            (OpportunityRules.CheckTypedSource(source) is null).ShouldBe(!ofRecord, source.ToString());
        }

        OpportunityRules.CheckTypedSource(null).ShouldNotBeNull();
    }

    [Fact]
    public void It_is_late_the_day_after_its_next_step_was_due_and_only_while_open()
    {
        var today = new DateOnly(2026, 12, 28);
        OpportunityRules.IsLate(Contacted, today.AddDays(-1), today).ShouldBeTrue();
        OpportunityRules.IsLate(Contacted, today, today).ShouldBeFalse();
        OpportunityRules.IsLate(Contacted, null, today).ShouldBeFalse();
        OpportunityRules.IsLate(Lost, today.AddDays(-1), today).ShouldBeFalse();
    }

    [Fact]
    public void A_next_step_is_reminded_of_on_its_morning_once_a_day()
    {
        OpportunityRules.DayToRemind(new DateTime(2026, 12, 30, 8, 59, 0)).ShouldBeNull();
        OpportunityRules.DayToRemind(new DateTime(2026, 12, 30, 9, 0, 0)).ShouldBe(new DateOnly(2026, 12, 30));
        OpportunityRules.DayToRemind(new DateTime(2026, 12, 30, 23, 30, 0)).ShouldBe(new DateOnly(2026, 12, 30));

        OpportunityRules.ReminderKey(7, new DateOnly(2027, 1, 5)).ShouldBe("opportunity-step-7-2027-01-05");
        OpportunityRules.ReminderKey(long.MaxValue, new DateOnly(2027, 1, 5)).Length.ShouldBeLessThanOrEqualTo(64);
    }

    [Fact]
    public void Only_a_lost_ones_contact_is_deleted_twelve_months_after()
    {
        var closed = new DateTime(2026, 12, 30, 10, 0, 0, DateTimeKind.Utc);
        OpportunityRules.ContactDeletedAt(Lost, closed).ShouldBe(new DateTime(2027, 12, 30, 10, 0, 0, DateTimeKind.Utc));
        OpportunityRules.ContactDeletedAt(Won, closed).ShouldBeNull();
        OpportunityRules.ContactDeletedAt(Meeting, null).ShouldBeNull();
        OpportunityRules.DeleteContactsLostBefore(closed).ShouldBe(new DateTime(2025, 12, 30, 10, 0, 0, DateTimeKind.Utc));
    }

    [Fact]
    public void Each_opportunity_counts_once_for_each_stage_it_moved_forward_to()
    {
        var reached = OpportunityRules.Reached(
        [
            // added at Research, contacted, back, contacted again, then a proposal
            new(1, null, Research), new(1, Research, Contacted), new(1, Contacted, Research), new(1, Research, Contacted), new(1, Contacted, Proposal),
            // won, opened again and won again
            new(2, Proposal, Won), new(2, Won, Proposal), new(2, Proposal, Won),
            // added at Meeting already, then lost and opened again
            new(3, null, Meeting), new(3, Meeting, Lost), new(3, Lost, Contacted),
        ]);

        reached.ShouldBe(new Dictionary<OpportunityStage, int> { [Research] = 1, [Contacted] = 1, [Meeting] = 1, [Proposal] = 1, [Won] = 1 }, ignoreOrder: true);
    }

    [Fact]
    public void A_client_it_became_says_how_the_company_was_found()
    {
        OpportunityRules.ClientSourceOf(OpportunitySource.LeadAd, null).ShouldBe(ClientSource.LeadAd);
        OpportunityRules.ClientSourceOf(OpportunitySource.Referral, null).ShouldBe(ClientSource.Referral);
        OpportunityRules.ClientSourceOf(OpportunitySource.LeadSearch, null).ShouldBe(ClientSource.Other);
        OpportunityRules.ClientSourceOf(OpportunitySource.Enquiry, null).ShouldBe(ClientSource.Website);
    }

    [Fact]
    public void The_history_says_why_it_was_lost_and_when_the_next_step_is_due()
    {
        OpportunityRules.MoveText(OpportunityLostReason.ArchitectAppointed, "They told us by phone.").ShouldBe("An architect was already appointed. They told us by phone.");
        OpportunityRules.MoveText(null, null).ShouldBeNull();
        OpportunityRules.NextStepText("Send the profile", new DateOnly(2027, 1, 5)).ShouldBe("Send the profile (by 2027-01-05)");
        OpportunityRules.NextStepText(null, null).ShouldBeNull();
        // the longest note or step still fits in a line of the history
        Enum.GetValues<OpportunityLostReason>().ShouldAllBe(r =>
            OpportunityRules.MoveText(r, new string('n', OpportunityRules.MaxNoteLength))!.Length <= OpportunityRules.MaxEventTextLength);
    }
}
