using FluentValidation;
using ID_Indetails.api.Business.Social;
using ID_Indetails.api.DTO.Request.Social;
using ID_Indetails.api.Validators.Common;

namespace ID_Indetails.api.Validators.Social;

public sealed class SocialGenerationEstimateQueryValidator : AbstractValidator<SocialGenerationEstimateQuery>
{
    public SocialGenerationEstimateQueryValidator()
    {
        RuleFor(x => x.Kind).NotNull().WithMessage("Choose what to make.");
        RuleFor(x => x.DurationSeconds)
            .Must(d => d is null || SocialGenerationRules.Durations.Contains(d.Value)).WithMessage("A video is 5 or 10 seconds long.");
    }
}

public sealed class CreateSocialGenerationRequestValidator : AbstractValidator<CreateSocialGenerationRequest>
{
    public CreateSocialGenerationRequestValidator()
    {
        RuleFor(x => x.Kind).NotNull().WithMessage("Choose what to make.");
        RuleFor(x => x.SourceAssetId).GreaterThan(0).WithMessage("Choose a picture from the library.");
        RuleFor(x => x.SecondAssetId)
            .Must(id => id is null or > 0).WithMessage("Choose the picture it ends on from the library.")
            .Must((x, id) => id != x.SourceAssetId).WithMessage("Choose a different picture to end on.");
        RuleFor(x => x.Preset).NotEmpty().WithMessage("Choose how it should look.").MaximumLength(40);
        RuleFor(x => x.Note).MaximumLength(SocialGenerationRules.MaxNoteLength)
            .WithMessage($"Keep the note to {SocialGenerationRules.MaxNoteLength} characters.");
        RuleFor(x => x.Prompt).MaximumLength(SocialGenerationRules.MaxPromptLength)
            .WithMessage($"Keep your prompt to {SocialGenerationRules.MaxPromptLength:N0} characters.");
    }
}

public sealed class SetHiggsfieldCapRequestValidator : AbstractValidator<SetHiggsfieldCapRequest>
{
    /// <summary>The same ceiling as <c>Social:Higgsfield:MonthlyCapUsd</c>.</summary>
    public const decimal MaxCapUsd = 10_000m;

    public SetHiggsfieldCapRequestValidator()
    {
        RuleFor(x => x.AmountUsd).Amount("The cap")
            .LessThanOrEqualTo(MaxCapUsd).WithMessage($"The cap can be at most {MaxCapUsd:N0} USD a month.");
        RuleFor(x => x.Note).MaximumLength(200).WithMessage("Keep the note to 200 characters.");
    }
}
