using TruckMate.Domain.Enums;

namespace TruckMate.Application.DTOs.Erp.Sync;

public sealed class ErpSyncQueueFilter
{
    public ErpSyncStatus? Status { get; init; }
    public string? SearchText { get; init; }
    public int PageNumber { get; init; } = 1;
    public int PageSize { get; init; } = 50;
}

public sealed class ErpOperationalQueueItemDto
{
    public long Id { get; init; }
    public string TransactionNumber { get; init; } = string.Empty;
    public string VehicleNumber { get; init; } = string.Empty;
    public DateTime? CompletedAtUtc { get; init; }
    public ErpSyncStatus Status { get; init; }
    public int AttemptCount { get; init; }
    public DateTime? LastAttemptAtUtc { get; init; }
    public string? LastErrorMessage { get; init; }
}

public class ErpSyncQueueItemDto
{
    public long Id { get; init; }
    public long WeighTransactionId { get; init; }
    public string TransactionNumber { get; init; } = string.Empty;
    public ErpSyncStatus Status { get; init; }
    public int AttemptCount { get; init; }
    public int MaxAttemptCount { get; init; }
    public int ManualRetryCount { get; init; }
    public DateTime CreatedAtUtc { get; init; }
    public DateTime? NextAttemptAtUtc { get; init; }
    public DateTime? LastAttemptAtUtc { get; init; }
    public DateTime? ProcessingStartedAtUtc { get; init; }
    public DateTime? CompletedAtUtc { get; init; }
    public int? LastStatusCode { get; init; }
    public string? LastErrorMessage { get; init; }
    public string ExternalReference { get; init; } = string.Empty;
    public string PayloadHash { get; init; } = string.Empty;

    // Gate Pass jobs (null for legacy completed-transaction rows).
    public ErpSyncOperationType OperationType { get; init; }
    public string? GatePassNumber { get; init; }
    public string? ExternalRecordId { get; init; }
    public int? ConfigVersion { get; init; }
}

public sealed class ErpSyncQueueDetailDto : ErpSyncQueueItemDto
{
    public string PayloadSnapshot { get; init; } = string.Empty;
    public string ProfileSnapshotJson { get; init; } = string.Empty;
    public string CanonicalTransactionSnapshotJson { get; init; } = string.Empty;
    public string? LastResponseSnapshot { get; init; }
    public IReadOnlyList<ErpSyncAttemptHistoryDto> Attempts { get; init; } = Array.Empty<ErpSyncAttemptHistoryDto>();
}

public sealed class ErpSyncAttemptHistoryDto
{
    public long Id { get; init; }
    public int AttemptNumber { get; init; }
    public DateTime StartedAtUtc { get; init; }
    public DateTime? CompletedAtUtc { get; init; }
    public long? DurationMilliseconds { get; init; }
    public int? StatusCode { get; init; }
    public bool WasSuccessful { get; init; }
    public string? ErrorType { get; init; }
    public string? ErrorMessage { get; init; }
    public string? ResponseSnapshot { get; init; }
}

public sealed class ErpSyncQueueSummaryDto
{
    public int PendingCount { get; init; }
    public int ProcessingCount { get; init; }
    public int FailedCount { get; init; }
    public int PermanentlyFailedCount { get; init; }
    public int CancelledCount { get; init; }
    public int SucceededCount { get; init; }
    public int NeedsReviewCount { get; init; }
}
