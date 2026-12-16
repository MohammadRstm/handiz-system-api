namespace ID_Indetails.api.DTO.Request.Requirements;

/// <summary>Creates a requirement, or replaces its text, deadline and assignees.</summary>
public sealed record SaveRequirementRequest
{
    public string Text { get; init; } = string.Empty;

    public DateOnly? Deadline { get; init; }

    /// <summary>Employees of the project's domain. Empty for nobody.</summary>
    public IReadOnlyList<long> AssigneeIds { get; init; } = [];
}

/// <summary>The work the caller handed out: one business or all they see, and how many days of done work to show.</summary>
public sealed record HandedOutQuery
{
    /// <summary>design or execution; every business the caller sees when left out.</summary>
    public string? Domain { get; init; }

    /// <summary>Done work from the last this many days (1 to 90).</summary>
    public int Days { get; init; } = Business.Requirements.HandedOut.DefaultDays;
}
