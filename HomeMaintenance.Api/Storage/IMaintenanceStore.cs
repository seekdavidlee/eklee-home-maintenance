using HomeMaintenance.Api.Models;

namespace HomeMaintenance.Api.Storage;

public interface IMaintenanceStore
{
    Task<IReadOnlyList<MaintenanceTask>> GetTasksAsync(CancellationToken cancellationToken);
    Task<MaintenanceTask?> GetTaskAsync(Guid id, CancellationToken cancellationToken);
    Task<MaintenanceTask> CreateTaskAsync(MaintenanceTask task, CancellationToken cancellationToken);
    Task<bool> UpdateTaskAsync(MaintenanceTask task, string etag, CancellationToken cancellationToken);
    Task<bool> DeleteTaskAsync(Guid id, CancellationToken cancellationToken);
    Task<IReadOnlyList<MaintenanceLogEntry>> GetLogsAsync(Guid taskId, CancellationToken cancellationToken);
    Task<MaintenanceLogEntry?> CreateLogAsync(Guid taskId, MaintenanceLogEntry logEntry, CancellationToken cancellationToken);
}
