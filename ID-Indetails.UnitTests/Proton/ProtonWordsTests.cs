using ID_Indetails.api.Proton.Tools;
using Shouldly;

namespace ID_Indetails.UnitTests.Proton;

/// <summary>How the user's own words are compared when a card is answered in them instead of with its buttons.</summary>
public class ProtonWordsTests
{
    /// <summary>A quote of what the user said still matches when its punctuation, case or spacing was tidied on the way.</summary>
    [Theory]
    [InlineData("Yes, go ahead!", "yes go ahead")]
    [InlineData("  OK…  send   it ", "ok send it")]
    [InlineData("d'accord", "d accord")]
    [InlineData("نعم، أكيد", "نعم أكيد")]
    [InlineData("", "")]
    [InlineData(null, "")]
    public void Words_compare_without_punctuation_case_or_spacing(string? text, string loose)
        => ProtonText.Loose(text).ShouldBe(loose);

    /// <summary>A strong card takes nothing less than a plain yes, in the languages the company speaks.</summary>
    [Theory]
    [InlineData("yes")]
    [InlineData("Yeah, go ahead")]
    [InlineData("ok send it")]
    [InlineData("Confirm.")]
    [InlineData("do it please")]
    [InlineData("that's right")]
    [InlineData("oui, vas-y")]
    [InlineData("d'accord")]
    [InlineData("yalla")]
    [InlineData("eh akid")]
    [InlineData("نعم")]
    [InlineData("تمام، يلا")]
    public void A_plain_yes_is_recognised(string text)
        => ProtonText.SaysYes(text).ShouldBeTrue(text);

    /// <summary>Thanks, a question or a word that only contains a yes is not one: "okra" is not "ok".</summary>
    [Theory]
    [InlineData("thanks")]
    [InlineData("what does the client's message say?")]
    [InlineData("how much is it")]
    [InlineData("okra and yesterday")]
    [InlineData("maybe later")]
    [InlineData("")]
    [InlineData(null)]
    public void Other_words_are_not_a_yes(string? text)
        => ProtonText.SaysYes(text).ShouldBeFalse(text);

    /// <summary>A wish to stay put, in the company's languages: what lets a change open nothing once it is done.</summary>
    [Theory]
    [InlineData("keep me on this page")]
    [InlineData("but stay here")]
    [InlineData("Don't open it")]
    [InlineData("reste ici")]
    [InlineData("خليني هون")]
    [InlineData("khallini hon")]
    public void A_wish_to_stay_is_recognised(string text)
        => ProtonText.AsksToStay(text).ShouldBeTrue(text);

    /// <summary>Words from the same request that don't ask it: Haiku quoted "Do it now" to stay put in the click-through.</summary>
    [Theory]
    [InlineData("Do it now")]
    [InlineData("order the samples")]
    [InlineData("take me there")]
    [InlineData("staying")]
    [InlineData("")]
    [InlineData(null)]
    public void Other_words_are_not_a_wish_to_stay(string? text)
        => ProtonText.AsksToStay(text).ShouldBeFalse(text);
}
