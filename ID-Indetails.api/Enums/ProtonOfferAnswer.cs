namespace ID_Indetails.api.Enums;

/// <summary>What the person did with an offer from Proton.</summary>
public enum ProtonOfferAnswer
{
    /// <summary>They said yes: Proton went on to tell them.</summary>
    Accepted,

    /// <summary>They said not now.</summary>
    Declined,

    /// <summary>It went away unanswered.</summary>
    Ignored,

    /// <summary>
    /// It was asked aloud at the start of a voice conversation: the answer was spoken, and the server doesn't hear it.
    /// Set by the server only.
    /// </summary>
    Aloud,
}
