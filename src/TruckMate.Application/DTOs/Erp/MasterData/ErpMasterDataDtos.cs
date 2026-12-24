using TruckMate.Domain.Enums;

namespace TruckMate.Application.DTOs.Erp.MasterData;

public sealed class ErpMasterDataRecordDto
{
    public string? ExternalId { get; init; }
    public string Code { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string? MaterialType { get; init; }
    public bool IsActive { get; init; } = true;
    public int SourceIndex { get; init; }
    public string? ValidationError { get; init; }
}

public sealed class ErpMasterDataPreviewItemDto
{
    public int SourceIndex { get; init; }
    public string? ExternalId { get; init; }
    public string? Code { get; init; }
    public string? Name { get; init; }
    public string? MaterialType { get; init; }
    public bool? IsActive { get; init; }
    public ErpMasterDataItemAction ProposedAction { get; init; }
    public int? ExistingLocalId { get; init; }
    public MasterDataSource? ExistingSource { get; init; }
    public string? ExistingName { get; init; }
    public string? Reason { get; init; }
    public bool CanImport { get; init; }
    public bool HasConflict { get; init; }
}

public sealed class ErpMasterDataPreviewResultDto
{
    public ErpMasterDataType MasterDataType { get; init; }
    public long SyncRunId { get; init; }
    public int ReceivedCount { get; init; }
    public int ValidCount { get; init; }
    public int InsertCount { get; init; }
    public int UpdateCount { get; init; }
    public int DeactivateCount { get; init; }
    public int ReactivateCount { get; init; }
    public int SkipCount { get; init; }
    public int ConflictCount { get; init; }
    public int InvalidCount { get; init; }
    public IReadOnlyList<ErpMasterDataPreviewItemDto> Items { get; init; } = Array.Empty<ErpMasterDataPreviewItemDto>();
    public string? SafeRawResponsePreview { get; init; }
    public bool CanCommit { get; init; }
    public string? EndpointSnapshot { get; init; }
    public int? HttpStatusCode { get; init; }
    public long? DurationMilliseconds { get; init; }
}

public sealed class ErpMasterDataSyncRequest
{
    public ErpMasterDataType MasterDataType { get; init; }
    public long PreviewSyncRunId { get; init; }
    public IReadOnlyList<ErpMasterDataConflictResolutionDto> ConflictResolutions { get; init; } = Array.Empty<ErpMasterDataConflictResolutionDto>();
}

public sealed class ErpMasterDataConflictResolutionDto
{
    public string NormalizedCode { get; init; } = string.Empty;
    public ErpMasterDataConflictResolution Resolution { get; init; }
}

public sealed class ErpMasterDataSyncResultDto
{
    public long SyncRunId { get; init; }
    public ErpMasterDataType MasterDataType { get; init; }
    public ErpMasterDataSyncStatus Status { get; init; }
    public int InsertedCount { get; init; }
    public int UpdatedCount { get; init; }
    public int DeactivatedCount { get; init; }
    public int ReactivatedCount { get; init; }
    public int SkippedCount { get; init; }
    public int ConflictCount { get; init; }
    public int InvalidCount { get; init; }
    public DateTime? CompletedAtUtc { get; init; }
    public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> Failures { get; init; } = Array.Empty<string>();
}

public sealed class ErpMasterDataSyncHistoryDto
{
    public long SyncRunId { get; init; }
    public ErpMasterDataType MasterDataType { get; init; }
    public ErpMasterDataSyncStatus Status { get; init; }
    public DateTime StartedAtUtc { get; init; }
    public DateTime? CompletedAtUtc { get; init; }
    public string StartedBy { get; init; } = string.Empty;
    public int ReceivedCount { get; init; }
    public int InsertedCount { get; init; }
    public int UpdatedCount { get; init; }
    public int DeactivatedCount { get; init; }
    public int ReactivatedCount { get; init; }
    public int ConflictCount { get; init; }
    public int InvalidCount { get; init; }
    public int SkippedCount { get; init; }
    public long? DurationMilliseconds { get; init; }
    public string? ErrorSummary { get; init; }
}

public sealed class ErpMasterDataFetchResult
{
    public int ProfileId { get; init; }
    public string EndpointUrl { get; init; } = string.Empty;
    public string ResponseMappingJson { get; init; } = "{}";
    public string RawJson { get; init; } = string.Empty;
    public string SafeRawResponsePreview { get; init; } = string.Empty;
    public int? StatusCode { get; init; }
    public long DurationMilliseconds { get; init; }
    public ErpInboundProtocol Protocol { get; init; } = ErpInboundProtocol.RestApi;
    public IReadOnlyList<ErpMasterDataRecordDto>? NormalizedRecords { get; init; }
    public long? AuthenticatedUid { get; init; }
}
