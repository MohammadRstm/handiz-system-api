using FluentValidation;
using ID_Indetails.api.Constants;
using ID_Indetails.api.DTO.Request.Proton;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Proton.Ui;
using ID_Indetails.api.Validators.Common;

namespace ID_Indetails.api.Validators.Proton;

public sealed class AskProtonRequestValidator : AbstractValidator<AskProtonRequest>
{
    public const int MaxTextLength = 2_000;

    /// <summary>Five minutes of quick speech, written out.</summary>
    public const int MaxVoiceNoteLength = 6_000;

    /// <summary>The areas a page context can name: the two businesses, the Website, Social media, Leads and Talent areas, and the company area.</summary>
    public static readonly IReadOnlyList<string> Areas = [DomainCodes.Design, DomainCodes.Execution, DomainCodes.Website, DomainCodes.Social, DomainCodes.Leads, DomainCodes.Talent, "company"];

    public AskProtonRequestValidator()
    {
        RuleFor(x => x.Text).NotEmpty().When(x => Buttons(x) == 0).WithMessage("Ask a question.")
            .Must((x, text) => text is null || text.Length <= MaxLengthOf(x)).WithMessage(x => $"A question can be at most {MaxLengthOf(x)} characters.");
        RuleFor(x => x.VoiceNote).Must((x, note) => !note || (x.Voice is null && Buttons(x) == 0)).WithMessage("A voice note is a question of its own.");
        RuleFor(x => x).Must(x => Buttons(x) <= 1).WithMessage("Pick one option at a time.");
        RuleFor(x => x.Page!).SetValidator(new ProtonPageContextValidator()).When(x => x.Page is not null);
        When(x => x.Choice is not null, () =>
        {
            RuleFor(x => x.Choice!.Type).IsInEnum().WithMessage("Pick one of the options.");
            RuleFor(x => x.Choice!.Id).GreaterThan(0).WithMessage("Pick one of the options.");
        });
        RuleFor(x => x.Reply).IsInEnum().WithMessage("Pick one of the options.");
        RuleFor(x => x.Suggestion).InclusiveBetween(0, ProtonUiRules.MaxSuggestions - 1).WithMessage("Pick one of the suggestions.");
        When(x => x.Voice is not null, () =>
        {
            RuleFor(x => x).Must(x => Buttons(x) == 0).WithMessage("A spoken question can't also pick an option.");
            RuleFor(x => x.ConversationId).NotEmpty().WithMessage("A spoken question belongs to its conversation.");
            RuleFor(x => x.Voice!.SessionId).Must(ProtonVoiceIds.IsValid).WithMessage("Unknown voice session.");
            RuleFor(x => x.Voice!.DelegationId).Must(ProtonVoiceIds.IsValid).WithMessage("Unknown spoken question.");
        });
    }

    private static int MaxLengthOf(AskProtonRequest request) => request.VoiceNote ? MaxVoiceNoteLength : MaxTextLength;

    /// <summary>How many of the last reply's buttons the request answers with.</summary>
    private static int Buttons(AskProtonRequest request)
        => (request.Choice is null ? 0 : 1) + (request.Reply is null ? 0 : 1) + (request.Suggestion is null ? 0 : 1);
}

/// <summary>A page is described by known values only: an area, a page, and a record only together with its kind.</summary>
public sealed class ProtonPageContextValidator : AbstractValidator<ProtonPageContext>
{
    public ProtonPageContextValidator()
    {
        RuleFor(x => x.Area).Must(a => AskProtonRequestValidator.Areas.Contains(a)).WithMessage("Unknown area.");
        RuleFor(x => x.Page).IsInEnum();
        RuleFor(x => x.Section).IsInEnum();
        RuleFor(x => x.Part).IsInEnum();
        RuleFor(x => x.Surface).IsInEnum();
        RuleFor(x => x.Tab).IsInEnum();
        RuleFor(x => x.CompanyTab).IsInEnum();
        RuleFor(x => x.To).NotNull().When(x => x.From is not null).WithMessage("A period needs its last day.");
        RuleFor(x => x.From).NotNull().When(x => x.To is not null).WithMessage("A period needs its first day.");
        RuleFor(x => x.To).GreaterThanOrEqualTo(x => x.From).When(x => x.From is not null && x.To is not null)
            .WithMessage("The period must end on or after its start.");
        RuleFor(x => x.EntityType).IsInEnum().NotNull().When(x => x.EntityId is not null).WithMessage("A record needs its kind.");
        RuleFor(x => x.EntityId).NotNull().GreaterThan(0).When(x => x.EntityType is not null).WithMessage("A record needs its id.");
    }
}

/// <summary>The provider's ids are opaque, but short and plain: letters, digits, "_" and "-".</summary>
public static class ProtonVoiceIds
{
    public const int MaxLength = 128;

    public static bool IsValid(string? id)
        => id is { Length: > 0 and <= MaxLength } && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-');
}

/// <summary>A WebRTC offer: a session description, of a size a browser's audio offer has.</summary>
public sealed class StartProtonVoiceRequestValidator : AbstractValidator<StartProtonVoiceRequest>
{
    public const int MaxSdpLength = 20_000;

    public StartProtonVoiceRequestValidator()
    {
        RuleFor(x => x.Sdp).NotEmpty().WithMessage("The browser's connection offer is missing.")
            .MaximumLength(MaxSdpLength).WithMessage("The browser's connection offer is too long.")
            .Must(s => s.StartsWith("v=0", StringComparison.Ordinal)).WithMessage("That isn't a connection offer.");
    }
}

