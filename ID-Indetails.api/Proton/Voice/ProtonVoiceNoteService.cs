using ID_Indetails.api.Business.Files;
using ID_Indetails.api.Configuration.Options;
using ID_Indetails.api.Constants;
using ID_Indetails.api.DTO.Response.Proton;
using ID_Indetails.api.Enums;
using ID_Indetails.api.Exceptions.Base;
using ID_Indetails.api.Models;
using ID_Indetails.api.Proton.Usage;
using ID_Indetails.api.Services.Common.Abstraction;
using ID_Indetails.api.Services.Execution.Abstraction;
using ID_Indetails.api.Validators.Proton;
using Microsoft.Extensions.Options;

namespace ID_Indetails.api.Proton.Voice;

/// <summary>
/// Writes out a voice note the person recorded for Proton, so the app can ask it in the chat like a typed question
/// (docs/proton.md, "Voice notes"). The recording goes to the provider voice conversations use, alone, and is never
/// stored: only the words come back. What it cost is recorded; it isn't a question, the asking is.
/// </summary>
public sealed class ProtonVoiceNoteService(
    IVoiceTranscriber transcriber,
    ProtonUsageService usage,
    IClock clock,
    IOptions<ProtonOptions> options)
{
    public async Task<ProtonVoiceNoteResponse> WriteOutAsync(long userId, IFormFile file, CancellationToken cancellationToken)
    {
        var voice = options.Value.Voice;
        if (!voice.IsOn)
        {
            throw new ServiceUnavailableException(ErrorCodes.ProtonVoiceUnavailable, "Voice isn't switched on. You can still type your question.");
        }

        // refused before the recording is sent anywhere: an allowance or budget that is used up couldn't answer it
        await usage.EnsureCanAskAsync(userId, cancellationToken);
        FileRules.CheckSize(FileKind.Audio, file.Length).ThrowIfDenied();
        using var copy = new MemoryStream();
        await file.CopyToAsync(copy, cancellationToken);
        var data = copy.ToArray();
        var type = FileRules.DetectVoice(data.AsSpan(0, Math.Min(data.Length, FileRules.HeaderLength)))
            ?? throw new BusinessRuleException(ErrorCodes.FileTypeNotAllowed, "Voice notes can be WebM, Ogg or MP4 audio.");

        using var hold = await usage.HoldBudgetAsync(voice.NoteHoldUsd, cancellationToken);
        VoiceWords said;
        try
        {
            said = await transcriber.TranscribeAsync(new VoiceRecording(data, type.MimeType, $"voice-note{type.Extension}"), cancellationToken);
        }
        catch (VoiceTranscriptionException exception)
        {
            throw exception.Permanent
                ? new BusinessRuleException(ErrorCodes.ProtonVoiceNoteUnclear, "I couldn't make out that voice note. Record it again, or type your question.")
                : new ServiceUnavailableException(ErrorCodes.ProtonVoiceUnavailable, "I couldn't write out that voice note just now. Try again, or type your question.");
        }

        // paid for whatever was heard, so it is recorded even if the person has gone
        await usage.RecordAsync(RowOf(userId, said.Seconds), CancellationToken.None);
        var text = said.Text.Trim();
        return text.Length switch
        {
            0 => throw new BusinessRuleException(ErrorCodes.ProtonVoiceNoteUnclear, "I didn't hear anything in that voice note. Record it again, a little closer to the microphone."),
            > AskProtonRequestValidator.MaxVoiceNoteLength => throw new BusinessRuleException(ErrorCodes.ProtonVoiceNoteUnclear, "That voice note is too long for one question. Send it in shorter parts."),
            _ => new ProtonVoiceNoteResponse(text),
        };
    }

    /// <summary>It belongs to no conversation yet, which tells it from a voice session; its words are kept with the question asked, not here.</summary>
    private ProtonUsage RowOf(long userId, int seconds)
    {
        var voice = options.Value.Voice;
        return new ProtonUsage
        {
            UserId = userId,
            ConversationId = Guid.Empty,
            OccurredAt = clock.UtcNow,
            Model = voice.TranscriptionModel,
            Outcome = ProtonOutcome.Answered,
            Channel = ProtonChannel.Voice,
            VoiceSeconds = seconds,
            CostUsd = Math.Round(seconds * voice.TranscriptionPricePerMinuteUsd / 60m, 6),
            Question = "[voice note]",
        };
    }
}
