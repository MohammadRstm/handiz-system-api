using ID_Indetails.api.Business.Proton;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Exceptions.Base;
using ID_Indetails.api.Models;
using ID_Indetails.api.Proton.Actions;
using Shouldly;

namespace ID_Indetails.UnitTests.Proton;

/// <summary>What became of a change is read from its record alone, and never said to be more, or less, than is known.</summary>
public class ProtonActionOutcomesTests
{
    private static readonly DateTime Now = new(2026, 12, 25, 10, 0, 0, DateTimeKind.Utc);

    private static ProtonAction Action(ProtonActionStatus status, string? code = null, int decidedMinutesAgo = 1, int? runMinutesAgo = null) => new()
    {
        Status = status,
        ErrorCode = code,
        CreatedAt = Now.AddMinutes(-decidedMinutesAgo - 1),
        DecidedAt = status == ProtonActionStatus.Pending ? null : Now.AddMinutes(-decidedMinutesAgo),
        ExpiresAt = Now.AddMinutes(10),
        RunAt = runMinutesAgo is { } ago ? Now.AddMinutes(-ago) : null,
    };

    [Theory]
    [InlineData(ProtonActionStatus.Pending, null, ProtonActionOutcome.Waiting)]
    [InlineData(ProtonActionStatus.Scheduled, null, ProtonActionOutcome.Scheduled)]
    [InlineData(ProtonActionStatus.Executing, null, ProtonActionOutcome.Running)]
    [InlineData(ProtonActionStatus.Succeeded, null, ProtonActionOutcome.Done)]
    [InlineData(ProtonActionStatus.Failed, ErrorCodes.ProtonActionPartial, ProtonActionOutcome.PartlyDone)]
    [InlineData(ProtonActionStatus.Failed, ErrorCodes.ProtonActionUncertain, ProtonActionOutcome.Uncertain)]
    [InlineData(ProtonActionStatus.Failed, ErrorCodes.ProfitFloor, ProtonActionOutcome.NotDone)]
    [InlineData(ProtonActionStatus.Failed, ErrorCodes.ProtonActionMissed, ProtonActionOutcome.NotDone)]
    [InlineData(ProtonActionStatus.Cancelled, null, ProtonActionOutcome.Closed)]
    [InlineData(ProtonActionStatus.Superseded, null, ProtonActionOutcome.Closed)]
    [InlineData(ProtonActionStatus.Expired, null, ProtonActionOutcome.Closed)]
    public void Each_record_has_one_outcome(ProtonActionStatus status, string? code, ProtonActionOutcome expected)
        => ProtonActionOutcomes.Of(Action(status, code), Now).ShouldBe(expected);

    [Fact]
    public void A_card_past_its_time_no_longer_waits()
        => ProtonActionOutcomes.Of(Action(ProtonActionStatus.Pending), Now.AddHours(1)).ShouldBe(ProtonActionOutcome.Closed);

    [Theory]
    [InlineData(9, null, ProtonActionOutcome.Running)]
    [InlineData(11, null, ProtonActionOutcome.Uncertain)]
    // confirmed days ago for a time that has just come: it started then, not on the yes
    [InlineData(3_000, 2, ProtonActionOutcome.Running)]
    [InlineData(3_000, 11, ProtonActionOutcome.Uncertain)]
    public void One_that_has_run_too_long_is_uncertain_and_never_failed(int decided, int? due, ProtonActionOutcome expected)
        => ProtonActionOutcomes.Of(Action(ProtonActionStatus.Executing, null, decided, due), Now).ShouldBe(expected);

    [Fact]
    public void Only_what_may_be_there_counts_as_already_made()
        => Enum.GetValues<ProtonActionOutcome>().Where(ProtonActionOutcomes.MayBeThere).ShouldBe(
            [ProtonActionOutcome.Running, ProtonActionOutcome.Done, ProtonActionOutcome.PartlyDone, ProtonActionOutcome.Uncertain], ignoreOrder: true);

    [Fact]
    public void Only_a_whole_success_is_called_done_and_only_a_refusal_unchanged()
    {
        foreach (var outcome in Enum.GetValues<ProtonActionOutcome>())
        {
            var line = ProtonActionOutcomes.Line(outcome, "Send invoice 7", "What the service said.");
            line.StartsWith("Done:", StringComparison.Ordinal).ShouldBe(outcome == ProtonActionOutcome.Done);
            line.Contains("nothing was changed", StringComparison.Ordinal).ShouldBe(outcome == ProtonActionOutcome.NotDone);
        }
    }

    [Fact]
    public void A_refusal_is_told_apart_from_a_part_done_and_from_no_answer()
    {
        var refusal = new BusinessRuleException("test_refused", "The second was refused.");
        ProtonActionService.FailureOf(refusal).Outcome.ShouldBe(ProtonActionOutcome.NotDone);

        var partly = ProtonActionService.FailureOf(new PartlyDoneException(refusal, "The first was saved."));
        (partly.Outcome, partly.Code, partly.Message).ShouldBe(
            (ProtonActionOutcome.PartlyDone, ErrorCodes.ProtonActionPartial, "The first was saved. The second was refused."));

        // the service's own wording says nothing was saved, which no one can know once the message was on its way
        var unanswered = new ServiceUnavailableException(ErrorCodes.EmailDeliveryFailed, "The email couldn't be sent, so nothing was saved.",
            new OutcomeUnknownException("Timed out.", new TimeoutException()));
        var unknown = ProtonActionService.FailureOf(unanswered);
        (unknown.Outcome, unknown.Code, unknown.MaybeSaved).ShouldBe((ProtonActionOutcome.Uncertain, ErrorCodes.ProtonActionUncertain, true));
        unknown.Message.ShouldNotContain("nothing was saved");

        // the first step is certain, the second is not
        var both = ProtonActionService.FailureOf(new PartlyDoneException(unanswered, "The address was changed."));
        both.Outcome.ShouldBe(ProtonActionOutcome.PartlyDone);
        both.Message.ShouldContain("may still have gone through");

        // a service that never reached the other side really changed nothing
        ProtonActionService.FailureOf(new ServiceUnavailableException(ErrorCodes.EmailDeliveryFailed, "The email couldn't be sent.", new TimeoutException()))
            .Outcome.ShouldBe(ProtonActionOutcome.NotDone);
    }
}
