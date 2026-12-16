namespace ID_Indetails.api.Services.Social.Implementation;

/// <summary>
/// Wakes the Higgsfield worker when something is asked for, and holds what the worker and the requests share: the lock
/// under which a new job is checked against the month's cap, and how long Higgsfield asked to be left alone.
/// </summary>
public sealed class SocialGenerationSignal : WakeSignal
{
    /// <summary>Held while a new job is checked against the month's cap and saved, so two at once can't both fit.</summary>
    public SemaphoreSlim Deciding { get; } = new(1, 1);

    /// <summary>Nothing is sent to Higgsfield before this: its queue was full, or it couldn't be reached.</summary>
    public DateTime SendAfter { get; set; }
}
