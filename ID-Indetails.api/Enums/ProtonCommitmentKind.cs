namespace ID_Indetails.api.Enums;

/// <summary>What a person asked Proton to keep track of for them.</summary>
public enum ProtonCommitmentKind
{
    /// <summary>Something they said they would do ("I'll send the drawings by Friday").</summary>
    Promise,

    /// <summary>Something they are waiting for from someone else ("the client owes me the signed plan").</summary>
    WaitingOn,

    /// <summary>Something to be reminded of at a time, with nobody owing anything.</summary>
    Reminder,
}

/// <summary>Where a commitment stands. Only an open one is brought up.</summary>
public enum ProtonCommitmentStatus
{
    Open,

    /// <summary>It was kept, or what was waited for arrived.</summary>
    Done,

    /// <summary>It no longer matters; nothing came of it.</summary>
    Dropped,
}
