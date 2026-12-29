using Azure;
using Azure.Core;
using Azure.Identity;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Eklee.HomeMaintenance.Models;
using OpenTelemetry;

namespace Eklee.HomeMaintenance.Services;

public sealed class AzureDatabaseBackupStore(IConfiguration configuration, IHostEnvironment environment,
    BackupSasSettings sas) : IDatabaseBackupStore
{
    private const long MaximumBackupBytes = 256L * 1024 * 1024;
    private BlobContainerClient? container;
    private bool usingSas;

    public async Task<IReadOnlyList<DatabaseBackup>> ListAsync(CancellationToken cancellationToken)
    {
        try
        {
            var client = await GetContainerAsync(cancellationToken);
            using var suppression = usingSas ? SuppressInstrumentationScope.Begin() : default;
            var result = new List<DatabaseBackup>();
            await foreach (var page in client.GetBlobsAsync(new GetBlobsOptions { Traits = BlobTraits.Metadata }, cancellationToken).AsPages(pageSizeHint: 100))
            {
                foreach (var blob in page.Values)
                {
                    if (!blob.Metadata.TryGetValue("verified", out var verified) || verified != "true") continue;
                    blob.Metadata.TryGetValue("applicationversion", out var applicationVersion);
                    result.Add(new DatabaseBackup(blob.Name, blob.Properties.CreatedOn ?? DateTimeOffset.MinValue,
                        blob.Properties.ContentLength ?? 0, blob.Metadata.TryGetValue("kind", out var kind) ? kind : "manual",
                        applicationVersion));
                    if (result.Count == 100) return result;
                }
            }
            return result;
        }
        catch (Exception exception) when (IsStorageFailure(exception))
        {
            throw StorageUnavailable();
        }
    }

    public async Task<string> UploadAsync(string id, string kind, string applicationVersion, Stream content, CancellationToken cancellationToken)
    {
        if (content.Length > MaximumBackupBytes)
        {
            throw new ApiException(422, ErrorCode.VALIDATION_ERROR, "The database exceeds the backup size limit.");
        }
        try
        {
            var client = await GetContainerAsync(cancellationToken);
            using var suppression = usingSas ? SuppressInstrumentationScope.Begin() : default;
            var response = await client.GetBlobClient(id).UploadAsync(content, new BlobUploadOptions
            {
                Conditions = new BlobRequestConditions { IfNoneMatch = ETag.All },
                Metadata = new Dictionary<string, string> { ["kind"] = kind, ["applicationversion"] = applicationVersion }
            }, cancellationToken);
            return response.Value.ETag.ToString();
        }
        catch (Exception exception) when (IsStorageFailure(exception))
        {
            throw StorageUnavailable();
        }
    }

    public async Task MarkVerifiedAsync(string id, string version, CancellationToken cancellationToken)
    {
        try
        {
            var client = await GetContainerAsync(cancellationToken);
            using var suppression = usingSas ? SuppressInstrumentationScope.Begin() : default;
            var blob = client.GetBlobClient(id);
            var properties = await blob.GetPropertiesAsync(new BlobRequestConditions { IfMatch = new ETag(version) }, cancellationToken);
            var metadata = properties.Value.Metadata;
            metadata["verified"] = "true";
            await blob.SetMetadataAsync(metadata, new BlobRequestConditions { IfMatch = new ETag(version) }, cancellationToken);
        }
        catch (Exception exception) when (IsStorageFailure(exception))
        {
            throw StorageUnavailable();
        }
    }

    public async Task<string?> DownloadAsync(string id, Stream destination, string? version, CancellationToken cancellationToken)
    {
        try
        {
            var client = await GetContainerAsync(cancellationToken);
            using var suppression = usingSas ? SuppressInstrumentationScope.Begin() : default;
            var blob = client.GetBlobClient(id);
            var properties = await blob.GetPropertiesAsync(cancellationToken: cancellationToken);
            if (version is null && (!properties.Value.Metadata.TryGetValue("verified", out var verified) || verified != "true"))
            {
                throw new ApiException(404, ErrorCode.NOT_FOUND, "Backup not found.");
            }
            if (properties.Value.ContentLength > MaximumBackupBytes)
            {
                throw new ApiException(422, ErrorCode.VALIDATION_ERROR, "The backup exceeds the size limit.");
            }
            var response = await blob.DownloadStreamingAsync(new BlobDownloadOptions
            {
                Conditions = new BlobRequestConditions { IfMatch = version is null ? properties.Value.ETag : new ETag(version) }
            }, cancellationToken);
            await using var content = response.Value.Content;
            await content.CopyToAsync(destination, cancellationToken);
            return properties.Value.Metadata.TryGetValue("applicationversion", out var applicationVersion) ? applicationVersion : null;
        }
        catch (RequestFailedException exception) when (exception.Status == 404 && (!usingSas || exception.ErrorCode == "BlobNotFound"))
        {
            throw new ApiException(404, ErrorCode.NOT_FOUND, "Backup not found.");
        }
        catch (Exception exception) when (IsStorageFailure(exception))
        {
            throw StorageUnavailable();
        }
    }

    public async Task DeleteAsync(string id, CancellationToken cancellationToken)
    {
        try
        {
            var client = await GetContainerAsync(cancellationToken);
            using var suppression = usingSas ? SuppressInstrumentationScope.Begin() : default;
            var blob = client.GetBlobClient(id);
            var properties = await blob.GetPropertiesAsync(cancellationToken: cancellationToken);
            if (!properties.Value.Metadata.TryGetValue("verified", out var verified) || verified != "true")
            {
                throw new ApiException(404, ErrorCode.NOT_FOUND, "Backup not found.");
            }
            await blob.DeleteAsync(conditions: new BlobRequestConditions { IfMatch = properties.Value.ETag }, cancellationToken: cancellationToken);
        }
        catch (RequestFailedException exception) when (exception.Status == 404 && (!usingSas || exception.ErrorCode == "BlobNotFound"))
        {
            throw new ApiException(404, ErrorCode.NOT_FOUND, "Backup not found.");
        }
        catch (RequestFailedException exception) when (usingSas && exception.ErrorCode == "AuthorizationPermissionMismatch")
        {
            throw new ApiException(422, ErrorCode.VALIDATION_ERROR, "Deleting backups requires the optional Delete permission on the container SAS.");
        }
        catch (Exception exception) when (IsStorageFailure(exception))
        {
            throw StorageUnavailable();
        }
    }

    private async Task<BlobContainerClient> GetContainerAsync(CancellationToken cancellationToken)
    {
        if (container is not null) return container;

        var configured = await sas.GetClientAsync(cancellationToken);
        usingSas = configured is not null;
        return container = configured ?? CreateIdentityContainer();
    }

    private bool IsStorageFailure(Exception exception) =>
        exception is RequestFailedException or AuthenticationFailedException or CredentialUnavailableException ||
        (usingSas && exception is not (ApiException or OperationCanceledException));

    private ApiException StorageUnavailable() => usingSas ? BackupSasSettings.StorageUnavailable() : SqliteDatabase.Unavailable();

    private BlobContainerClient CreateIdentityContainer()
    {
        var value = configuration["Backups:ContainerUri"];
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
            !uri.Host.EndsWith(".blob.core.windows.net", StringComparison.OrdinalIgnoreCase) ||
            !uri.IsDefaultPort || !string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Query) ||
            !string.IsNullOrEmpty(uri.Fragment) || uri.Segments.Length != 2)
        {
            throw SqliteDatabase.Unavailable();
        }
        TokenCredential credential;
        if (environment.IsDevelopment())
        {
            credential = new AzureCliCredential();
        }
        else if (Guid.TryParse(configuration["Backups:ManagedIdentityClientId"], out var identity))
        {
            credential = new ManagedIdentityCredential(ManagedIdentityId.FromUserAssignedClientId(identity.ToString("D")));
        }
        else
        {
            throw SqliteDatabase.Unavailable();
        }
        return new BlobContainerClient(uri, credential);
    }
}