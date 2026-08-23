using System.Text.Json.Serialization;

namespace HomeMaintenance.Api.Models;

public sealed class MaintenanceTask
{
    public Guid Id { get; init; }
    public required string Name { get; set; }
    public string? Description { get; set; }
    public string? Category { get; set; }
    public required MaintenanceInterval Interval { get; set; }
    public DateTimeOffset? LastCompletedUtc { get; set; }
    public bool IsActive { get; set; } = true;
    public Dictionary<string, string> CustomFields { get; set; } = [];
    public DateTimeOffset CreatedUtc { get; init; }
    public DateTimeOffset UpdatedUtc { get; set; }

    [JsonIgnore]
    public string? ETag { get; set; }
}
