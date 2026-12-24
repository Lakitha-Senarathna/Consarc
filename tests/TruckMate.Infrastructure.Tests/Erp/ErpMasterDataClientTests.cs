using System.Reflection;
using FluentAssertions;
using TruckMate.Application.Abstractions.Erp;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Application.Common;
using TruckMate.Application.DTOs.Erp;
using TruckMate.Application.DTOs.Erp.MasterData;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;
using TruckMate.Infrastructure.Erp;

namespace TruckMate.Infrastructure.Tests.Erp;

public sealed class ErpMasterDataClientTests
{
    [Theory]
    [InlineData(ErpMasterDataType.Supplier, ErpInboundProtocol.RestApi)]
    [InlineData(ErpMasterDataType.Supplier, ErpInboundProtocol.OdooWebJsonRpc)]
    [InlineData(ErpMasterDataType.Material, ErpInboundProtocol.RestApi)]
    [InlineData(ErpMasterDataType.Material, ErpInboundProtocol.OdooWebJsonRpc)]
    public async Task FetchAsync_RoutesEachDataTypeToItsConfiguredProtocol(
        ErpMasterDataType type,
        ErpInboundProtocol expectedProtocol)
    {
        var profile = ErpIntegrationProfile.Create("Default", isEnabled: true, isActive: true);
        SetId(profile, 7);
        profile.ConfigureInboundProtocols(
            type == ErpMasterDataType.Supplier ? expectedProtocol : ErpInboundProtocol.RestApi,
            type == ErpMasterDataType.Material ? expectedProtocol : ErpInboundProtocol.RestApi);
        var rest = new FakeTransport(ErpInboundProtocol.RestApi);
        var odoo = new FakeOdooTransport();
        var client = new ErpMasterDataClient(new FakeProfileRepository(profile), [rest, odoo]);

        var result = type == ErpMasterDataType.Supplier
            ? await client.FetchSuppliersAsync(7)
            : await client.FetchMaterialsAsync(7);

        result.IsSuccess.Should().BeTrue(result.Error);
        result.Value!.Protocol.Should().Be(expectedProtocol);
        (expectedProtocol == ErpInboundProtocol.RestApi ? rest.CallCount : odoo.CallCount).Should().Be(1);
    }

    private static void SetId<T>(T entity, object id) =>
        typeof(T).GetProperty("Id", BindingFlags.Instance | BindingFlags.Public)!.SetValue(entity, id);

    private class FakeTransport : IErpMasterDataTransport
    {
        public FakeTransport(ErpInboundProtocol protocol) => Protocol = protocol;
        public ErpInboundProtocol Protocol { get; }
        public int CallCount { get; private set; }

        public Task<Result<ErpMasterDataFetchResult>> FetchAsync(ErpIntegrationProfile profile, ErpMasterDataType masterDataType, CancellationToken cancellationToken = default)
        {
            CallCount++;
            return Task.FromResult(Result<ErpMasterDataFetchResult>.Success(new ErpMasterDataFetchResult { ProfileId = profile.Id, Protocol = Protocol }));
        }
    }

    private sealed class FakeOdooTransport : FakeTransport, IOdooWebJsonRpcMasterDataTransport
    {
        public FakeOdooTransport() : base(ErpInboundProtocol.OdooWebJsonRpc) { }

        public Task<Result<OdooAuthenticationTestResultDto>> TestAuthenticationAsync(ErpIntegrationProfile profile, CancellationToken cancellationToken = default) =>
            Task.FromResult(Result<OdooAuthenticationTestResultDto>.Success(new OdooAuthenticationTestResultDto { IsSuccess = true, Uid = 1 }));
    }

    private sealed class FakeProfileRepository : IErpIntegrationProfileRepository
    {
        private readonly ErpIntegrationProfile _profile;
        public FakeProfileRepository(ErpIntegrationProfile profile) => _profile = profile;
        public Task<IReadOnlyList<ErpIntegrationProfile>> GetAllAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<ErpIntegrationProfile>>([_profile]);
        public Task<ErpIntegrationProfile?> GetByIdAsync(int id, CancellationToken cancellationToken = default) => Task.FromResult<ErpIntegrationProfile?>(id == _profile.Id ? _profile : null);
        public Task<ErpIntegrationProfile?> GetActiveAsync(CancellationToken cancellationToken = default) => Task.FromResult<ErpIntegrationProfile?>(_profile);
        public Task AddAsync(ErpIntegrationProfile entity, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
