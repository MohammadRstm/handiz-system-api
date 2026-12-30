namespace ID_Indetails.api.Services.Opportunities.Abstraction;

/// <summary>What the opportunity board does on its own, with nobody asking (docs/lead-search.md, "Opportunities").</summary>
public interface IOpportunityUpkeep
{
    /// <summary>Stages the reminders of the next steps due today, from the morning on; the caller saves them.</summary>
    Task RemindAsync(CancellationToken cancellationToken = default);

    /// <summary>Deletes the contacts of opportunities lost 12 months ago or more, and says how many.</summary>
    Task<int> DeleteOldContactsAsync(CancellationToken cancellationToken = default);
}
