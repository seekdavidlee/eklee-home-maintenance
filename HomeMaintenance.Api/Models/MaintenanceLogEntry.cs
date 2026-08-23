namespace HomeMaintenance.Api.Models;

public sealed class MaintenanceLogEntry
{
    public Guid Id { get; init; }
    public Guid TaskId { get; init; }
    public DateTimeOffset CompletedUtc { get; init; }
    public string? Notes { get; init; }
    public Dictionary<string, string> CustomFields { get; init; } = [];
    public DateTimeOffset CreatedUtc { get; init; }
}
