using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Eklee.HomeMaintenance.Models;
using Microsoft.Data.Sqlite;

namespace Eklee.HomeMaintenance.Services;

public sealed class BackupApplicationVersion(Version value)
{
    public Version Value { get; } = value;

    public static Version? Parse(string? value) =>
        Version.TryParse(value, out var version) && version.Build >= 0 && version.Revision < 0 ? version : null;

    public bool IsCompatibleWith(Version? backupVersion) =>
        backupVersion is not null && backupVersion.Major == Value.Major && backupVersion.Minor == Value.Minor;

    public static BackupApplicationVersion FromReleaseManifest()
    {
        using var stream = typeof(BackupApplicationVersion).Assembly.GetManifestResourceStream("Eklee.HomeMaintenance.ReleaseManifest")
            ?? throw new InvalidOperationException("The release version is unavailable.");
        using var manifest = JsonDocument.Parse(stream);
        var version = Parse(manifest.RootElement.GetProperty("version").GetString())
            ?? throw new InvalidOperationException("The release version is invalid.");
        return new BackupApplicationVersion(version);
    }
}

public sealed record DatabaseBackup(string Id, DateTimeOffset CreatedAt, long Size, string Kind, string? ApplicationVersion);

public sealed record DatabaseBackupSummary(string Id, DateTimeOffset CreatedAt, long Size, string Kind, string? RestoreSeries,
    bool IsVersionCompatible);

public interface IDatabaseBackupStore
{
    Task<IReadOnlyList<DatabaseBackup>> ListAsync(CancellationToken cancellationToken);
    Task<string> UploadAsync(string id, string kind, string applicationVersion, Stream content, CancellationToken cancellationToken);
    Task MarkVerifiedAsync(string id, string version, CancellationToken cancellationToken);
    Task<string?> DownloadAsync(string id, Stream destination, string? version, CancellationToken cancellationToken);
    Task DeleteAsync(string id, CancellationToken cancellationToken);
}

