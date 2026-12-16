namespace ID_Indetails.api.Enums;

/// <summary>How loaded someone is, from the workload rules (<c>Business/Reports/WorkloadRules</c>): most loaded first.</summary>
public enum WorkloadLevel
{
    /// <summary>A hard sign, or two signs or more.</summary>
    Overloaded,

    /// <summary>One sign.</summary>
    Busy,

    /// <summary>No sign, and nothing that shows room.</summary>
    Steady,

    /// <summary>No sign, not away for long soon, and room shown by their hours or their few commitments.</summary>
    HasRoom,
}
