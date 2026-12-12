using Eklee.HomeMaintenance.Models;
using FluentValidation;
using Microsoft.Data.Sqlite;

namespace Eklee.HomeMaintenance.Services;

public sealed class MaintenanceEntryService(SqliteDatabase database, IValidator<MaintenanceEntryRequest> validator)
    : IMaintenanceEntryService
{
    public Task<MaintenanceEntry> CreateAsync(MaintenanceEntryRequest request, CancellationToken cancellationToken = default)
    {
        validator.ValidateRequest(request);
        CalendarDate.TryParse(request.MaintenanceDate, out var date);
        return database.ExecuteAsync(async connection =>
        {
            using var transaction = connection.BeginTransaction(deferred: false);
            var activity = await RequireActiveAsync(connection, transaction, request.ActivityId, cancellationToken);
            using var command = SqliteDatabase.Command(connection, transaction, """
                INSERT INTO MaintenanceEntries(ActivityId, MaintenanceDate, Notes)
                VALUES ($activityId, $date, $notes) RETURNING Id;
                """, ("$activityId", request.ActivityId), ("$date", CalendarDate.Format(date)), ("$notes", request.Notes));
            var id = Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken));
            if (activity.Schedule is not null)
            {
                var completed = await ActivityService.FindAsync(connection, transaction, activity.Id, cancellationToken);
                if (string.CompareOrdinal(completed.NextDueDate, activity.NextDueDate) > 0)
                {
                    using var rearm = SqliteDatabase.Command(connection, transaction, """
                        UPDATE ActivityReminders SET RearmedDueDate = $dueDate
                        WHERE ActivityId = $activityId AND Recurring = 1;
                        """, ("$dueDate", completed.NextDueDate), ("$activityId", activity.Id));
                    await rearm.ExecuteNonQueryAsync(cancellationToken);
                }
            }
            transaction.Commit();
            return new MaintenanceEntry(id, request.ActivityId, date, request.Notes);
        }, cancellationToken);
    }

    public Task<PagedResult<MaintenanceEntry>> ListAsync(HistoryQuery query, CancellationToken cancellationToken = default)
    {
        var offset = Extensions.ValidatePagination(query.Page, query.PageSize);
        if (query.ActivityId.HasValue)
        {
            Extensions.ValidateId(query.ActivityId.Value);
        }
        DateOnly? from = null;
        DateOnly? to = null;
        if (query.FromDate is not null)
        {
            if (!CalendarDate.TryParse(query.FromDate, out var date))
            {
                throw new ApiException(400, ErrorCode.BAD_REQUEST, "Invalid history date bounds.");
            }
            from = date;
        }
        if (query.ToDate is not null)
        {
            if (!CalendarDate.TryParse(query.ToDate, out var date))
            {
                throw new ApiException(400, ErrorCode.BAD_REQUEST, "Invalid history date bounds.");
            }
            to = date;
        }
        if (from > to)
        {
            throw new ApiException(400, ErrorCode.BAD_REQUEST, "History date bounds are reversed.");
        }
        var clauses = new List<string>();
        var parameters = new List<(string Name, object? Value)>();
        if (query.ActivityId.HasValue)
        {
            clauses.Add("ActivityId = $activityId");
            parameters.Add(("$activityId", query.ActivityId.Value));
        }
        if (from.HasValue)
        {
            clauses.Add("MaintenanceDate >= $from");
            parameters.Add(("$from", CalendarDate.Format(from.Value)));
        }
        if (to.HasValue)
        {
            clauses.Add("MaintenanceDate <= $to");
            parameters.Add(("$to", CalendarDate.Format(to.Value)));
        }
        var where = clauses.Count == 0 ? "" : " WHERE " + string.Join(" AND ", clauses);
        return database.ExecuteAsync(async connection =>
        {
            using var transaction = connection.BeginTransaction(deferred: true);
            using var count = SqliteDatabase.Command(connection, transaction,
                "SELECT COUNT(*) FROM MaintenanceEntries" + where, parameters.ToArray());
            var total = Convert.ToInt64(await count.ExecuteScalarAsync(cancellationToken));
            var pageParameters = parameters.Concat(new (string Name, object? Value)[]
                { ("$limit", query.PageSize), ("$offset", offset) }).ToArray();
            using var command = SqliteDatabase.Command(connection, transaction,
                "SELECT Id, ActivityId, MaintenanceDate, Notes FROM MaintenanceEntries" + where
                + " ORDER BY MaintenanceDate DESC, Id DESC LIMIT $limit OFFSET $offset;", pageParameters);
            var items = new List<MaintenanceEntry>();
            await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
            {
                while (await reader.ReadAsync(cancellationToken))
                {
                    items.Add(Read(reader));
                }
            }
            transaction.Commit();
            return new PagedResult<MaintenanceEntry>(items, query.Page, query.PageSize, total);
        }, cancellationToken);
    }

    public Task<MaintenanceEntry> GetAsync(long id, CancellationToken cancellationToken = default)
    {
        Extensions.ValidateId(id);
        return database.ExecuteAsync(connection => FindAsync(connection, null, id, cancellationToken), cancellationToken);
    }

    public Task<MaintenanceEntry> UpdateAsync(long id, MaintenanceEntryRequest request,
        CancellationToken cancellationToken = default)
    {
        Extensions.ValidateId(id);
        validator.ValidateRequest(request);
        CalendarDate.TryParse(request.MaintenanceDate, out var date);
        return database.ExecuteAsync(async connection =>
        {
            using var transaction = connection.BeginTransaction(deferred: false);
            var entry = await FindAsync(connection, transaction, id, cancellationToken);
            if (entry.ActivityId != request.ActivityId)
            {
                await RequireActiveAsync(connection, transaction, request.ActivityId, cancellationToken);
            }
            using var command = SqliteDatabase.Command(connection, transaction, """
                UPDATE MaintenanceEntries SET ActivityId = $activityId, MaintenanceDate = $date, Notes = $notes
                WHERE Id = $id;
                """, ("$activityId", request.ActivityId), ("$date", CalendarDate.Format(date)),
                ("$notes", request.Notes), ("$id", id));
            await command.ExecuteNonQueryAsync(cancellationToken);
            transaction.Commit();
            return entry with { ActivityId = request.ActivityId, MaintenanceDate = date, Notes = request.Notes };
        }, cancellationToken);
    }

    public async Task DeleteAsync(long id, CancellationToken cancellationToken = default)
    {
        Extensions.ValidateId(id);
        await database.ExecuteAsync(async connection =>
        {
            using var transaction = connection.BeginTransaction(deferred: false);
            using var command = SqliteDatabase.Command(connection, transaction,
                "DELETE FROM MaintenanceEntries WHERE Id = $id;", ("$id", id));
            if (await command.ExecuteNonQueryAsync(cancellationToken) == 0)
            {
                throw new ApiException(404, ErrorCode.NOT_FOUND, "Maintenance entry was not found.");
            }
            transaction.Commit();
            return true;
        }, cancellationToken);
    }

    private static async Task<Activity> RequireActiveAsync(SqliteConnection connection, SqliteTransaction transaction,
        long id, CancellationToken cancellationToken)
    {
        var activity = await ActivityService.FindAsync(connection, transaction, id, cancellationToken);
        if (activity.IsArchived)
        {
            throw new ApiException(409, ErrorCode.CONFLICT, "An active activity is required.");
        }
        return activity;
    }

    private static async Task<MaintenanceEntry> FindAsync(SqliteConnection connection, SqliteTransaction? transaction,
        long id, CancellationToken cancellationToken)
    {
        using var command = SqliteDatabase.Command(connection, transaction,
            "SELECT Id, ActivityId, MaintenanceDate, Notes FROM MaintenanceEntries WHERE Id = $id;", ("$id", id));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            throw new ApiException(404, ErrorCode.NOT_FOUND, "Maintenance entry was not found.");
        }
        return Read(reader);
    }

    private static MaintenanceEntry Read(SqliteDataReader reader)
    {
        if (!CalendarDate.TryParse(reader.GetString(2), out var date))
        {
            throw SqliteDatabase.Unavailable();
        }
        return new MaintenanceEntry(reader.GetInt64(0), reader.GetInt64(1), date,
            reader.IsDBNull(3) ? null : reader.GetString(3));
    }
}