using System.Net.Mail;
using Eklee.HomeMaintenance.Models;
using Eklee.HomeMaintenance.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

namespace Eklee.HomeMaintenance.Tests;

public sealed class EmailReminderJobTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 5, 14, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task UpgradePreservesPendingReminderForCompletionLoggedBeforeUpgrade()
    {
        using var fixture = new SqliteFixture();
        var settings = CreateSettings(fixture);
        var activity = await ConfigureReminderAsync(fixture, settings);
        await fixture.Activities.UpdateAsync(activity.Id, new("Activity", null, new(1, "months", "2027-01-31")));
        var reminder = Assert.Single(await settings.ListAsync(activity.Id, CancellationToken.None));
        await settings.SaveAsync(activity.Id, reminder.Id, new(7, 9, "America/Los_Angeles"), CancellationToken.None);
        var mailer = new RecordingMailer();
        var job = new EmailReminderJob(fixture.Database, settings, mailer, NullLogger<EmailReminderJob>.Instance);
        await job.RunAsync(new DateTimeOffset(2027, 1, 24, 17, 0, 0, TimeSpan.Zero), CancellationToken.None);
        Assert.Equal(1, mailer.Attempts);

        await using (var connection = await fixture.OpenAsync())
        {
            var root = Path.Combine(AppContext.BaseDirectory, "database");
            var status = await SchemaInitializer.GetStatusAsync(connection, root, default);
            while (status.RollbackVersion is { } version && version != "20261206130611")
            {
                status = (await SchemaInitializer.ChangeAsync(connection, root, version, true, default))!;
            }
            using var completion = SqliteDatabase.Command(connection, null, """
                INSERT INTO MaintenanceEntries (ActivityId, MaintenanceDate) VALUES ($activity, '2027-01-31');
                """, ("$activity", activity.Id));
            await completion.ExecuteNonQueryAsync();
            await SchemaInitializer.InitializeAsync(connection, root);
        }

        var pendingSend = new DateTimeOffset(2027, 2, 21, 17, 0, 0, TimeSpan.Zero);
        await job.RunAsync(pendingSend.AddHours(-1), CancellationToken.None);
        Assert.Equal(1, mailer.Attempts);
        await job.RunAsync(pendingSend, CancellationToken.None);
        await job.RunAsync(pendingSend, CancellationToken.None);

        Assert.Equal(2, mailer.Attempts);
        var migrated = Assert.Single(await settings.ListAsync(activity.Id, CancellationToken.None));
        Assert.Equal(reminder.Id, migrated.Id);
        Assert.True(migrated.Recurring);
        Assert.Equal("2027-02-28", migrated.Delivery!.DueDate);
    }

    [Fact]
    public async Task SentOneTimeReminderDoesNotSendAfterCompletionAdvancesDueDate()
    {
        using var fixture = new SqliteFixture();
        var settings = CreateSettings(fixture);
        var activity = await ConfigureReminderAsync(fixture, settings);
        var mailer = new RecordingMailer();
        var job = new EmailReminderJob(fixture.Database, settings, mailer, NullLogger<EmailReminderJob>.Instance);

        await job.RunAsync(Start, CancellationToken.None);
        await fixture.Entries.CreateAsync(new(activity.Id, "2026-12-05", null));
        await job.RunAsync(Start.AddMonths(1), CancellationToken.None);

        Assert.Equal(1, mailer.Attempts);
        var reminder = Assert.Single(await settings.ListAsync(activity.Id, CancellationToken.None));
        Assert.Equal("2026-12-05", reminder.Delivery!.DueDate);
    }

    [Fact]
    public async Task OneTimeReminderCannotClaimNewDueDateWhileEarlierRetryIsSending()
    {
        using var fixture = new SqliteFixture();
        var settings = CreateSettings(fixture);
        var activity = await ConfigureReminderAsync(fixture, settings);
        var rejected = new RecordingMailer { Error = new SmtpException(SmtpStatusCode.MailboxBusy, "temporary") };
        var firstJob = new EmailReminderJob(fixture.Database, settings, rejected, NullLogger<EmailReminderJob>.Instance);
        Assert.Equal("Failed", (await firstJob.RunAsync(Start, CancellationToken.None)).Status);

        var mailer = new RecordingMailer { Pause = true };
        var job = new EmailReminderJob(fixture.Database, settings, mailer, NullLogger<EmailReminderJob>.Instance);
        var retry = job.RunAsync(Start.AddDays(1), CancellationToken.None);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        try
        {
            await mailer.Entered.Task.WaitAsync(timeout.Token);
            await fixture.Entries.CreateAsync(new(activity.Id, "2026-11-06", null));
            Assert.Equal("Skipped", (await job.RunAsync(Start.AddDays(1), timeout.Token)).Status);
        }
        finally
        {
            mailer.Release.TrySetResult();
        }
        Assert.Equal("Succeeded", (await retry).Status);
        Assert.Equal(1, mailer.Attempts);
        Assert.Equal("2026-12-05", Assert.Single(await settings.ListAsync(activity.Id, CancellationToken.None)).Delivery!.DueDate);
    }

    [Fact]
    public async Task ShutdownCancelsQueuedJobAndReleasesItsRestoreLease()
    {
        using var fixture = new SqliteFixture();
        var settings = CreateSettings(fixture);
        using var stopping = new CancellationTokenSource();
        var gate = new JobExecutionGate();
        var job = new EmailReminderJob(fixture.Database, settings, new RecordingMailer(), NullLogger<EmailReminderJob>.Instance);
        var jobs = new JobsService(fixture.Database, settings, [job], TimeProvider.System,
            new TestLifetime(stopping), NullLogger<JobsService>.Instance, gate);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var holding = fixture.Database.ExecuteAsync(async _ =>
        {
            await release.Task;
            return true;
        });
        var queued = jobs.RunAsync("Manual");
        try
        {
            Assert.Throws<ApiException>(() => gate.EnterRestore());
            await stopping.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => queued.WaitAsync(TimeSpan.FromSeconds(10)));
            using var restore = gate.EnterRestore();
        }
        finally
        {
            release.TrySetResult();
            await holding;
        }
        Assert.Empty((await jobs.ListAsync(1, 10, CancellationToken.None)).Items);
    }

    [Fact]
    public async Task ShutdownStillFinalizesInFlightDeliveryAndJobHistory()
    {
        using var fixture = new SqliteFixture();
        var settings = CreateSettings(fixture);
        var activity = await ConfigureReminderAsync(fixture, settings);
        using var stopping = new CancellationTokenSource();
        var mailer = new RecordingMailer { Pause = true };
        var job = new EmailReminderJob(fixture.Database, settings, mailer, NullLogger<EmailReminderJob>.Instance);
        var jobs = new JobsService(fixture.Database, settings, [job], new FixedClock(Start),
            new TestLifetime(stopping), NullLogger<JobsService>.Instance, new JobExecutionGate());

        var running = jobs.RunAsync("Manual");
        try
        {
            await mailer.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        }
        finally
        {
            await stopping.CancelAsync();
        }

        var result = Assert.Single(await running.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal("Failed", result.Status);
        Assert.NotNull(result.FinishedAt);
        Assert.Equal("Failed", Assert.Single((await jobs.ListAsync(1, 10, CancellationToken.None)).Items).Status);
        Assert.Equal("Failed", Assert.Single(await settings.ListAsync(activity.Id, CancellationToken.None)).Delivery!.State);
    }

    [Theory]
    [InlineData(false, "Skipped", 2)]
    [InlineData(true, "Succeeded", 3)]
    public async Task EarlierRetryAfterLaterSuccessfulDeliveryRequiresRecurringReminder(bool recurring, string expectedStatus, int expectedAttempts)
    {
        using var fixture = new SqliteFixture();
        var settings = CreateSettings(fixture);
        var activity = await ConfigureReminderAsync(fixture, settings);
        var reminder = Assert.Single(await settings.ListAsync(activity.Id, CancellationToken.None));
        await settings.SaveAsync(activity.Id, reminder.Id, new(0, 9, "America/New_York", recurring), CancellationToken.None);
        var mailer = new RecordingMailer { Error = new SmtpException(SmtpStatusCode.MailboxBusy, "temporary") };
        var job = new EmailReminderJob(fixture.Database, settings, mailer, NullLogger<EmailReminderJob>.Instance);

        Assert.Equal("Failed", (await job.RunAsync(Start, CancellationToken.None)).Status);
        var completion = await fixture.Entries.CreateAsync(new(activity.Id, "2026-11-06", null));
        mailer.Error = null;
        Assert.Equal("Succeeded", (await job.RunAsync(Start.AddDays(1), CancellationToken.None)).Status);
        await fixture.Entries.DeleteAsync(completion.Id);

        Assert.Equal(expectedStatus, (await job.RunAsync(Start.AddHours(25), CancellationToken.None)).Status);
        Assert.Equal(expectedAttempts, mailer.Attempts);
    }

    [Fact]
    public async Task RecurringRemindersReusePacificSendTimesAndKeepDeliveryHistory()
    {
        using var fixture = new SqliteFixture();
        var settings = CreateSettings(fixture);
        var activity = await ConfigureReminderAsync(fixture, settings);
        var defaultReminder = Assert.Single(await settings.ListAsync(activity.Id, CancellationToken.None));
        await fixture.Activities.UpdateAsync(activity.Id, new("Activity", null, new(1, "months", "2026-12-12")));
        var week = await settings.SaveAsync(activity.Id, defaultReminder.Id, new(7, 9, "America/Los_Angeles", true), CancellationToken.None);
        var day = await settings.SaveAsync(activity.Id, null, new(1, 9, "America/Los_Angeles", true), CancellationToken.None);
        var mailer = new RecordingMailer();
        var job = new EmailReminderJob(fixture.Database, settings, mailer, NullLogger<EmailReminderJob>.Instance);

        var firstSend = Start.AddHours(3);
        await job.RunAsync(firstSend, CancellationToken.None);
        await job.RunAsync(firstSend.AddDays(6), CancellationToken.None);
        Assert.Equal(2, mailer.Attempts);
        await fixture.Entries.CreateAsync(new(activity.Id, "2026-12-12", null));
        Assert.Equal(2, mailer.Attempts);

        var nextSend = firstSend.AddMonths(1);
        await job.RunAsync(nextSend.AddHours(-1), CancellationToken.None);
        Assert.Equal(2, mailer.Attempts);
        await job.RunAsync(nextSend, CancellationToken.None);
        await job.RunAsync(nextSend, CancellationToken.None);
        Assert.Equal(3, mailer.Attempts);
        await job.RunAsync(nextSend.AddDays(6).AddHours(-1), CancellationToken.None);
        Assert.Equal(3, mailer.Attempts);
        await job.RunAsync(nextSend.AddDays(6), CancellationToken.None);
        Assert.Equal(4, mailer.Attempts);

        var reminders = await settings.ListAsync(activity.Id, CancellationToken.None);
        Assert.Equal(new[] { week.Id, day.Id }, reminders.Select(reminder => reminder.Id));
        Assert.All(reminders, reminder => Assert.Equal("2027-01-12", reminder.Delivery!.DueDate));
        await using var connection = await fixture.OpenAsync();
        using var history = SqliteDatabase.Command(connection, null,
            "SELECT COUNT(*) FROM ReminderDeliveries WHERE DueDate = '2026-12-12' AND State = 'Sent';");
        Assert.Equal(2L, await history.ExecuteScalarAsync());
    }

    [Fact]
    public async Task FailedAndBackdatedCompletionsDoNotRearmSentRecurringReminder()
    {
        using var fixture = new SqliteFixture();
        var settings = CreateSettings(fixture);
        var activity = await ConfigureReminderAsync(fixture, settings);
        var reminder = Assert.Single(await settings.ListAsync(activity.Id, CancellationToken.None));
        await settings.SaveAsync(activity.Id, reminder.Id, new(0, 9, "America/New_York", true), CancellationToken.None);
        await fixture.Entries.CreateAsync(new(activity.Id, "2026-11-05", null));
        var mailer = new RecordingMailer();
        var job = new EmailReminderJob(fixture.Database, settings, mailer, NullLogger<EmailReminderJob>.Instance);
        await job.RunAsync(Start, CancellationToken.None);
        Assert.Equal(1, mailer.Attempts);

        await fixture.Activities.UpdateAsync(activity.Id, new("Activity", null, new(2, "months", "2026-12-05")));
        await Assert.ThrowsAsync<ApiException>(() => fixture.Entries.CreateAsync(new(activity.Id, "not-a-date", null)));
        await fixture.Entries.CreateAsync(new(activity.Id, "2026-11-04", null));
        Assert.Equal("2027-01-05", (await fixture.Activities.GetAsync(activity.Id)).NextDueDate);
        await job.RunAsync(Start.AddMonths(1), CancellationToken.None);

        Assert.Equal(1, mailer.Attempts);
        Assert.Equal("2026-12-05", Assert.Single(await settings.ListAsync(activity.Id, CancellationToken.None)).Delivery!.DueDate);
    }

    [Fact]
    public async Task ReminderFirstEncounteredSixHoursAfterSendTimeIsDeliveredOnce()
    {
        using var fixture = new SqliteFixture();
        var settings = CreateSettings(fixture);
        await ConfigureReminderAsync(fixture, settings);
        var mailer = new RecordingMailer();
        var job = new EmailReminderJob(fixture.Database, settings, mailer, NullLogger<EmailReminderJob>.Instance);

        await job.RunAsync(Start.AddHours(6), CancellationToken.None);
        await job.RunAsync(Start.AddHours(6), CancellationToken.None);

        Assert.Equal(1, mailer.Attempts);
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(3, 1)]
    [InlineData(6, 4)]
    [InlineData(12, 10)]
    public async Task ReminderIsDeliveredAtNextAlignedSchedule(int cadence, int delay)
    {
        using var fixture = new SqliteFixture();
        var settings = CreateSettings(fixture);
        await ConfigureReminderAsync(fixture, settings);
        var mailer = new RecordingMailer();
        var job = new EmailReminderJob(fixture.Database, settings, mailer, NullLogger<EmailReminderJob>.Instance);

        await job.RunAsync(Start.AddHours(-1), CancellationToken.None);
        Assert.Equal(0, mailer.Attempts);
        var scheduled = Start.AddHours(delay);
        Assert.Equal(0, scheduled.Hour % cadence);
        await job.RunAsync(scheduled, CancellationToken.None);
        await job.RunAsync(scheduled.AddHours(cadence), CancellationToken.None);
        Assert.Equal(1, mailer.Attempts);
    }

    [Theory]
    [InlineData(11, 1)]
    [InlineData(12, 0)]
    public async Task InitialAttemptHasBoundedCatchUpWindow(int delay, int expectedAttempts)
    {
        using var fixture = new SqliteFixture();
        var settings = CreateSettings(fixture);
        await ConfigureReminderAsync(fixture, settings);
        var mailer = new RecordingMailer();
        var job = new EmailReminderJob(fixture.Database, settings, mailer, NullLogger<EmailReminderJob>.Instance);

        await job.RunAsync(Start.AddHours(delay), CancellationToken.None);

        Assert.Equal(expectedAttempts, mailer.Attempts);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(6)]
    [InlineData(12)]
    public async Task TransientFailuresHaveAtMostThreeAttemptsAcrossCadences(int cadence)
    {
        using var fixture = new SqliteFixture();
        var settings = CreateSettings(fixture);
        await ConfigureReminderAsync(fixture, settings);
        var mailer = new RecordingMailer { Error = new SmtpException(SmtpStatusCode.MailboxBusy, "temporary") };
        var job = new EmailReminderJob(fixture.Database, settings, mailer, NullLogger<EmailReminderJob>.Instance);

        await job.RunAsync(Start, CancellationToken.None);
        await job.RunAsync(Start, CancellationToken.None);
        await job.RunAsync(Start.AddHours(cadence), CancellationToken.None);
        await job.RunAsync(Start.AddHours(cadence * 2), CancellationToken.None);
        await job.RunAsync(Start.AddHours(cadence * 3), CancellationToken.None);

        Assert.Equal(3, mailer.Attempts);
    }

    [Fact]
    public async Task RetryExpiresThirtySixHoursAfterSendTime()
    {
        using var fixture = new SqliteFixture();
        var settings = CreateSettings(fixture);
        await ConfigureReminderAsync(fixture, settings);
        var mailer = new RecordingMailer { Error = new SmtpException(SmtpStatusCode.MailboxBusy, "temporary") };
        var job = new EmailReminderJob(fixture.Database, settings, mailer, NullLogger<EmailReminderJob>.Instance);

        await job.RunAsync(Start.AddHours(11), CancellationToken.None);
        await job.RunAsync(Start.AddHours(35), CancellationToken.None);
        await job.RunAsync(Start.AddHours(36), CancellationToken.None);

        Assert.Equal(2, mailer.Attempts);
    }

    [Fact]
    public async Task ConcurrentTriggersDoNotDuplicateLateDelivery()
    {
        using var fixture = new SqliteFixture();
        var settings = CreateSettings(fixture);
        await ConfigureReminderAsync(fixture, settings);
        var mailer = new RecordingMailer { Pause = true };
        var job = new EmailReminderJob(fixture.Database, settings, mailer, NullLogger<EmailReminderJob>.Instance);

        var first = job.RunAsync(Start.AddHours(6), CancellationToken.None);
        try
        {
            await mailer.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal("Skipped", (await job.RunAsync(Start.AddHours(6), CancellationToken.None)).Status);
            Assert.Equal(1, mailer.Attempts);
        }
        finally
        {
            mailer.Release.TrySetResult();
        }
        Assert.Equal("Succeeded", (await first).Status);
    }

    [Theory]
    [InlineData("single", "Failed", 1)]
    [InlineData("multiple", "Failed", 1)]
    [InlineData("transient", "Retry", 2)]
    public async Task RecipientFailuresAreNotRetried(string failure, string expectedState, int expectedAttempts)
    {
        using var fixture = new SqliteFixture();
        var settings = CreateSettings(fixture);
        var activity = await ConfigureReminderAsync(fixture, settings);
        var recipientError = new SmtpFailedRecipientException(SmtpStatusCode.MailboxBusy, "rejected@example.test");
        var mailer = new RecordingMailer
        {
            Error = failure switch
            {
                "single" => recipientError,
                "multiple" => new SmtpFailedRecipientsException("Recipients rejected", [recipientError]),
                _ => new SmtpException(SmtpStatusCode.MailboxBusy, "temporary")
            }
        };
        var job = new EmailReminderJob(fixture.Database, settings, mailer, NullLogger<EmailReminderJob>.Instance);

        Assert.Equal("Failed", (await job.RunAsync(Start, CancellationToken.None)).Status);
        var reminder = Assert.Single(await settings.ListAsync(activity.Id, CancellationToken.None));
        Assert.Equal(expectedState, reminder.Delivery!.State);
        mailer.Error = null;
        await job.RunAsync(Start.AddHours(1), CancellationToken.None);
        Assert.Equal(expectedAttempts, mailer.Attempts);
    }

    [Theory]
    [InlineData("rescheduled", 1)]
    [InlineData("unscheduled", 1)]
    [InlineData("completed", 1)]
    [InlineData("unchanged", 2)]
    public async Task DueDateIsRecheckedBeforeClaimingEachReminder(string change, int expectedAttempts)
    {
        using var fixture = new SqliteFixture();
        var settings = CreateSettings(fixture);
        var activity = await ConfigureReminderAsync(fixture, settings);
        await settings.SaveAsync(activity.Id, null, new(0, 8, "America/Chicago"), CancellationToken.None);
        var mailer = new RecordingMailer { Pause = true };
        var job = new EmailReminderJob(fixture.Database, settings, mailer, NullLogger<EmailReminderJob>.Instance);

        var running = job.RunAsync(Start, CancellationToken.None);
        try
        {
            await mailer.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            if (change == "rescheduled")
            {
                await fixture.Activities.UpdateAsync(activity.Id, new("Activity", null, new(1, "months", "2026-12-06")));
            }
            else if (change == "unscheduled")
            {
                await fixture.Activities.UpdateAsync(activity.Id, new("Activity", null));
            }
            else if (change == "completed")
            {
                await fixture.Entries.CreateAsync(new(activity.Id, "2026-12-05", null));
            }
        }
        finally
        {
            mailer.Release.TrySetResult();
        }

        Assert.Equal("Succeeded", (await running).Status);
        Assert.Equal(expectedAttempts, mailer.Attempts);
        var reminders = await settings.ListAsync(activity.Id, CancellationToken.None);
        Assert.Equal(expectedAttempts == 2 ? "Sent" : null, reminders[1].Delivery?.State);
    }

    private static ReminderSettingsService CreateSettings(SqliteFixture fixture)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["EmailReminders:Enabled"] = "true",
            ["EmailReminders:EncryptionKey"] = Convert.ToBase64String(new byte[32])
        }).Build();
        return new ReminderSettingsService(fixture.Database, configuration);
    }

    private static async Task<Activity> ConfigureReminderAsync(SqliteFixture fixture, ReminderSettingsService settings)
    {
        var activity = await fixture.Activities.CreateAsync(new("Activity", null, new(1, "months", "2026-12-05")));
        await settings.SaveSmtpAsync(new("smtp-user", "sender@example.test", "first@example.test, rejected@example.test",
            "test-secret", Server: "mail.example.test"), CancellationToken.None);
        await settings.SaveAsync(activity.Id, null, new(0, 9, "America/New_York"), CancellationToken.None);
        return activity;
    }

    private sealed class TestLifetime(CancellationTokenSource stopping) : IHostApplicationLifetime
    {
        public CancellationToken ApplicationStarted => CancellationToken.None;
        public CancellationToken ApplicationStopping => stopping.Token;
        public CancellationToken ApplicationStopped => CancellationToken.None;

        public void StopApplication() => stopping.Cancel();
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class RecordingMailer : IReminderMailer
    {
        public SmtpException? Error { get; set; }
        public bool Pause { get; init; }
        public int Attempts { get; private set; }
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task SendAsync(string server, string username, string secret, string sender, string recipient, string html,
            int port, CancellationToken cancellationToken)
        {
            Attempts++;
            Entered.TrySetResult();
            if (Pause)
            {
                await Release.Task.WaitAsync(cancellationToken);
            }
            if (Error is not null)
            {
                throw Error;
            }
        }
    }
}