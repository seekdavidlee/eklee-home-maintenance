using Eklee.HomeMaintenance.Models;
using Eklee.HomeMaintenance.Services;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace Eklee.HomeMaintenance.Tests;

public sealed class SchemaInitializerTests : IDisposable
{
    private readonly SqliteFixture fixture = new();

    [Fact]
    public async Task InitializesVersionTwoIndexesAndNoSeedsAtContentRoot()
    {
        await fixture.Database.HealthAsync();
        Assert.True(File.Exists(Path.Combine(fixture.Root, "data", "test.db")));
        Assert.Empty((await fixture.Activities.ListAsync()).Items);
        Assert.Empty((await fixture.Entries.ListAsync(new())).Items);
        await using var connection = await fixture.OpenAsync();
        using var version = SqliteDatabase.Command(connection, null, "PRAGMA user_version;");
        Assert.Equal(SchemaInitializer.CurrentVersion, Convert.ToInt32(await version.ExecuteScalarAsync()));
        using var indexes = SqliteDatabase.Command(connection, null,
            "SELECT COUNT(*) FROM sqlite_master WHERE type = 'index' AND name LIKE 'IX_%';");
        Assert.Equal(3, Convert.ToInt32(await indexes.ExecuteScalarAsync()));
    }

    [Fact]
    public async Task UpgradesVersionOneTransactionallyWithoutLosingRecords()
    {
        var activity = await fixture.Activities.CreateAsync(new("Existing", null));
        var entry = await fixture.Entries.CreateAsync(new(activity.Id, "2026-01-01", null));
        await using (var connection = await fixture.OpenAsync())
        {
            using var downgrade = SqliteDatabase.Command(connection, null, """
                DROP INDEX IX_MaintenanceEntries_Activity_Date_Id;
                DROP INDEX IX_MaintenanceEntries_Date_Id;
                DROP INDEX IX_Activities_Archived_Id;
                PRAGMA user_version = 1;
                """);
            await downgrade.ExecuteNonQueryAsync();
            await SchemaInitializer.InitializeAsync(connection);
            await SchemaInitializer.InitializeAsync(connection);
            using var version = SqliteDatabase.Command(connection, null, "PRAGMA user_version;");
            Assert.Equal(2, Convert.ToInt32(await version.ExecuteScalarAsync()));
        }
        Assert.Equal(entry, await fixture.Entries.GetAsync(entry.Id));
    }

    [Fact]
    public async Task FailedUpgradeRollsBackNewIndexesAndVersion()
    {
        await using var connection = await fixture.OpenAsync();
        using var setup = SqliteDatabase.Command(connection, null,
            "DROP INDEX IX_MaintenanceEntries_Activity_Date_Id; PRAGMA user_version = 1;");
        await setup.ExecuteNonQueryAsync();
        await Assert.ThrowsAsync<SqliteException>(() => SchemaInitializer.InitializeAsync(connection));
        using var version = SqliteDatabase.Command(connection, null, "PRAGMA user_version;");
        Assert.Equal(1, Convert.ToInt32(await version.ExecuteScalarAsync()));
        using var index = SqliteDatabase.Command(connection, null,
            "SELECT COUNT(*) FROM sqlite_master WHERE name = 'IX_MaintenanceEntries_Activity_Date_Id';");
        Assert.Equal(0, Convert.ToInt32(await index.ExecuteScalarAsync()));
    }

    [Fact]
    public async Task FutureSchemaIsUnavailableNotSilentlyDowngraded()
    {
        await using (var connection = await fixture.OpenAsync())
        {
            using var version = SqliteDatabase.Command(connection, null, "PRAGMA user_version = 99;");
            await version.ExecuteNonQueryAsync();
        }
        await SqliteFixture.ErrorAsync(503, () => fixture.Database.HealthAsync());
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
            await fixture.Database.HealthAsync();
        });
        await Task.WhenAll(Initialize(), Initialize());
        Assert.Empty((await fixture.Activities.ListAsync()).Items);
        await using var connection = await fixture.OpenAsync();
        using var version = SqliteDatabase.Command(connection, null, "PRAGMA user_version;");
        Assert.Equal(2, Convert.ToInt32(await version.ExecuteScalarAsync()));
    }

    public void Dispose() => fixture.Dispose();
}