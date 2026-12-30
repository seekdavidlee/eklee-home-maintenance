using Eklee.HomeMaintenance.Models;

namespace Eklee.HomeMaintenance.Services;

internal sealed class ReminderScheduler(IServiceScopeFactory scopes, TimeProvider clock, ILogger<ReminderScheduler> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(5), clock);
        using var stopTimer = stoppingToken.Register(timer.Dispose);
        while (await timer.WaitForNextTickAsync())
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var settings = scope.ServiceProvider.GetRequiredService<ReminderSettingsService>();
                if (settings.Enabled && (await settings.GetSchedulerAsync(stoppingToken)).Enabled)
                {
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
}