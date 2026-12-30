using Eklee.HomeMaintenance.Models;

namespace Eklee.HomeMaintenance.Services;

internal sealed class ReminderScheduler(IServiceScopeFactory scopes, ReminderSettingsService settings, TimeProvider clock, ILogger<ReminderScheduler> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var changed = settings.CadenceChanged;
                var interval = await ReadIntervalAsync(stoppingToken);
                using var waitCancellation = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                var tick = Task.Delay(interval, clock, waitCancellation.Token);
                await Task.WhenAny(tick, changed);
                if (changed.IsCompleted)
                {
                    await waitCancellation.CancelAsync();
                    continue;
                }
                await tick;

                if (settings.Enabled && (await settings.GetSchedulerAsync(stoppingToken)).Enabled && !changed.IsCompleted)
                {
                    await using var scope = scopes.CreateAsyncScope();
                    await scope.ServiceProvider.GetRequiredService<JobsService>().RunInContainerAsync();
                }
            }
            catch (ApiException exception) when (exception.Code == ErrorCode.CONFLICT)
            {
                logger.LogDebug("Automatic reminder run skipped because a job or restore is in progress.");
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                logger.LogError("Automatic reminder run could not start or complete ({FailureType}).", exception.GetType().Name);
            }
        }
    }

    private async Task<TimeSpan> ReadIntervalAsync(CancellationToken cancellationToken)
    {
        var status = ReminderSchedulerStatus.Default;
        try
        {
            if (settings.Enabled)
            {
                status = await settings.GetSchedulerAsync(cancellationToken);
            }
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogError("Automatic reminder cadence could not be read ({FailureType}).", exception.GetType().Name);
        }
        return status.Unit == "hours" ? TimeSpan.FromHours(status.Interval) : TimeSpan.FromMinutes(status.Interval);
    }
}