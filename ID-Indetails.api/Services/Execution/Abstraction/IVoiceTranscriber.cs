namespace ID_Indetails.api.Services.Execution.Abstraction;

/// <summary>A voice note's recording, as stored.</summary>
public sealed record VoiceRecording(byte[] Data, string MimeType, string FileName);

/// <summary>What was said (empty when nothing was), and how long the provider counted, in whole seconds: what it charges for.</summary>
public sealed record VoiceWords(string Text, int Seconds);

/// <summary>
/// Why a voice note couldn't be written out. <see cref="Permanent"/>: this recording never will be (the provider refused
/// it), so it is given up on; otherwise it is tried again later.
/// </summary>
public sealed class VoiceTranscriptionException(bool permanent, string message) : Exception(message)
{
    public bool Permanent { get; } = permanent;
}

/// <summary>The transcription provider: writes a recording out in words.</summary>
public interface IVoiceTranscriber
{
    /// <summary>Throws <see cref="VoiceTranscriptionException"/>.</summary>
    Task<VoiceWords> TranscribeAsync(VoiceRecording recording, CancellationToken cancellationToken);
}

/// <summary>Writes daily logs' voice notes out in words, one at a time, while the company allows it.</summary>
public interface IVoiceTranscriptRunner
{
    /// <summary>Writes out the oldest voice note waiting. False when none waits, or none can be sent now.</summary>
    Task<bool> ProcessNextAsync(CancellationToken cancellationToken);
}
