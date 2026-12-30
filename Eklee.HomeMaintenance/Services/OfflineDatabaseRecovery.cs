using Microsoft.Data.Sqlite;

namespace Eklee.HomeMaintenance.Services;

public static class OfflineDatabaseRecovery
{
    private const long MaximumBackupBytes = 256L * 1024 * 1024;

    public static async Task<string?> RestoreAsync(string backupPath, string databasePath, string backupVersion,
        BackupApplicationVersion applicationVersion, bool writersStopped, CancellationToken cancellationToken = default)
    {
        if (!writersStopped) throw new InvalidOperationException("Confirm all database writers are stopped before recovery.");
        if (!applicationVersion.IsCompatibleWith(BackupApplicationVersion.Parse(backupVersion)))
            throw new InvalidOperationException("The backup application version is missing or incompatible.");

        backupPath = Path.GetFullPath(backupPath);
        databasePath = Path.GetFullPath(databasePath);
        if (string.Equals(backupPath, databasePath, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            throw new InvalidOperationException("The backup and live database paths must be different.");
        if ((File.GetAttributes(backupPath) & FileAttributes.ReparsePoint) != 0 ||
            (File.Exists(databasePath) && (File.GetAttributes(databasePath) & FileAttributes.ReparsePoint) != 0))
            throw new InvalidOperationException("Backup and database files must not be symbolic links.");
        if (new FileInfo(backupPath).Length > MaximumBackupBytes)
            throw new InvalidOperationException("The backup exceeds the size limit.");
        if (new[] { "-journal", "-wal", "-shm" }.Any(suffix => File.Exists(databasePath + suffix)))
            throw new InvalidOperationException("SQLite sidecar files exist; preserve and investigate them before recovery.");

        var stagingPath = Path.Combine(Path.GetDirectoryName(databasePath)!, $".recovery-{Guid.NewGuid():N}.db");
        try
        {
            File.Copy(backupPath, stagingPath);
            await using var reference = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = ":memory:", ForeignKeys = true, Pooling = false
            }.ToString());
            await reference.OpenAsync(cancellationToken);
            await SchemaInitializer.InitializeAsync(reference, Path.Combine(AppContext.BaseDirectory, "database"), cancellationToken);
            await using (var candidate = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = stagingPath, Mode = SqliteOpenMode.ReadWrite, ForeignKeys = true, Pooling = false
            }.ToString()))
            {
                await DatabaseBackupService.ValidateAsync(candidate, reference, cancellationToken);
                using var journalMode = candidate.CreateCommand();
                journalMode.CommandText = "PRAGMA journal_mode;";
                if (!string.Equals(await journalMode.ExecuteScalarAsync(cancellationToken) as string, "delete", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("The backup must use SQLite DELETE journal mode.");
                await IntegrationKeyService.RevokeRestoredKeysAsync(candidate, cancellationToken);
            }

            string? preservedPath = null;
            if (File.Exists(databasePath))
            {
                preservedPath = databasePath + $".before-restore-{Guid.NewGuid():N}";
                File.Copy(databasePath, preservedPath);
            }
            File.Move(stagingPath, databasePath, overwrite: preservedPath is not null);
            return preservedPath;
        }
        finally
        {
            if (File.Exists(stagingPath)) File.Delete(stagingPath);
        }
    }
}