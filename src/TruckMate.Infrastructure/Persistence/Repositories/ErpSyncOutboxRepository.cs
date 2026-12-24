using Microsoft.EntityFrameworkCore;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Application.Common;
using TruckMate.Application.DTOs.Erp.Sync;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;

namespace TruckMate.Infrastructure.Persistence.Repositories;

public sealed class ErpSyncOutboxRepository : IErpSyncOutboxRepository
{
    private readonly TruckMateDbContext _dbContext;
    private readonly IDbContextFactory<TruckMateDbContext> _dbContextFactory;

    public ErpSyncOutboxRepository(
        TruckMateDbContext dbContext,
        IDbContextFactory<TruckMateDbContext> dbContextFactory)
    {
        _dbContext = dbContext;
        _dbContextFactory = dbContextFactory;
    }

    public Task<ErpSyncOutbox?> GetByIdAsync(long id, CancellationToken cancellationToken = default)
    {
        return _dbContext.ErpSyncOutbox.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
    }

    public Task<ErpSyncOutbox?> GetByIdForUpdateAsync(long id, CancellationToken cancellationToken = default)
    {
        return _dbContext.ErpSyncOutbox.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
    }

    public Task<ErpSyncOutbox?> GetByTransactionProfileOperationAsync(
        long weighTransactionId,
        int erpIntegrationProfileId,
        ErpSyncOperationType operationType,
        CancellationToken cancellationToken = default)
    {
        return _dbContext.ErpSyncOutbox.FirstOrDefaultAsync(
            x => x.WeighTransactionId == weighTransactionId
                && x.ErpIntegrationProfileId == erpIntegrationProfileId
                && x.OperationType == operationType,
            cancellationToken);
    }

    public Task<ErpSyncOutbox?> GetByExternalReferenceAsync(string externalReference, CancellationToken cancellationToken = default)
    {
        var normalized = externalReference.Trim();
        return _dbContext.ErpSyncOutbox.FirstOrDefaultAsync(x => x.ExternalReference == normalized, cancellationToken);
    }

