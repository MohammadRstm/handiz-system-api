using FluentValidation;
using ID_Indetails.api.DTO.Request.Opportunities;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Validators.Opportunities;
using Shouldly;

namespace ID_Indetails.UnitTests.Validators;

/// <summary>The shape of what the opportunity board is sent.</summary>
public sealed class OpportunityValidatorTests
{
    private static readonly OpportunityDetailsRequest Details = new() { Name = "Seafront hotel", Organisation = "Marsa Hotels", Market = "SA", City = "Jeddah" };

    private static bool Passes<T>(IValidator<T> validator, T request) => validator.Validate(request).IsValid;

    [Fact]
    public void Details_need_a_name_and_a_company_on_one_line_each()
    {
        var validator = new OpportunityDetailsRequestValidator();
        Passes(validator, Details).ShouldBeTrue();
        Passes(validator, Details with { Name = " " }).ShouldBeFalse();
        Passes(validator, Details with { Organisation = "" }).ShouldBeFalse();
        Passes(validator, Details with { Name = "Two\nlines" }).ShouldBeFalse();
        Passes(validator, Details with { Name = new string('n', 161) }).ShouldBeFalse();
        Passes(validator, Details with { Market = "Lebanon" }).ShouldBeFalse();
        Passes(validator, Details with { Market = "", City = null }).ShouldBeTrue();
    }

    [Fact]
    public void A_new_one_is_made_from_one_record_at_most_and_starts_open()
    {
        var validator = new CreateOpportunityRequestValidator();
        Passes(validator, new CreateOpportunityRequest { Details = Details, LeadId = 1 }).ShouldBeTrue();
        Passes(validator, new CreateOpportunityRequest { Details = Details, LeadId = 1, SocialLeadId = 2 }).ShouldBeFalse();
        Passes(validator, new CreateOpportunityRequest { Details = Details, Stage = OpportunityStage.Proposal }).ShouldBeTrue();
        Passes(validator, new CreateOpportunityRequest { Details = Details, Stage = OpportunityStage.Won }).ShouldBeFalse();
    }

    [Fact]
    public void A_day_needs_a_next_step_and_an_empty_one_clears_it()
    {
        var validator = new OpportunityNextStepRequestValidator();
        Passes(validator, new OpportunityNextStepRequest { Text = "Call them", On = new DateOnly(2027, 1, 5) }).ShouldBeTrue();
        Passes(validator, new OpportunityNextStepRequest()).ShouldBeTrue();
        Passes(validator, new OpportunityNextStepRequest { Text = " ", On = new DateOnly(2027, 1, 5) }).ShouldBeFalse();
    }

    [Fact]
    public void A_change_changes_something_and_a_closing_move_plans_nothing()
    {
        Passes(new UpdateOpportunityRequestValidator(), new UpdateOpportunityRequest()).ShouldBeFalse();
        Passes(new UpdateOpportunityRequestValidator(), new UpdateOpportunityRequest { OwnerId = 4 }).ShouldBeTrue();

        var step = new OpportunityNextStepRequest { Text = "Send the profile" };
        Passes(new MoveOpportunityRequestValidator(), new MoveOpportunityRequest { Stage = OpportunityStage.Contacted, NextStep = step }).ShouldBeTrue();
        Passes(new MoveOpportunityRequestValidator(), new MoveOpportunityRequest { Stage = OpportunityStage.Lost, NextStep = step }).ShouldBeFalse();
    }

    [Fact]
    public void A_contact_may_be_empty_but_an_email_and_a_phone_must_be_real()
    {
        var validator = new OpportunityContactRequestValidator();
        Passes(validator, new OpportunityContactRequest()).ShouldBeTrue();
        Passes(validator, new OpportunityContactRequest { Name = "Rania", Email = "rania@example.com", Phone = "+961 3 000 000" }).ShouldBeTrue();
        Passes(validator, new OpportunityContactRequest { Email = "rania" }).ShouldBeFalse();
        Passes(validator, new OpportunityContactRequest { Phone = "call me" }).ShouldBeFalse();
    }
}
