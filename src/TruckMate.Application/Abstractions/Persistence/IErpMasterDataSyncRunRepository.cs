using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;

namespace TruckMate.Application.Abstractions.Persistence;

public interface IErpMasterDataSyncRunRepository
{
    Task AddAsync(ErpMasterDataSyncRun run, CancellationToken cancellationToken = default);
    Task<ErpMasterDataSyncRun?> GetByIdAsync(long id, CancellationToken cancellationToken = default);
    Task<ErpMasterDataSyncRun?> GetByIdWithItemsAsync(long id, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ErpMasterDataSyncRun>> SearchAsync(
        ErpMasterDataType? type,
        DateTime? fromUtc,
        DateTime? toUtc,
        CancellationToken cancellationToken = default);
}
