using Eklee.HomeMaintenance.Models;
using FluentValidation;
using Microsoft.Data.Sqlite;

namespace Eklee.HomeMaintenance.Services;

public sealed class EquipmentService(SqliteDatabase database, IValidator<EquipmentRequest> validator)
{
    private const string Columns = "Id, Name, SerialNumber, ManufacturerName, WarrantyDate, WarrantyDetails, PurchaseDate, Notes";

    public Task<Equipment> CreateAsync(EquipmentRequest request, CancellationToken cancellationToken)
    {
        validator.ValidateRequest(request);
        return database.ExecuteAsync(async connection =>
        {
            using var command = SqliteDatabase.Command(connection, null, """
                INSERT INTO Equipment (Name, SerialNumber, ManufacturerName, WarrantyDate, WarrantyDetails, PurchaseDate, Notes)
                VALUES ($name, $serial, $manufacturer, $warranty, $details, $purchase, $notes)
                RETURNING
                """ + " " + Columns + ";", ("$name", request.Name!.Trim()), ("$serial", request.SerialNumber),
                ("$manufacturer", request.ManufacturerName), ("$warranty", request.WarrantyDate),
                ("$details", request.WarrantyDetails), ("$purchase", request.PurchaseDate), ("$notes", request.Notes));
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            await reader.ReadAsync(cancellationToken);
            return Read(reader);
        }, cancellationToken);
    }

    public Task<Equipment> GetAsync(long id, CancellationToken cancellationToken)
    {
        Extensions.ValidateId(id);
        return database.ExecuteAsync(async connection =>
        {
            using var command = SqliteDatabase.Command(connection, null,
                $"SELECT {Columns} FROM Equipment WHERE Id = $id;", ("$id", id));
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
            {
                throw new ApiException(404, ErrorCode.NOT_FOUND, "Equipment was not found.");
            }
            return Read(reader);
        }, cancellationToken);
    }

    public Task<PagedResult<Equipment>> ListAsync(int page, int pageSize, CancellationToken cancellationToken)
    {
        var offset = Extensions.ValidatePagination(page, pageSize);
        return database.ExecuteAsync(async connection =>
        {
            using var transaction = connection.BeginTransaction(deferred: true);
            using var count = SqliteDatabase.Command(connection, transaction, "SELECT COUNT(*) FROM Equipment;");
            var total = Convert.ToInt64(await count.ExecuteScalarAsync(cancellationToken));
            using var command = SqliteDatabase.Command(connection, transaction,
                $"SELECT {Columns} FROM Equipment ORDER BY Id LIMIT $limit OFFSET $offset;",
                ("$limit", pageSize), ("$offset", offset));
            var items = new List<Equipment>();
            await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
            {
                while (await reader.ReadAsync(cancellationToken))
                {
                    items.Add(Read(reader));
                }
            }
            transaction.Commit();
            return new PagedResult<Equipment>(items, page, pageSize, total);
        }, cancellationToken);
    }

    private static Equipment Read(SqliteDataReader reader)
    {
        string? Optional(int index) => reader.IsDBNull(index) ? null : reader.GetString(index);
        return new Equipment(reader.GetInt64(0), reader.GetString(1), Optional(2), Optional(3), Optional(4),
            Optional(5), Optional(6), Optional(7));
    }
}