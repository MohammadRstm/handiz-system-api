namespace ID_Indetails.api.Enums;

/// <summary>A case of the company's cash forecast: how money in is taken against the recent pace.</summary>
public enum ForecastCase
{
    /// <summary>At the recent pace.</summary>
    Expected,

    /// <summary>Less work and slower payments: money in at the cautious share of the pace, long-overdue invoices lost.</summary>
    Cautious,

    /// <summary>A hard turn: money in at the worse share of the pace, every overdue invoice lost.</summary>
    Worse,
}
