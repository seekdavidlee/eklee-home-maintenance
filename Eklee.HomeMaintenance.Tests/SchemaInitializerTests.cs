using Eklee.HomeMaintenance.Models;
using Eklee.HomeMaintenance.Services;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace Eklee.HomeMaintenance.Tests;

public sealed class SchemaInitializerTests : IDisposable
{
    private const string ReminderVersion = "20261206130611";
    private const string RecurrenceVersion = "20261212215015";
    private const string SchedulerVersion = "20261229204545";
    private const string IntegrationKeysVersion = "20261230142321";
    private const string SchedulerCadenceVersion = "20261230153124";
    private const string IntegrationProxyVersion = "20261230233531";
    private const string RemoveIntegrationProxyVersion = "20261231033851";
    private const string TestVersion = "20991231000000";
    private readonly SqliteFixture fixture = new();

    [Fact]
    public async Task DatabaseOperationsWaitForEarlierOperations()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = fixture.Database.ExecuteAsync(async connection =>
        {
            entered.SetResult();
            await release.Task;
            return true;
        });
        await entered.Task;
        var second = fixture.Database.ExecuteAsync(_ => Task.FromResult(true));
        Assert.False(second.IsCompleted);
        release.SetResult();
        Assert.True(await first);
        Assert.True(await second);
    }

    [Fact]
    public async Task AccessRequestMigrationPreservesExistingRecordsAndStartsEmpty()
    {
        var activity = await fixture.Activities.CreateAsync(new("Existing", null));
        await using var connection = await fixture.OpenAsync();
        using (var reminderRollback = SqliteDatabase.Command(connection, null,
            await ReadRollbackAsync(RemoveIntegrationProxyVersion) + await ReadRollbackAsync(IntegrationProxyVersion) + await ReadRollbackAsync(SchedulerCadenceVersion)
            + await ReadRollbackAsync(IntegrationKeysVersion) + await ReadRollbackAsync(SchedulerVersion)
            + await ReadRollbackAsync(RecurrenceVersion) + await ReadRollbackAsync(ReminderVersion)))
        {
            await reminderRollback.ExecuteNonQueryAsync();
        }
        using (var revert = SqliteDatabase.Command(connection, null,
            "DROP TABLE AccessRequests; DELETE FROM SchemaMigrations WHERE Version = '20261204000000';"))
        {
            await revert.ExecuteNonQueryAsync();
        }

        await SchemaInitializer.InitializeAsync(connection, Path.Combine(AppContext.BaseDirectory, "database"));
        using var records = SqliteDatabase.Command(connection, null,
            "SELECT COUNT(*) FROM Activities WHERE Id = $id;", ("$id", activity.Id));
        Assert.Equal(1, Convert.ToInt32(await records.ExecuteScalarAsync()));
        using var requests = SqliteDatabase.Command(connection, null, "SELECT COUNT(*) FROM AccessRequests;");
        Assert.Equal(0, Convert.ToInt32(await requests.ExecuteScalarAsync()));
    }

    [Fact]
    public async Task InitializesCurrentSchemaWithIndexesAndNoSeedsAtContentRoot()
    {
        await fixture.Database.HealthAsync();
        Assert.True(File.Exists(Path.Combine(fixture.Root, "data", "test.db")));
        Assert.Empty((await fixture.Activities.ListAsync()).Items);
        Assert.Empty((await fixture.Entries.ListAsync(new())).Items);
        await using var connection = await fixture.OpenAsync();
        using var version = SqliteDatabase.Command(connection, null, "SELECT Version FROM SchemaMigrations ORDER BY Version;");
        await using (var history = await version.ExecuteReaderAsync())
        {
            Assert.True(await history.ReadAsync());
            Assert.Equal("20261203000000", history.GetString(0));
            Assert.True(await history.ReadAsync());
            Assert.Equal("20261204000000", history.GetString(0));
            Assert.True(await history.ReadAsync());
            Assert.Equal(ReminderVersion, history.GetString(0));
            Assert.True(await history.ReadAsync());
            Assert.Equal(RecurrenceVersion, history.GetString(0));
            Assert.True(await history.ReadAsync());
            Assert.Equal(SchedulerVersion, history.GetString(0));
            Assert.True(await history.ReadAsync());
            Assert.Equal(IntegrationKeysVersion, history.GetString(0));
            Assert.True(await history.ReadAsync());
            Assert.Equal(SchedulerCadenceVersion, history.GetString(0));
            Assert.True(await history.ReadAsync());
            Assert.Equal(IntegrationProxyVersion, history.GetString(0));
            Assert.True(await history.ReadAsync());
            Assert.Equal(RemoveIntegrationProxyVersion, history.GetString(0));
            Assert.False(await history.ReadAsync());
        }
        using var proxy = SqliteDatabase.Command(connection, null,
            "SELECT COUNT(*) FROM sqlite_schema WHERE type = 'table' AND name = 'IntegrationProxySettings';");
        Assert.Equal(0, Convert.ToInt32(await proxy.ExecuteScalarAsync()));
        using var keys = SqliteDatabase.Command(connection, null, "SELECT COUNT(*) FROM IntegrationKeys;");
        Assert.Equal(0, Convert.ToInt32(await keys.ExecuteScalarAsync()));
        using var equipment = SqliteDatabase.Command(connection, null, "SELECT COUNT(*) FROM Equipment;");
        Assert.Equal(0, Convert.ToInt32(await equipment.ExecuteScalarAsync()));
        using var indexes = SqliteDatabase.Command(connection, null,
            "SELECT COUNT(*) FROM sqlite_master WHERE type = 'index' AND name LIKE 'IX_%';");
        Assert.Equal(4, Convert.ToInt32(await indexes.ExecuteScalarAsync()));
    }

    [Fact]
    public async Task UnknownHistoryIsRejectedWithoutChangingRecords()
    {
        var activity = await fixture.Activities.CreateAsync(new("Existing", null));
        var entry = await fixture.Entries.CreateAsync(new(activity.Id, "2026-01-01", null));
        await using (var connection = await fixture.OpenAsync())
        {
            using var downgrade = SqliteDatabase.Command(connection, null, "UPDATE SchemaMigrations SET Version = '20200101000000' WHERE Version = '20261203000000';");
            await downgrade.ExecuteNonQueryAsync();
            await Assert.ThrowsAsync<InvalidOperationException>(() => SchemaInitializer.InitializeAsync(connection, Path.Combine(AppContext.BaseDirectory, "database")));
            using var version = SqliteDatabase.Command(connection, null, "SELECT Version FROM SchemaMigrations;");
            Assert.Equal("20200101000000", await version.ExecuteScalarAsync());
            using var count = SqliteDatabase.Command(connection, null, "SELECT COUNT(*) FROM MaintenanceEntries WHERE Id = $id;", ("$id", entry.Id));
            Assert.Equal(1, Convert.ToInt32(await count.ExecuteScalarAsync()));
        }
    }

    [Fact]
    public async Task FutureSchemaIsUnavailableNotSilentlyDowngraded()
    {
        await using (var connection = await fixture.OpenAsync())
        {
            using var version = SqliteDatabase.Command(connection, null, "UPDATE SchemaMigrations SET Version = '20990101000000' WHERE Version = '20261203000000';");
            await version.ExecuteNonQueryAsync();
        }
        await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Database.InitializeAsync());
    }

    [Fact]
    public async Task DatabaseOperationsDoNotRerunMigrations()
    {
        await using var connection = await fixture.OpenAsync();
        using var change = SqliteDatabase.Command(connection, null, "UPDATE SchemaMigrations SET Version = '20990101000000' WHERE Version = '20261203000000';");
        await change.ExecuteNonQueryAsync();
        Assert.True(await fixture.Database.HealthAsync());
    }

    [Fact]
    public async Task NewerMigrationsRunOnceInOrder()
    {
        var root = Path.Combine(fixture.Root, "migrations");
        CopyCurrentMigrations(root);
        var next = Path.Combine(root, TestVersion);
        Directory.CreateDirectory(next);
        await File.WriteAllTextAsync(Path.Combine(next, "push.sql"), "CREATE TABLE MigrationTest (Id INTEGER PRIMARY KEY);");
        await File.WriteAllTextAsync(Path.Combine(next, "rollback.sql"), "DROP TABLE MigrationTest;");
        await using var connection = await fixture.OpenAsync();
        await SchemaInitializer.InitializeAsync(connection, root);
        await SchemaInitializer.InitializeAsync(connection, root);
        using var count = SqliteDatabase.Command(connection, null, "SELECT COUNT(*) FROM SchemaMigrations;");
        Assert.Equal(10, Convert.ToInt32(await count.ExecuteScalarAsync()));
    }

    [Fact]
    public async Task DevModeRollsBackAndPushesOnlyAdjacentMigrations()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "database");
        await using var connection = await fixture.OpenAsync();
        await SchemaInitializer.InitializeAsync(connection, root, devMode: true);
        Assert.Null(await SchemaInitializer.ChangeAsync(connection, root, "20261204000000", true, default));
        Assert.Null(await SchemaInitializer.ChangeAsync(connection, root, ReminderVersion, true, default));
        Assert.Null(await SchemaInitializer.ChangeAsync(connection, root, RecurrenceVersion, true, default));
        Assert.Null(await SchemaInitializer.ChangeAsync(connection, root, SchedulerVersion, true, default));
        Assert.Null(await SchemaInitializer.ChangeAsync(connection, root, SchedulerCadenceVersion, true, default));
        Assert.Null(await SchemaInitializer.ChangeAsync(connection, root, IntegrationProxyVersion, true, default));
        Assert.NotNull(await SchemaInitializer.ChangeAsync(connection, root, RemoveIntegrationProxyVersion, true, default));
        Assert.NotNull(await SchemaInitializer.ChangeAsync(connection, root, IntegrationProxyVersion, true, default));
        Assert.NotNull(await SchemaInitializer.ChangeAsync(connection, root, SchedulerCadenceVersion, true, default));
        Assert.NotNull(await SchemaInitializer.ChangeAsync(connection, root, IntegrationKeysVersion, true, default));
        Assert.NotNull(await SchemaInitializer.ChangeAsync(connection, root, SchedulerVersion, true, default));
        Assert.NotNull(await SchemaInitializer.ChangeAsync(connection, root, RecurrenceVersion, true, default));
        var rolledBack = await SchemaInitializer.ChangeAsync(connection, root, ReminderVersion, true, default);
        Assert.NotNull(rolledBack);
        Assert.Equal(ReminderVersion, rolledBack.PushVersion);
        Assert.Equal("20261204000000", rolledBack.RollbackVersion);

        await SchemaInitializer.InitializeAsync(connection, root, devMode: true);
        var restarted = await SchemaInitializer.GetStatusAsync(connection, root, default);
        Assert.Null(restarted.PushVersion);
        Assert.Equal(RemoveIntegrationProxyVersion, restarted.RollbackVersion);
        Assert.NotNull(await SchemaInitializer.ChangeAsync(connection, root, RemoveIntegrationProxyVersion, true, default));
        Assert.NotNull(await SchemaInitializer.ChangeAsync(connection, root, IntegrationProxyVersion, true, default));
        Assert.NotNull(await SchemaInitializer.ChangeAsync(connection, root, SchedulerCadenceVersion, true, default));
        Assert.NotNull(await SchemaInitializer.ChangeAsync(connection, root, IntegrationKeysVersion, true, default));
        Assert.NotNull(await SchemaInitializer.ChangeAsync(connection, root, SchedulerVersion, true, default));
        Assert.NotNull(await SchemaInitializer.ChangeAsync(connection, root, RecurrenceVersion, true, default));
        Assert.NotNull(await SchemaInitializer.ChangeAsync(connection, root, ReminderVersion, true, default));
        Assert.NotNull(await SchemaInitializer.ChangeAsync(connection, root, "20261204000000", true, default));
        Assert.Null(await SchemaInitializer.ChangeAsync(connection, root, ReminderVersion, false, default));
        Assert.NotNull(await SchemaInitializer.ChangeAsync(connection, root, "20261204000000", false, default));
        var restored = await SchemaInitializer.ChangeAsync(connection, root, ReminderVersion, false, default);
        Assert.NotNull(restored);
        Assert.Equal(RecurrenceVersion, restored.PushVersion);
        Assert.Equal(ReminderVersion, restored.RollbackVersion);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LegacyReminderMigrationsRequireRollbackBeforeConsolidatedDeployment(bool devMode)
    {
        const string oldReminder = "20261205000000";
        const string oldPort = "20261205233239";
        const string oldServer = "20261205235735";
        var currentRoot = Path.Combine(AppContext.BaseDirectory, "database");
        var legacyRoot = Path.Combine(fixture.Root, "legacy-migrations");
        CopyCurrentMigrations(legacyRoot);
        Directory.Delete(Path.Combine(legacyRoot, RemoveIntegrationProxyVersion), recursive: true);
        Directory.Delete(Path.Combine(legacyRoot, IntegrationProxyVersion), recursive: true);
        Directory.Delete(Path.Combine(legacyRoot, SchedulerCadenceVersion), recursive: true);
        Directory.Delete(Path.Combine(legacyRoot, IntegrationKeysVersion), recursive: true);
        Directory.Delete(Path.Combine(legacyRoot, SchedulerVersion), recursive: true);
        Directory.Delete(Path.Combine(legacyRoot, RecurrenceVersion), recursive: true);
        var consolidated = Path.Combine(legacyRoot, ReminderVersion);
        var reminderPush = await File.ReadAllTextAsync(Path.Combine(consolidated, "push.sql"));
        var reminderRollback = await File.ReadAllTextAsync(Path.Combine(consolidated, "rollback.sql"));
        Directory.Delete(consolidated, recursive: true);
        var legacyScripts = new[]
        {
            (oldReminder, reminderPush + "\nALTER TABLE ReminderSmtp DROP COLUMN Server; ALTER TABLE ReminderSmtp DROP COLUMN Port;",
                reminderRollback.Replace(ReminderVersion, oldReminder, StringComparison.Ordinal)),
            (oldPort, "ALTER TABLE ReminderSmtp ADD COLUMN Port INTEGER NOT NULL DEFAULT 587 CHECK (Port BETWEEN 1 AND 65535);",
                $"ALTER TABLE ReminderSmtp DROP COLUMN Port; DELETE FROM SchemaMigrations WHERE Version = '{oldPort}';"),
            (oldServer, "ALTER TABLE ReminderSmtp ADD COLUMN Server TEXT NOT NULL DEFAULT '';",
                $"ALTER TABLE ReminderSmtp DROP COLUMN Server; DELETE FROM SchemaMigrations WHERE Version = '{oldServer}';")
        };
        foreach (var (version, push, rollback) in legacyScripts)
        {
            var directory = Path.Combine(legacyRoot, version);
            Directory.CreateDirectory(directory);
            await File.WriteAllTextAsync(Path.Combine(directory, "push.sql"), push);
            await File.WriteAllTextAsync(Path.Combine(directory, "rollback.sql"), rollback);
        }

        var activity = await fixture.Activities.CreateAsync(new("Existing", null));
        var entry = await fixture.Entries.CreateAsync(new(activity.Id, "2026-01-01", null));
        await using var connection = await fixture.OpenAsync();
        using (var rollback = SqliteDatabase.Command(connection, null,
            await ReadRollbackAsync(RemoveIntegrationProxyVersion) + await ReadRollbackAsync(IntegrationProxyVersion) + await ReadRollbackAsync(SchedulerCadenceVersion)
            + await ReadRollbackAsync(IntegrationKeysVersion) + await ReadRollbackAsync(SchedulerVersion)
            + await ReadRollbackAsync(RecurrenceVersion) + await ReadRollbackAsync(ReminderVersion)))
        {
            await rollback.ExecuteNonQueryAsync();
        }
        await SchemaInitializer.InitializeAsync(connection, legacyRoot, devMode: true);
        using (var records = SqliteDatabase.Command(connection, null, """
            INSERT INTO AccessRequests (TenantId, ObjectId, Status) VALUES ('tenant', 'user', 'Approved');
            INSERT INTO ReminderSmtp (Id, Username, Sender, Recipient, ProtectedSecret) VALUES (1, 'user', 'sender', 'recipient', X'01');
            INSERT INTO ActivityReminders (ActivityId, DaysBefore, LocalHour, TimeZone) VALUES ($activity, 0, 9, 'America/New_York');
            INSERT INTO ReminderDeliveries (ReminderId, DueDate, Attempt, AttemptHour, State)
                SELECT Id, '2026-01-01', 1, '2026-01-01', 'Sent' FROM ActivityReminders WHERE ActivityId = $activity;
            INSERT INTO JobExecutions (Name, Trigger, StartedAt, Status) VALUES ('job', 'Manual', '2026-01-01', 'Succeeded');
            """, ("$activity", activity.Id)))
        {
            await records.ExecuteNonQueryAsync();
        }

        await Assert.ThrowsAsync<InvalidOperationException>(() => SchemaInitializer.InitializeAsync(connection, currentRoot, devMode: devMode));
        foreach (var version in new[] { oldServer, oldPort, oldReminder })
        {
            Assert.NotNull(await SchemaInitializer.ChangeAsync(connection, legacyRoot, version, true, default));
        }
        await SchemaInitializer.InitializeAsync(connection, currentRoot, devMode: devMode);
        var status = await SchemaInitializer.GetStatusAsync(connection, currentRoot, default);
        Assert.Null(status.PushVersion);
        Assert.Equal(RemoveIntegrationProxyVersion, status.RollbackVersion);
        using var preserved = SqliteDatabase.Command(connection, null, """
            SELECT (SELECT COUNT(*) FROM Activities WHERE Id = $activity),
                   (SELECT COUNT(*) FROM MaintenanceEntries WHERE Id = $entry),
                   (SELECT COUNT(*) FROM AccessRequests WHERE Status = 'Approved'),
                   (SELECT COUNT(*) FROM ReminderSmtp),
                   (SELECT COUNT(*) FROM ActivityReminders),
                   (SELECT COUNT(*) FROM JobExecutions),
                   (SELECT COUNT(*) FROM ReminderDeliveries);
            """, ("$activity", activity.Id), ("$entry", entry.Id));
        await using var reader = await preserved.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        Assert.Equal(1, reader.GetInt32(0));
        Assert.Equal(1, reader.GetInt32(1));
        Assert.Equal(1, reader.GetInt32(2));
        Assert.Equal(0, reader.GetInt32(3));
        Assert.Equal(0, reader.GetInt32(4));
        Assert.Equal(0, reader.GetInt32(5));
        Assert.Equal(0, reader.GetInt32(6));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InitializationRemovesLegacyHoldAndAppliesPendingMigrations(bool devMode)
    {
        var root = Path.Combine(AppContext.BaseDirectory, "database");
        await using var connection = await fixture.OpenAsync();
        Assert.NotNull(await SchemaInitializer.ChangeAsync(connection, root, RemoveIntegrationProxyVersion, true, default));
        using (var hold = SqliteDatabase.Command(connection, null,
            "CREATE TABLE SchemaMigrationHold (Id INTEGER PRIMARY KEY CHECK (Id = 1)); INSERT INTO SchemaMigrationHold VALUES (1);"))
        {
            await hold.ExecuteNonQueryAsync();
        }

        await SchemaInitializer.InitializeAsync(connection, root, devMode: devMode);
        var status = await SchemaInitializer.GetStatusAsync(connection, root, default);
        Assert.Null(status.PushVersion);
        Assert.Equal(RemoveIntegrationProxyVersion, status.RollbackVersion);
        using var table = SqliteDatabase.Command(connection, null,
            "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'SchemaMigrationHold';");
        Assert.Equal(0, Convert.ToInt32(await table.ExecuteScalarAsync()));
    }

    [Fact]
    public async Task FailedMigrationRollsBackSchemaAndHistory()
    {
        var root = Path.Combine(fixture.Root, "failed-migrations");
        CopyCurrentMigrations(root);
        var next = Path.Combine(root, TestVersion);
        Directory.CreateDirectory(next);
        await File.WriteAllTextAsync(Path.Combine(next, "push.sql"), "CREATE TABLE MigrationTest (Id INTEGER); INVALID SQL;");
        await File.WriteAllTextAsync(Path.Combine(next, "rollback.sql"), "DROP TABLE MigrationTest;");
        await using var connection = await fixture.OpenAsync();
        await Assert.ThrowsAsync<SqliteException>(() => SchemaInitializer.InitializeAsync(connection, root));
        using var count = SqliteDatabase.Command(connection, null, "SELECT COUNT(*) FROM SchemaMigrations;");
        Assert.Equal(9, Convert.ToInt32(await count.ExecuteScalarAsync()));
        using var table = SqliteDatabase.Command(connection, null, "SELECT COUNT(*) FROM sqlite_master WHERE name = 'MigrationTest';");
        Assert.Equal(0, Convert.ToInt32(await table.ExecuteScalarAsync()));
    }

    [Fact]
    public async Task RollbackScriptRemovesSchemaAndMigrationRecord()
    {
        await using var connection = await fixture.OpenAsync();
        using var transaction = connection.BeginTransaction();
        foreach (var version in new[] { RemoveIntegrationProxyVersion, IntegrationProxyVersion, SchedulerCadenceVersion, IntegrationKeysVersion, SchedulerVersion, RecurrenceVersion, ReminderVersion, "20261204000000", "20261203000000" })
        {
            using var rollback = SqliteDatabase.Command(connection, transaction, await ReadRollbackAsync(version));
            await rollback.ExecuteNonQueryAsync();
        }
        transaction.Commit();
        using var count = SqliteDatabase.Command(connection, null, "SELECT COUNT(*) FROM SchemaMigrations;");
        Assert.Equal(0, Convert.ToInt32(await count.ExecuteScalarAsync()));
        using var table = SqliteDatabase.Command(connection, null, """
            SELECT COUNT(*) FROM sqlite_master WHERE name IN (
                'Activities', 'MaintenanceEntries', 'Equipment', 'AccessRequests', 'ActivityReminders', 'ReminderSmtp', 'ReminderScheduler', 'IntegrationProxySettings');
            """);
        Assert.Equal(0, Convert.ToInt32(await table.ExecuteScalarAsync()));
    }

    [Fact]
    public async Task ReminderMigrationPreservesExistingActivityAndDefaultsSmtpSettings()
    {
        var activity = await fixture.Activities.CreateAsync(new("Existing", null));
        await using var connection = await fixture.OpenAsync();
        using (var rollback = SqliteDatabase.Command(connection, null,
            await ReadRollbackAsync(RemoveIntegrationProxyVersion) + await ReadRollbackAsync(IntegrationProxyVersion)
            + await ReadRollbackAsync(SchedulerCadenceVersion) + await ReadRollbackAsync(IntegrationKeysVersion)
            + await ReadRollbackAsync(SchedulerVersion) + await ReadRollbackAsync(RecurrenceVersion) + await ReadRollbackAsync(ReminderVersion)))
        {
            await rollback.ExecuteNonQueryAsync();
        }
        await SchemaInitializer.InitializeAsync(connection, Path.Combine(AppContext.BaseDirectory, "database"));
        using var records = SqliteDatabase.Command(connection, null,
            "SELECT COUNT(*) FROM Activities WHERE Id = $id;", ("$id", activity.Id));
        Assert.Equal(1, Convert.ToInt32(await records.ExecuteScalarAsync()));
        using (var insert = SqliteDatabase.Command(connection, null, """
            INSERT INTO ReminderSmtp (Id, Username, Sender, Recipient, ProtectedSecret)
            VALUES (1, 'existing-user', 'sender@example.test', 'recipient@example.test', X'010203');
            """))
        {
            await insert.ExecuteNonQueryAsync();
        }
        using var read = SqliteDatabase.Command(connection, null, "SELECT Username, Sender, Recipient, ProtectedSecret, Port, Server FROM ReminderSmtp;");
        await using var reader = await read.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        Assert.Equal("existing-user", reader.GetString(0));
        Assert.Equal("sender@example.test", reader.GetString(1));
        Assert.Equal("recipient@example.test", reader.GetString(2));
        Assert.Equal<byte>([1, 2, 3], reader.GetFieldValue<byte[]>(3));
        Assert.Equal(587, reader.GetInt32(4));
        Assert.Equal("", reader.GetString(5));
    }

    [Fact]
    public async Task RecurrenceMigrationOptsExistingRemindersInAndPreservesDeliveryHistory()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "database");
        var activity = await fixture.Activities.CreateAsync(new("Existing", null));
        await using var connection = await fixture.OpenAsync();
        Assert.NotNull(await SchemaInitializer.ChangeAsync(connection, root, RemoveIntegrationProxyVersion, true, default));
        Assert.NotNull(await SchemaInitializer.ChangeAsync(connection, root, IntegrationProxyVersion, true, default));
        Assert.NotNull(await SchemaInitializer.ChangeAsync(connection, root, SchedulerCadenceVersion, true, default));
        Assert.NotNull(await SchemaInitializer.ChangeAsync(connection, root, IntegrationKeysVersion, true, default));
        Assert.NotNull(await SchemaInitializer.ChangeAsync(connection, root, SchedulerVersion, true, default));
        Assert.NotNull(await SchemaInitializer.ChangeAsync(connection, root, RecurrenceVersion, true, default));
        using (var insert = SqliteDatabase.Command(connection, null, """
            INSERT INTO ActivityReminders (ActivityId, DaysBefore, LocalHour, TimeZone) VALUES ($activity, 7, 9, 'America/Los_Angeles');
            INSERT INTO ReminderDeliveries (ReminderId, DueDate, Attempt, AttemptHour, State)
                VALUES (last_insert_rowid(), '2026-12-12', 1, '2026-12-05T17:00:00Z', 'Sent');
            """, ("$activity", activity.Id)))
        {
            await insert.ExecuteNonQueryAsync();
        }
        Assert.NotNull(await SchemaInitializer.ChangeAsync(connection, root, RecurrenceVersion, false, default));
        using (var recurring = SqliteDatabase.Command(connection, null, "SELECT Recurring FROM ActivityReminders;"))
        {
            Assert.Equal(1L, await recurring.ExecuteScalarAsync());
        }
        Assert.NotNull(await SchemaInitializer.ChangeAsync(connection, root, RecurrenceVersion, true, default));
        using var history = SqliteDatabase.Command(connection, null, """
            SELECT d.State FROM ReminderDeliveries d JOIN ActivityReminders r ON r.Id = d.ReminderId
            WHERE r.ActivityId = $activity AND r.DaysBefore = 7 AND d.DueDate = '2026-12-12';
            """, ("$activity", activity.Id));
        Assert.Equal("Sent", await history.ExecuteScalarAsync());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SchedulerCadenceMigrationPreservesEnabledSettingAndDefaultsToFiveMinutes(bool enabled)
    {
        var root = Path.Combine(AppContext.BaseDirectory, "database");
        await using var connection = await fixture.OpenAsync();
        Assert.NotNull(await SchemaInitializer.ChangeAsync(connection, root, RemoveIntegrationProxyVersion, true, default));
        Assert.NotNull(await SchemaInitializer.ChangeAsync(connection, root, IntegrationProxyVersion, true, default));
        Assert.NotNull(await SchemaInitializer.ChangeAsync(connection, root, SchedulerCadenceVersion, true, default));
        using (var insert = SqliteDatabase.Command(connection, null,
            "INSERT INTO ReminderScheduler (Id, Enabled) VALUES (1, $enabled);", ("$enabled", enabled)))
        {
            await insert.ExecuteNonQueryAsync();
        }

        Assert.NotNull(await SchemaInitializer.ChangeAsync(connection, root, SchedulerCadenceVersion, false, default));
        using var select = SqliteDatabase.Command(connection, null, "SELECT Enabled, Interval, Unit FROM ReminderScheduler;");
        await using var reader = await select.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        Assert.Equal(enabled, reader.GetBoolean(0));
        Assert.Equal(5, reader.GetInt32(1));
        Assert.Equal("minutes", reader.GetString(2));
    }

    [Fact]
    public async Task EveryOperationEnforcesRestrictiveForeignKeys()
    {
        var activity = await fixture.Activities.CreateAsync(new("Activity", null));
        await fixture.Entries.CreateAsync(new(activity.Id, "2026-01-01", null));
        for (var index = 0; index < 2; index++)
        {
            await fixture.Database.ExecuteAsync(async connection =>
            {
                using var foreignKeys = SqliteDatabase.Command(connection, null, "PRAGMA foreign_keys;");
                Assert.Equal(1, Convert.ToInt32(await foreignKeys.ExecuteScalarAsync()));
                using var delete = SqliteDatabase.Command(connection, null, "DELETE FROM Activities WHERE Id = $id;", ("$id", activity.Id));
                var failure = await Assert.ThrowsAsync<SqliteException>(() => delete.ExecuteNonQueryAsync());
                Assert.Equal(19, failure.SqliteErrorCode);
                using var insert = SqliteDatabase.Command(connection, null,
                    "INSERT INTO MaintenanceEntries(ActivityId, MaintenanceDate) VALUES ($id, $date);",
                    ("$id", long.MaxValue), ("$date", "2026-01-01"));
                await Assert.ThrowsAsync<SqliteException>(() => insert.ExecuteNonQueryAsync());
                return true;
            });
        }
    }

    [Fact]
    public async Task WriterLockHasBoundedWaitAndGenericUnavailableError()
    {
        var activity = await fixture.Activities.CreateAsync(new("Activity", null));
        await using var connection = await fixture.OpenAsync();
        using var transaction = connection.BeginTransaction(deferred: false);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var error = await SqliteFixture.ErrorAsync(503, () => fixture.Activities.ArchiveAsync(activity.Id));
        Assert.Equal(ErrorCode.SERVICE_UNAVAILABLE, error.Code);
        Assert.Equal("Persistence is unavailable.", error.Message);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5));
        transaction.Rollback();
        Assert.False((await fixture.Activities.GetAsync(activity.Id)).IsArchived);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("invalid-setting=private")]
    [InlineData("Data Source=:memory:")]
    public async Task InvalidPersistenceConfigurationFailsGenerically(string? connectionString)
    {
        var database = new SqliteDatabase(connectionString, fixture.Root);
        var error = await SqliteFixture.ErrorAsync(503, () => database.HealthAsync());
        Assert.Equal("Persistence is unavailable.", error.Message);
    }

    [Fact]
    public async Task PersistenceFailureLogsOriginalExceptionAndSqliteCodes()
    {
        var logger = new RecordingLogger();
        var database = new SqliteDatabase("Data Source=data/logging.db", fixture.Root, logger: logger);
        var failure = new SqliteException("Underlying SQLite failure", 5, 5);
        var error = await SqliteFixture.ErrorAsync(503,
            () => database.ExecuteAsync<bool>(_ => throw failure));

        Assert.Equal("Persistence is unavailable.", error.Message);
        Assert.Same(failure, logger.Exception);
        Assert.Equal(LogLevel.Error, logger.Level);
        Assert.Contains("SQLite error code: 5; extended error code: 5", logger.Message);
        Assert.DoesNotContain("Data Source=", logger.Message);
    }

    private sealed class RecordingLogger : ILogger<SqliteDatabase>
    {
        public Exception? Exception { get; private set; }
        public LogLevel Level { get; private set; }
        public string Message { get; private set; } = "";

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state,
            Exception? exception, Func<TState, Exception?, string> formatter)
        {
            Exception = exception;
            Level = logLevel;
            Message = formatter(state, exception);
        }
    }

    [Theory]
    [InlineData(false, "IX_MaintenanceEntries_Date_Id")]
    [InlineData(true, "IX_MaintenanceEntries_Activity_Date_Id")]
    public async Task HistoryQueryPlansUseTheExpectedIndexes(bool filtered, string expectedIndex)
    {
        await using var connection = await fixture.OpenAsync();
        var where = filtered ? "WHERE ActivityId = $activity AND MaintenanceDate >= $from" : "WHERE MaintenanceDate >= $from";
        using var query = SqliteDatabase.Command(connection, null,
            "EXPLAIN QUERY PLAN SELECT Id, ActivityId, MaintenanceDate, Notes FROM MaintenanceEntries "
            + where + " ORDER BY MaintenanceDate DESC, Id DESC LIMIT $limit OFFSET $offset;",
            ("$activity", 1), ("$from", "2026-01-01"), ("$limit", 20), ("$offset", 0));
        await using var reader = await query.ExecuteReaderAsync();
        var details = new List<string>();
        while (await reader.ReadAsync())
        {
            details.Add(reader.GetString(3));
        }
        Assert.Contains(details, detail => detail.Contains(expectedIndex, StringComparison.Ordinal));
        Assert.DoesNotContain(details, detail => detail.Contains("TEMP B-TREE", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ConcurrentFirstUseProducesOneEmptyVersionedSchema()
    {
        using var gate = new Barrier(2);
        Task Initialize() => Task.Run(async () =>
        {
            Assert.True(gate.SignalAndWait(TimeSpan.FromSeconds(10)));
            await fixture.Database.InitializeAsync();
        });
        await Task.WhenAll(Initialize(), Initialize());
        Assert.Empty((await fixture.Activities.ListAsync()).Items);
        await using var connection = await fixture.OpenAsync();
        using var version = SqliteDatabase.Command(connection, null, "SELECT COUNT(*) FROM SchemaMigrations;");
        Assert.Equal(9, Convert.ToInt32(await version.ExecuteScalarAsync()));
    }

    private static Task<string> ReadRollbackAsync(string version) =>
        File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "database", version, "rollback.sql"));

    private static void CopyCurrentMigrations(string root)
    {
        foreach (var source in Directory.GetDirectories(Path.Combine(AppContext.BaseDirectory, "database")))
        {
            var destination = Path.Combine(root, Path.GetFileName(source));
            Directory.CreateDirectory(destination);
            foreach (var file in Directory.GetFiles(source, "*.sql"))
            {
                File.Copy(file, Path.Combine(destination, Path.GetFileName(file)));
            }
        }
    }

    public void Dispose() => fixture.Dispose();
}