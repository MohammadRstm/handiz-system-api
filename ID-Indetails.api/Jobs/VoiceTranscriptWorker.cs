using ID_Indetails.api.Configuration.Options;
using ID_Indetails.api.Services.Execution.Abstraction;
using ID_Indetails.api.Services.Execution.Implementation;
using Microsoft.Extensions.Options;

namespace ID_Indetails.api.Jobs;

/// <summary>
/// Writes daily logs' voice notes out in words (docs/execution.md, "Voice notes in words"). It is woken when a log gets a
/// voice note, and looks every few minutes otherwise, so switching transcripts on picks up the last few days' notes.
/// </summary>
public sealed class VoiceTranscriptWorker(
    IServiceScopeFactory scopes,
    VoiceTranscriptSignal signal,
    IOptions<ProtonOptions> options,
    ILogger<VoiceTranscriptWorker> logger) : BackgroundService
{
    private static readonly TimeSpan LookEvery = TimeSpan.FromMinutes(10);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Voice.TranscriptWorkerEnabled || !options.Value.Voice.CanTranscribe)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                bool worked;
                do
                {
                    await using var scope = scopes.CreateAsyncScope();
                    worked = await scope.ServiceProvider.GetRequiredService<IVoiceTranscriptRunner>().ProcessNextAsync(stoppingToken);
                }
                while (worked && !stoppingToken.IsCancellationRequested);

                await signal.WaitAsync(LookEvery, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "The voice transcript worker failed; it tries again in a minute.");
                await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken).ContinueWith(_ => { }, TaskScheduler.Default);
            }
        }
    }
}
