using Eklee.HomeMaintenance.Models;

namespace Eklee.HomeMaintenance.Services;

public interface IActivityService
{
    Task<Activity> CreateAsync(ActivityRequest request, CancellationToken cancellationToken = default);
    Task<PagedResult<Activity>> ListAsync(int page = 1, int pageSize = 20,
        bool includeArchived = false, CancellationToken cancellationToken = default);
    Task<Activity> GetAsync(long id, CancellationToken cancellationToken = default);
    Task<Activity> UpdateAsync(long id, ActivityRequest request, CancellationToken cancellationToken = default);
    Task<Activity> ArchiveAsync(long id, CancellationToken cancellationToken = default);
}