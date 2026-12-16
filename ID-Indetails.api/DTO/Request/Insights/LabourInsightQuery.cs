namespace ID_Indetails.api.DTO.Request.Insights;

/// <summary>Which months of Design labour to show.</summary>
public sealed record LabourInsightQuery
{
    /// <summary>How many months, ending with this one: 1 to 24, 12 when left out.</summary>
    public int? Months { get; init; }
}

/// <summary>How far ahead to forecast the company's cash.</summary>
public sealed record CashForecastQuery
{
    /// <summary>Whole months after this one: 1 to 6, 3 when left out.</summary>
    public int? Months { get; init; }
}
