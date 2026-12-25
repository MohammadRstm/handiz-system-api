using ID_Indetails.api.Business.Projects;

namespace ID_Indetails.api.Business.Finance.Intelligence;

/// <summary>
/// What changes across many projects would do to a business's agreed revenue, cost and profit. Nothing is saved.
/// <list type="bullet">
/// <item>Each change is a fraction (0.10 is 10% more, -0.05 is 5% less) of the projects' price, labour or expenses.</item>
/// <item>So far: as if the change had been there from the start, on what was priced and spent up to now.</item>
/// <item>At completion: each project where it is heading (<see cref="ProjectComparison.AtCompletion"/>). A cost change
/// is worked out twice: from now on (only the cost still to come changes) and from the start.</item>
/// <item>A project too early to project is left out of the completion figures, and named.</item>
/// </list>
/// </summary>
public static class BusinessScenarioRules
{
    /// <param name="Labour">Employee and ground labour.</param>
    /// <param name="Expenses">Everything else it cost.</param>
    /// <param name="PocketNet">Execution: what pocket money paid to it less what was moved from it. Part of its profit; no change here moves it.</param>
    public sealed record ProjectFacts(
        long ProjectId, string Title, bool Done, int ProgressPct, decimal Price, decimal Labour, decimal Expenses, decimal PocketNet = 0);

    public sealed record Changes(decimal Price, decimal Labour, decimal Expenses);

    public sealed record Money(decimal Price, decimal Cost, decimal PocketNet = 0)
    {
        public decimal Profit => Price - Cost + PocketNet;

        public decimal? Margin => Price > 0 ? Profit / Price : null;

        public static Money Sum(IEnumerable<Money> all)
        {
            var list = all.ToList();
            return new Money(list.Sum(m => m.Price), list.Sum(m => m.Cost), list.Sum(m => m.PocketNet));
        }
    }

    /// <param name="AtCompletion">Null too early to project.</param>
    /// <param name="AtCompletionFromNow">With the cost changes on the cost still to come only.</param>
    /// <param name="AtCompletionFromStart">With them on all of its cost.</param>
    public sealed record ProjectResult(
        ProjectFacts Project, Money SoFar, Money SoFarChanged, Money? AtCompletion, Money? AtCompletionFromNow, Money? AtCompletionFromStart);

    public static ProjectResult Of(ProjectFacts p, Changes c)
    {
        var price = p.Price * (1 + c.Price);
        var soFar = new Money(p.Price, p.Labour + p.Expenses, p.PocketNet);
        var soFarChanged = new Money(price, p.Labour * (1 + c.Labour) + p.Expenses * (1 + c.Expenses), p.PocketNet);
        if (ProjectComparison.AtCompletion(p.Labour, p.ProgressPct, p.Done) is not { } labour
            || ProjectComparison.AtCompletion(p.Expenses, p.ProgressPct, p.Done) is not { } expenses)
        {
            return new ProjectResult(p, soFar, soFarChanged, null, null, null);
        }

        return new ProjectResult(
            p,
            soFar,
            soFarChanged,
            new Money(p.Price, labour + expenses, p.PocketNet),
            new Money(price, p.Labour + (labour - p.Labour) * (1 + c.Labour) + p.Expenses + (expenses - p.Expenses) * (1 + c.Expenses), p.PocketNet),
            new Money(price, labour * (1 + c.Labour) + expenses * (1 + c.Expenses), p.PocketNet));
    }
}
