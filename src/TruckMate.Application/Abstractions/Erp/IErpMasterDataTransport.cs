using TruckMate.Application.Common;
using TruckMate.Application.DTOs.Erp;
using TruckMate.Application.DTOs.Erp.MasterData;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;

namespace TruckMate.Application.Abstractions.Erp;

public interface IErpMasterDataTransport
{
    ErpInboundProtocol Protocol { get; }

    Task<Result<ErpMasterDataFetchResult>> FetchAsync(
        ErpIntegrationProfile profile,
        ErpMasterDataType masterDataType,
        CancellationToken cancellationToken = default);
}

public interface IOdooWebJsonRpcMasterDataTransport : IErpMasterDataTransport
{
    Task<Result<OdooAuthenticationTestResultDto>> TestAuthenticationAsync(
        ErpIntegrationProfile profile,
        CancellationToken cancellationToken = default);
}
