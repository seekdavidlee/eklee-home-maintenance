using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using Eklee.HomeMaintenance.Models;
using Microsoft.Data.Sqlite;

namespace Eklee.HomeMaintenance.Services;

public sealed class ReminderSettingsService(SqliteDatabase database, IConfiguration configuration)
{
    private TaskCompletionSource cadenceChanged = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public bool Enabled => configuration.GetValue<bool>("EmailReminders:Enabled");

    internal Task CadenceChanged => Volatile.Read(ref cadenceChanged).Task;

    public void RequireEnabled()
    {
        if (!Enabled)
        {
            throw new ApiException(404, ErrorCode.NOT_FOUND, "Email reminders are disabled.");
        }
    }

    public async Task<ReminderFeatureStatus> GetStatusAsync(CancellationToken cancellationToken)
    {
        return new(Enabled, Enabled && await database.ExecuteAsync(async connection =>
            await ReadCredentialsAsync(connection, null, cancellationToken) is not null, cancellationToken));
    }

    public Task<ReminderSchedulerStatus> GetSchedulerAsync(CancellationToken cancellationToken)
    {
        RequireEnabled();
        return database.ExecuteAsync(async connection =>
        {
            using var command = SqliteDatabase.Command(connection, null, "SELECT Enabled, Interval, Unit FROM ReminderScheduler WHERE Id = 1;");
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            return await reader.ReadAsync(cancellationToken) ? ReadScheduler(reader) : ReminderSchedulerStatus.Default;
        }, cancellationToken);
    }

    public async Task<ReminderSchedulerStatus> SaveSchedulerAsync(ReminderSchedulerRequest request, CancellationToken cancellationToken)
    {
        RequireEnabled();
        var enabled = request.Enabled ?? throw Invalid("Provide an enabled value for automatic scheduling.");
        if ((request.Interval, request.Unit) is not ((null, null) or (>= 1 and <= 720, "minutes") or (>= 1 and <= 12, "hours")))
        {
            throw Invalid("Provide a whole-number interval from 1 to 720 minutes or 1 to 12 hours.");
        }
        var saved = await database.ExecuteAsync(async connection =>
        {
            using var command = SqliteDatabase.Command(connection, null, """
                INSERT INTO ReminderScheduler (Id, Enabled, Interval, Unit)
                VALUES (1, $enabled, COALESCE($interval, $defaultInterval), COALESCE($unit, $defaultUnit))
                ON CONFLICT (Id) DO UPDATE SET Enabled = excluded.Enabled,
                    Interval = COALESCE($interval, Interval), Unit = COALESCE($unit, Unit)
                RETURNING Enabled, Interval, Unit;
                """, ("$enabled", enabled), ("$interval", request.Interval), ("$unit", request.Unit),
                ("$defaultInterval", ReminderSchedulerStatus.Default.Interval), ("$defaultUnit", ReminderSchedulerStatus.Default.Unit));
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            await reader.ReadAsync(cancellationToken);
            return ReadScheduler(reader);
        }, cancellationToken);
        if (request.Interval.HasValue)
        {
            NotifyCadenceChanged();
        }
        return saved;
    }

    internal void NotifyCadenceChanged() =>
        Interlocked.Exchange(ref cadenceChanged, new(TaskCreationOptions.RunContinuationsAsynchronously)).SetResult();

    private static ReminderSchedulerStatus ReadScheduler(SqliteDataReader reader) =>
        new(reader.GetBoolean(0), reader.GetInt32(1), reader.GetString(2));

    public Task<SmtpSettings?> GetSmtpAsync(CancellationToken cancellationToken)
    {
        RequireEnabled();
        return database.ExecuteAsync(async connection =>
        {
            using var command = SqliteDatabase.Command(connection, null, "SELECT Username, Sender, Recipient, Port, Server FROM ReminderSmtp;");
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            return await reader.ReadAsync(cancellationToken) ? new SmtpSettings(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetInt32(3), reader.GetString(4)) : null;
        }, cancellationToken);
    }

