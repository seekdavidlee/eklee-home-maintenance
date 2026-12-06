using Eklee.HomeMaintenance.Models;
using Eklee.HomeMaintenance.Services;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace Eklee.HomeMaintenance.Tests;

public sealed class SchemaInitializerTests : IDisposable
{
    private const string ReminderVersion = "20261205000000";
    private const string SmtpPortVersion = "20261205233239";
    private const string SmtpServerVersion = "20261205235735";
    private const string TestVersion = "20991231000000";
    private readonly SqliteFixture fixture = new();

    [Fact]
    public async Task AccessRequestMigrationPreservesExistingRecordsAndStartsEmpty()
    {
        var activity = await fixture.Activities.CreateAsync(new("Existing", null));
        await using var connection = await fixture.OpenAsync();
        using (var serverRollback = SqliteDatabase.Command(connection, null, await ReadRollbackAsync(SmtpServerVersion)))
        {
            await serverRollback.ExecuteNonQueryAsync();
        }
        using (var portRollback = SqliteDatabase.Command(connection, null, await ReadRollbackAsync(SmtpPortVersion)))
        {
            await portRollback.ExecuteNonQueryAsync();
        }
        using (var reminderRollback = SqliteDatabase.Command(connection, null, await ReadRollbackAsync(ReminderVersion)))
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
            Assert.Equal(SmtpPortVersion, history.GetString(0));
            Assert.True(await history.ReadAsync());
            Assert.Equal(SmtpServerVersion, history.GetString(0));
            Assert.False(await history.ReadAsync());
        }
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
        Assert.Equal(6, Convert.ToInt32(await count.ExecuteScalarAsync()));
    }

    [Fact]
    public async Task DevModeRollsBackAndPushesOnlyAdjacentMigrations()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "database");
        await using var connection = await fixture.OpenAsync();
        await SchemaInitializer.InitializeAsync(connection, root, devMode: true);
        Assert.Null(await SchemaInitializer.ChangeAsync(connection, root, SmtpPortVersion, true, default));
        var rolledBack = await SchemaInitializer.ChangeAsync(connection, root, SmtpServerVersion, true, default);
        Assert.NotNull(rolledBack);
        Assert.Equal(SmtpServerVersion, rolledBack.PushVersion);
        Assert.Equal(SmtpPortVersion, rolledBack.RollbackVersion);

        Assert.NotNull(await SchemaInitializer.ChangeAsync(connection, root, SmtpPortVersion, true, default));
        Assert.Null(await SchemaInitializer.ChangeAsync(connection, root, SmtpServerVersion, false, default));
        Assert.NotNull(await SchemaInitializer.ChangeAsync(connection, root, SmtpPortVersion, false, default));
        var restored = await SchemaInitializer.ChangeAsync(connection, root, SmtpServerVersion, false, default);
        Assert.NotNull(restored);
        Assert.Null(restored.PushVersion);
        Assert.Equal(SmtpServerVersion, restored.RollbackVersion);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InitializationRemovesLegacyHoldAndAppliesPendingMigrations(bool devMode)
    {
        var root = Path.Combine(AppContext.BaseDirectory, "database");
        await using var connection = await fixture.OpenAsync();
        Assert.NotNull(await SchemaInitializer.ChangeAsync(connection, root, SmtpServerVersion, true, default));
        using (var hold = SqliteDatabase.Command(connection, null,
            "CREATE TABLE SchemaMigrationHold (Id INTEGER PRIMARY KEY CHECK (Id = 1)); INSERT INTO SchemaMigrationHold VALUES (1);"))
        {
            await hold.ExecuteNonQueryAsync();
        }

        await SchemaInitializer.InitializeAsync(connection, root, devMode: devMode);
        var status = await SchemaInitializer.GetStatusAsync(connection, root, default);
        Assert.Null(status.PushVersion);
        Assert.Equal(SmtpServerVersion, status.RollbackVersion);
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
        Assert.Equal(5, Convert.ToInt32(await count.ExecuteScalarAsync()));
        using var table = SqliteDatabase.Command(connection, null, "SELECT COUNT(*) FROM sqlite_master WHERE name = 'MigrationTest';");
        Assert.Equal(0, Convert.ToInt32(await table.ExecuteScalarAsync()));
    }

    [Fact]
    public async Task RollbackScriptRemovesSchemaAndMigrationRecord()
    {
        await using var connection = await fixture.OpenAsync();
        using var transaction = connection.BeginTransaction();
        foreach (var version in new[] { SmtpServerVersion, SmtpPortVersion, ReminderVersion, "20261204000000", "20261203000000" })
        {
            using var rollback = SqliteDatabase.Command(connection, transaction, await ReadRollbackAsync(version));
            await rollback.ExecuteNonQueryAsync();
        }
        transaction.Commit();
        using var count = SqliteDatabase.Command(connection, null, "SELECT COUNT(*) FROM SchemaMigrations;");
        Assert.Equal(0, Convert.ToInt32(await count.ExecuteScalarAsync()));
        using var table = SqliteDatabase.Command(connection, null, """
            SELECT COUNT(*) FROM sqlite_master WHERE name IN (
                'Activities', 'MaintenanceEntries', 'Equipment', 'AccessRequests', 'ActivityReminders', 'ReminderSmtp');
            """);
        Assert.Equal(0, Convert.ToInt32(await table.ExecuteScalarAsync()));
    }

    [Fact]
    public async Task SmtpPortMigrationPreservesExistingSettingsAndDefaultsTo587()
    {
        await using var connection = await fixture.OpenAsync();
        using (var rollback = SqliteDatabase.Command(connection, null, await ReadRollbackAsync(SmtpServerVersion)))
        {
            await rollback.ExecuteNonQueryAsync();
        }
        using (var rollback = SqliteDatabase.Command(connection, null, await ReadRollbackAsync(SmtpPortVersion)))
        {
            await rollback.ExecuteNonQueryAsync();
        }
        using (var insert = SqliteDatabase.Command(connection, null, """
            INSERT INTO ReminderSmtp (Id, Username, Sender, Recipient, ProtectedSecret)
            VALUES (1, 'existing-user', 'sender@example.test', 'recipient@example.test', X'010203');
            """))
        {
            await insert.ExecuteNonQueryAsync();
        }
        await SchemaInitializer.InitializeAsync(connection, Path.Combine(AppContext.BaseDirectory, "database"));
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
        Assert.Equal(5, Convert.ToInt32(await version.ExecuteScalarAsync()));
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