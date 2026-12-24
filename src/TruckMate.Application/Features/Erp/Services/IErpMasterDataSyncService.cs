using TruckMate.Application.Common;
using TruckMate.Application.DTOs.Erp.MasterData;
using TruckMate.Domain.Enums;

namespace TruckMate.Application.Features.Erp.Services;

public interface IErpMasterDataSyncService
{
    Task<Result<ErpMasterDataPreviewResultDto>> PreviewAsync(
        ErpMasterDataType masterDataType,
        CancellationToken cancellationToken = default);

    Task<Result<ErpMasterDataSyncResultDto>> CommitAsync(
        ErpMasterDataSyncRequest request,
        CancellationToken cancellationToken = default);

    Task<Result<IReadOnlyList<ErpMasterDataSyncHistoryDto>>> GetHistoryAsync(
        ErpMasterDataType? type,
        DateTime? fromUtc,
        DateTime? toUtc,
        CancellationToken cancellationToken = default);

    Task<Result<ErpMasterDataPreviewResultDto>> GetRunDetailsAsync(
        long syncRunId,
        CancellationToken cancellationToken = default);

    Task<Result> CancelPreviewAsync(long syncRunId, CancellationToken cancellationToken = default);
}
