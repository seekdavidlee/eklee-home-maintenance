using Eklee.HomeMaintenance.Models;
using Microsoft.Data.Sqlite;

namespace Eklee.HomeMaintenance.Services;

public sealed class SqliteDatabase(string? connectionString, string contentRoot, int lockTimeoutSeconds = 2,
    ILogger<SqliteDatabase>? logger = null, bool devMode = false)
{
    private static readonly string MigrationsRoot = Path.Combine(AppContext.BaseDirectory, "database");
    private readonly SemaphoreSlim operationGate = new(1, 1);
    public bool DevMode { get; } = devMode;

    public async Task<T> ExecuteAsync<T>(Func<SqliteConnection, Task<T>> operation,
        CancellationToken cancellationToken = default)
    {
        return await ExecuteCoreAsync(operation, true, cancellationToken);
    }

    private async Task<T> ExecuteCoreAsync<T>(Func<SqliteConnection, Task<T>> operation, bool serialize,
        CancellationToken cancellationToken)
    {
        if (serialize) await operationGate.WaitAsync(cancellationToken);
        try
        {
            if (string.IsNullOrWhiteSpace(connectionString) || lockTimeoutSeconds is < 1 or > 5)
            {
                logger?.LogError("Persistence configuration is missing or invalid.");
                throw Unavailable();
            }
            var settings = new SqliteConnectionStringBuilder(connectionString)
            {
                ForeignKeys = true,
                DefaultTimeout = lockTimeoutSeconds,
                Pooling = false
            };
            if (string.IsNullOrWhiteSpace(settings.DataSource) || settings.DataSource == ":memory:"
                || settings.Mode == SqliteOpenMode.Memory)
            {
                logger?.LogError("Persistence requires a file-backed SQLite data source.");
                throw Unavailable();
            }
            settings.DataSource = Path.GetFullPath(settings.DataSource, contentRoot);
            Directory.CreateDirectory(Path.GetDirectoryName(settings.DataSource)!);
            await using var connection = new SqliteConnection(settings.ToString());
            await connection.OpenAsync(cancellationToken);
            return await operation(connection);
        }
        catch (Exception exception) when (exception is SqliteException or IOException
            or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            logger?.LogError(exception,
                "Persistence operation failed. SQLite error code: {SqliteErrorCode}; extended error code: {SqliteExtendedErrorCode}",
                (exception as SqliteException)?.SqliteErrorCode,
                (exception as SqliteException)?.SqliteExtendedErrorCode);
            throw Unavailable();
        }
        finally
        {
            if (serialize) operationGate.Release();
        }
    }

    public Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        return ExecuteAsync(async connection =>
        {
            await SchemaInitializer.InitializeAsync(connection, MigrationsRoot, cancellationToken, DevMode);
            return true;
        }, cancellationToken);
    }

    public Task<MigrationStatus> GetMigrationsAsync(CancellationToken cancellationToken) =>
        ExecuteAsync(connection => SchemaInitializer.GetStatusAsync(connection, MigrationsRoot, cancellationToken), cancellationToken);

    public Task<MigrationStatus?> ChangeMigrationAsync(string version, bool rollback, CancellationToken cancellationToken) =>
        ExecuteAsync(connection => SchemaInitializer.ChangeAsync(connection, MigrationsRoot, version, rollback, cancellationToken), cancellationToken);

    public Task<bool> HealthAsync(CancellationToken cancellationToken = default)
    {
        return ExecuteCoreAsync(async connection =>
        {
            using var command = Command(connection, null, DevMode
                ? "SELECT Version FROM SchemaMigrations LIMIT 1;"
                : "SELECT COUNT(*) FROM Activities;");
            await command.ExecuteScalarAsync(cancellationToken);
            return true;
        }, false, cancellationToken);
    }

    public static SqliteCommand Command(SqliteConnection connection, SqliteTransaction? transaction,
        string sql, params (string Name, object? Value)[] parameters)
    {
        var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }
        return command;
    }

    public static ApiException Unavailable()
    {
        return new ApiException(503, ErrorCode.SERVICE_UNAVAILABLE, "Persistence is unavailable.");
    }
}