    public Task<SmtpSettings> SaveSmtpAsync(SmtpSettingsRequest request, CancellationToken cancellationToken)
    {
        RequireEnabled();
        var username = request.Username?.Trim();
        var server = request.Server?.Trim();
        var recipients = request.Recipient?.Split(',', StringSplitOptions.TrimEntries);
        if (string.IsNullOrEmpty(username) || username.Length > 256 || username.Any(char.IsControl)
            || !IsServer(server)
            || !IsAddress(request.Sender) || request.Recipient is null || request.Recipient.Any(char.IsControl)
            || recipients is not { Length: >= 1 and <= 5 }
            || recipients.Any(recipient => !IsAddress(recipient))
            || request.Port is < 1 or > 65535
            || (request.Secret is not null && (string.IsNullOrWhiteSpace(request.Secret) || request.Secret.Length > 4096)))
        {
            throw Invalid("Provide a valid SMTP server, username, sender, one to five recipients, a port from 1 to 65535, and secret when replacing it.");
        }
        if (GetKey() is not { } key)
        {
            throw new ApiException(503, ErrorCode.SERVICE_UNAVAILABLE, "SMTP secret storage is unavailable.");
        }
        var settings = new SmtpSettings(username, request.Sender!, string.Join(", ", recipients), request.Port, server!);
        return database.ExecuteAsync(async connection =>
        {
            using var transaction = connection.BeginTransaction(deferred: false);
            byte[] secret;
            if (request.Secret is not null)
            {
                secret = Protect(request.Secret, key);
            }
            else
            {
                using var existing = SqliteDatabase.Command(connection, transaction, "SELECT ProtectedSecret FROM ReminderSmtp;");
                if (await existing.ExecuteScalarAsync(cancellationToken) is not byte[] stored || Unprotect(stored, key) is null)
                {
                    throw Invalid("An SMTP secret is required.");
                }
                secret = stored;
            }
            using var command = SqliteDatabase.Command(connection, transaction, """
                INSERT INTO ReminderSmtp (Id, Username, Sender, Recipient, ProtectedSecret, Port, Server)
                VALUES (1, $username, $sender, $recipient, $secret, $port, $server)
                ON CONFLICT (Id) DO UPDATE SET Username = excluded.Username, Sender = excluded.Sender,
                    Recipient = excluded.Recipient, ProtectedSecret = excluded.ProtectedSecret, Port = excluded.Port, Server = excluded.Server;
                """, ("$username", settings.Username), ("$sender", settings.Sender), ("$recipient", settings.Recipient), ("$secret", secret), ("$port", settings.Port), ("$server", settings.Server));
            await command.ExecuteNonQueryAsync(cancellationToken);
            transaction.Commit();
            return settings;
        }, cancellationToken);
    }

    public Task<IReadOnlyList<ActivityReminder>> ListAsync(long activityId, CancellationToken cancellationToken)
    {
        RequireEnabled();
        Extensions.ValidateId(activityId);
        return database.ExecuteAsync<IReadOnlyList<ActivityReminder>>(async connection =>
        {
            await ActivityService.FindAsync(connection, null, activityId, cancellationToken);
            using var command = SqliteDatabase.Command(connection, null, """
                SELECT r.Id, r.DaysBefore, r.LocalHour, r.TimeZone, r.Recurring, d.DueDate, d.State, d.AttemptHour
                FROM ActivityReminders r
                LEFT JOIN ReminderDeliveries d ON d.ReminderId = r.Id AND d.DueDate = (
                    SELECT DueDate FROM ReminderDeliveries WHERE ReminderId = r.Id ORDER BY AttemptHour DESC, DueDate DESC LIMIT 1)
                WHERE r.ActivityId = $activity ORDER BY r.Id;
                """, ("$activity", activityId));
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            var reminders = new List<ActivityReminder>();
            while (await reader.ReadAsync(cancellationToken))
            {
                var delivery = reader.IsDBNull(5) ? null : new ReminderDelivery(reader.GetString(5), reader.GetString(6), reader.GetString(7));
                reminders.Add(new(reader.GetInt64(0), reader.GetInt32(1), reader.GetInt32(2), reader.GetString(3), reader.GetBoolean(4), delivery));
            }
            return reminders;
        }, cancellationToken);
    }