    public Task<ErpSyncOutbox?> GetNextEligibleAsync(DateTime utcNow, CancellationToken cancellationToken = default)
    {
        return _dbContext.ErpSyncOutbox
            .Where(x => x.OperationType == ErpSyncOperationType.CompletedWeighTransaction
                && (x.Status == ErpSyncStatus.Pending || x.Status == ErpSyncStatus.Failed)
                && x.AttemptCount < x.MaxRetryCount + 1
                && (x.NextAttemptAtUtc == null || x.NextAttemptAtUtc <= utcNow))
            .OrderBy(x => x.NextAttemptAtUtc ?? x.CreatedAtUtc)
            .ThenBy(x => x.CreatedAtUtc)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public Task<ErpSyncOutbox?> GetNextEligibleGatePassAsync(DateTime utcNow, CancellationToken cancellationToken = default)
    {
        var outbox = _dbContext.ErpSyncOutbox;
        return outbox
            .Where(x => (x.OperationType == ErpSyncOperationType.GatePassGross || x.OperationType == ErpSyncOperationType.GatePassTare)
                && (x.Status == ErpSyncStatus.Pending || x.Status == ErpSyncStatus.Failed)
                && x.AttemptCount < x.MaxRetryCount + 1
                && (x.NextAttemptAtUtc == null || x.NextAttemptAtUtc <= utcNow)
                // Gross before tare: a tare waits until the gross of the same transaction has succeeded.
                && (x.OperationType != ErpSyncOperationType.GatePassTare
                    || outbox.Any(g => g.WeighTransactionId == x.WeighTransactionId
                        && g.OperationType == ErpSyncOperationType.GatePassGross
                        && g.Status == ErpSyncStatus.Succeeded)))
            .OrderBy(x => x.NextAttemptAtUtc ?? x.CreatedAtUtc)
            .ThenBy(x => x.CreatedAtUtc)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public Task<ErpSyncOutbox?> GetGatePassJobAsync(
        long weighTransactionId,
        ErpSyncOperationType operationType,
        CancellationToken cancellationToken = default)
    {
        return _dbContext.ErpSyncOutbox.FirstOrDefaultAsync(
            x => x.WeighTransactionId == weighTransactionId && x.OperationType == operationType,
            cancellationToken);
    }

    public async Task<IReadOnlyList<ErpSyncOutbox>> GetStaleProcessingAsync(
        DateTime cutoffUtc,
        CancellationToken cancellationToken = default)
    {
        return await _dbContext.ErpSyncOutbox
            .Where(x => x.Status == ErpSyncStatus.Processing
                && x.ProcessingStartedAtUtc != null
                && x.ProcessingStartedAtUtc <= cutoffUtc)
            .OrderBy(x => x.ProcessingStartedAtUtc)
            .ToListAsync(cancellationToken);
    }

    public async Task<PagedResult<ErpSyncQueueItemDto>> SearchAsync(
        ErpSyncQueueFilter filter,
        CancellationToken cancellationToken = default)
    {
        var pageNumber = Math.Max(1, filter.PageNumber);
        var pageSize = Math.Clamp(filter.PageSize, 1, 200);
        var query = _dbContext.ErpSyncOutbox.AsNoTracking();

        if (filter.Status.HasValue)
            query = query.Where(x => x.Status == filter.Status.Value);

        if (!string.IsNullOrWhiteSpace(filter.SearchText))
        {
            var text = filter.SearchText.Trim();
            query = query.Where(x =>
                x.TransactionNumber.Contains(text) ||
                x.ExternalReference.Contains(text) ||
                (x.LastErrorMessage != null && x.LastErrorMessage.Contains(text)));
        }

        var total = await query.CountAsync(cancellationToken);
        var items = await query
            .OrderByDescending(x => x.CreatedAtUtc)
            .Skip((pageNumber - 1) * pageSize)
            .Take(pageSize)
            .Select(x => new ErpSyncQueueItemDto
            {
                Id = x.Id,
                WeighTransactionId = x.WeighTransactionId,
                TransactionNumber = x.TransactionNumber,
                Status = x.Status,
                AttemptCount = x.AttemptCount,
                MaxAttemptCount = x.MaxRetryCount + 1,
                ManualRetryCount = x.ManualRetryCount,
                CreatedAtUtc = x.CreatedAtUtc,
                NextAttemptAtUtc = x.NextAttemptAtUtc,
                LastAttemptAtUtc = x.LastAttemptAtUtc,
                ProcessingStartedAtUtc = x.ProcessingStartedAtUtc,
                CompletedAtUtc = x.CompletedAtUtc,
                LastStatusCode = x.LastStatusCode,
                LastErrorMessage = x.LastErrorMessage,
                ExternalReference = x.ExternalReference,
                PayloadHash = x.PayloadHash,
                OperationType = x.OperationType,
                GatePassNumber = x.GatePassNumber,
                ExternalRecordId = x.ExternalRecordId,
                ConfigVersion = x.ConfigVersion
            })
            .ToListAsync(cancellationToken);

        return new PagedResult<ErpSyncQueueItemDto>(items, total, pageNumber, pageSize);
    }

    public async Task<PagedResult<ErpOperationalQueueItemDto>> SearchOperationalAsync(
        int pageNumber,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        pageNumber = Math.Max(1, pageNumber);
        pageSize = Math.Clamp(pageSize, 1, 100);
        var query = from outbox in _dbContext.ErpSyncOutbox.AsNoTracking()
                    join transaction in _dbContext.WeighTransactions.AsNoTracking()
                        on outbox.WeighTransactionId equals transaction.Id
                    where outbox.Status == ErpSyncStatus.Pending ||
                          outbox.Status == ErpSyncStatus.Processing ||
                          outbox.Status == ErpSyncStatus.Failed ||
                          outbox.Status == ErpSyncStatus.PermanentlyFailed ||
                          outbox.Status == ErpSyncStatus.NeedsReview
                    select new { outbox, transaction };

        var total = await query.CountAsync(cancellationToken);
        var items = await query
            .OrderByDescending(x => x.outbox.CreatedAtUtc)
            .Skip((pageNumber - 1) * pageSize)
            .Take(pageSize)
            .Select(x => new ErpOperationalQueueItemDto
            {
                Id = x.outbox.Id,
                TransactionNumber = x.outbox.TransactionNumber,
                VehicleNumber = x.transaction.VehicleNumber,
                CompletedAtUtc = x.transaction.SecondWeightDateTimeUtc,
                Status = x.outbox.Status,
                AttemptCount = x.outbox.AttemptCount,
                LastAttemptAtUtc = x.outbox.LastAttemptAtUtc,
                LastErrorMessage = x.outbox.LastErrorMessage != null && x.outbox.LastErrorMessage.StartsWith("ERP configuration error")
                    ? "ERP configuration needs correction by a Super Admin."
                    : x.outbox.LastStatusCode == 401 || x.outbox.LastStatusCode == 403
                    ? "ERP authentication failed."
                    : x.outbox.LastStatusCode == 404 ? "ERP endpoint was not found."
                    : x.outbox.LastStatusCode >= 500 ? "ERP server error."
                    : x.outbox.Status == ErpSyncStatus.Failed || x.outbox.Status == ErpSyncStatus.PermanentlyFailed
                        ? "Delivery failed; check ERP monitor."
                        : null
            })
            .ToListAsync(cancellationToken);

        return new PagedResult<ErpOperationalQueueItemDto>(items, total, pageNumber, pageSize);
    }

    public async Task<ErpSyncQueueSummaryDto> GetSummaryAsync(CancellationToken cancellationToken = default)
    {
        var rows = await _dbContext.ErpSyncOutbox
            .AsNoTracking()
            .GroupBy(x => x.Status)
            .Select(x => new { Status = x.Key, Count = x.Count() })
            .ToListAsync(cancellationToken);

        int Count(ErpSyncStatus status) => rows.FirstOrDefault(x => x.Status == status)?.Count ?? 0;

        return new ErpSyncQueueSummaryDto
        {
            PendingCount = Count(ErpSyncStatus.Pending),
            ProcessingCount = Count(ErpSyncStatus.Processing),
            FailedCount = Count(ErpSyncStatus.Failed),
            PermanentlyFailedCount = Count(ErpSyncStatus.PermanentlyFailed),
            CancelledCount = Count(ErpSyncStatus.Cancelled),
            SucceededCount = Count(ErpSyncStatus.Succeeded),
            NeedsReviewCount = Count(ErpSyncStatus.NeedsReview)
        };
    }

    public async Task<ErpQueueAttentionDto> GetAttentionCountsAsync(
        DateTime staleProcessingCutoffUtc,
        CancellationToken cancellationToken = default)
    {
        // Notification polling runs from long-lived UI scopes, so it uses its own short-lived context
        // (never the shared scoped one) and loads no rows: one grouped COUNT plus one stale-Processing COUNT.
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var outbox = dbContext.ErpSyncOutbox.AsNoTracking();

        var grouped = await outbox
            .Where(x => x.Status == ErpSyncStatus.Pending
                || x.Status == ErpSyncStatus.Processing
                || x.Status == ErpSyncStatus.Failed
                || x.Status == ErpSyncStatus.PermanentlyFailed
                || x.Status == ErpSyncStatus.NeedsReview)
            .GroupBy(x => x.Status)
            .Select(x => new { Status = x.Key, Count = x.Count() })
            .ToListAsync(cancellationToken);

        var staleProcessing = await outbox.CountAsync(
            x => x.Status == ErpSyncStatus.Processing
                && x.ProcessingStartedAtUtc != null
                && x.ProcessingStartedAtUtc < staleProcessingCutoffUtc,
            cancellationToken);

        return ErpQueueAttentionDto.FromCounts(
            grouped.ToDictionary(x => x.Status, x => x.Count),
            staleProcessing);
    }

    public async Task<IReadOnlyList<ErpSyncOutbox>> GetRetryEligibleForUpdateAsync(
        int maxCount,
        CancellationToken cancellationToken = default)
    {
        return await _dbContext.ErpSyncOutbox
            .Where(x => x.Status == ErpSyncStatus.Failed || x.Status == ErpSyncStatus.PermanentlyFailed)
            .OrderBy(x => x.CreatedAtUtc)
            .Take(Math.Clamp(maxCount, 1, 500))
            .ToListAsync(cancellationToken);
    }

    public Task<bool> ExistsForTransactionAsync(
        long weighTransactionId,
        ErpSyncOperationType operationType,
        CancellationToken cancellationToken = default)
    {
        return _dbContext.ErpSyncOutbox.AnyAsync(
            x => x.WeighTransactionId == weighTransactionId && x.OperationType == operationType,
            cancellationToken);
    }

    public async Task<IReadOnlyList<GatePassJobState>> GetGatePassJobStatesAsync(
        IReadOnlyCollection<long> weighTransactionIds,
        CancellationToken cancellationToken = default)
    {
        if (weighTransactionIds.Count == 0)
            return Array.Empty<GatePassJobState>();

        // Own short-lived context: the pending list is refreshed from long-lived UI scopes and must never read a stale copy.
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var ids = weighTransactionIds.ToArray();
        return await dbContext.ErpSyncOutbox
            .AsNoTracking()
            .Where(x => ids.Contains(x.WeighTransactionId)
                && (x.OperationType == ErpSyncOperationType.GatePassGross || x.OperationType == ErpSyncOperationType.GatePassTare))
            .Select(x => new GatePassJobState(x.WeighTransactionId, x.OperationType, x.Status))
            .ToListAsync(cancellationToken);
    }

    public async Task AddAsync(ErpSyncOutbox entity, CancellationToken cancellationToken = default)
    {
        await _dbContext.ErpSyncOutbox.AddAsync(entity, cancellationToken);
    }
}
