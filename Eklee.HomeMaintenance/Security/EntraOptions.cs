namespace Eklee.HomeMaintenance.Security;

public sealed class EntraOptions
{
    public const string SectionName = "Entra";
    public string TenantId { get; set; } = "";
    public string Audience { get; set; } = "";
    public string AllowedUserObjectId { get; set; } = "";
    public string RequiredScope { get; set; } = "";

    public bool IsConfigured => Guid.TryParse(TenantId, out var tenantId) && tenantId != Guid.Empty
        && Guid.TryParse(AllowedUserObjectId, out var userId) && userId != Guid.Empty
        && !string.IsNullOrWhiteSpace(Audience)
        && !string.IsNullOrWhiteSpace(RequiredScope)
        && !RequiredScope.Any(char.IsWhiteSpace);
}