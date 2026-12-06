using System.Globalization;
using Eklee.HomeMaintenance.Models;
using Microsoft.Data.Sqlite;

namespace Eklee.HomeMaintenance.Services;

public static class SchemaInitializer
{
    public static async Task InitializeAsync(SqliteConnection connection, string migrationsRoot,
        CancellationToken cancellationToken = default, bool devMode = false)
    {
        var directories = GetDirectories(migrationsRoot);
        using var transaction = connection.BeginTransaction(deferred: false);
        await ExecuteAsync(connection, transaction,
            "CREATE TABLE IF NOT EXISTS SchemaMigrations (Version TEXT PRIMARY KEY NOT NULL);", cancellationToken);
        var applied = await ReadHistoryAsync(connection, transaction, directories, cancellationToken);
        if (devMode)
        {
            await ExecuteAsync(connection, transaction,
                "CREATE TABLE IF NOT EXISTS SchemaMigrationHold (Id INTEGER PRIMARY KEY CHECK (Id = 1));", cancellationToken);
            using var hold = SqliteDatabase.Command(connection, transaction, "SELECT Id FROM SchemaMigrationHold;");
            if (await hold.ExecuteScalarAsync(cancellationToken) is not null)
            {
                transaction.Commit();
                return;
            }
        }
        else
        {
            await ExecuteAsync(connection, transaction, "DROP TABLE IF EXISTS SchemaMigrationHold;", cancellationToken);
        }
        foreach (var directory in directories.Skip(applied.Count))
        {
            await PushAsync(connection, transaction, directory, cancellationToken);
        }
        transaction.Commit();
    }

    public static async Task<MigrationStatus> GetStatusAsync(SqliteConnection connection, string migrationsRoot,
        CancellationToken cancellationToken)
    {
        var directories = GetDirectories(migrationsRoot);
        using var transaction = connection.BeginTransaction(deferred: true);
        var applied = await ReadHistoryAsync(connection, transaction, directories, cancellationToken);
        return Describe(applied, directories);
    }

    public static async Task<MigrationStatus?> ChangeAsync(SqliteConnection connection, string migrationsRoot,
        string version, bool rollback, CancellationToken cancellationToken)
    {
        var directories = GetDirectories(migrationsRoot);
        using var transaction = connection.BeginTransaction(deferred: false);
        var applied = await ReadHistoryAsync(connection, transaction, directories, cancellationToken);
        var status = Describe(applied, directories);
        if (version != (rollback ? status.RollbackVersion : status.PushVersion))
        {
            return null;
        }

        if (rollback)
        {
            var sql = await File.ReadAllTextAsync(Path.Combine(directories[applied.Count - 1], "rollback.sql"), cancellationToken);
            await ExecuteAsync(connection, transaction, sql, cancellationToken);
            var remaining = await ReadHistoryAsync(connection, transaction, directories, cancellationToken);
            if (remaining.Count != applied.Count - 1)
            {
                throw new InvalidOperationException("Rollback did not remove exactly one migration from history.");
            }
            applied = remaining;
        }
        else
        {
            await PushAsync(connection, transaction, directories[applied.Count], cancellationToken);
            applied.Add(version);
        }

        await ExecuteAsync(connection, transaction, applied.Count == directories.Length
            ? "DELETE FROM SchemaMigrationHold;"
            : "INSERT OR IGNORE INTO SchemaMigrationHold (Id) VALUES (1);", cancellationToken);
        transaction.Commit();
        return Describe(applied, directories);
    }

    private static MigrationStatus Describe(List<string> applied, string[] directories) => new(
        applied, applied.LastOrDefault(), applied.Count < directories.Length ? Path.GetFileName(directories[applied.Count]) : null);

    private static string[] GetDirectories(string migrationsRoot)
    {
        var directories = Directory.GetDirectories(migrationsRoot)
            .OrderBy(Path.GetFileName, StringComparer.Ordinal).ToArray();
        if (directories.Length == 0 || directories.Any(directory =>
            !DateTime.TryParseExact(Path.GetFileName(directory), "yyyyMMddHHmmss", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out _) || !File.Exists(Path.Combine(directory, "push.sql"))
                || !File.Exists(Path.Combine(directory, "rollback.sql"))))
        {
            throw new InvalidOperationException("Invalid database migrations directory.");
        }
        return directories;
    }

    private static async Task<List<string>> ReadHistoryAsync(SqliteConnection connection, SqliteTransaction transaction,
        string[] directories, CancellationToken cancellationToken)
    {
        using var getHistory = SqliteDatabase.Command(connection, transaction,
            "SELECT Version FROM SchemaMigrations ORDER BY Version;");
        var applied = new List<string>();
        await using (var reader = await getHistory.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                applied.Add(reader.GetString(0));
            }
        }
        var versions = directories.Select(directory => Path.GetFileName(directory)!).ToArray();
        if (applied.Count > versions.Length || !applied.SequenceEqual(versions.Take(applied.Count)))
        {
            throw new InvalidOperationException("Database migration history does not match available migrations.");
        }
        return applied;
    }

    private static async Task PushAsync(SqliteConnection connection, SqliteTransaction transaction, string directory,
        CancellationToken cancellationToken)
    {
        var sql = await File.ReadAllTextAsync(Path.Combine(directory, "push.sql"), cancellationToken);
        await ExecuteAsync(connection, transaction, sql, cancellationToken);
        using var record = SqliteDatabase.Command(connection, transaction,
            "INSERT INTO SchemaMigrations (Version) VALUES ($version);", ("$version", Path.GetFileName(directory)));
        await record.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task ExecuteAsync(SqliteConnection connection, SqliteTransaction transaction, string sql,
        CancellationToken cancellationToken)
    {
        using var command = SqliteDatabase.Command(connection, transaction, sql);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}