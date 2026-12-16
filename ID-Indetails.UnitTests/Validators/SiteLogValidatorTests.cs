using ID_Indetails.api.Business.Execution;
using ID_Indetails.api.Business.Meetings;
using ID_Indetails.api.DTO.Request.Execution;
using ID_Indetails.api.DTO.Request.Meetings;
using ID_Indetails.api.Validators.Execution;
using ID_Indetails.api.Validators.Meetings;
using Shouldly;

namespace ID_Indetails.UnitTests.Validators;

public class SiteLogValidatorTests
{
    private static readonly SaveSiteLogRequestValidator Validator = new();

    [Fact]
    public void A_log_is_words_a_voice_note_or_photos()
    {
        Validator.Validate(new SaveSiteLogRequest { Body = "Poured the slab." }).IsValid.ShouldBeTrue();
        Validator.Validate(new SaveSiteLogRequest { Body = " ", VoiceFileId = 4 }).IsValid.ShouldBeTrue();
        Validator.Validate(new SaveSiteLogRequest { Body = "", PhotoIds = [7] }).IsValid.ShouldBeTrue();
        Validator.Validate(new SaveSiteLogRequest { Body = " " }).IsValid.ShouldBeFalse();
        Validator.Validate(new SaveSiteLogRequest { Body = "", PhotoIds = [] }).IsValid.ShouldBeFalse();
    }

    [Fact]
    public void A_log_has_at_most_ten_photos_each_once()
    {
        var ten = Enumerable.Range(1, SiteTeamRules.MaxLogPhotos).Select(i => (long)i).ToList();

        Validator.Validate(new SaveSiteLogRequest { Body = "Site", PhotoIds = ten }).IsValid.ShouldBeTrue();
        Validator.Validate(new SaveSiteLogRequest { Body = "Site", PhotoIds = [.. ten, 11] }).IsValid.ShouldBeFalse();
        Validator.Validate(new SaveSiteLogRequest { Body = "Site", PhotoIds = [3, 3] }).IsValid.ShouldBeFalse();
        Validator.Validate(new SaveSiteLogRequest { Body = "Site", PhotoIds = [0] }).IsValid.ShouldBeFalse();
    }

    [Fact]
    public void Meeting_notes_are_up_to_4000_characters_or_none()
    {
        var notes = new SaveMeetingNotesRequestValidator();

        notes.Validate(new SaveMeetingNotesRequest { Notes = null }).IsValid.ShouldBeTrue();
        notes.Validate(new SaveMeetingNotesRequest { Notes = new string('a', MeetingRules.MaxNotesLength) }).IsValid.ShouldBeTrue();
        notes.Validate(new SaveMeetingNotesRequest { Notes = new string('a', MeetingRules.MaxNotesLength + 1) }).IsValid.ShouldBeFalse();
    }
}