public sealed class DatabaseBackupService(SqliteDatabase database, IDatabaseBackupStore store, TimeProvider clock, JobExecutionGate jobs,
    BackupApplicationVersion applicationVersion, ReminderSettingsService reminderSettings)
{
    private static readonly string MigrationsRoot = Path.Combine(AppContext.BaseDirectory, "database");

    public async Task<IReadOnlyList<DatabaseBackupSummary>> ListAsync(CancellationToken cancellationToken)
    {
        var backups = await store.ListAsync(cancellationToken);
        return backups.Select(backup =>
        {
            var backupVersion = BackupApplicationVersion.Parse(backup.ApplicationVersion);
            return new DatabaseBackupSummary(backup.Id, backup.CreatedAt, backup.Size, backup.Kind,
                backupVersion?.ToString(2), applicationVersion.IsCompatibleWith(backupVersion));
        }).ToArray();
    }

    public Task DeleteAsync(string id, CancellationToken cancellationToken)
    {
        ValidateId(id);
        return store.DeleteAsync(id, cancellationToken);
    }

    public async Task CreateAsync(CancellationToken cancellationToken)
    {
        var directory = Directory.CreateTempSubdirectory("home-maintenance-backup-");
        try
        {
            var snapshot = Path.Combine(directory.FullName, "backup.db");
            await database.ExecuteAsync(async connection =>
            {
                CreateSnapshot(connection, snapshot);
                await using var candidate = new SqliteConnection(new SqliteConnectionStringBuilder
                {
                    DataSource = snapshot, Mode = SqliteOpenMode.ReadOnly, Pooling = false, ForeignKeys = true
                }.ToString());
                await ValidateAsync(candidate, connection, cancellationToken);
                await UploadAsync(snapshot, "manual", cancellationToken);
                return true;
            }, cancellationToken);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    public async Task RestoreAsync(string id, CancellationToken cancellationToken)
    {
        ValidateId(id);
        using var restore = jobs.EnterRestore();
        var directory = Directory.CreateTempSubdirectory("home-maintenance-restore-");
        try
        {
            var candidatePath = Path.Combine(directory.FullName, "candidate.db");
            await using (var destination = File.Create(candidatePath))
            {
                var backupVersion = await store.DownloadAsync(id, destination, null, cancellationToken);
                if (!applicationVersion.IsCompatibleWith(BackupApplicationVersion.Parse(backupVersion)))
                {
                    throw new ApiException(422, ErrorCode.VALIDATION_ERROR, "The backup application version is missing or incompatible.");
                }
            }
            await database.ExecuteAsync(async connection =>
            {
                await using var candidate = new SqliteConnection(new SqliteConnectionStringBuilder
                {
                    DataSource = candidatePath, Mode = SqliteOpenMode.ReadWrite, Pooling = false, ForeignKeys = true
                }.ToString());
                await ValidateAsync(candidate, connection, cancellationToken);
                await IntegrationKeyService.RevokeRestoredKeysAsync(candidate, cancellationToken);
                var rollbackPath = Path.Combine(directory.FullName, "before-restore.db");
                CreateSnapshot(connection, rollbackPath);
                await using (var rollback = new SqliteConnection(new SqliteConnectionStringBuilder
                {
                    DataSource = rollbackPath, Mode = SqliteOpenMode.ReadOnly, Pooling = false, ForeignKeys = true
                }.ToString()))
                {
                    try
                    {
                        await ValidateAsync(rollback, connection, cancellationToken);
                    }
                    catch (ApiException exception) when (exception.StatusCode == 422)
                    {
                        throw new ApiException(422, ErrorCode.VALIDATION_ERROR, "The current database cannot be preserved for rollback.");
                    }
                }
                await UploadAsync(rollbackPath, "rollback", cancellationToken);
                candidate.BackupDatabase(connection);
                return true;
            }, cancellationToken);
            reminderSettings.NotifyCadenceChanged();
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private static void ValidateId(string id)
    {
        if (!Regex.IsMatch(id, @"\A[0-9]{19}-[a-f0-9]{32}\.db\z", RegexOptions.CultureInvariant))
        {
            throw new ApiException(400, ErrorCode.BAD_REQUEST, "Invalid backup identifier.");
        }
    }

    private async Task UploadAsync(string path, string kind, CancellationToken cancellationToken)
    {
        var reverseTicks = DateTime.MaxValue.Ticks - clock.GetUtcNow().UtcTicks;
        var id = $"{reverseTicks.ToString("D19", CultureInfo.InvariantCulture)}-{Guid.NewGuid():N}.db";
        await using var content = File.OpenRead(path);
        var version = await store.UploadAsync(id, kind, applicationVersion.Value.ToString(), content, cancellationToken);
        content.Position = 0;
        var expected = await SHA256.HashDataAsync(content, cancellationToken);
        var verificationPath = path + ".verified";
        await using (var verification = File.Create(verificationPath))
        {
            await store.DownloadAsync(id, verification, version, cancellationToken);
        }
        await using var verified = File.OpenRead(verificationPath);
        var actual = await SHA256.HashDataAsync(verified, cancellationToken);
        if (!CryptographicOperations.FixedTimeEquals(expected, actual))
        {
            throw new ApiException(503, ErrorCode.SERVICE_UNAVAILABLE, "The backup could not be verified.");
        }
        await store.MarkVerifiedAsync(id, version, cancellationToken);
    }

    private static void CreateSnapshot(SqliteConnection source, string destinationPath)
    {
        using var destination = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = destinationPath, Mode = SqliteOpenMode.ReadWriteCreate, Pooling = false
        }.ToString());
        destination.Open();
        source.BackupDatabase(destination);
    }

    internal static async Task ValidateAsync(SqliteConnection candidate, SqliteConnection live, CancellationToken cancellationToken)
    {
        try
        {
            await candidate.OpenAsync(cancellationToken);
            using var integrity = candidate.CreateCommand();
            integrity.CommandText = "PRAGMA integrity_check;";
            await using (var reader = await integrity.ExecuteReaderAsync(cancellationToken))
            {
                if (!await reader.ReadAsync(cancellationToken) || reader.GetString(0) != "ok" || await reader.ReadAsync(cancellationToken))
                {
                    throw new InvalidOperationException();
                }
            }
            using var foreignKeys = candidate.CreateCommand();
            foreignKeys.CommandText = "PRAGMA foreign_key_check;";
            await using (var reader = await foreignKeys.ExecuteReaderAsync(cancellationToken))
            {
                if (await reader.ReadAsync(cancellationToken)) throw new InvalidOperationException();
            }
            var candidateStatus = await SchemaInitializer.GetStatusAsync(candidate, MigrationsRoot, cancellationToken);
            var liveStatus = await SchemaInitializer.GetStatusAsync(live, MigrationsRoot, cancellationToken);
            if (!candidateStatus.Applied.SequenceEqual(liveStatus.Applied) ||
                !(await ReadSchemaAsync(candidate, cancellationToken)).SequenceEqual(await ReadSchemaAsync(live, cancellationToken)))
            {
                throw new InvalidOperationException();
            }
        }
        catch (Exception exception) when (exception is SqliteException or InvalidOperationException)
        {
            throw new ApiException(422, ErrorCode.VALIDATION_ERROR, "The backup is corrupt or incompatible with this database.");
        }
    }

    private static async Task<List<string>> ReadSchemaAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT type, name, tbl_name, coalesce(sql, '') FROM sqlite_schema WHERE name NOT LIKE 'sqlite!_%' ESCAPE '!' ORDER BY type, name;";
        var result = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            result.Add(string.Join('\0', Enumerable.Range(0, 4).Select(reader.GetString)));
        }
        return result;
    }
}