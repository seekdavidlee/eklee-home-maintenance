namespace Eklee.HomeMaintenance.Models;

public sealed record AccessRequest(long Id, string TenantId, string ObjectId, string? DisplayName,
    string? DisplayAddress, string Status);

public sealed record AccessStatus(string Role, string? Status, bool DevMode = false);