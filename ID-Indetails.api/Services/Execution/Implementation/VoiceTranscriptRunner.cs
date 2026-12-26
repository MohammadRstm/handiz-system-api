using ID_Indetails.api.Business.Execution;
using ID_Indetails.api.Configuration.Options;
using ID_Indetails.api.Repositories.Execution.Abstraction;
using ID_Indetails.api.Repositories.Files.Abstraction;
using ID_Indetails.api.Services.Common.Abstraction;
using ID_Indetails.api.Services.Company.Abstraction;
using ID_Indetails.api.Services.Execution.Abstraction;
using ID_Indetails.api.Services.Files.Abstraction;
using Microsoft.Extensions.Options;

namespace ID_Indetails.api.Services.Execution.Implementation;

/// <summary>
/// Writes daily logs' voice notes out in words (docs/execution.md, "Voice notes in words"), while the company allows it
/// and the key is set: the oldest waiting first, only those of the last few days. A voice note changed while it was being
/// written out keeps no transcript of the old one.
/// </summary>
public sealed class VoiceTranscriptRunner(
    ISiteTeamRepository team,
    IFileRepository files,
    IFileStorage storage,
    ICompanySettingsService company,
    IVoiceTranscriber transcriber,
    VoiceTranscriptSignal signal,
    IOptions<ProtonOptions> options,
    IClock clock,
    ILogger<VoiceTranscriptRunner> logger) : IVoiceTranscriptRunner
{
    /// <summary>How long a busy or unreachable provider is left alone.</summary>
    private static readonly TimeSpan Pause = TimeSpan.FromMinutes(5);

    public async Task<bool> ProcessNextAsync(CancellationToken cancellationToken)
    {
        var voice = options.Value.Voice;
        if (!voice.CanTranscribe || clock.UtcNow < signal.SendAfter || !(await company.GetAsync(cancellationToken)).VoiceTranscripts)
        {
            return false;
        }

        if (await team.NextVoiceToTranscribeAsync(clock.UtcNow.AddDays(-voice.TranscriptMaxAgeDays), cancellationToken) is not { } next)
        {
            return false;
        }

        var file = await files.GetAsync(next.FileId, cancellationToken);
        byte[]? data = null;
        if (file is not null)
        {
            try
            {
                await using var stream = storage.OpenRead(file.StorageKey);
                using var copy = new MemoryStream();
                await stream.CopyToAsync(copy, cancellationToken);
                data = copy.ToArray();
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                logger.LogWarning("Voice transcripts: the recording of log {LogId} couldn't be read ({Error}).", next.LogId, exception.GetType().Name);
            }
        }

        string? transcript = null;
        if (file is not null && data is not null)
        {
            try
            {
                var words = (await transcriber.TranscribeAsync(new VoiceRecording(data, file.MimeType, file.OriginalName), cancellationToken)).Text.Trim();
                transcript = words.Length == 0 ? null : words[..Math.Min(words.Length, SiteTeamRules.MaxTranscriptLength)];
            }
            catch (VoiceTranscriptionException exception) when (!exception.Permanent)
            {
                signal.SendAfter = clock.UtcNow + Pause;
                return false;
            }
            catch (VoiceTranscriptionException)
            {
                logger.LogWarning("Voice transcripts: the recording of log {LogId} was refused; it stays without a transcript.", next.LogId);
            }
        }

        // given up on too when its recording is gone or was refused, so it doesn't hold up the ones after it
        await team.SaveTranscriptAsync(next.LogId, next.FileId, transcript, clock.UtcNow, cancellationToken);
        return true;
    }
}
