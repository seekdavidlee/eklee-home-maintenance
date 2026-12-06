using Eklee.HomeMaintenance.Models;
using FluentValidation;
using Microsoft.Data.Sqlite;

namespace Eklee.HomeMaintenance.Services;

public sealed class ActivityService(SqliteDatabase database, IValidator<ActivityRequest> validator) : IActivityService
{
    private const string ActivityQuery = """
        SELECT Id, Name, Description, IsArchived, ScheduleInterval, ScheduleUnit, FirstDueDate,
            CASE WHEN ScheduleInterval IS NOT NULL THEN (
                SELECT MaintenanceDate FROM MaintenanceEntries WHERE ActivityId = Activities.Id
                ORDER BY MaintenanceDate DESC, Id DESC LIMIT 1
            ) END, EquipmentId, (SELECT Name FROM Equipment WHERE Id = Activities.EquipmentId)
        FROM Activities
        """;

    public Task<Activity> CreateAsync(ActivityRequest request, CancellationToken cancellationToken = default)
    {
        validator.ValidateRequest(request);
        return database.ExecuteAsync(async connection =>
        {
            using var transaction = connection.BeginTransaction(deferred: false);
            await ValidateEquipmentAsync(connection, transaction, request.EquipmentId, cancellationToken);
            using var command = SqliteDatabase.Command(connection, transaction, """
                INSERT INTO Activities(Name, Description, ScheduleInterval, ScheduleUnit, FirstDueDate, EquipmentId)
                VALUES ($name, $description, $interval, $unit, $firstDueDate, $equipmentId) RETURNING Id;
                """, ("$name", request.Name!.Trim()), ("$description", request.Description),
                ("$interval", request.Schedule?.Interval), ("$unit", request.Schedule?.Unit),
                ("$firstDueDate", request.Schedule?.FirstDueDate), ("$equipmentId", request.EquipmentId));
            var id = Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken));
            var activity = await FindAsync(connection, transaction, id, cancellationToken);
            transaction.Commit();
            return activity;
        }, cancellationToken);
    }

    public Task<PagedResult<Activity>> ListAsync(int page = 1, int pageSize = 20,
        bool includeArchived = false, CancellationToken cancellationToken = default)
    {
        var offset = Extensions.ValidatePagination(page, pageSize);
        return database.ExecuteAsync(async connection =>
        {
            using var transaction = connection.BeginTransaction(deferred: true);
            var where = includeArchived ? "" : " WHERE IsArchived = 0";
            using var count = SqliteDatabase.Command(connection, transaction, "SELECT COUNT(*) FROM Activities" + where);
            var total = Convert.ToInt64(await count.ExecuteScalarAsync(cancellationToken));
            using var command = SqliteDatabase.Command(connection, transaction,
                ActivityQuery + where + " ORDER BY Id LIMIT $limit OFFSET $offset;",
                ("$limit", pageSize), ("$offset", offset));
            var items = new List<Activity>();
            await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
            {
                while (await reader.ReadAsync(cancellationToken))
                {
                    items.Add(Read(reader));
                }
            }
            transaction.Commit();
            return new PagedResult<Activity>(items, page, pageSize, total);
        }, cancellationToken);
    }

    public Task<Activity> GetAsync(long id, CancellationToken cancellationToken = default)
    {
        Extensions.ValidateId(id);
        return database.ExecuteAsync(connection => FindAsync(connection, null, id, cancellationToken), cancellationToken);
    }

    public Task<Activity> UpdateAsync(long id, ActivityRequest request, CancellationToken cancellationToken = default)
    {
        Extensions.ValidateId(id);
        validator.ValidateRequest(request);
        return database.ExecuteAsync(async connection =>
        {
            using var transaction = connection.BeginTransaction(deferred: false);
            await ValidateEquipmentAsync(connection, transaction, request.EquipmentId, cancellationToken);
            using var command = SqliteDatabase.Command(connection, transaction,
                """
                UPDATE Activities SET Name = $name, Description = $description,
                    ScheduleInterval = $interval, ScheduleUnit = $unit, FirstDueDate = $firstDueDate, EquipmentId = $equipmentId
                WHERE Id = $id;
                """, ("$name", request.Name!.Trim()), ("$description", request.Description),
                ("$interval", request.Schedule?.Interval), ("$unit", request.Schedule?.Unit),
                ("$firstDueDate", request.Schedule?.FirstDueDate), ("$equipmentId", request.EquipmentId), ("$id", id));
            await command.ExecuteNonQueryAsync(cancellationToken);
            var activity = await FindAsync(connection, transaction, id, cancellationToken);
            transaction.Commit();
            return activity;
        }, cancellationToken);
    }

    public Task<Activity> ArchiveAsync(long id, CancellationToken cancellationToken = default)
    {
        Extensions.ValidateId(id);
        return database.ExecuteAsync(async connection =>
        {
            using var transaction = connection.BeginTransaction(deferred: false);
            var activity = await FindAsync(connection, transaction, id, cancellationToken);
            using var command = SqliteDatabase.Command(connection, transaction,
                "UPDATE Activities SET IsArchived = 1 WHERE Id = $id;", ("$id", id));
            await command.ExecuteNonQueryAsync(cancellationToken);
            transaction.Commit();
            return activity with { IsArchived = true };
        }, cancellationToken);
    }

    internal static async Task<Activity> FindAsync(SqliteConnection connection, SqliteTransaction? transaction,
        long id, CancellationToken cancellationToken)
    {
        using var command = SqliteDatabase.Command(connection, transaction,
            ActivityQuery + " WHERE Id = $id;", ("$id", id));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            throw new ApiException(404, ErrorCode.NOT_FOUND, "Activity was not found.");
        }
        return Read(reader);
    }

    private static async Task ValidateEquipmentAsync(SqliteConnection connection, SqliteTransaction transaction,
        long? equipmentId, CancellationToken cancellationToken)
    {
        if (equipmentId is null)
        {
            return;
        }
        using var command = SqliteDatabase.Command(connection, transaction,
            "SELECT 1 FROM Equipment WHERE Id = $id;", ("$id", equipmentId));
        if (await command.ExecuteScalarAsync(cancellationToken) is null)
        {
            throw new ApiException(422, ErrorCode.VALIDATION_ERROR, "Equipment was not found.",
                new Dictionary<string, string[]> { ["equipmentId"] = ["Equipment does not exist."] });
        }
    }

    private static Activity Read(SqliteDataReader reader)
    {
        var schedule = reader.IsDBNull(4) ? null : new ActivitySchedule(reader.GetInt32(4), reader.GetString(5),
            reader.GetString(6));
        var latestCompletion = reader.IsDBNull(7) ? null : reader.GetString(7);
        return new Activity(reader.GetInt64(0), reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetString(2),
            reader.GetBoolean(3), schedule, NextDueDate(schedule, latestCompletion),
            reader.IsDBNull(8) ? null : reader.GetInt64(8), reader.IsDBNull(9) ? null : reader.GetString(9));
    }

    internal static string? NextDueDate(ActivitySchedule? schedule, string? latestCompletion)
    {
        if (schedule is null || !CalendarDate.TryParse(latestCompletion, out var completed))
        {
            return schedule?.FirstDueDate;
        }
        try
        {
            var due = schedule.Unit switch
            {
                "days" => completed.AddDays(schedule.Interval),
                "weeks" => completed.AddDays(schedule.Interval * 7),
                "months" => completed.AddMonths(schedule.Interval),
                "years" => completed.AddYears(schedule.Interval),
                _ => throw new InvalidOperationException("Unknown schedule unit.")
            };
            return CalendarDate.Format(due);
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }
}