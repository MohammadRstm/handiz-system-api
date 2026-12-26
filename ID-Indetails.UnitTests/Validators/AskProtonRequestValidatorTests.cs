using ID_Indetails.api.DTO.Request.Proton;
using ID_Indetails.api.Validators.Proton;
using Shouldly;

namespace ID_Indetails.UnitTests.Validators;

public class AskProtonRequestValidatorTests
{
    private static bool Valid(AskProtonRequest request) => new AskProtonRequestValidator().Validate(request).IsValid;

    private static string Words(int length) => new('a', length);

    [Fact]
    public void A_voice_note_may_be_longer_than_a_typed_question()
    {
        Valid(new AskProtonRequest { Text = Words(2_000) }).ShouldBeTrue();
        Valid(new AskProtonRequest { Text = Words(2_001) }).ShouldBeFalse();
        Valid(new AskProtonRequest { Text = Words(6_000), VoiceNote = true }).ShouldBeTrue();
        Valid(new AskProtonRequest { Text = Words(6_001), VoiceNote = true }).ShouldBeFalse();
    }

    [Fact]
    public void A_voice_note_is_a_question_of_its_own()
    {
        Valid(new AskProtonRequest { VoiceNote = true }).ShouldBeFalse();
        Valid(new AskProtonRequest { Text = "Yes", Suggestion = 0, VoiceNote = true }).ShouldBeFalse();
        Valid(new AskProtonRequest
        {
            ConversationId = Guid.NewGuid(), Text = "How are we doing?", VoiceNote = true,
            Voice = new ProtonVoiceTurnRequest { SessionId = "live_1", DelegationId = "item_1" },
        }).ShouldBeFalse();
    }
}
