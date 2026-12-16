using ID_Indetails.api.Business.Requirements;
using Shouldly;

namespace ID_Indetails.UnitTests.Business;

/// <summary>Where work someone handed out stands, and the order it is listed in: late first, done last.</summary>
public class HandedOutRulesTests
{
    private static readonly DateOnly Today = new(2026, 12, 15);
    private static readonly DateTime Added = new(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData("2026-12-14", false, HandedOutState.Overdue)]
    [InlineData("2026-12-15", false, HandedOutState.DueSoon)]
    [InlineData("2026-12-22", false, HandedOutState.DueSoon)]
    [InlineData("2026-12-23", false, HandedOutState.Open)]
    [InlineData(null, false, HandedOutState.Open)]
    [InlineData("2026-12-01", true, HandedOutState.Done)]
    public void A_piece_of_work_is_late_due_soon_open_or_done(string? deadline, bool done, HandedOutState state)
        => HandedOut.StateOf(deadline is null ? null : DateOnly.Parse(deadline), done, Today).ShouldBe(state);

    [Fact]
    public void Late_comes_first_longest_late_first_then_due_soon_open_undated_and_done_most_recent_first()
    {
        var items = new HandedOut.Item[]
        {
            new(1, null, false, Added, null),
            new(2, new DateOnly(2026, 12, 30), false, Added, null),
            new(3, new DateOnly(2026, 12, 10), false, Added, null),
            new(4, new DateOnly(2026, 12, 1), false, Added, null),
            new(5, new DateOnly(2026, 12, 16), false, Added, null),
            new(6, null, true, Added, Added.AddDays(2)),
            new(7, null, true, Added, Added.AddDays(5)),
            new(8, null, false, Added.AddDays(-1), null),
        };

        var summary = HandedOut.Summarise(items, Today);

        summary.Items.Select(i => i.Id).ShouldBe([4, 3, 5, 2, 8, 1, 7, 6]);
        (summary.Open, summary.Overdue, summary.DueSoon, summary.Done).ShouldBe((6, 2, 1, 2));
    }
}
