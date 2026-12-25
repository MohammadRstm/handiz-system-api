using ID_Indetails.api.Configuration.Options;
using ID_Indetails.api.Proton.FollowUps;
using Microsoft.Extensions.Options;

namespace ID_Indetails.api.Jobs;

/// <summary>
/// Proton's follow-ups, every minute (Proton:FollowUps:Enabled): each person is told of what they asked it to keep
/// track of as it falls due, and the changes people confirmed for a later time are carried out. Each scheduled change
/// runs in its own scope, as its owner; one that fails is recorded and doesn't stop the rest. With several API
/// instances, a change is claimed before it runs, so it runs once; one whose server went away while it ran is never run
/// again, and its owner is asked to check it.
/// </summary>
public sealed class ProtonFollowUpJob(
    IServiceScopeFactory scopes,
    IOptions<ProtonOptions> options,
    ILogger<ProtonFollowUpJob> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enabled || !options.Value.FollowUps.Enabled || !options.Value.FollowUps.JobEnabled)
        {
            return;
        }

        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        do
        {
            try
            {
                await using (var scope = scopes.CreateAsyncScope())
                {
                    await scope.ServiceProvider.GetRequiredService<ProtonCommitmentService>().RaiseDueAsync(stoppingToken);
                }

                IReadOnlyList<Guid> due;
                await using (var scope = scopes.CreateAsyncScope())
                {
                    var runner = scope.ServiceProvider.GetRequiredService<ProtonScheduledChangeRunner>();
                    await runner.SettleStuckAsync(stoppingToken);
                    due = await runner.DueAsync(stoppingToken);
                }

                foreach (var actionId in due)
                {
                    if (stoppingToken.IsCancellationRequested)
                    {
                        break;
                    }

                    try
                    {
                        await using var scope = scopes.CreateAsyncScope();
                        await scope.ServiceProvider.GetRequiredService<ProtonScheduledChangeRunner>().RunAsync(actionId);
                    }
                    catch (Exception ex)
                    {
                        logger.LogError(ex, "Running Proton's scheduled change {ActionId} failed.", actionId);
                    }
                }
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "Proton's follow-up check failed.");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
