using HomeMaintenance.Api.Models;
using HomeMaintenance.Api.Services;
using Microsoft.Extensions.Options;

namespace HomeMaintenance.Api.Tests;

public sealed class StatusCalculatorTests
{
    private static readonly DateTimeOffset Now = new(2026, 8, 22, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void ReturnsNeverWhenTaskHasNoCompletion()
    {
        var task = CreateTask(null);

        var result = CreateCalculator().Calculate(task);

        Assert.Equal(MaintenanceStatus.Never, result.Status);
        Assert.Null(result.NextDueUtc);
    }

    [Fact]
    public void ReturnsDueSoonWhenNextDueIsWithinConfiguredWindow()
    {
        var task = CreateTask(Now.AddDays(-85), new MaintenanceInterval(3, RecurrenceUnit.Months));

        var result = CreateCalculator().Calculate(task);

        Assert.Equal(MaintenanceStatus.DueSoon, result.Status);
        Assert.Equal(new DateTimeOffset(2026, 8, 29, 12, 0, 0, TimeSpan.Zero), result.NextDueUtc);
    }

    [Fact]
    public void AddsMonthsUsingCalendarArithmetic()
    {
        var task = CreateTask(
            new DateTimeOffset(2026, 1, 31, 0, 0, 0, TimeSpan.Zero),
            new MaintenanceInterval(1, RecurrenceUnit.Months));

        var result = CreateCalculator().Calculate(task);

        Assert.Equal(new DateTimeOffset(2026, 2, 28, 0, 0, 0, TimeSpan.Zero), result.NextDueUtc);
        Assert.Equal(MaintenanceStatus.Overdue, result.Status);
    }

    private static StatusCalculator CreateCalculator() =>
        new(Options.Create(new MaintenanceOptions { DueSoonWindowDays = 7 }), new FixedTimeProvider(Now));

    private static MaintenanceTask CreateTask(
        DateTimeOffset? lastCompletedUtc,
        MaintenanceInterval? interval = null) =>
        new()
        {
            Id = Guid.NewGuid(),
            Name = "Generic task",
            Interval = interval ?? new MaintenanceInterval(30, RecurrenceUnit.Days),
            LastCompletedUtc = lastCompletedUtc,
            CreatedUtc = Now,
            UpdatedUtc = Now
        };

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
