using System.Net;
using System.Net.Http.Json;
using System.Net.Mail;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Channels;
using Eklee.HomeMaintenance.Models;
using Eklee.HomeMaintenance.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Eklee.HomeMaintenance.Tests;

public sealed class JobsContractTests
{
    private const string Scheduled = "/api/jobs/scheduled";
    private const string Manual = "/api/jobs/trigger";
    private const string History = "/api/jobs/executions";
    private const string SchedulerSettings = "/api/jobs/scheduler";
    private const string Backups = "/api/database/backups";
    private const string Scheduler = "78399be3-5c64-4604-9b53-e029506275a6";

    [Fact]
    public async Task SchedulerAndAdminUseSeparatePoliciesAndShareSkippedHistory()
    {
        var mailer = new RecordingMailer();
        using var factory = Factory(mailer, new Clock());
        using var admin = factory.AuthorizedClient();
        using var scheduler = factory.AuthorizedClient(factory.Token(SchedulerClaims()));
        using var invalid = factory.AuthorizedClient(factory.Token(SchedulerClaims("Other.Role")));
        using var delegatedScheduler = factory.AuthorizedClient(factory.Token([.. SchedulerClaims(), new("scp", ApiFactory.Scope)]));
        using var anonymous = factory.CreateClient();
        using var member = factory.AuthorizedClient(factory.Token([new("tid", ApiFactory.Tenant),
            new("oid", Guid.NewGuid().ToString()), new("scp", ApiFactory.Scope)]));
        await member.PostAsync("/api/access/requests", null);
        var request = Assert.Single((await admin.GetFromJsonAsync<PagedResult<AccessRequest>>("/api/access/requests"))!.Items);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsync($"/api/access/requests/{request.Id}/approve", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsync(Scheduled, null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PutAsJsonAsync(SchedulerSettings, new { enabled = true })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PostAsync(Scheduled, null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await invalid.PostAsync(Scheduled, null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await delegatedScheduler.PostAsync(Scheduled, null)).StatusCode);
        foreach (var denied in new[] { scheduler, member })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await denied.GetAsync(History)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await denied.PostAsync(Manual, null)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await denied.GetAsync(SchedulerSettings)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await denied.PutAsJsonAsync(SchedulerSettings, new { enabled = true })).StatusCode);
        }
        Assert.Equal(HttpStatusCode.Forbidden, (await scheduler.GetAsync("/api/activities")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await scheduler.GetAsync("/api/reminders/smtp")).StatusCode);
        Assert.Equal("Scheduled", (await RunAsync(scheduler, Scheduled)).Trigger);
        Assert.Equal("Manual", (await RunAsync(admin, Manual)).Trigger);
        var page = (await admin.GetFromJsonAsync<PagedResult<JobExecution>>(History + "?pageSize=1"))!;
        Assert.Equal(2, page.TotalCount);
        Assert.Equal("Manual", Assert.Single(page.Items).Trigger);
        Assert.Equal("Skipped", Assert.Single(page.Items).Status);
        Assert.Empty(mailer.Bodies);
    }

    [Theory]
    [InlineData(1, "minutes")]
    [InlineData(720, "minutes")]
    [InlineData(1, "hours")]
    [InlineData(12, "hours")]
    public async Task SchedulerAcceptsCadenceBoundsAndToggleOnlyPreservesCadence(int interval, string unit)
    {
        using var factory = Factory(new RecordingMailer(), new Clock());
        using var admin = factory.AuthorizedClient();
        using var save = await admin.PutAsJsonAsync(SchedulerSettings, new { enabled = true, interval, unit });
        Assert.Equal(HttpStatusCode.OK, save.StatusCode);
        await SetSchedulerAsync(admin, false);
        Assert.Equal(new ReminderSchedulerStatus(false, interval, unit), await admin.GetFromJsonAsync<ReminderSchedulerStatus>(SchedulerSettings));
    }

    [Theory]
    [InlineData("0", "minutes")]
    [InlineData("721", "minutes")]
    [InlineData("0", "hours")]
    [InlineData("13", "hours")]
    [InlineData("1.5", "minutes", HttpStatusCode.BadRequest)]
    [InlineData("2", "days")]
    [InlineData("2", null)]
    [InlineData("null", "hours")]
    public async Task SchedulerRejectsInvalidCadenceWithoutChangingSettings(string rawInterval, string? unit,
        HttpStatusCode expected = HttpStatusCode.UnprocessableEntity)
    {
        using var factory = Factory(new RecordingMailer(), new Clock());
        using var admin = factory.AuthorizedClient();
        using var save = await admin.PutAsJsonAsync(SchedulerSettings, new { enabled = true, interval = 3, unit = "hours" });
        Assert.Equal(HttpStatusCode.OK, save.StatusCode);

        using var invalid = await admin.PutAsJsonAsync(SchedulerSettings,
            new { enabled = false, interval = JsonSerializer.Deserialize<JsonElement>(rawInterval), unit });
        Assert.Equal(expected, invalid.StatusCode);
        Assert.Equal(new ReminderSchedulerStatus(true, 3, "hours"), await admin.GetFromJsonAsync<ReminderSchedulerStatus>(SchedulerSettings));
    }


    [Fact]
    public async Task SchedulerSettingsDefaultAndSurviveReopeningDatabase()
    {
        using var factory = Factory(new RecordingMailer(), new Clock());
        using var admin = factory.AuthorizedClient();
        var defaults = await admin.GetFromJsonAsync<JsonElement>(SchedulerSettings);
        Assert.False(defaults.GetProperty("enabled").GetBoolean());
        Assert.Equal(5, defaults.GetProperty("interval").GetInt32());
        Assert.Equal("minutes", defaults.GetProperty("unit").GetString());
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await admin.PutAsJsonAsync(SchedulerSettings, new { })).StatusCode);
        using var save = await admin.PutAsJsonAsync(SchedulerSettings, new { enabled = true, interval = 2, unit = "hours" });
        Assert.Equal(HttpStatusCode.OK, save.StatusCode);
        using var invalid = await admin.PutAsJsonAsync(SchedulerSettings, new { enabled = false, interval = 13, unit = "hours" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, invalid.StatusCode);

        using var restarted = new ApiFactory(overrides: new()
        {
            ["EmailReminders:Enabled"] = "true",
            ["ConnectionStrings:HomeMaintenance"] = factory.Storage.ConnectionString
        });
        using var restartedAdmin = restarted.AuthorizedClient();
        var persisted = await restartedAdmin.GetFromJsonAsync<JsonElement>(SchedulerSettings);
        Assert.True(persisted.GetProperty("enabled").GetBoolean());
        Assert.Equal(2, persisted.GetProperty("interval").GetInt32());
        Assert.Equal("hours", persisted.GetProperty("unit").GetString());
    }

    [Fact]
    public async Task HostedSchedulerReplacesPeriodicTimerWhenCadenceChanges()
    {
        var clock = new SchedulerClock();
        using var factory = Factory(new RecordingMailer(), clock);
        using var admin = factory.AuthorizedClient();
        var original = await clock.NextTimerAsync();
        Assert.Equal(TimeSpan.FromMinutes(5), original.DueTime);

        using var save = await admin.PutAsJsonAsync(SchedulerSettings, new { enabled = false, interval = 2, unit = "hours" });
        Assert.Equal(HttpStatusCode.OK, save.StatusCode);
        var replacement = await clock.NextTimerAsync();
        Assert.True(original.Disposed);
        Assert.Equal(TimeSpan.FromHours(2), replacement.DueTime);
        Assert.Equal(replacement.DueTime, replacement.Period);
    }

    [Fact]
    public async Task HostedSchedulerReloadsCadenceAfterOnlineRestore()
    {
        var clock = new SchedulerClock();
        using var factory = Factory(new RecordingMailer(), clock, backupStore: new DatabaseBackupServiceTests.FakeBackupStore());
        using var admin = factory.AuthorizedClient();
        await clock.NextTimerAsync();
        using var created = await admin.PostAsync(Backups, null);
        Assert.Equal(HttpStatusCode.NoContent, created.StatusCode);
        var backup = Assert.Single((await admin.GetFromJsonAsync<DatabaseBackupSummary[]>(Backups))!);

        using var saved = await admin.PutAsJsonAsync(SchedulerSettings, new { enabled = true, interval = 12, unit = "hours" });
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        var previousTimer = await clock.NextTimerAsync();
        Assert.Equal(TimeSpan.FromHours(12), previousTimer.Period);

        using var restored = await admin.PostAsync($"{Backups}/{backup.Id}/restore", null);
        Assert.Equal(HttpStatusCode.NoContent, restored.StatusCode);
        var restoredTimer = await clock.NextTimerAsync();
        Assert.True(previousTimer.Disposed);
        Assert.Equal(TimeSpan.FromMinutes(5), restoredTimer.Period);
    }

    [Fact]
    public async Task HostedSchedulerRetriesCadenceAfterPersistenceRecovers()
    {
        var clock = new SchedulerClock();
        using var factory = Factory(new RecordingMailer(), clock);
        await using var connection = await factory.Storage.OpenAsync();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO ReminderScheduler (Id, Enabled, Interval, Unit) VALUES (1, 1, 12, 'hours')
                ON CONFLICT (Id) DO UPDATE SET Enabled = 1, Interval = 12, Unit = 'hours';
            ALTER TABLE ReminderScheduler RENAME COLUMN Interval TO UnavailableInterval;
            """;
        await command.ExecuteNonQueryAsync();

        using var admin = factory.AuthorizedClient();
        var retryTimer = await clock.NextTimerAsync();
        Assert.Equal(TimeSpan.FromMinutes(5), retryTimer.Period);

        command.CommandText = "ALTER TABLE ReminderScheduler RENAME COLUMN UnavailableInterval TO Interval;";
        await command.ExecuteNonQueryAsync();
        retryTimer.Tick();

        var recoveredTimer = await clock.NextTimerAsync();
        Assert.True(retryTimer.Disposed);
        Assert.Equal(TimeSpan.FromHours(12), recoveredTimer.Period);
        Assert.Empty((await admin.GetFromJsonAsync<PagedResult<JobExecution>>(History))!.Items);
    }

    [Fact]
    public async Task HostedSchedulerPreservesFirstDeliveryAtMaximumCadenceAfterSlowRun()
    {
        var mailer = new RecordingMailer { Pause = true };
        var clock = new SchedulerClock { Now = new(2026, 12, 5, 2, 59, 0, TimeSpan.Zero) };
        using var factory = Factory(mailer, clock);
        using var admin = factory.AuthorizedClient();
        var activity = await ConfigureDueReminderAsync(factory, admin);
        Assert.Equal(HttpStatusCode.Created, (await admin.PostAsJsonAsync($"/api/activities/{activity.Id}/reminders",
            new ActivityReminderRequest(0, 10, "America/New_York"))).StatusCode);
        await clock.NextTimerAsync();
        using var save = await admin.PutAsJsonAsync(SchedulerSettings, new { enabled = true, interval = 12, unit = "hours" });
        Assert.Equal(HttpStatusCode.OK, save.StatusCode);
        var timer = await clock.NextTimerAsync();
        Assert.Equal(TimeSpan.FromHours(12), timer.DueTime);
        Assert.Equal(timer.DueTime, timer.Period);

        try
        {
            clock.Now = clock.Now.AddHours(12);
            timer.Tick();
            await mailer.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            clock.Now = clock.Now.AddMinutes(2);
            mailer.Release.TrySetResult();
            clock.Now = clock.Now.AddHours(12).AddMinutes(-2);
            timer.Tick();
            await mailer.SecondDelivery.Task.WaitAsync(TimeSpan.FromSeconds(10));
        }
        finally
        {
            mailer.Release.TrySetResult();
        }
    }

    [Fact]
    public async Task HostedSchedulerUsesScheduledHistoryAndAllowsHandoffWithoutDuplicateDelivery()
    {
        var mailer = new RecordingMailer { Pause = true };
        var clock = new SchedulerClock();
        using var factory = Factory(mailer, clock);
        using var admin = factory.AuthorizedClient();
        using var external = factory.AuthorizedClient(factory.Token(SchedulerClaims()));
        await ConfigureDueReminderAsync(factory, admin);
        await SetSchedulerAsync(admin, true);
        Assert.Equal(HttpStatusCode.Conflict, (await external.PostAsync(Scheduled, null)).StatusCode);

        var timer = await clock.NextTimerAsync();
        var worker = Assert.Single(factory.Services.GetServices<IHostedService>(), service => service is BackgroundService);
        timer.Tick();
        try
        {
            await mailer.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            var history = (await admin.GetFromJsonAsync<PagedResult<JobExecution>>(History))!;
            Assert.Equal("Scheduled", Assert.Single(history.Items).Trigger);
            await SetSchedulerAsync(admin, false);
            Assert.Equal(HttpStatusCode.Conflict, (await external.PostAsync(Scheduled, null)).StatusCode);
            Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync(Manual, null)).StatusCode);
        }
        finally
        {
            mailer.Release.TrySetResult();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await worker.StopAsync(timeout.Token);
        }

        using var scope = factory.Services.CreateScope();
        Assert.Empty(await scope.ServiceProvider.GetRequiredService<JobsService>().RunInContainerAsync());
        var completed = Assert.Single((await admin.GetFromJsonAsync<PagedResult<JobExecution>>(History))!.Items);
        Assert.Equal("Succeeded", completed.Status);
        Assert.Equal("Skipped", (await RunAsync(external, Scheduled)).Status);
        Assert.Equal("Manual", (await RunAsync(admin, Manual)).Trigger);
        Assert.Single(mailer.Bodies);
    }

    [Theory]
    [InlineData("tid", ApiFactory.User, false)]
    [InlineData("tid", null, false)]
    [InlineData("tid", ApiFactory.Tenant, true)]
    [InlineData("oid", ApiFactory.User, false)]
    [InlineData("oid", null, false)]
    [InlineData("oid", Scheduler, true)]
    public async Task SchedulerRejectsIncorrectMissingOrDuplicateIdentityClaim(string claimType, string? claimValue, bool duplicate)
    {
        using var factory = Factory(new RecordingMailer(), new Clock());
        var claims = SchedulerClaims().Where(claim => duplicate || claim.Type != claimType).ToList();
        if (claimValue is not null)
        {
            claims.Add(new Claim(claimType, claimValue));
        }

        using var client = factory.AuthorizedClient(factory.Token(claims));
        using var response = await client.PostAsync(Scheduled, null);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("not-a-guid")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    [InlineData(ApiFactory.User)]
    public async Task SchedulerRejectsMissingOrInvalidObjectIdConfiguration(string? schedulerObjectId)
    {
        using var factory = Factory(new RecordingMailer(), new Clock(), schedulerObjectId: schedulerObjectId);
        var claims = SchedulerClaims(objectId: schedulerObjectId == ApiFactory.User ? ApiFactory.User : Scheduler);
        using var client = factory.AuthorizedClient(factory.Token(claims));
        using var response = await client.PostAsync(Scheduled, null);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task OverlappingTriggersClaimOneDeliveryAndEscapeActivityName()
    {
        var mailer = new RecordingMailer { Pause = true };
        using var factory = Factory(mailer, new Clock());
        using var admin = factory.AuthorizedClient();
        using var scheduler = factory.AuthorizedClient(factory.Token(SchedulerClaims()));
        var activity = await ConfigureDueReminderAsync(factory, admin);
        var started = RunAsync(admin, Manual);
        try
        {
            await mailer.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            var remindersPath = $"/api/activities/{activity.Id}/reminders";
            var reminder = Assert.Single((await admin.GetFromJsonAsync<ActivityReminder[]>(remindersPath))!);
            Assert.Equal("Claimed", reminder.Delivery!.State);
            Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsJsonAsync($"{remindersPath}/{reminder.Id}",
                new ActivityReminderRequest(0, 10, "America/New_York"))).StatusCode);
            Assert.Equal(HttpStatusCode.Conflict, (await scheduler.PostAsync(Scheduled, null)).StatusCode);
        }
        finally
        {
            mailer.Release.TrySetResult();
        }
        Assert.Equal("Succeeded", (await started).Status);
        var html = Assert.Single(mailer.Bodies);
        Assert.Contains("&lt;inspect&gt;", html);
        Assert.Contains("2026-12-05", html);
        Assert.Equal("Skipped", (await RunAsync(admin, Manual)).Status);
    }

    [Fact]
    public async Task DeliveryAttemptIsVisibleAndLocksReminderEdits()
    {
        var mailer = new RecordingMailer { Error = new SmtpException(SmtpStatusCode.MailboxBusy, "temporary") };
        var clock = new Clock();
        using var factory = Factory(mailer, clock);
        using var client = factory.AuthorizedClient();
        var activity = await ConfigureDueReminderAsync(factory, client);
        var path = $"/api/activities/{activity.Id}/reminders";
        var reminder = Assert.Single((await client.GetFromJsonAsync<ActivityReminder[]>(path))!);
        Assert.Null(reminder.Delivery);
        Assert.Equal("Failed", (await RunAsync(client, Manual)).Status);
        reminder = Assert.Single((await client.GetFromJsonAsync<ActivityReminder[]>(path))!);
        Assert.Equal(new ReminderDelivery("2026-12-05", "Retry", "2026-12-05T14:00:00.0000000+00:00"), reminder.Delivery);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PutAsJsonAsync($"{path}/{reminder.Id}",
            new ActivityReminderRequest(0, 10, "America/New_York"))).StatusCode);
        mailer.Error = null;
        clock.Now = clock.Now.AddHours(1);
        Assert.Equal("Succeeded", (await RunAsync(client, Manual)).Status);
        Assert.Equal("Sent", (await client.GetFromJsonAsync<ActivityReminder>($"{path}/{reminder.Id}"))!.Delivery!.State);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PutAsJsonAsync($"{path}/{reminder.Id}",
            new ActivityReminderRequest(0, 10, "America/New_York"))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"{path}/{reminder.Id}")).StatusCode);
    }

    [Fact]
    public async Task ActivityArchivedAfterBatchReadDoesNotSendUnclaimedReminder()
    {
        var mailer = new RecordingMailer { Pause = true };
        using var factory = Factory(mailer, new Clock());
        using var admin = factory.AuthorizedClient();
        var activity = await ConfigureDueReminderAsync(factory, admin);
        Assert.Equal(HttpStatusCode.Created, (await admin.PostAsJsonAsync($"/api/activities/{activity.Id}/reminders",
            new ActivityReminderRequest(0, 8, "America/Chicago"))).StatusCode);

        var started = RunAsync(admin, Manual);
        try
        {
            await mailer.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await factory.Storage.Activities.ArchiveAsync(activity.Id);
        }
        finally
        {
            mailer.Release.TrySetResult();
        }

        Assert.Equal("Succeeded", (await started).Status);
        Assert.Single(mailer.Bodies);
    }

    [Fact]
    public async Task TransientRejectionsRetryInTheNextHourAndHistoryIsSanitized()
    {
        var clock = new Clock();
        var mailer = new RecordingMailer { Error = new SmtpException(SmtpStatusCode.MailboxBusy, "private provider response") };
        using var factory = Factory(mailer, clock);
        using var client = factory.AuthorizedClient();
        await ConfigureDueReminderAsync(factory, client);
        Assert.Equal("Failed", (await RunAsync(client, Manual)).Status);
        Assert.DoesNotContain("private provider response", await client.GetStringAsync(History));
        Assert.Equal("Skipped", (await RunAsync(client, Manual)).Status);
        mailer.Error = null;
        clock.Now = clock.Now.AddHours(1);
        Assert.Equal("Succeeded", (await RunAsync(client, Manual)).Status);
        Assert.Equal(2, mailer.Bodies.Count);
    }

    [Fact]
    public async Task DeliveryFailureLogsRedactedExceptionDetailsWithoutExposingThemInHistory()
    {
        var logger = new RecordingLogger();
        var mailer = new RecordingMailer
        {
            Error = new SmtpException("Delivery failed for RECEIVE@example.test and another@example.test",
                new IOException("Connection closed at mail.example.test; smtp-user fake-password send@example.test"))
        };
        using var factory = Factory(mailer, new Clock(), logger);
        using var client = factory.AuthorizedClient();
        await ConfigureDueReminderAsync(factory, client);
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync("/api/reminders/smtp",
            new SmtpSettingsRequest("smtp-user", "send@example.test", "receive@example.test, another@example.test",
                Secret: null, Server: "mail.example.test"))).StatusCode);

        var result = await RunAsync(client, Manual);

        Assert.Equal("Failed", result.Status);
        Assert.Equal("Delivered 0; 1 delivery attempts failed.", result.Outcome);
        Assert.Equal(LogLevel.Warning, logger.Level);
        Assert.Null(logger.Exception);
        Assert.Contains("SmtpException, SMTP status -1", logger.Message);
        Assert.Contains("Delivery failed", logger.Message);
        Assert.Contains("System.IO.IOException: Connection closed", logger.Message);
        Assert.Contains(nameof(RecordingMailer.SendAsync), logger.Message);
        Assert.Contains("[REDACTED]", logger.Message);
        foreach (var value in new[] { "smtp-user", "fake-password", "send@example.test", "receive@example.test",
            "another@example.test", "mail.example.test" })
        {
            Assert.DoesNotContain(value, logger.Message, StringComparison.OrdinalIgnoreCase);
        }
        Assert.DoesNotContain("Connection closed", await client.GetStringAsync(History));
    }

    private static Claim[] SchedulerClaims(string role = "Jobs.Invoke", string objectId = Scheduler) =>
        [new("tid", ApiFactory.Tenant), new("oid", objectId), new("roles", role)];

    private static ApiFactory Factory(RecordingMailer mailer, Clock clock, RecordingLogger? logger = null,
        string? schedulerObjectId = Scheduler, IDatabaseBackupStore? backupStore = null) => new(customize: services =>
    {
        services.AddSingleton<IReminderMailer>(mailer);
        services.AddSingleton<TimeProvider>(clock);
        if (backupStore is not null)
        {
            services.AddSingleton(backupStore);
        }
        if (logger is not null)
        {
            services.AddSingleton<ILogger<EmailReminderJob>>(logger);
        }
    }, overrides: new()
    {
        ["EmailReminders:Enabled"] = "true",
        ["EmailReminders:EncryptionKey"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
        ["EmailReminders:SchedulerObjectId"] = schedulerObjectId
    });

    private static async Task<Activity> ConfigureDueReminderAsync(ApiFactory factory, HttpClient admin)
    {
        var activity = await factory.Storage.Activities.CreateAsync(new("<inspect>", null, new(1, "months", "2026-12-05")));
        Assert.Equal(HttpStatusCode.OK, (await admin.PutAsJsonAsync("/api/reminders/smtp",
            new SmtpSettingsRequest("smtp-user", "send@example.test", "receive@example.test", "fake-password", Server: "mail.example.test"))).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await admin.PostAsJsonAsync($"/api/activities/{activity.Id}/reminders",
            new ActivityReminderRequest(0, 9, "America/New_York"))).StatusCode);
        return activity;
    }

    private static async Task<JobExecution> RunAsync(HttpClient client, string path)
    {
        using var response = await client.PostAsync(path, null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return Assert.Single((await response.Content.ReadFromJsonAsync<JobExecution[]>())!);
    }

    private static async Task SetSchedulerAsync(HttpClient client, bool enabled)
    {
        using var response = await client.PutAsJsonAsync(SchedulerSettings, new ReminderSchedulerRequest(enabled));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(enabled, (await response.Content.ReadFromJsonAsync<ReminderSchedulerStatus>())!.Enabled);
    }

    private class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 5, 14, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class SchedulerClock : Clock
    {
        private readonly Channel<TestTimer> timers = Channel.CreateUnbounded<TestTimer>();

        public async Task<TestTimer> NextTimerAsync() =>
            await timers.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new TestTimer(callback, state, dueTime, period);
            timers.Writer.TryWrite(timer);
            return timer;
        }
    }

    private sealed class TestTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) : ITimer
    {
        public TimeSpan DueTime => dueTime;
        public TimeSpan Period => period;
        public bool Disposed { get; private set; }
        public void Tick() => callback(state);
        public bool Change(TimeSpan dueTime, TimeSpan period) => throw new NotSupportedException();
        public void Dispose() => Disposed = true;
        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }

    private sealed class RecordingLogger : ILogger<EmailReminderJob>
    {
        public LogLevel Level { get; private set; }
        public string Message { get; private set; } = "";
        public Exception? Exception { get; private set; }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state,
            Exception? exception, Func<TState, Exception?, string> formatter)
        {
            Level = logLevel;
            Message = formatter(state, exception);
            Exception = exception;
        }
    }

    private sealed class RecordingMailer : IReminderMailer
    {
        public List<string> Bodies { get; } = [];
        public bool Pause { get; init; }
        public SmtpException? Error { get; set; }
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource SecondDelivery { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task SendAsync(string server, string username, string secret, string sender, string recipient, string html, int port, CancellationToken cancellationToken)
        {
            Bodies.Add(html);
            Entered.TrySetResult();
            if (Bodies.Count == 2)
            {
                SecondDelivery.TrySetResult();
            }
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