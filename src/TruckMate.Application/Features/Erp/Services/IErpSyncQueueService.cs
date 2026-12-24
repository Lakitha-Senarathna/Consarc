using TruckMate.Application.Common;
using TruckMate.Application.DTOs.Erp.Sync;

namespace TruckMate.Application.Features.Erp.Services;

public interface IErpSyncQueueService
{
    Task<Result<PagedResult<ErpOperationalQueueItemDto>>> SearchOperationalAsync(
        int pageNumber = 1, int pageSize = 50, CancellationToken cancellationToken = default);
    Task<Result<PagedResult<ErpSyncQueueItemDto>>> SearchAsync(ErpSyncQueueFilter filter, CancellationToken cancellationToken = default);
    Task<Result<ErpSyncQueueDetailDto>> GetDetailAsync(long id, CancellationToken cancellationToken = default);
    Task<Result> RetryAsync(long id, CancellationToken cancellationToken = default);
    Task<Result> CancelAsync(long id, CancellationToken cancellationToken = default);
    Task<Result> RegenerateAsync(long id, CancellationToken cancellationToken = default);
    Task<Result<ErpSyncQueueSummaryDto>> GetSummaryAsync(CancellationToken cancellationToken = default);

    /// <summary>Counts-only "needs attention" summary for the Odoo Sync notification (Operator and above).</summary>
    Task<Result<ErpQueueAttentionDto>> GetAttentionAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Requeues every Failed or PermanentlyFailed item so the background worker sends it again.
    /// It never sends HTTP itself and never touches Processing, Succeeded or Cancelled rows.
    /// Returns the number of items requeued.
    /// </summary>
    Task<Result<int>> RetryAllEligibleAsync(CancellationToken cancellationToken = default);
}
