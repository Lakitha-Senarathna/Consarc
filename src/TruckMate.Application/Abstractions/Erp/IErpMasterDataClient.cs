using TruckMate.Application.Common;
using TruckMate.Application.DTOs.Erp;
using TruckMate.Application.DTOs.Erp.MasterData;

namespace TruckMate.Application.Abstractions.Erp;

public interface IErpMasterDataClient
{
    Task<Result<ErpMasterDataFetchResult>> FetchSuppliersAsync(
        int profileId,
        CancellationToken cancellationToken = default);

    Task<Result<ErpMasterDataFetchResult>> FetchMaterialsAsync(
        int profileId,
        CancellationToken cancellationToken = default);

    Task<Result<OdooAuthenticationTestResultDto>> TestOdooAuthenticationAsync(
        int profileId,
        CancellationToken cancellationToken = default);
}
