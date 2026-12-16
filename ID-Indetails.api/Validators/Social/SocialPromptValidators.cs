using FluentValidation;
using ID_Indetails.api.Business.Social;
using ID_Indetails.api.DTO.Request.Social;

namespace ID_Indetails.api.Validators.Social;

public sealed class CreateSocialPromptRequestValidator : AbstractValidator<CreateSocialPromptRequest>
{
    public CreateSocialPromptRequestValidator()
    {
        RuleFor(x => x.Kind).NotNull().WithMessage("Choose what the prompt makes.");
        RuleFor(x => x.Name).SavedPromptName();
        RuleFor(x => x.Text).SavedPromptText();
    }
}

public sealed class UpdateSocialPromptRequestValidator : AbstractValidator<UpdateSocialPromptRequest>
{
    public UpdateSocialPromptRequestValidator()
    {
        RuleFor(x => x.Name).SavedPromptName();
        RuleFor(x => x.Text).SavedPromptText();
    }
}

internal static class SocialPromptValidation
{
    public static IRuleBuilderOptions<T, string> SavedPromptName<T>(this IRuleBuilder<T, string> name)
        => name.Must(n => !string.IsNullOrWhiteSpace(n)).WithMessage("Give the prompt a name.")
            .MaximumLength(SocialGenerationRules.MaxPromptNameLength)
            .WithMessage($"Keep the name to {SocialGenerationRules.MaxPromptNameLength} characters.");

    public static IRuleBuilderOptions<T, string> SavedPromptText<T>(this IRuleBuilder<T, string> text)
        => text.Must(t => !string.IsNullOrWhiteSpace(t)).WithMessage("Write the prompt.")
            .MaximumLength(SocialGenerationRules.MaxPromptLength)
            .WithMessage($"Keep the prompt to {SocialGenerationRules.MaxPromptLength:N0} characters.");
}
