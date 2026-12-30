using System.Buffers;
using System.Globalization;
using System.Security.Cryptography;
using Eklee.HomeMaintenance.Models;
using Microsoft.Data.Sqlite;

namespace Eklee.HomeMaintenance.Services;

public sealed class IntegrationKeyService(SqliteDatabase database, TimeProvider clock)
{
    private const int SecretSize = 32;

    public Task<CreatedIntegrationKey> CreateAsync(string name, bool readActivities, bool readMaintenanceEntries,
        CancellationToken cancellationToken) => database.ExecuteAsync(async connection =>
    {
        var secret = RandomNumberGenerator.GetBytes(SecretSize);
        var key = Convert.ToHexStringLower(secret);
        var prefix = key[..3];
        var createdAt = clock.GetUtcNow();
        using var command = SqliteDatabase.Command(connection, null, """
            INSERT INTO IntegrationKeys (IntegrationName, KeyPrefix, KeyDigest, CreatedAt, ReadActivities, ReadMaintenanceEntries)
            VALUES ($name, $prefix, $digest, $createdAt, $activities, $entries)
            RETURNING Id;
            """, ("$name", name), ("$prefix", prefix), ("$digest", SHA256.HashData(secret)),
            ("$createdAt", createdAt.ToString("O", CultureInfo.InvariantCulture)),
            ("$activities", readActivities), ("$entries", readMaintenanceEntries));
        var id = (long)(await command.ExecuteScalarAsync(cancellationToken))!;
        return new CreatedIntegrationKey(new IntegrationKey(id, name, prefix, createdAt, readActivities,
            readMaintenanceEntries, false), key);
    }, cancellationToken);

    public Task<PagedResult<IntegrationKey>> ListAsync(int page, int pageSize, CancellationToken cancellationToken)
    {
        var offset = Extensions.ValidatePagination(page, pageSize);
        return database.ExecuteAsync(async connection =>
        {
            using var transaction = connection.BeginTransaction(deferred: true);
            using var count = SqliteDatabase.Command(connection, transaction, "SELECT COUNT(*) FROM IntegrationKeys;");
            var total = Convert.ToInt32(await count.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);
            using var command = SqliteDatabase.Command(connection, transaction, """
                SELECT Id, IntegrationName, KeyPrefix, CreatedAt, ReadActivities, ReadMaintenanceEntries, Revoked
                FROM IntegrationKeys ORDER BY Id DESC LIMIT $limit OFFSET $offset;
                """, ("$limit", pageSize), ("$offset", offset));
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            var items = new List<IntegrationKey>();
            while (await reader.ReadAsync(cancellationToken))
            {
                items.Add(new IntegrationKey(reader.GetInt64(0), reader.GetString(1), reader.GetString(2),
                    DateTimeOffset.Parse(reader.GetString(3), CultureInfo.InvariantCulture), reader.GetBoolean(4),
                    reader.GetBoolean(5), reader.GetBoolean(6)));
            }
            return new PagedResult<IntegrationKey>(items, page, pageSize, total);
        }, cancellationToken);
    }

    public Task<bool> RevokeAsync(long id, CancellationToken cancellationToken) => database.ExecuteAsync(async connection =>
    {
        using var command = SqliteDatabase.Command(connection, null,
            "UPDATE IntegrationKeys SET Revoked = 1 WHERE Id = $id;", ("$id", id));
        return await command.ExecuteNonQueryAsync(cancellationToken) == 1;
    }, cancellationToken);

    internal static async Task RevokeRestoredKeysAsync(SqliteConnection candidate, CancellationToken cancellationToken)
    {
        using var table = SqliteDatabase.Command(candidate, null,
            "SELECT 1 FROM sqlite_schema WHERE type = 'table' AND name = 'IntegrationKeys';");
        if (await table.ExecuteScalarAsync(cancellationToken) is not null)
        {
            using var revoke = SqliteDatabase.Command(candidate, null, "UPDATE IntegrationKeys SET Revoked = 1 WHERE Revoked = 0;");
            await revoke.ExecuteNonQueryAsync(cancellationToken);
        }
    }

    public Task<(bool ReadActivities, bool ReadMaintenanceEntries)?> VerifyAsync(string key, CancellationToken cancellationToken)
    {
        Span<byte> secret = stackalloc byte[SecretSize];
        if (key.Length != SecretSize * 2 || Convert.FromHexString(key.AsSpan(), secret, out _, out _) != OperationStatus.Done)
        {
            return Task.FromResult<(bool, bool)?>(null);
        }
        var digest = SHA256.HashData(secret);
        return database.ExecuteAsync<(bool, bool)?>(async connection =>
        {
            using var command = SqliteDatabase.Command(connection, null, """
                SELECT ReadActivities, ReadMaintenanceEntries FROM IntegrationKeys WHERE KeyDigest = $digest AND Revoked = 0;
                """, ("$digest", digest));
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            return await reader.ReadAsync(cancellationToken) ? (reader.GetBoolean(0), reader.GetBoolean(1)) : null;
        }, cancellationToken);
    }
}