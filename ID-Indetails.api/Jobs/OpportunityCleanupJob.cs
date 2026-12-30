using ID_Indetails.api.Services.Opportunities.Abstraction;

namespace ID_Indetails.api.Jobs;

/// <summary>
/// Once a day, deletes the contacts of opportunities lost 12 months ago or more: people's details aren't kept longer
/// than they are of use (docs/lead-search.md, "Opportunities").
/// </summary>
public sealed class OpportunityCleanupJob(IServiceScopeFactory scopes, ILogger<OpportunityCleanupJob> logger) : BackgroundService
{
    private static readonly TimeSpan Every = TimeSpan.FromHours(24);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromHours(1), stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        using var timer = new PeriodicTimer(Every);
        do
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var deleted = await scope.ServiceProvider.GetRequiredService<IOpportunityUpkeep>().DeleteOldContactsAsync(stoppingToken);
                if (deleted > 0)
                {
                    logger.LogInformation("Deleted the contacts of {Count} opportunities lost more than 12 months ago.", deleted);
                }
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "Deleting the contacts of old lost opportunities failed.");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
