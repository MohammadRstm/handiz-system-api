using FluentValidation;
using ID_Indetails.api.Business.LeadSearch;
using ID_Indetails.api.Business.Opportunities;
using ID_Indetails.api.Business.Website;
using ID_Indetails.api.DTO.Request.Opportunities;
using ID_Indetails.api.Validators.LeadSearch;

namespace ID_Indetails.api.Validators.Opportunities;

public sealed class OpportunitiesQueryValidator : AbstractValidator<OpportunitiesQuery>
{
    public OpportunitiesQueryValidator()
    {
        RuleFor(x => x.Page).GreaterThanOrEqualTo(1).WithMessage("Pages start at 1.");
        RuleFor(x => x.PageSize).InclusiveBetween(1, 100).WithMessage("A page holds 1 to 100 opportunities.");
        RuleFor(x => x.Show).IsInEnum().WithMessage("Choose open, closed or all.");
        RuleFor(x => x.Stage).IsInEnum().WithMessage("Choose a stage.").When(x => x.Stage is not null);
        RuleFor(x => x.Source).IsInEnum().WithMessage("Choose a source.").When(x => x.Source is not null);
        RuleFor(x => x.Search).MaximumLength(OpportunityRules.MaxNameLength)
            .WithMessage($"Search for at most {OpportunityRules.MaxNameLength} characters.");
    }
}

public sealed class OpportunityDetailsRequestValidator : AbstractValidator<OpportunityDetailsRequest>
{
    public OpportunityDetailsRequestValidator()
    {
        RuleFor(x => x.Name).Line("The name", OpportunityRules.MaxNameLength);
        RuleFor(x => x.Organisation).Line("The company", LeadSearchRules.MaxOrganisationLength);
        RuleFor(x => x.Service).IsInEnum().WithMessage("Choose a service.").When(x => x.Service is not null);
        RuleFor(x => x.Market).Must(m => LeadSearchValidation.IsMarketCode(m!)).WithMessage("The country is a two-letter code, such as SA.")
            .When(x => !string.IsNullOrWhiteSpace(x.Market));
        RuleFor(x => x.City).OptionalLine("The city", LeadSearchRules.MaxCityLength);
        RuleFor(x => x.Source).IsInEnum().WithMessage("Choose a source.").When(x => x.Source is not null);
        RuleFor(x => x.IntroducedBy).OptionalLine("Who introduced it", OpportunityRules.MaxIntroducedByLength);
    }
}

public sealed class OpportunityNextStepRequestValidator : AbstractValidator<OpportunityNextStepRequest>
{
    public OpportunityNextStepRequestValidator()
    {
        RuleFor(x => x.Text).OptionalLine("The next step", OpportunityRules.MaxNextStepLength);
        RuleFor(x => x.Text).Must(t => !string.IsNullOrWhiteSpace(t)).WithMessage("Say what the next step is, or take its date away.")
            .When(x => x.On is not null);
    }
}

public sealed class CreateOpportunityRequestValidator : AbstractValidator<CreateOpportunityRequest>
{
    public CreateOpportunityRequestValidator()
    {
        RuleFor(x => x.Details).NotNull().WithMessage("Say what the opportunity is.").SetValidator(new OpportunityDetailsRequestValidator());
        RuleFor(x => x).Must(x => new[] { x.LeadId, x.WebsiteEnquiryId, x.SocialLeadId }.Count(id => id is not null) <= 1)
            .WithMessage("Make it from one lead, enquiry or ad lead.");
        RuleFor(x => x.Stage).Must(s => Enum.IsDefined(s) && OpportunityRules.IsOpen(s)).WithMessage("A new opportunity starts at one of the open stages.");
        RuleFor(x => x.NextStep!).SetValidator(new OpportunityNextStepRequestValidator()).When(x => x.NextStep is not null);
    }
}

