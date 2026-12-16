namespace ID_Indetails.api.Enums;

/// <summary>Who asked Higgsfield for a job, as its spending is broken down. Not stored: read from the job.</summary>
public enum SocialGenerationSource
{
    /// <summary>A person, in the library's Make window.</summary>
    ByHand,

    /// <summary>Proton, on a card the person confirmed in a chat.</summary>
    Proton,

    /// <summary>A "Plan with Proton" run, within the money it was given for media.</summary>
    PlanRun,
}
