namespace Eklee.HomeMaintenance.Models;

public sealed record JobExecution(long Id, string Name, string Trigger, DateTimeOffset StartedAt,
    DateTimeOffset? FinishedAt, string Status, string? Outcome);