public sealed class UpdateOpportunityRequestValidator : AbstractValidator<UpdateOpportunityRequest>
{
    public UpdateOpportunityRequestValidator()
    {
        RuleFor(x => x).Must(x => x.Details is not null || x.OwnerId is not null || x.NextStep is not null)
            .WithMessage("Change the details, the owner or the next step.");
        RuleFor(x => x.Details!).SetValidator(new OpportunityDetailsRequestValidator()).When(x => x.Details is not null);
        RuleFor(x => x.NextStep!).SetValidator(new OpportunityNextStepRequestValidator()).When(x => x.NextStep is not null);
    }
}

public sealed class MoveOpportunityRequestValidator : AbstractValidator<MoveOpportunityRequest>
{
    public MoveOpportunityRequestValidator()
    {
        RuleFor(x => x.Stage).IsInEnum().WithMessage("Choose a stage.");
        RuleFor(x => x.LostReason).IsInEnum().WithMessage("Choose a reason.").When(x => x.LostReason is not null);
        RuleFor(x => x.Note).MaximumLength(OpportunityRules.MaxNoteLength)
            .WithMessage($"A note can be at most {OpportunityRules.MaxNoteLength} characters.");
        RuleFor(x => x.NextStep!).SetValidator(new OpportunityNextStepRequestValidator()).When(x => x.NextStep is not null);
        RuleFor(x => x.NextStep).Null().WithMessage("A closed opportunity has no next step.")
            .When(x => Enum.IsDefined(x.Stage) && !OpportunityRules.IsOpen(x.Stage));
    }
}

public sealed class AddOpportunityNoteRequestValidator : AbstractValidator<AddOpportunityNoteRequest>
{
    public AddOpportunityNoteRequestValidator()
    {
        RuleFor(x => x.Text)
            .Must(t => !string.IsNullOrWhiteSpace(t)).WithMessage("Write the note.")
            .MaximumLength(OpportunityRules.MaxNoteLength).WithMessage($"A note can be at most {OpportunityRules.MaxNoteLength} characters.");
    }
}

public sealed class OpportunityContactRequestValidator : AbstractValidator<OpportunityContactRequest>
{
    public OpportunityContactRequestValidator()
    {
        RuleFor(x => x.Name).OptionalLine("The name", OpportunityRules.MaxContactNameLength);
        RuleFor(x => x.Role).OptionalLine("The role", OpportunityRules.MaxContactRoleLength);
        RuleFor(x => x.Email).EmailAddress().WithMessage("Enter a valid email address.")
            .MaximumLength(OpportunityRules.MaxContactEmailLength).WithMessage("The email address is too long.")
            .When(x => !string.IsNullOrWhiteSpace(x.Email));
        RuleFor(x => x.Phone).Must(p => WebsiteContactRules.IsPhone(p!.Trim()))
            .WithMessage("Enter a phone number of at least 6 digits, using only digits, spaces, ( ) . - and a leading +.")
            .When(x => !string.IsNullOrWhiteSpace(x.Phone));
    }
}

public sealed class WinOpportunityRequestValidator : AbstractValidator<WinOpportunityRequest>
{
    public WinOpportunityRequestValidator() => RuleFor(x => x.ClientId).GreaterThan(0).WithMessage("Choose the client it became.");
}

internal static class OpportunityText
{
    /// <summary>One line of text that must be there.</summary>
    public static IRuleBuilderOptions<T, string> Line<T>(this IRuleBuilder<T, string> rule, string what, int maxLength)
        => rule.Must(v => !string.IsNullOrWhiteSpace(v)).WithMessage($"{what} is needed.")
            .Must(v => v is null || v.Trim().Length <= maxLength).WithMessage($"{what} can be at most {maxLength} characters.")
            .Must(IsLine).WithMessage($"{what} is one line.");

    public static IRuleBuilderOptions<T, string?> OptionalLine<T>(this IRuleBuilder<T, string?> rule, string what, int maxLength)
        => rule.Must(v => v is null || v.Trim().Length <= maxLength).WithMessage($"{what} can be at most {maxLength} characters.")
            .Must(IsLine).WithMessage($"{what} is one line.");

    private static bool IsLine(string? value) => value is null || !value.Trim().Any(char.IsControl);
}
