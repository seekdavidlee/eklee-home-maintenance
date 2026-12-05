using Eklee.HomeMaintenance.Models;
using Microsoft.Data.Sqlite;

namespace Eklee.HomeMaintenance.Services;

public sealed class AccessRequestService(SqliteDatabase database)
{
    public Task<AccessRequest?> FindAsync(Guid tenant, Guid user, CancellationToken cancellationToken = default)
    {
        return database.ExecuteAsync(async connection =>
        {
            using var command = SqliteDatabase.Command(connection, null,
                "SELECT Id, TenantId, ObjectId, DisplayName, DisplayAddress, Status FROM AccessRequests WHERE TenantId = $tenant AND ObjectId = $user;",
                ("$tenant", tenant.ToString("D")), ("$user", user.ToString("D")));
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            return await reader.ReadAsync(cancellationToken) ? Read(reader) : null;
        }, cancellationToken);
    }

    public Task<AccessRequest> SubmitAsync(Guid tenant, Guid user, string? name, string? address,
        CancellationToken cancellationToken = default)
    {
        return database.ExecuteAsync(async connection =>
        {
            using var transaction = connection.BeginTransaction(deferred: false);
            using var command = SqliteDatabase.Command(connection, transaction, """
                INSERT INTO AccessRequests (TenantId, ObjectId, DisplayName, DisplayAddress, Status)
                VALUES ($tenant, $user, $name, $address, 'Pending')
                ON CONFLICT (TenantId, ObjectId) DO UPDATE SET Status = 'Pending', DisplayName = $name, DisplayAddress = $address
                WHERE Status = 'Revoked';
                """, ("$tenant", tenant.ToString("D")), ("$user", user.ToString("D")),
                ("$name", Limit(name)), ("$address", Limit(address)));
            await command.ExecuteNonQueryAsync(cancellationToken);
            using var find = SqliteDatabase.Command(connection, transaction,
                "SELECT Id, TenantId, ObjectId, DisplayName, DisplayAddress, Status FROM AccessRequests WHERE TenantId = $tenant AND ObjectId = $user;",
                ("$tenant", tenant.ToString("D")), ("$user", user.ToString("D")));
            AccessRequest request;
            await using (var reader = await find.ExecuteReaderAsync(cancellationToken))
            {
                await reader.ReadAsync(cancellationToken);
                request = Read(reader);
            }
            if (request.Status is not "Pending")
            {
                throw new ApiException(409, ErrorCode.CONFLICT, "The existing request cannot be submitted again.");
            }
            transaction.Commit();
            return request;
        }, cancellationToken);
    }

    public Task<PagedResult<AccessRequest>> ListAsync(string status, int page, int pageSize,
        CancellationToken cancellationToken = default)
    {
        if (status is not ("Pending" or "Approved" or "Declined"))
        {
            throw new ApiException(400, ErrorCode.BAD_REQUEST, "Invalid access request status.");
        }
        var offset = Extensions.ValidatePagination(page, pageSize);
        return database.ExecuteAsync(async connection =>
        {
            using var transaction = connection.BeginTransaction(deferred: true);
            using var count = SqliteDatabase.Command(connection, transaction,
                "SELECT COUNT(*) FROM AccessRequests WHERE Status = $status;", ("$status", status));
            var total = Convert.ToInt64(await count.ExecuteScalarAsync(cancellationToken));
            using var command = SqliteDatabase.Command(connection, transaction,
                "SELECT Id, TenantId, ObjectId, DisplayName, DisplayAddress, Status FROM AccessRequests WHERE Status = $status ORDER BY Id LIMIT $limit OFFSET $offset;",
                ("$status", status), ("$limit", pageSize), ("$offset", offset));
            var items = new List<AccessRequest>();
            await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
            {
                while (await reader.ReadAsync(cancellationToken))
                {
                    items.Add(Read(reader));
                }
            }
            transaction.Commit();
            return new PagedResult<AccessRequest>(items, page, pageSize, total);
        }, cancellationToken);
    }

    public Task ChangeStatusAsync(long id, string action, Guid adminTenant, Guid adminUser, CancellationToken cancellationToken = default)
    {
        Extensions.ValidateId(id);
        var (status, allowed) = action switch
        {
            "approve" => ("Approved", "Pending,Declined"),
            "decline" => ("Declined", "Pending"),
            "revoke" => ("Revoked", "Approved"),
            _ => throw new ApiException(400, ErrorCode.BAD_REQUEST, "Invalid access request action.")
        };
        return database.ExecuteAsync(async connection =>
        {
            using var command = SqliteDatabase.Command(connection, null, """
                UPDATE AccessRequests SET Status = $status
                WHERE Id = $id AND (Status = $first OR Status = $second)
                    AND NOT (TenantId = $adminTenant AND ObjectId = $adminUser);
                """, ("$status", status), ("$id", id), ("$first", allowed.Split(',')[0]),
                ("$second", allowed.Split(',')[^1]), ("$adminTenant", adminTenant.ToString("D")),
                ("$adminUser", adminUser.ToString("D")));
            if (await command.ExecuteNonQueryAsync(cancellationToken) != 1)
            {
                throw new ApiException(409, ErrorCode.CONFLICT, "The access request cannot be changed.");
            }
            return true;
        }, cancellationToken);
    }

    private static string? Limit(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? null : value[..Math.Min(value.Length, 256)];
    }

    private static AccessRequest Read(SqliteDataReader reader)
    {
        return new AccessRequest(reader.GetInt64(0), reader.GetString(1), reader.GetString(2),
            reader.IsDBNull(3) ? null : reader.GetString(3), reader.IsDBNull(4) ? null : reader.GetString(4), reader.GetString(5));
    }
}