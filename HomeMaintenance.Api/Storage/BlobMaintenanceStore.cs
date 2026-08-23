using System.Text.Json;
using Azure;
using Azure.Identity;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using HomeMaintenance.Api.Models;
using Microsoft.Extensions.Options;

namespace HomeMaintenance.Api.Storage;

public sealed class BlobMaintenanceStore : IMaintenanceStore
{
    private readonly IOptions<StorageOptions> _options;
    private readonly Lazy<BlobContainerClient> _container;
    private readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() }
    };

    public BlobMaintenanceStore(IOptions<StorageOptions> options)
    {
        _options = options;
        _container = new(() => CreateContainer());
    }

    public async Task<IReadOnlyList<MaintenanceTask>> GetTasksAsync(CancellationToken cancellationToken)
    {
        await EnsureContainerAsync(cancellationToken);
        var tasks = new List<MaintenanceTask>();

        await foreach (var item in _container.Value.GetBlobsAsync(
            BlobTraits.None,
            BlobStates.None,
            prefix: "tasks/",
            cancellationToken))
        {
            var task = await ReadAsync<MaintenanceTask>(item.Name, cancellationToken);
            if (task is not null)
            {
                tasks.Add(task);
            }
        }

        return tasks.OrderBy(task => task.Name, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public async Task<MaintenanceTask?> GetTaskAsync(Guid id, CancellationToken cancellationToken)
    {
        await EnsureContainerAsync(cancellationToken);
        return await ReadAsync<MaintenanceTask>(TaskBlobName(id), cancellationToken);
    }

    public async Task<MaintenanceTask> CreateTaskAsync(MaintenanceTask task, CancellationToken cancellationToken)
    {
        await EnsureContainerAsync(cancellationToken);
        var response = await _container.Value.GetBlobClient(TaskBlobName(task.Id)).UploadAsync(
            ToBinaryData(task),
            overwrite: false,
            cancellationToken);
        task.ETag = NormalizeETag(response.Value.ETag);
        return task;
    }

    public async Task<bool> UpdateTaskAsync(
        MaintenanceTask task,
        string etag,
        CancellationToken cancellationToken)
    {
        await EnsureContainerAsync(cancellationToken);

        try
        {
            var response = await _container.Value.GetBlobClient(TaskBlobName(task.Id)).UploadAsync(
                ToBinaryData(task),
                new BlobUploadOptions
                {
                    Conditions = new BlobRequestConditions { IfMatch = new ETag(etag) }
                },
                cancellationToken);
            task.ETag = NormalizeETag(response.Value.ETag);
            return true;
        }
        catch (RequestFailedException exception) when (exception.Status == 412)
        {
            return false;
        }
    }

    public async Task<bool> DeleteTaskAsync(Guid id, CancellationToken cancellationToken)
    {
        await EnsureContainerAsync(cancellationToken);
        var taskDeleted = await _container.Value.GetBlobClient(TaskBlobName(id)).DeleteIfExistsAsync(
            cancellationToken: cancellationToken);

        if (!taskDeleted.Value)
        {
            return false;
        }

        await foreach (var item in _container.Value.GetBlobsAsync(
            BlobTraits.None,
            BlobStates.None,
            prefix: $"logs/{id:D}/",
            cancellationToken: cancellationToken))
        {
            await _container.Value.DeleteBlobIfExistsAsync(item.Name, cancellationToken: cancellationToken);
        }

        return true;
    }

    public async Task<IReadOnlyList<MaintenanceLogEntry>> GetLogsAsync(
        Guid taskId,
        CancellationToken cancellationToken)
    {
        await EnsureContainerAsync(cancellationToken);
        var logs = new List<MaintenanceLogEntry>();

        await foreach (var item in _container.Value.GetBlobsAsync(
            BlobTraits.None,
            BlobStates.None,
            prefix: $"logs/{taskId:D}/",
            cancellationToken: cancellationToken))
        {
            var log = await ReadAsync<MaintenanceLogEntry>(item.Name, cancellationToken);
            if (log is not null)
            {
                logs.Add(log);
            }
        }

        return logs.OrderByDescending(log => log.CompletedUtc).ToArray();
    }

    public async Task<MaintenanceLogEntry?> CreateLogAsync(
        Guid taskId,
        MaintenanceLogEntry logEntry,
        CancellationToken cancellationToken)
    {
        await EnsureContainerAsync(cancellationToken);
        var task = await GetTaskAsync(taskId, cancellationToken);
        if (task is null)
        {
            return null;
        }

        await _container.Value.GetBlobClient(LogBlobName(taskId, logEntry.Id)).UploadAsync(
            ToBinaryData(logEntry),
            overwrite: false,
            cancellationToken);

        for (var attempt = 0; attempt < 3; attempt++)
        {
            task = await GetTaskAsync(taskId, cancellationToken);
            if (task is null)
            {
                return null;
            }

            if (task.LastCompletedUtc is null || logEntry.CompletedUtc > task.LastCompletedUtc)
            {
                task.LastCompletedUtc = logEntry.CompletedUtc;
            }

            task.UpdatedUtc = DateTimeOffset.UtcNow;
            if (task.ETag is not null && await UpdateTaskAsync(task, task.ETag, cancellationToken))
            {
                return logEntry;
            }
        }

        return null;
    }

    private async Task EnsureContainerAsync(CancellationToken cancellationToken) =>
        await _container.Value.CreateIfNotExistsAsync(cancellationToken: cancellationToken);

    private async Task<T?> ReadAsync<T>(string blobName, CancellationToken cancellationToken)
        where T : class
    {
        try
        {
            var response = await _container.Value.GetBlobClient(blobName).DownloadContentAsync(cancellationToken);
            var document = response.Value.Content.ToObjectFromJson<T>(_jsonOptions);
            if (document is MaintenanceTask task)
            {
                task.ETag = NormalizeETag(response.Value.Details.ETag);
            }

            return document;
        }
        catch (RequestFailedException exception) when (exception.Status == 404)
        {
            return null;
        }
    }

    private BinaryData ToBinaryData<T>(T document) => BinaryData.FromObjectAsJson(document, _jsonOptions);

    private static string NormalizeETag(ETag etag) => etag.ToString().Trim('"');

    private BlobContainerClient CreateContainer()
    {
        var storageUri = _options.Value.StorageUri;
        if (!Uri.TryCreate(storageUri, UriKind.Absolute, out var endpoint))
        {
            throw new InvalidOperationException("StorageUri must be configured with an absolute Blob Storage endpoint.");
        }

        var credential = new DefaultAzureCredential(new DefaultAzureCredentialOptions
        {
            ManagedIdentityClientId = Environment.GetEnvironmentVariable("AZURE_CLIENT_ID")
        });
        return new BlobServiceClient(endpoint, credential)
            .GetBlobContainerClient(_options.Value.ContainerName);
    }

    private static string TaskBlobName(Guid id) => $"tasks/{id:D}.json";
    private static string LogBlobName(Guid taskId, Guid logId) => $"logs/{taskId:D}/{logId:D}.json";
}
