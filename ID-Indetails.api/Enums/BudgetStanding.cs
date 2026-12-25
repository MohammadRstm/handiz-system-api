namespace ID_Indetails.api.Enums;

/// <summary>A cost budget, or one line of it, against the cost so far (<c>Business/Projects/BudgetRules</c>). Never stored.</summary>
public enum BudgetStanding
{
    /// <summary>The cost so far is above the amount.</summary>
    Over,

    /// <summary>Spent to the cent: nothing left, and not over.</summary>
    UsedUp,

    /// <summary>Past 85% of the amount, and not all of it.</summary>
    Near,

    Within,
}
