using ID_Indetails.api.Services.Social.Implementation;

namespace ID_Indetails.api.Services.Execution.Implementation;

/// <summary>Wakes the transcript worker when a log gets a voice note, and holds how long the provider asked to be left alone.</summary>
public sealed class VoiceTranscriptSignal : WakeSignal
{
    /// <summary>Nothing is sent to the provider before this: it was busy, or couldn't be reached.</summary>
    public DateTime SendAfter { get; set; }
}
