namespace Eklee.HomeMaintenance.Models;

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, long TotalCount);

public sealed record HistoryQuery(int Page = 1, int PageSize = 20, long? ActivityId = null,
    string? FromDate = null, string? ToDate = null);