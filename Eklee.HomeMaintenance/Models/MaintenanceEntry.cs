namespace Eklee.HomeMaintenance.Models;

public sealed record MaintenanceEntry(long Id, long ActivityId, DateOnly MaintenanceDate, string? Notes);