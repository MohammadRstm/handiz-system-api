using ID_Indetails.api.Business.Proton;
using Shouldly;

namespace ID_Indetails.UnitTests.Proton;

/// <summary>A name typed or heard wrong is still close to its record; an unrelated one isn't.</summary>
public class ProtonNameMatchTests
{
    private static readonly string[] Names = ["Cafe Rawda", "Villa Mounir", "Library fit-out", "Alpha House", "Alpha Tower", "Showroom Hamra"];

    [Theory]
    [InlineData("Kafe Rauda", "Cafe Rawda")]
    [InlineData("vila munir", "Villa Mounir")]
    [InlineData("Hamra shoroom", "Showroom Hamra")]
    [InlineData("libary fitout", "Library fit-out")]
    public void A_slip_of_spelling_or_hearing_finds_its_record_first(string asked, string expected)
        => ProtonNameMatch.Closest(asked, Names, n => n, 3).First().ShouldBe(expected);

    [Theory]
    [InlineData("Marina Bay")]
    [InlineData("Zebra")]
    [InlineData("xy")]
    public void A_name_nothing_like_any_record_finds_nothing(string asked)
        => ProtonNameMatch.Closest(asked, Names, n => n, 3).ShouldBeEmpty();

    [Fact]
    public void The_same_words_are_a_full_match_whatever_their_order_or_case()
    {
        ProtonNameMatch.Similarity("mounir VILLA", "Villa Mounir").ShouldBe(1);
        ProtonNameMatch.Similarity("", "Villa Mounir").ShouldBe(0);
    }

    [Fact]
    public void No_more_are_offered_than_asked_for()
        => ProtonNameMatch.Closest("Alpha", Names, n => n, 1).Count.ShouldBe(1);
}
