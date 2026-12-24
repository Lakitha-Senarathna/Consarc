using TruckMate.Domain.Common;
using TruckMate.Domain.Enums;

namespace TruckMate.Domain.Entities;

public sealed class ErpMasterDataSyncItem : BaseEntity<long>
{
    public long ErpMasterDataSyncRunId { get; private set; }
    public int SourceIndex { get; private set; }
    public ErpMasterDataItemAction Action { get; private set; }
    public string? ExternalId { get; private set; }
    public string? Code { get; private set; }
    public string? NormalizedCode { get; private set; }
    public string? Name { get; private set; }
    public string? MaterialType { get; private set; }
    public bool? RemoteIsActive { get; private set; }
    public int? ExistingLocalEntityId { get; private set; }
    public MasterDataSource? ExistingSource { get; private set; }
    public string? ExistingNameSnapshot { get; private set; }
    public string? Reason { get; private set; }
    public ErpMasterDataConflictResolution ConflictResolution { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }

    private ErpMasterDataSyncItem() { }

    private ErpMasterDataSyncItem(
        ErpMasterDataItemAction action,
        int sourceIndex,
        string? externalId,
        string? code,
        string? name,
        string? materialType,
        bool? remoteIsActive,
        int? existingLocalEntityId,
        MasterDataSource? existingSource,
        string? existingNameSnapshot,
        string? reason,
        DateTime createdAtUtc)
    {
        if (sourceIndex < 0)
            throw new ArgumentOutOfRangeException(nameof(sourceIndex), "Source index cannot be negative.");

        SourceIndex = sourceIndex;
        Action = action;
        ExternalId = NormalizeOptional(externalId);
        Code = NormalizeOptional(code);
        NormalizedCode = NormalizeCode(code);
        Name = NormalizeOptional(name);
        MaterialType = NormalizeOptional(materialType);
        RemoteIsActive = remoteIsActive;
        ExistingLocalEntityId = existingLocalEntityId;
        ExistingSource = existingSource;
        ExistingNameSnapshot = NormalizeOptional(existingNameSnapshot);
        Reason = NormalizeOptional(reason);
        CreatedAtUtc = createdAtUtc;
        ConflictResolution = ErpMasterDataConflictResolution.Unresolved;
    }

    public static ErpMasterDataSyncItem Create(
        ErpMasterDataItemAction action,
        int sourceIndex,
        string? externalId,
        string? code,
        string? name,
        string? materialType,
        bool? remoteIsActive,
        int? existingLocalEntityId,
        MasterDataSource? existingSource,
        string? existingNameSnapshot,
        string? reason,
        DateTime createdAtUtc)
    {
        return new ErpMasterDataSyncItem(
            action,
            sourceIndex,
            externalId,
            code,
            name,
            materialType,
            remoteIsActive,
            existingLocalEntityId,
            existingSource,
            existingNameSnapshot,
            reason,
            createdAtUtc);
    }

    public void ApplyFinalDecision(
        ErpMasterDataItemAction action,
        ErpMasterDataConflictResolution resolution,
        string? reason)
    {
        Action = action;
        ConflictResolution = resolution;
        Reason = NormalizeOptional(reason);
    }

    private static string? NormalizeOptional(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    private static string? NormalizeCode(string? code)
    {
        return string.IsNullOrWhiteSpace(code) ? null : code.Trim().ToUpperInvariant();
    }
}
