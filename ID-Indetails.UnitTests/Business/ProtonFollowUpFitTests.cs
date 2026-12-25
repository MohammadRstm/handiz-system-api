using ID_Indetails.api.Business.Proton;
using Shouldly;

namespace ID_Indetails.UnitTests.Business;

/// <summary>Which of the things Proton keeps track of a question is about: only those it names, however it names them.</summary>
public class ProtonFollowUpFitTests
{
    [Theory]
    [InlineData("How is Gem Lake Park doing?", "Gem Lake Park")]
    [InlineData("is gem on track?", "Gem Lake Park")]
    [InlineData("What did Mounir's villa cost?", "Villa Mounir")]
    [InlineData("ZS House seems to eat hours", "ZS House")]
    [InlineData("what about zs?", "ZS House")]
    [InlineData("Résidence Émeraude, is it late?", "Residence Emeraude")]
    [InlineData("And the lake house?", "Lake House")]
    [InlineData("متى ننتهي من فيلا سمير؟", "فيلا سمير")]
    public void A_record_is_named_whole_or_by_the_word_people_call_it(string question, string name)
        => ProtonFollowUpFit.Names(question, name).ShouldBeTrue();

    [Theory]
    [InlineData("Which projects are over budget?", "Gem Lake Park")]
    [InlineData("How is the park by the lake?", "Gem Lake Park")]
    [InlineData("Which villa costs most?", "Villa Mounir")]
    [InlineData("Is the house late?", "ZS House")]
    [InlineData("Did we find a gemstone supplier?", "Gem Lake Park")]
    [InlineData("", "Gem Lake Park")]
    [InlineData("Anything late?", "")]
    public void A_word_it_shares_with_others_is_not_its_name(string question, string name)
        => ProtonFollowUpFit.Names(question, name).ShouldBeFalse();

    [Theory]
    [InlineData("What does Rana still owe me?", true)]
    [InlineData("What does Khoury still owe me?", true)]
    [InlineData("Who is on site today?", false)]
    public void A_person_is_named_by_either_name(string question, bool named)
        => ProtonFollowUpFit.NamesPerson(question, "Rana Khoury").ShouldBe(named);

    [Theory]
    [InlineData("If Atlas left us, how exposed would we be?", "Send Atlas Leisure the proposal", true)]
    [InlineData("How much does Atlas Leisure owe?", "Waiting for the deposit from Atlas Leisure", true)]
    [InlineData("Who should send the proposal?", "Send Atlas Leisure the proposal", false)]
    [InlineData("Which proposal is waiting?", "The signed proposal", false)]
    [InlineData("What did we earn in December?", "Send the December report", false)]
    public void A_name_in_the_note_itself_counts(string question, string note, bool named)
        => ProtonFollowUpFit.NamesSomethingIn(question, note).ShouldBe(named);
}
