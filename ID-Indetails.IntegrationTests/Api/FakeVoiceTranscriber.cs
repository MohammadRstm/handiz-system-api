using ID_Indetails.api.Services.Execution.Abstraction;

namespace ID_Indetails.IntegrationTests.Api;

/// <summary>The transcription provider for the tests: words set by the test, every recording kept. Never OpenAI.</summary>
public sealed class FakeVoiceTranscriber : IVoiceTranscriber
{
    private readonly object _lock = new();

    /// <summary>What every recording says.</summary>
    public string Words { get; set; } = "The slab was poured this morning.";

    /// <summary>Set to refuse every recording (true: for good; false: busy, try later).</summary>
    public bool? Refuse { get; set; }

    public List<VoiceRecording> Heard { get; } = [];

    public Task<string> TranscribeAsync(VoiceRecording recording, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            Heard.Add(recording);
        }

        return Refuse is { } permanent
            ? throw new VoiceTranscriptionException(permanent, permanent ? "Refused." : "Busy.")
            : Task.FromResult(Words);
    }
}
