using System.Text.Json.Serialization;

namespace Eklee.HomeMaintenance.Models;

/// <summary>Integration name and the read permissions to grant.</summary>
public sealed record CreateIntegrationKeyRequest(string? Name, bool ReadActivities, bool ReadMaintenanceEntries);

/// <summary>Non-secret information about an integration key.</summary>
public sealed record IntegrationKey(long Id, string Name, string Prefix, DateTimeOffset CreatedAt,
    bool ReadActivities, bool ReadMaintenanceEntries, bool Revoked);

/// <summary>The one-time response containing a newly created credential.</summary>
public sealed record CreatedIntegrationKey(IntegrationKey Metadata, string Key);

/// <summary>Comma-separated trusted proxy IPs, or null to require HTTPS at the API.</summary>
public sealed record IntegrationProxySetting([property: JsonRequired] string? TrustedProxyIp);