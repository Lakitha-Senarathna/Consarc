using TruckMate.Domain.Common;
using TruckMate.Domain.Enums;

namespace TruckMate.Domain.Entities;

public sealed class ErpMasterDataSyncRun : BaseEntity<long>
{
    private readonly List<ErpMasterDataSyncItem> _items = new();

    public ErpMasterDataType MasterDataType { get; private set; }
    public int ErpIntegrationProfileId { get; private set; }
    public ErpMasterDataSyncStatus Status { get; private set; }
    public DateTime StartedAtUtc { get; private set; }
    public DateTime? CompletedAtUtc { get; private set; }
    public long StartedByUserId { get; private set; }
    public string StartedByUsernameSnapshot { get; private set; } = string.Empty;
    public int ReceivedCount { get; private set; }
    public int ValidCount { get; private set; }
    public int InsertedCount { get; private set; }
    public int UpdatedCount { get; private set; }
    public int DeactivatedCount { get; private set; }
    public int ReactivatedCount { get; private set; }
    public int SkippedCount { get; private set; }
    public int ConflictCount { get; private set; }
    public int InvalidCount { get; private set; }
    public string? ErrorSummary { get; private set; }
    public string? EndpointSnapshot { get; private set; }
    public string? ResponseMappingSnapshot { get; private set; }
    public long? DurationMilliseconds { get; private set; }
    public byte[] RowVersion { get; private set; } = Array.Empty<byte>();

    public IReadOnlyCollection<ErpMasterDataSyncItem> Items => _items.AsReadOnly();

    private ErpMasterDataSyncRun() { }

    private ErpMasterDataSyncRun(
        ErpMasterDataType masterDataType,
        int erpIntegrationProfileId,
        long startedByUserId,
        string startedByUsernameSnapshot,
        string? endpointSnapshot,
        string? responseMappingSnapshot,
        DateTime startedAtUtc)
    {
        if (erpIntegrationProfileId <= 0)
            throw new ArgumentOutOfRangeException(nameof(erpIntegrationProfileId));

        if (startedByUserId <= 0)
            throw new ArgumentOutOfRangeException(nameof(startedByUserId));

        if (string.IsNullOrWhiteSpace(startedByUsernameSnapshot))
            throw new ArgumentException("Started-by user snapshot is required.", nameof(startedByUsernameSnapshot));

        MasterDataType = masterDataType;
        ErpIntegrationProfileId = erpIntegrationProfileId;
        StartedByUserId = startedByUserId;
        StartedByUsernameSnapshot = startedByUsernameSnapshot.Trim();
        EndpointSnapshot = NormalizeOptional(endpointSnapshot);
        ResponseMappingSnapshot = NormalizeOptional(responseMappingSnapshot);
        StartedAtUtc = startedAtUtc;
        Status = ErpMasterDataSyncStatus.Started;
    }

    public static ErpMasterDataSyncRun Start(
        ErpMasterDataType masterDataType,
        int erpIntegrationProfileId,
        long startedByUserId,
        string startedByUsernameSnapshot,
        string? endpointSnapshot,
        string? responseMappingSnapshot,
        DateTime startedAtUtc)
    {
        return new ErpMasterDataSyncRun(
            masterDataType,
            erpIntegrationProfileId,
            startedByUserId,
            startedByUsernameSnapshot,
            endpointSnapshot,
            responseMappingSnapshot,
            startedAtUtc);
    }

    public void AddItem(ErpMasterDataSyncItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        _items.Add(item);
    }

    public void MarkPreviewed(
        int receivedCount,
        int validCount,
        int insertCount,
        int updateCount,
        int deactivateCount,
        int reactivateCount,
        int skipCount,
        int conflictCount,
        int invalidCount,
        long durationMilliseconds,
        DateTime completedAtUtc)
    {
        EnsureStatus(ErpMasterDataSyncStatus.Started);
        ApplyCounts(receivedCount, validCount, insertCount, updateCount, deactivateCount, reactivateCount, skipCount, conflictCount, invalidCount);
        DurationMilliseconds = ValidateNonNegative(durationMilliseconds, nameof(durationMilliseconds));
        CompletedAtUtc = completedAtUtc;
        Status = ErpMasterDataSyncStatus.Previewed;
    }

    public void MarkCommitted(
        int insertCount,
        int updateCount,
        int deactivateCount,
        int reactivateCount,
        int skipCount,
        int conflictCount,
        int invalidCount,
        DateTime completedAtUtc)
    {
        EnsureStatus(ErpMasterDataSyncStatus.Previewed);
        ApplyCounts(ReceivedCount, ValidCount, insertCount, updateCount, deactivateCount, reactivateCount, skipCount, conflictCount, invalidCount);
        CompletedAtUtc = completedAtUtc;
        Status = conflictCount > 0 || invalidCount > 0 || skipCount > 0
            ? ErpMasterDataSyncStatus.CompletedWithWarnings
            : ErpMasterDataSyncStatus.Completed;
    }

    public void MarkFailed(string errorSummary, long? durationMilliseconds, DateTime completedAtUtc)
    {
        if (string.IsNullOrWhiteSpace(errorSummary))
            throw new ArgumentException("Error summary is required.", nameof(errorSummary));

        ErrorSummary = errorSummary.Trim();
        if (ErrorSummary.Length > 1000)
            ErrorSummary = ErrorSummary[..1000];

        DurationMilliseconds = durationMilliseconds.HasValue
            ? ValidateNonNegative(durationMilliseconds.Value, nameof(durationMilliseconds))
            : null;
        CompletedAtUtc = completedAtUtc;
        Status = ErpMasterDataSyncStatus.Failed;
    }

    public void Cancel(DateTime completedAtUtc)
    {
        if (Status != ErpMasterDataSyncStatus.Started &&
            Status != ErpMasterDataSyncStatus.Previewed)
        {
            throw new InvalidOperationException("Only started or previewed synchronization runs can be cancelled.");
        }

        CompletedAtUtc = completedAtUtc;
        Status = ErpMasterDataSyncStatus.Cancelled;
    }

    private void ApplyCounts(
        int receivedCount,
        int validCount,
        int insertCount,
        int updateCount,
        int deactivateCount,
        int reactivateCount,
        int skipCount,
        int conflictCount,
        int invalidCount)
    {
        ReceivedCount = ValidateNonNegative(receivedCount, nameof(receivedCount));
        ValidCount = ValidateNonNegative(validCount, nameof(validCount));
        InsertedCount = ValidateNonNegative(insertCount, nameof(insertCount));
        UpdatedCount = ValidateNonNegative(updateCount, nameof(updateCount));
        DeactivatedCount = ValidateNonNegative(deactivateCount, nameof(deactivateCount));
        ReactivatedCount = ValidateNonNegative(reactivateCount, nameof(reactivateCount));
        SkippedCount = ValidateNonNegative(skipCount, nameof(skipCount));
        ConflictCount = ValidateNonNegative(conflictCount, nameof(conflictCount));
        InvalidCount = ValidateNonNegative(invalidCount, nameof(invalidCount));
    }

    private void EnsureStatus(ErpMasterDataSyncStatus status)
    {
        if (Status != status)
            throw new InvalidOperationException($"Synchronization run must be {status}.");
    }

    private static int ValidateNonNegative(int value, string paramName)
    {
        if (value < 0)
            throw new ArgumentOutOfRangeException(paramName);

        return value;
    }

    private static long ValidateNonNegative(long value, string paramName)
    {
        if (value < 0)
            throw new ArgumentOutOfRangeException(paramName);

        return value;
    }

    private static string? NormalizeOptional(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }
}
