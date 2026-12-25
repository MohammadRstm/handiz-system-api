namespace ID_Indetails.api.Business.Proton;

/// <summary>What showed that a question is analysis.</summary>
public enum ProtonAnalysisReason
{
    /// <summary>It ran a tool whose result has to be weighed (a comparison, a trend, a forecast), or worked a figure out from what it had looked up.</summary>
    AnalysisTool,

    /// <summary>It has put together what several lookups found.</summary>
    Lookups,

    /// <summary>It follows straight on from an analysis in the same chat.</summary>
    FollowUp,
}

/// <summary>
/// When a question goes from the everyday model to the analysis model (docs/proton.md, "Which model answers"). It is told
/// by what the question has turned out to need, never by its words, and what was measured is in docs/proton-models.md.
/// </summary>
public static class ProtonAnalysisRules
{
    /// <summary>Why the question is analysis by what it has done so far; null while the everyday model is enough for it.</summary>
    /// <param name="analysed">One of its tools gave a result to be weighed. With nothing found yet that is only arithmetic.</param>
    /// <param name="found">Lookups that found something new.</param>
    public static ProtonAnalysisReason? ReasonFor(bool analysed, int found, int afterLookups)
        => analysed && found > 0 ? ProtonAnalysisReason.AnalysisTool
            : found >= afterLookups ? ProtonAnalysisReason.Lookups
            : null;

    /// <summary>
    /// The chat's last question was analysis a moment ago, so this one starts with the model that did it: only that model
    /// can read its own reasoning, and its prompt is still cached.
    /// </summary>
    public static bool FollowsOn(DateTime? analysedAt, DateTime now, int minutes) => analysedAt is { } at && now - at < TimeSpan.FromMinutes(minutes);

    /// <summary>Past this share of the month's budget the rest is kept for the everyday model, so analysis never leaves anyone without answers.</summary>
    public static bool MaySpend(ProtonAllowance budget, int maxBudgetUsedPct) => budget.UsedPct < maxBudgetUsedPct;
}
