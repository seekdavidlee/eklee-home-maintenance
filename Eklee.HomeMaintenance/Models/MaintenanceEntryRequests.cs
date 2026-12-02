namespace Eklee.HomeMaintenance.Models;

public sealed record MaintenanceEntryRequest(long ActivityId, string? MaintenanceDate, string? Notes);