using System.Globalization;
using Microsoft.Data.Sqlite;

namespace Eklee.HomeMaintenance.Services;

public static class SchemaInitializer
{
    public static async Task InitializeAsync(SqliteConnection connection, string migrationsRoot,
        CancellationToken cancellationToken = default)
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
        using var transaction = connection.BeginTransaction(deferred: false);
        using var createHistory = SqliteDatabase.Command(connection, transaction,
            "CREATE TABLE IF NOT EXISTS SchemaMigrations (Version TEXT PRIMARY KEY NOT NULL);");
        await createHistory.ExecuteNonQueryAsync(cancellationToken);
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
        foreach (var directory in directories.Skip(applied.Count))
        {
            var sql = await File.ReadAllTextAsync(Path.Combine(directory, "push.sql"), cancellationToken);
            using var migration = SqliteDatabase.Command(connection, transaction, sql);
            await migration.ExecuteNonQueryAsync(cancellationToken);
            using var record = SqliteDatabase.Command(connection, transaction,
                "INSERT INTO SchemaMigrations (Version) VALUES ($version);", ("$version", Path.GetFileName(directory)));
            await record.ExecuteNonQueryAsync(cancellationToken);
        }
        transaction.Commit();
    }
}