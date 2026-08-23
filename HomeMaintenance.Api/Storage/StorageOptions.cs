namespace HomeMaintenance.Api.Storage;

public sealed class StorageOptions
{
    public string? StorageUri { get; set; }
    public string ContainerName { get; set; } = "maintenance";
}
