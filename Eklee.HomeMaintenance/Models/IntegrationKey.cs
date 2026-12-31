namespace Eklee.HomeMaintenance.Models;

/// <summary>Integration name and the read permissions to grant.</summary>
public sealed record CreateIntegrationKeyRequest(string? Name, bool ReadActivities, bool ReadMaintenanceEntries);

/// <summary>Non-secret information about an integration key.</summary>
public sealed record IntegrationKey(long Id, string Name, string Prefix, DateTimeOffset CreatedAt,
    bool ReadActivities, bool ReadMaintenanceEntries, bool Revoked);

/// <summary>The one-time response containing a newly created credential.</summary>
public sealed record CreatedIntegrationKey(IntegrationKey Metadata, string Key);
