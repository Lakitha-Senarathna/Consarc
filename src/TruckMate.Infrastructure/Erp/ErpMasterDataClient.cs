using TruckMate.Application.Abstractions.Erp;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Application.Common;
using TruckMate.Application.DTOs.Erp;
using TruckMate.Application.DTOs.Erp.MasterData;
using TruckMate.Domain.Enums;

namespace TruckMate.Infrastructure.Erp;

public sealed class ErpMasterDataClient : IErpMasterDataClient
{
    private readonly IErpIntegrationProfileRepository _profileRepository;
    private readonly IReadOnlyDictionary<ErpInboundProtocol, IErpMasterDataTransport> _transports;

    public ErpMasterDataClient(
        IErpIntegrationProfileRepository profileRepository,
        IEnumerable<IErpMasterDataTransport> transports)
    {
        _profileRepository = profileRepository;
        _transports = transports.ToDictionary(x => x.Protocol);
    }

    public Task<Result<ErpMasterDataFetchResult>> FetchSuppliersAsync(
        int profileId,
        CancellationToken cancellationToken = default)
    {
        return FetchAsync(profileId, ErpMasterDataType.Supplier, cancellationToken);
    }

    public Task<Result<ErpMasterDataFetchResult>> FetchMaterialsAsync(
        int profileId,
        CancellationToken cancellationToken = default)
    {
        return FetchAsync(profileId, ErpMasterDataType.Material, cancellationToken);
    }

    public async Task<Result<OdooAuthenticationTestResultDto>> TestOdooAuthenticationAsync(
        int profileId,
        CancellationToken cancellationToken = default)
    {
        var profile = await _profileRepository.GetByIdAsync(profileId, cancellationToken);
        if (profile is null)
            return Result<OdooAuthenticationTestResultDto>.Failure("ERP profile was not found.");

        if (!_transports.TryGetValue(ErpInboundProtocol.OdooWebJsonRpc, out var transport) ||
            transport is not IOdooWebJsonRpcMasterDataTransport odooTransport)
        {
            return Result<OdooAuthenticationTestResultDto>.Failure("Odoo Web JSON-RPC transport is not available.");
        }

        return await odooTransport.TestAuthenticationAsync(profile, cancellationToken);
    }

    private async Task<Result<ErpMasterDataFetchResult>> FetchAsync(
        int profileId,
        ErpMasterDataType masterDataType,
        CancellationToken cancellationToken)
    {
        var profile = await _profileRepository.GetByIdAsync(profileId, cancellationToken);
        if (profile is null)
            return Result<ErpMasterDataFetchResult>.Failure("ERP profile was not found.");

        var protocol = masterDataType == ErpMasterDataType.Supplier
            ? profile.SupplierInboundProtocol
            : profile.MaterialInboundProtocol;

        if (!_transports.TryGetValue(protocol, out var transport))
            return Result<ErpMasterDataFetchResult>.Failure($"ERP inbound protocol '{protocol}' is not available.");

        return await transport.FetchAsync(profile, masterDataType, cancellationToken);
    }
}
