namespace ID_Indetails.api.Enums;

/// <summary>
/// What became of a change Proton proposed, as people are told it. Never stored: worked out from the action's status,
/// its error code and how long it has been running (<c>ProtonActionOutcomes</c>).
/// </summary>
public enum ProtonActionOutcome
{
    /// <summary>Prepared, and waiting for the user's yes. Nothing has changed.</summary>
    Waiting,

    /// <summary>Confirmed for a later time. Nothing has changed yet.</summary>
    Scheduled,

    /// <summary>Being carried out now.</summary>
    Running,

    Done,

    /// <summary>One part was made and another wasn't: the message says which.</summary>
    PartlyDone,

    /// <summary>Tried and refused. Nothing was changed.</summary>
    NotDone,

    /// <summary>It may or may not have gone through. Never tried again on its own.</summary>
    Uncertain,

    /// <summary>Cancelled, replaced or expired before anything was done.</summary>
    Closed,
}
