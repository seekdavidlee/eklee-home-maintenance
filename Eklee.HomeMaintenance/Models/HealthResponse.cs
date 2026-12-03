namespace Eklee.HomeMaintenance.Models;

public sealed record HealthResponse(string Status, IReadOnlyDictionary<string, string> Services);