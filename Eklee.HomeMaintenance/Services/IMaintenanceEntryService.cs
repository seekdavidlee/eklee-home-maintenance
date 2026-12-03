using Eklee.HomeMaintenance.Models;

namespace Eklee.HomeMaintenance.Services;

public interface IMaintenanceEntryService
{
    Task<MaintenanceEntry> CreateAsync(MaintenanceEntryRequest request, CancellationToken cancellationToken = default);
    Task<PagedResult<MaintenanceEntry>> ListAsync(HistoryQuery query, CancellationToken cancellationToken = default);
    Task<MaintenanceEntry> GetAsync(long id, CancellationToken cancellationToken = default);
    Task<MaintenanceEntry> UpdateAsync(long id, MaintenanceEntryRequest request, CancellationToken cancellationToken = default);
    Task DeleteAsync(long id, CancellationToken cancellationToken = default);
}