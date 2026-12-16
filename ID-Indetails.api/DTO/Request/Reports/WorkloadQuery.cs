namespace ID_Indetails.api.DTO.Request.Reports;

/// <summary>Whose workload to show: everyone of the business by default.</summary>
public sealed record WorkloadQuery
{
    /// <summary>Only the people of this department.</summary>
    public long? TeamId { get; init; }

    /// <summary>Only this person; nobody is listed when they aren't among the people workload covers.</summary>
    public long? UserId { get; init; }
}
