using HomeMaintenance.Api.Models;
using Microsoft.Extensions.Options;

namespace HomeMaintenance.Api.Services;

public interface IStatusCalculator
{
    MaintenanceTaskStatus Calculate(MaintenanceTask task);
}

public sealed record MaintenanceTaskStatus(
    DateTimeOffset? NextDueUtc,
    MaintenanceStatus Status);

public sealed class StatusCalculator(IOptions<MaintenanceOptions> options, TimeProvider timeProvider)
    : IStatusCalculator
{
    private readonly TimeSpan _dueSoonWindow = TimeSpan.FromDays(Math.Max(0, options.Value.DueSoonWindowDays));

    public MaintenanceTaskStatus Calculate(MaintenanceTask task)
    {
        if (task.LastCompletedUtc is null)
        {
            return new MaintenanceTaskStatus(null, MaintenanceStatus.Never);
        }

        var nextDueUtc = AddInterval(task.LastCompletedUtc.Value, task.Interval);
        var now = timeProvider.GetUtcNow();
        var status = now >= nextDueUtc
            ? MaintenanceStatus.Overdue
            : nextDueUtc - now <= _dueSoonWindow
                ? MaintenanceStatus.DueSoon
                : MaintenanceStatus.UpToDate;

        return new MaintenanceTaskStatus(nextDueUtc, status);
    }

    private static DateTimeOffset AddInterval(DateTimeOffset value, MaintenanceInterval interval) =>
        interval.Unit switch
        {
            RecurrenceUnit.Days => value.AddDays(interval.Every),
            RecurrenceUnit.Weeks => value.AddDays(interval.Every * 7),
            RecurrenceUnit.Months => value.AddMonths(interval.Every),
            RecurrenceUnit.Years => value.AddYears(interval.Every),
            _ => throw new ArgumentOutOfRangeException(nameof(interval.Unit))
        };
}

public sealed class MaintenanceOptions
{
    public int DueSoonWindowDays { get; set; } = 7;
}
