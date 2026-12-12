using System.Globalization;
using System.Net;
using System.Net.Mail;
using Eklee.HomeMaintenance.Models;

namespace Eklee.HomeMaintenance.Services;

public sealed class EmailReminderJob(SqliteDatabase database, ReminderSettingsService settings, IReminderMailer mailer,
    ILogger<EmailReminderJob> logger) : IJobHandler
{
    public string Name => "Email reminders";

    public async Task<JobOutcome> RunAsync(DateTimeOffset started, CancellationToken cancellationToken)
    {
        var credentials = await database.ExecuteAsync(connection => settings.ReadCredentialsAsync(connection, null, cancellationToken),
            cancellationToken);
        if (credentials is null)
        {
            return new("Skipped", "SMTP is not configured.");
        }
        var hour = new DateTimeOffset(started.UtcDateTime.Date.AddHours(started.UtcDateTime.Hour), TimeSpan.Zero);
        var template = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Templates", "Reminder.html"), cancellationToken);
        var delivered = 0;
        var failed = 0;
        var cursor = 0L;
        while (true)
        {
            var candidates = await ReadBatchAsync(cursor, cancellationToken);
            if (candidates.Count == 0)
            {
                break;
            }
            foreach (var candidate in candidates)
            {
                cancellationToken.ThrowIfCancellationRequested();
                cursor = candidate.Id;
                if (!CalendarDate.TryParse(candidate.DueDate, out var dueDate)
                    || ReminderTiming.GetSendTime(dueDate, candidate.DaysBefore, candidate.LocalHour, candidate.Zone) is not { } sendTime
                    || hour < sendTime || hour - sendTime >= TimeSpan.FromHours(36))
                {
                    continue;
                }
                var html = string.Format(CultureInfo.InvariantCulture, template, WebUtility.HtmlEncode(candidate.Name),
                    WebUtility.HtmlEncode(candidate.DueDate));
                if (!await ClaimAsync(candidate, hour, sendTime, cancellationToken))
                {
                    continue;
                }
                string state;
                try
                {
                    await mailer.SendAsync(credentials.Settings.Server, credentials.Settings.Username, credentials.Secret, credentials.Settings.Sender,
                        credentials.Settings.Recipient, html, credentials.Settings.Port, cancellationToken);
                    state = "Sent";
                    delivered++;
                }
                catch (Exception exception)
                {
                    var status = (exception as SmtpException)?.StatusCode;
                    state = exception is not SmtpFailedRecipientException
                        && status is SmtpStatusCode.ServiceNotAvailable or SmtpStatusCode.MailboxBusy
                            or SmtpStatusCode.LocalErrorInProcessing or SmtpStatusCode.InsufficientStorage ? "Retry" : "Failed";
                    var errorDetails = exception.ToString();
                    var sensitiveValues = new[] { credentials.Secret, credentials.Settings.Username,
                        credentials.Settings.Sender, credentials.Settings.Recipient, credentials.Settings.Server }
                        .Concat(credentials.Settings.Recipient.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                        .Where(value => !string.IsNullOrEmpty(value)).OrderByDescending(value => value.Length);
                    foreach (var value in sensitiveValues)
                    {
                        errorDetails = errorDetails.Replace(value, "[REDACTED]", StringComparison.OrdinalIgnoreCase);
                    }
                    logger.LogWarning("Reminder {ReminderId} delivery failed ({FailureType}, SMTP status {StatusCode}). Details: {ErrorDetails}",
                        candidate.Id, exception.GetType().Name, (int?)status, errorDetails);
                    failed++;
                }
                await FinishAsync(candidate, state);
                cancellationToken.ThrowIfCancellationRequested();
            }
        }
        return failed > 0 ? new("Failed", $"Delivered {delivered}; {failed} delivery attempts failed.")
            : delivered > 0 ? new("Succeeded", $"Delivered {delivered} reminders.")
            : new("Skipped", "No reminders were ready to send.");
    }

    private Task<List<Candidate>> ReadBatchAsync(long cursor, CancellationToken cancellationToken) =>
        database.ExecuteAsync(async connection =>
        {
            using var command = SqliteDatabase.Command(connection, null, """
                SELECT r.Id, r.DaysBefore, r.LocalHour, r.TimeZone, a.Name, a.ScheduleInterval, a.ScheduleUnit, a.FirstDueDate,
                    (SELECT MaintenanceDate FROM MaintenanceEntries WHERE ActivityId = a.Id ORDER BY MaintenanceDate DESC, Id DESC LIMIT 1)
                FROM ActivityReminders r JOIN Activities a ON a.Id = r.ActivityId
                WHERE r.Id > $cursor AND a.IsArchived = 0 AND a.ScheduleInterval IS NOT NULL
                ORDER BY r.Id LIMIT 100;
                """, ("$cursor", cursor));
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            var candidates = new List<Candidate>();
            while (await reader.ReadAsync(cancellationToken))
            {
                var schedule = new ActivitySchedule(reader.GetInt32(5), reader.GetString(6), reader.GetString(7));
                var dueDate = ActivityService.NextDueDate(schedule, reader.IsDBNull(8) ? null : reader.GetString(8));
                candidates.Add(new(reader.GetInt64(0), reader.GetInt32(1), reader.GetInt32(2), reader.GetString(3), reader.GetString(4), dueDate));
            }
            return candidates;
        }, cancellationToken);

    private Task<bool> ClaimAsync(Candidate candidate, DateTimeOffset hour, DateTimeOffset sendTime, CancellationToken cancellationToken) =>
        database.ExecuteAsync(async connection =>
        {
            using var transaction = connection.BeginTransaction(deferred: false);
            using (var current = SqliteDatabase.Command(connection, transaction, """
                SELECT a.ScheduleInterval, a.ScheduleUnit, a.FirstDueDate,
                    (SELECT MaintenanceDate FROM MaintenanceEntries WHERE ActivityId = a.Id ORDER BY MaintenanceDate DESC, Id DESC LIMIT 1)
                FROM ActivityReminders r JOIN Activities a ON a.Id = r.ActivityId
                WHERE r.Id = $id AND a.IsArchived = 0 AND a.ScheduleInterval IS NOT NULL;
                """, ("$id", candidate.Id)))
            await using (var reader = await current.ExecuteReaderAsync(cancellationToken))
            {
                if (!await reader.ReadAsync(cancellationToken))
                {
                    return false;
                }
                var schedule = new ActivitySchedule(reader.GetInt32(0), reader.GetString(1), reader.GetString(2));
                var dueDate = ActivityService.NextDueDate(schedule, reader.IsDBNull(3) ? null : reader.GetString(3));
                if (dueDate != candidate.DueDate)
                {
                    return false;
                }
            }
            using var command = SqliteDatabase.Command(connection, transaction, """
                INSERT INTO ReminderDeliveries (ReminderId, DueDate, Attempt, AttemptHour, State)
                SELECT $id, $date, 1, $hour, 'Claimed' FROM ActivityReminders
                WHERE Id = $id AND DaysBefore = $days AND LocalHour = $localHour AND TimeZone = $zone
                    AND EXISTS (SELECT 1 FROM Activities WHERE Id = ActivityReminders.ActivityId AND IsArchived = 0)
                    AND ($first OR EXISTS (SELECT 1 FROM ReminderDeliveries WHERE ReminderId = $id AND DueDate = $date))
                    AND ((Recurring = 1 AND RearmedDueDate = $date)
                        OR NOT EXISTS (SELECT 1 FROM ReminderDeliveries WHERE ReminderId = $id
                            AND (State = 'Sent' OR (ActivityReminders.Recurring = 0 AND State = 'Claimed')))
                        OR (Recurring = 1 AND EXISTS (SELECT 1 FROM ReminderDeliveries WHERE ReminderId = $id AND DueDate = $date)))
                ON CONFLICT (ReminderId, DueDate) DO UPDATE SET Attempt = Attempt + 1,
                    AttemptHour = excluded.AttemptHour, State = 'Claimed'
                WHERE State = 'Retry' AND Attempt < 3 AND AttemptHour < excluded.AttemptHour;
                """, ("$id", candidate.Id), ("$date", candidate.DueDate), ("$hour", JobsService.Stamp(hour)),
                ("$first", hour - sendTime < TimeSpan.FromHours(12)), ("$days", candidate.DaysBefore), ("$localHour", candidate.LocalHour), ("$zone", candidate.Zone));
            var claimed = await command.ExecuteNonQueryAsync(cancellationToken) > 0;
            transaction.Commit();
            return claimed;
        }, cancellationToken);

    private async Task FinishAsync(Candidate candidate, string state)
    {
        using var cleanup = new CancellationTokenSource(JobsService.CleanupTimeout);
        await database.ExecuteAsync(async connection =>
        {
            using var command = SqliteDatabase.Command(connection, null, """
                UPDATE ReminderDeliveries SET State = $state WHERE ReminderId = $id AND DueDate = $date;
                """, ("$state", state), ("$id", candidate.Id), ("$date", candidate.DueDate));
            return await command.ExecuteNonQueryAsync(cleanup.Token);
        }, cleanup.Token);
    }

    private sealed record Candidate(long Id, int DaysBefore, int LocalHour, string Zone, string Name, string? DueDate);
}