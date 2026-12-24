using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;
using TruckMate.Application.Common;
using TruckMate.Application.DTOs.Erp.Sync;

namespace TruckMate.Application.Abstractions.Persistence;

public interface IErpSyncOutboxRepository
{
    Task<PagedResult<ErpOperationalQueueItemDto>> SearchOperationalAsync(
        int pageNumber, int pageSize, CancellationToken cancellationToken = default);
    Task<ErpSyncOutbox?> GetByIdAsync(long id, CancellationToken cancellationToken = default);
    Task<ErpSyncOutbox?> GetByIdForUpdateAsync(long id, CancellationToken cancellationToken = default);
    Task<ErpSyncOutbox?> GetByTransactionProfileOperationAsync(
        long weighTransactionId,
        int erpIntegrationProfileId,
        ErpSyncOperationType operationType,
        CancellationToken cancellationToken = default);
    Task<ErpSyncOutbox?> GetByExternalReferenceAsync(string externalReference, CancellationToken cancellationToken = default);
    /// <summary>Next due legacy (completed-transaction) item. Gate Pass jobs are never returned here.</summary>
    Task<ErpSyncOutbox?> GetNextEligibleAsync(DateTime utcNow, CancellationToken cancellationToken = default);

    /// <summary>
    /// Next due Gate Pass job, oldest first. A tare job is only due once the gross job of the same transaction has
    /// succeeded (gross before tare), and a job whose gross needs review or failed blocks its tare.
    /// </summary>
    Task<ErpSyncOutbox?> GetNextEligibleGatePassAsync(DateTime utcNow, CancellationToken cancellationToken = default);

    /// <summary>Tracked Gate Pass job of a transaction (null when it has none).</summary>
    Task<ErpSyncOutbox?> GetGatePassJobAsync(long weighTransactionId, ErpSyncOperationType operationType, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ErpSyncOutbox>> GetStaleProcessingAsync(DateTime cutoffUtc, CancellationToken cancellationToken = default);
    Task<PagedResult<ErpSyncQueueItemDto>> SearchAsync(ErpSyncQueueFilter filter, CancellationToken cancellationToken = default);
    Task<ErpSyncQueueSummaryDto> GetSummaryAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Cheap counts-only query for the notification (grouped COUNT, no rows or payloads loaded,
    /// no tracking, its own short-lived context).
    /// </summary>
    Task<ErpQueueAttentionDto> GetAttentionCountsAsync(DateTime staleProcessingCutoffUtc, CancellationToken cancellationToken = default);

    /// <summary>Tracked Failed / PermanentlyFailed rows (oldest first), capped, for bulk requeue.</summary>
    Task<IReadOnlyList<ErpSyncOutbox>> GetRetryEligibleForUpdateAsync(int maxCount, CancellationToken cancellationToken = default);
    Task<bool> ExistsForTransactionAsync(long weighTransactionId, ErpSyncOperationType operationType, CancellationToken cancellationToken = default);

    /// <summary>Delivery state of the Gate Pass gross/tare jobs of the given transactions (one cheap query, no tracking).</summary>
    Task<IReadOnlyList<GatePassJobState>> GetGatePassJobStatesAsync(IReadOnlyCollection<long> weighTransactionIds, CancellationToken cancellationToken = default);
    Task AddAsync(ErpSyncOutbox entity, CancellationToken cancellationToken = default);
}

/// <summary>The ERP delivery state of one Gate Pass job. Not the local transaction status.</summary>
public sealed record GatePassJobState(long WeighTransactionId, ErpSyncOperationType Operation, ErpSyncStatus Status);
