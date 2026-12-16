using FluentValidation;
using ID_Indetails.api.Business.Social;
using ID_Indetails.api.DTO.Request.Social;
using ID_Indetails.api.Services.Common.Abstraction;

namespace ID_Indetails.api.Validators.Social;

internal static class SocialPlanCampaigns
{
    /// <summary>1 to 10 campaigns, each named once.</summary>
    public static void Rules<T, TIds>(AbstractValidator<T> validator, System.Linq.Expressions.Expression<Func<T, TIds>> ids)
        where TIds : IReadOnlyCollection<long>
    {
        validator.RuleFor(ids)
            .Cascade(CascadeMode.Stop)
            .NotNull().WithMessage("Choose the campaigns to plan.")
            .Must(c => c.Count is >= 1 and <= SocialPlanRules.MaxCampaigns).WithMessage($"Choose 1 to {SocialPlanRules.MaxCampaigns} campaigns.")
            .Must(c => c.All(id => id > 0)).WithMessage("Choose campaigns from the list.")
            .Must(c => c.Distinct().Count() == c.Count).WithMessage("Choose each campaign once.");
    }
}

public sealed class SocialPlanEstimateQueryValidator : AbstractValidator<SocialPlanEstimateQuery>
{
    public SocialPlanEstimateQueryValidator() => SocialPlanCampaigns.Rules(this, x => x.CampaignIds);
}

public sealed class StartSocialPlanRunRequestValidator : AbstractValidator<StartSocialPlanRunRequest>
{
    public StartSocialPlanRunRequestValidator(IClock clock)
    {
        SocialPlanCampaigns.Rules(this, x => x.CampaignIds);
        RuleFor(x => x.MediaLimitUsd)
            .InclusiveBetween(0, SocialPlanRules.MaxMediaLimitUsd).WithMessage($"Give 0 to {SocialPlanRules.MaxMediaLimitUsd} USD for media.")
            .PrecisionScale(10, 2, true).WithMessage("Give the amount in dollars and cents.");
        RuleFor(x => x).Custom((x, context) =>
        {
            var today = clock.CompanyToday;
            if (SocialPlanRules.PeriodProblem(x.From, x.To, today) is { } problem)
            {
                context.AddFailure(x.From <= today ? "from" : "to", problem);
            }
        });
    }
}