public sealed class SaveCompanyFactRequestValidator : AbstractValidator<SaveCompanyFactRequest>
{
    public SaveCompanyFactRequestValidator()
    {
        RuleFor(x => x.Text).NotEmpty().MaximumLength(Business.Proton.ProtonCompanyFactRules.MaxFactLength);
        RuleFor(x => x.Audience).IsInEnum();
        RuleFor(x => x.Domain).Must(d => d is null || DomainCodes.All.Contains(d)).WithMessage("Domain is not an area of the app.");
        RuleFor(x => x.Replaces).Must(r => r.Count <= 5).WithMessage("A fact takes the place of at most 5 others.");
        RuleForEach(x => x.Replaces).NotEmpty().MaximumLength(12);
    }
}

public sealed class TopUpProtonBudgetRequestValidator : AbstractValidator<TopUpProtonBudgetRequest>
{
    public const decimal MaxTopUpUsd = 10_000m;

    public TopUpProtonBudgetRequestValidator()
    {
        RuleFor(x => x.AmountUsd).Amount("Amount", allowZero: false)
            .LessThanOrEqualTo(MaxTopUpUsd).WithMessage($"A top-up can be at most {MaxTopUpUsd:N0} USD.");
        RuleFor(x => x.Note).MaximumLength(200);
    }
}

public sealed class SuggestReplyRequestValidator : AbstractValidator<SuggestReplyRequest>
{
    public SuggestReplyRequestValidator()
    {
        RuleFor(x => x.ProjectId).GreaterThan(0).WithMessage("Which project's discussion?");
    }
}

public sealed class SaveProtonMemoryRequestValidator : AbstractValidator<SaveProtonMemoryRequest>
{
    public SaveProtonMemoryRequestValidator()
    {
        RuleFor(x => x.ConversationId).NotEmpty().WithMessage("Which conversation is this from?");
        RuleFor(x => x.Text).NotEmpty().WithMessage("What should I remember?")
            .MaximumLength(Business.Proton.ProtonMemoryRules.MaxLength)
            .WithMessage($"A memory is at most {Business.Proton.ProtonMemoryRules.MaxLength} characters.");
    }
}

public sealed class DecideProtonActionRequestValidator : AbstractValidator<DecideProtonActionRequest>
{
    public DecideProtonActionRequestValidator()
    {
        RuleFor(x => x.ConversationId).NotEmpty().WithMessage("Which conversation is this from?");
        RuleFor(x => x.Typed).MaximumLength(200);
    }
}

public sealed class ProtonConversationListQueryValidator : AbstractValidator<ProtonConversationListQuery>
{
    public const int MaxPageSize = 50;

    public ProtonConversationListQueryValidator()
    {
        RuleFor(x => x.Search).MaximumLength(100);
        RuleFor(x => x.Page).ValidPage();
        RuleFor(x => x.PageSize).InclusiveBetween(1, MaxPageSize).WithMessage($"Page size must be between 1 and {MaxPageSize}.");
    }
}

public sealed class NextProtonOfferRequestValidator : AbstractValidator<NextProtonOfferRequest>
{
    public NextProtonOfferRequestValidator()
    {
        RuleFor(x => x.ProjectId).GreaterThan(0).When(x => x.ProjectId is not null);
    }
}

public sealed class ProtonOfferAnswerRequestValidator : AbstractValidator<ProtonOfferAnswerRequest>
{
    public ProtonOfferAnswerRequestValidator()
    {
        // "aloud" is the server's own mark for an offer made in a voice conversation
        RuleFor(x => x.Answer).IsInEnum().NotEqual(ProtonOfferAnswer.Aloud).WithMessage("Answer yes, not now, or ignored.");
    }
}

public sealed class CloseProtonCommitmentRequestValidator : AbstractValidator<CloseProtonCommitmentRequest>
{
    public CloseProtonCommitmentRequestValidator()
    {
        RuleFor(x => x.Done).NotNull().WithMessage("Say whether it is done (true) or dropped (false).");
    }
}

public sealed class RenameProtonConversationRequestValidator : AbstractValidator<RenameProtonConversationRequest>
{
    public RenameProtonConversationRequestValidator()
    {
        RuleFor(x => x.Title).Must(t => !string.IsNullOrWhiteSpace(t)).WithMessage("Give the chat a name.")
            .MaximumLength(Configuration.ModelConfig.ProtonStoredConversationConfiguration.TitleLength)
            .WithMessage($"A chat's name can be at most {Configuration.ModelConfig.ProtonStoredConversationConfiguration.TitleLength} characters.")
            .Must(t => t.All(c => !char.IsControl(c))).WithMessage("A chat's name is one line of text.");
    }
}

public sealed class ProtonCalendarQueryValidator : AbstractValidator<ProtonCalendarQuery>
{
    /// <summary>A month on the Calendar is at most six weeks of days; this leaves room for a page that shows a little more.</summary>
    public const int MaxDays = 62;

    public ProtonCalendarQueryValidator()
    {
        RuleFor(x => x.From).NotNull().WithMessage("Give the first day.");
        RuleFor(x => x.To).NotNull().WithMessage("Give the last day.");
        RuleFor(x => x.To)
            .Must((query, to) => to >= query.From && to!.Value.DayNumber - query.From!.Value.DayNumber < MaxDays)
            .When(x => x.From is not null && x.To is not null)
            .WithMessage($"The days must end on or after the first, and cover at most {MaxDays}.");
    }
}

public sealed class ProtonChangesQueryValidator : AbstractValidator<ProtonChangesQuery>
{
    public const int MaxDays = 90;

    public ProtonChangesQueryValidator()
    {
        RuleFor(x => x.Days).InclusiveBetween(1, MaxDays);
    }
}
