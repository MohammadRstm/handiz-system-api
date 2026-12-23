using ID_Indetails.api.Constants;
using ID_Indetails.api.Proton.Tools;
using Shouldly;

namespace ID_Indetails.UnitTests.Proton;

public class ProtonHiddenDomainsTests
{
    [Fact]
    public void A_question_says_nothing_of_hidden_businesses_when_every_one_is_shown()
        => ProtonHiddenDomains.Note([]).ShouldBeNull();

    [Fact]
    public void A_question_names_the_hidden_business_as_the_app_does()
    {
        var note = ProtonHiddenDomains.Note([DomainCodes.Execution]).ShouldNotBeNull();
        note.ShouldStartWith("Not available here: Execution.");
        note.ShouldNotContain("Design");
    }

    [Fact]
    public void A_refused_opening_says_what_to_tell_the_user()
        => ProtonHiddenDomains.Refusal(DomainCodes.Execution).ShouldContain("Tell the user Execution isn't available here");
}
