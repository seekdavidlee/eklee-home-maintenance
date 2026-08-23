namespace HomeMaintenance.Api.Models;

public sealed record CreateMaintenanceTaskRequest(
    string Name,
    string? Description,
    string? Category,
    MaintenanceInterval Interval,
    bool IsActive,
    Dictionary<string, string>? CustomFields);

public sealed record UpdateMaintenanceTaskRequest(
    string Name,
    string? Description,
    string? Category,
    MaintenanceInterval Interval,
    bool IsActive,
    Dictionary<string, string>? CustomFields);

public sealed record CreateMaintenanceLogRequest(
    DateTimeOffset? CompletedUtc,
    string? Notes,
    Dictionary<string, string>? CustomFields);