    public Task<ActivityReminder> SaveAsync(long activityId, long? id, ActivityReminderRequest request, CancellationToken cancellationToken)
    {
        RequireEnabled();
        Extensions.ValidateId(activityId);
        if (id.HasValue)
        {
            Extensions.ValidateId(id.Value);
        }
        if (request.DaysBefore is not int days || request.LocalHour is not int hour ||
            request.TimeZone is not { } zone || !ReminderTiming.IsValid(days, hour, zone))
        {
            throw Invalid("Provide nonnegative days, an hour from 0 to 23, and an approved US time zone.");
        }
        return database.ExecuteAsync(async connection =>
        {
            using var transaction = connection.BeginTransaction(deferred: false);
            if (await ReadCredentialsAsync(connection, transaction, cancellationToken) is null)
            {
                throw new ApiException(409, ErrorCode.CONFLICT, "Configure SMTP before changing reminders.");
            }
            if ((await ActivityService.FindAsync(connection, transaction, activityId, cancellationToken)).IsArchived)
            {
                throw new ApiException(409, ErrorCode.CONFLICT, "Archived activities cannot send reminders.");
            }
            if (id.HasValue)
            {
                using var delivered = SqliteDatabase.Command(connection, transaction, """
                    SELECT EXISTS(SELECT 1 FROM ReminderDeliveries d JOIN ActivityReminders r ON r.Id = d.ReminderId
                        WHERE r.Id = $id AND r.ActivityId = $activity);
                    """, ("$id", id), ("$activity", activityId));
                if ((long)(await delivered.ExecuteScalarAsync(cancellationToken))! != 0)
                {
                    throw new ApiException(409, ErrorCode.CONFLICT, "Reminders with delivery attempts cannot be edited.");
                }
            }
            var sql = id.HasValue ? """
                UPDATE ActivityReminders SET DaysBefore = $days, LocalHour = $hour, TimeZone = $zone,
                    Recurring = $recurring, RearmedDueDate = NULL
                WHERE Id = $id AND ActivityId = $activity RETURNING Id;
                """ : """
                INSERT INTO ActivityReminders (ActivityId, DaysBefore, LocalHour, TimeZone, Recurring)
                SELECT $activity, $days, $hour, $zone, $recurring
                WHERE (SELECT COUNT(*) FROM ActivityReminders WHERE ActivityId = $activity) < 5 RETURNING Id;
                """;
            using var command = SqliteDatabase.Command(connection, transaction, sql, ("$activity", activityId),
                ("$id", id), ("$days", days), ("$hour", hour), ("$zone", zone), ("$recurring", request.Recurring));
            if (await command.ExecuteScalarAsync(cancellationToken) is not long saved)
            {
                throw id.HasValue ? NotFound() : Invalid("An activity can have at most five reminders.");
            }
            transaction.Commit();
            return new ActivityReminder(saved, days, hour, zone, request.Recurring);
        }, cancellationToken);
    }

    public Task DeleteAsync(long activityId, long id, CancellationToken cancellationToken)
    {
        RequireEnabled();
        Extensions.ValidateId(activityId);
        Extensions.ValidateId(id);
        return database.ExecuteAsync(async connection =>
        {
            using var command = SqliteDatabase.Command(connection, null,
                "DELETE FROM ActivityReminders WHERE Id = $id AND ActivityId = $activity;", ("$id", id), ("$activity", activityId));
            if (await command.ExecuteNonQueryAsync(cancellationToken) == 0)
            {
                throw NotFound();
            }
            return true;
        }, cancellationToken);
    }

    internal async Task<SmtpCredentials?> ReadCredentialsAsync(SqliteConnection connection, SqliteTransaction? transaction,
        CancellationToken cancellationToken)
    {
        if (GetKey() is not { } key)
        {
            return null;
        }
        using var command = SqliteDatabase.Command(connection, transaction, "SELECT Username, Sender, Recipient, ProtectedSecret, Port, Server FROM ReminderSmtp;");
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) && IsServer(reader.GetString(5)) && Unprotect(reader.GetFieldValue<byte[]>(3), key) is { } secret
            ? new(new(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetInt32(4), reader.GetString(5)), secret) : null;
    }

    private byte[]? GetKey()
    {
        var key = new byte[32];
        return Convert.TryFromBase64String(configuration["EmailReminders:EncryptionKey"] ?? "", key, out var size) && size == key.Length
            ? key : null;
    }

    private static byte[] Protect(string secret, byte[] key)
    {
        using var cipher = new AesGcm(key, 16);
        var plaintext = Encoding.UTF8.GetBytes(secret);
        try
        {
            var result = new byte[28 + plaintext.Length];
            RandomNumberGenerator.Fill(result.AsSpan(0, 12));
            cipher.Encrypt(result.AsSpan(0, 12), plaintext, result.AsSpan(28), result.AsSpan(12, 16));
            return result;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    private static string? Unprotect(byte[] secret, byte[] key)
    {
        if (secret.Length <= 28)
        {
            return null;
        }
        using var cipher = new AesGcm(key, 16);
        var plaintext = new byte[secret.Length - 28];
        try
        {
            cipher.Decrypt(secret.AsSpan(0, 12), secret.AsSpan(28), secret.AsSpan(12, 16), plaintext);
            return Encoding.UTF8.GetString(plaintext);
        }
        catch (CryptographicException)
        {
            return null;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    private static bool IsServer(string? server) => server is { Length: > 0 and <= 253 } &&
        !server.Any(char.IsWhiteSpace) && !server.Any(char.IsControl) && Uri.CheckHostName(server) != UriHostNameType.Unknown;

    private static bool IsAddress(string? address) => address is { Length: <= 254 } &&
        !address.Any(char.IsControl) && MailAddress.TryCreate(address, out var parsed) && parsed.Address == address;

    private static ApiException Invalid(string message) => new(422, ErrorCode.VALIDATION_ERROR, message);

    private static ApiException NotFound() => new(404, ErrorCode.NOT_FOUND, "Reminder was not found.");

    internal sealed class SmtpCredentials(SmtpSettings settings, string secret)
    {
        public SmtpSettings Settings { get; } = settings;
        public string Secret { get; } = secret;
    }
}