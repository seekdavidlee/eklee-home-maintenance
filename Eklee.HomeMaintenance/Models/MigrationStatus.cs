namespace Eklee.HomeMaintenance.Models;

public sealed record MigrationStatus(IReadOnlyList<string> Applied, string? RollbackVersion, string? PushVersion);