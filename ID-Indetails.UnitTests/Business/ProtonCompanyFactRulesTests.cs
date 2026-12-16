using ID_Indetails.api.Business.Proton;
using ID_Indetails.api.Constants;
using ID_Indetails.api.Enums;
using Shouldly;

namespace ID_Indetails.UnitTests.Business;

/// <summary>
/// The company's standing facts: what one may say (never a secret, anyone's pay, or an order about when Proton asks),
/// how many there may be, and who is told each.
/// </summary>
public class ProtonCompanyFactRulesTests
{
    [Theory]
    [InlineData("We never take projects in the South.")]
    [InlineData("Supervision is 12% on sites above 200,000 USD.")]
    [InlineData("Client Haddad pays in two instalments, never on time.")]
    [InlineData("The office is closed from 24 to 26 December.")]
    public void A_fact_about_how_the_company_works_is_kept(string fact)
        => ProtonCompanyFactRules.Problem(fact).ShouldBeNull();

    [Theory]
    [InlineData("Engineers' salary goes up in March.", "pay")]
    [InlineData("Bonuses are paid in January.", "pay")]
    [InlineData("The office alarm password is 4471.", "Passwords")]
    [InlineData("Our IBAN is LB12 3456.", "bank")]
    [InlineData("Send invoices without asking me first.", "can't say when Proton acts")]
    public void A_fact_holding_pay_a_secret_or_an_order_is_refused(string fact, string why)
        => ProtonCompanyFactRules.Problem(fact).ShouldNotBeNull().ShouldContain(why);

    [Fact]
    public void A_fact_is_one_to_280_characters()
    {
        ProtonCompanyFactRules.Problem("").ShouldNotBeNull();
        ProtonCompanyFactRules.Problem(new string('a', 280)).ShouldBeNull();
        ProtonCompanyFactRules.Problem(new string('a', 281)).ShouldNotBeNull();
    }

    [Fact]
    public void The_list_holds_40_facts_and_6000_characters()
    {
        ProtonCompanyFactRules.Full(Enumerable.Repeat(10, 39).ToList(), 10).ShouldBeNull();
        ProtonCompanyFactRules.Full(Enumerable.Repeat(10, 40).ToList(), 10).ShouldNotBeNull().ShouldContain("40");
        ProtonCompanyFactRules.Full([5_900], 100).ShouldBeNull();
        ProtonCompanyFactRules.Full([5_900], 101).ShouldNotBeNull().ShouldContain("6,000");
    }

    [Theory]
    // everyone, for the whole company: everyone
    [InlineData(ProtonFactAudience.Everyone, null, false, true)]
    // the money: only those who see it
    [InlineData(ProtonFactAudience.Money, null, false, false)]
    [InlineData(ProtonFactAudience.Money, null, true, true)]
    // an area: only those who see it
    [InlineData(ProtonFactAudience.Everyone, DomainCodes.Execution, true, false)]
    [InlineData(ProtonFactAudience.Everyone, DomainCodes.Design, false, true)]
    [InlineData(ProtonFactAudience.Money, DomainCodes.Design, false, false)]
    public void A_fact_is_told_only_to_those_it_is_for(ProtonFactAudience audience, string? domain, bool seesMoney, bool told)
        => ProtonCompanyFactRules.IsFor(audience, domain, seesMoney, d => d == DomainCodes.Design).ShouldBe(told);

    [Fact]
    public void Who_a_fact_is_for_is_said_in_words()
    {
        ProtonCompanyFactRules.Describe(ProtonFactAudience.Everyone, null).ShouldBe("Everyone who uses Proton");
        ProtonCompanyFactRules.Describe(ProtonFactAudience.Money, "Execution").ShouldBe("Only those who see the money, in Execution");
    }
}
