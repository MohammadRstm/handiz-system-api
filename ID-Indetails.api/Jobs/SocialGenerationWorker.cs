using ID_Indetails.api.Configuration.Options;
using ID_Indetails.api.Services.Social.Abstraction;
using ID_Indetails.api.Services.Social.Implementation;
using Microsoft.Extensions.Options;

namespace ID_Indetails.api.Jobs;

/// <summary>
/// Sends what was asked of Higgsfield and brings back what it made (docs/social-media.md, "Made with Higgsfield"). It is
/// woken when a job is asked for, looks every few seconds while one is being made, and every few minutes otherwise.
/// A restart loses nothing: a job waiting is sent again with the same key, and one being made is asked about again.
/// </summary>
public sealed class SocialGenerationWorker(
    IServiceScopeFactory scopes,
    SocialGenerationSignal signal,
    IOptions<HiggsfieldOptions> options,
    ILogger<SocialGenerationWorker> logger) : BackgroundService
{
    private static readonly TimeSpan CheckEvery = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan LookEvery = TimeSpan.FromMinutes(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enabled || !options.Value.WorkerEnabled)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                bool worked, open;
                do
                {
                    await using var scope = scopes.CreateAsyncScope();
                    var runner = scope.ServiceProvider.GetRequiredService<ISocialGenerationRunner>();
                    worked = await runner.ProcessNextAsync(stoppingToken);
                    open = await runner.AnyOpenAsync(stoppingToken);
                }
                while (worked && !stoppingToken.IsCancellationRequested);

                await signal.WaitAsync(open ? CheckEvery : LookEvery, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "The Higgsfield worker failed; it tries again in a minute.");
                await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken).ContinueWith(_ => { }, TaskScheduler.Default);
            }
        }
    }
}
