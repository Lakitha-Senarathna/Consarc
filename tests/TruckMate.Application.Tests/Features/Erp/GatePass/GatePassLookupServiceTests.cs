using FluentAssertions;
using Moq;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Application.Features.Erp.GatePass;
using TruckMate.Domain.Enums;

namespace TruckMate.Application.Tests.Features.Erp.GatePass;

public sealed class GatePassLookupServiceTests
{
    private const string Vehicle = "WP CA-1234";

    private static FakeGatePassApiClient ClientAnswering(string json, int status = 200)
    {
        var client = new FakeGatePassApiClient();
        client.Handler = _ => FakeGatePassApiClient.Json(status, json);
        return client;
    }

    [Fact]
    public async Task ManualVehicle_WithOneCollectionGatePass_IsVerified_AndAskedForByVehicleNumber()
    {
        var client = ClientAnswering(GatePassMappingEngineTests.CollectionJson);
        var service = GatePassTestKit.LookupService(client, GatePassTestKit.Settings());

        var outcome = await service.LookupAsync("wp ca-1234");

        outcome.Status.Should().Be(GatePassLookupStatus.Verified, outcome.Message);
        outcome.Verification!.GatePassNumber.Should().Be("GP/2026/00012");
        outcome.Verification.VehicleNumber.Should().Be("WP CA-1234");
        outcome.Verification.Direction.Should().Be(DirectionType.GR);
        outcome.Verification.DocumentKind.Should().Be(GatePassDocumentKind.Collection);
        outcome.Verification.DriverName.Should().Be("K. Perera");

        var request = client.Requests.Should().ContainSingle().Subject;
        request.Method.Should().Be("GET");
        request.Url.Should().StartWith(GatePassTestKit.BaseUrl + "/lookup?");
        GatePassTestKit.Query(request, "vehicle_no").Should().Be("WP CA-1234");
        request.ApiKey.Should().Be(GatePassTestKit.ApiKey);
    }

    [Fact]
    public async Task AnprVehicle_ProducesTheSameVerification_AsManualEntry()
    {
        // An ANPR plate arrives in the same normalised form the operator would type.
        var client = ClientAnswering(GatePassMappingEngineTests.DispatchJson);
        var service = GatePassTestKit.LookupService(client, GatePassTestKit.Settings());

        var outcome = await service.LookupAsync(Vehicle);

        outcome.IsVerified.Should().BeTrue(outcome.Message);
        outcome.Verification!.Direction.Should().Be(DirectionType.GD);
        outcome.Verification.DocumentKind.Should().Be(GatePassDocumentKind.Dispatch);
    }

    [Fact]
    public async Task NoGatePass_Http404_IsNotFound_AndNothingIsVerified()
    {
        var store = new Mock<IGatePassVerificationStore>();
        var client = ClientAnswering("""{"success":false,"error":{"code":"not_found","message":"No active gate pass"}}""", 404);
        var service = GatePassTestKit.LookupService(client, GatePassTestKit.Settings(), store.Object);

        var outcome = await service.LookupAsync(Vehicle);

        outcome.Status.Should().Be(GatePassLookupStatus.NotFound);
        outcome.Message.Should().Contain("No active Gate Pass").And.Contain("cannot be saved");
        outcome.Verification.Should().BeNull();
        store.Verify(x => x.Register(It.IsAny<GatePassVerification>()), Times.Never);
    }

    [Fact]
    public async Task InvalidGatePass_ForAnotherVehicle_IsBlocked()
    {
        var client = ClientAnswering(GatePassMappingEngineTests.CollectionJson.Replace("WP CA-1234", "WP ZZ-0001"));
        var service = GatePassTestKit.LookupService(client, GatePassTestKit.Settings());

        var outcome = await service.LookupAsync(Vehicle);

        outcome.Status.Should().Be(GatePassLookupStatus.Blocked);
        outcome.Message.Should().Contain("belongs to vehicle WP ZZ-0001");
        outcome.Verification.Should().BeNull();
    }

    [Fact]
    public async Task ErpOffline_IsUnavailable_WithAClearMessage()
    {
        var client = new FakeGatePassApiClient { Handler = _ => FakeGatePassApiClient.Offline() };
        var service = GatePassTestKit.LookupService(client, GatePassTestKit.Settings());

        var outcome = await service.LookupAsync(Vehicle);

        outcome.Status.Should().Be(GatePassLookupStatus.Unavailable);
        outcome.Message.Should().Contain("cannot be reached").And.Contain("First Weight cannot be saved");
    }

    [Theory]
    [InlineData(500)]
    [InlineData(503)]
    [InlineData(429)]
    [InlineData(408)]
    public async Task ErpTemporaryFailures_AreUnavailable(int status)
    {
        var service = GatePassTestKit.LookupService(ClientAnswering("{}", status), GatePassTestKit.Settings());

        (await service.LookupAsync(Vehicle)).Status.Should().Be(GatePassLookupStatus.Unavailable);
    }

    [Fact]
    public async Task Http409Busy_IsReportedAsBusy_NotAsAMissingGatePass()
    {
        var client = ClientAnswering("""{"success":false,"error":{"code":"busy","message":"Record is being processed"}}""", 409);
        var service = GatePassTestKit.LookupService(client, GatePassTestKit.Settings());

        var outcome = await service.LookupAsync(Vehicle);

        outcome.Status.Should().Be(GatePassLookupStatus.Unavailable);
        outcome.Message.Should().Contain("busy");
    }

    [Fact]
    public async Task InvalidState_FromTheErp_IsBlocked_WithTheErpMessage()
    {
        var client = ClientAnswering("""{"success":false,"error":{"code":"invalid_state","message":"Gate pass is cancelled"}}""", 422);
        var service = GatePassTestKit.LookupService(client, GatePassTestKit.Settings());

        var outcome = await service.LookupAsync(Vehicle);

        outcome.Status.Should().Be(GatePassLookupStatus.Blocked);
        outcome.Message.Should().Contain("Gate pass is cancelled");
    }

    [Fact]
    public async Task Http401_AsksForTheApiKeyToBeChecked()
    {
        var service = GatePassTestKit.LookupService(ClientAnswering("{}", 401), GatePassTestKit.Settings());

        var outcome = await service.LookupAsync(Vehicle);

        outcome.Status.Should().Be(GatePassLookupStatus.Blocked);
        outcome.Message.Should().Contain("API key");
    }

    [Fact]
    public async Task SeveralOpenRecords_RequireASelection_ThenTheChosenOneIsVerified()
    {
        var client = ClientAnswering(GatePassMappingEngineTests.SelectRecordJson);
        var service = GatePassTestKit.LookupService(client, GatePassTestKit.Settings());

        var first = await service.LookupAsync(Vehicle);

        first.Status.Should().Be(GatePassLookupStatus.NeedsSelection);
        first.Verification.Should().BeNull("nothing is verified until the operator chooses");
        first.Candidates.Select(x => x.ErpRecordNumber).Should().Equal("WB/2026/00027", "WB/2026/00028", "WB/2026/00026");
        first.Candidates.Count(x => x.IsUsable).Should().Be(2, "only draft records can take a first weight");

        var chosen = await service.ChooseAsync(Vehicle, first.Candidates[1]);

        chosen.Status.Should().Be(GatePassLookupStatus.Verified, chosen.Message);
        chosen.Verification!.ErpRecordNumber.Should().Be("WB/2026/00028");
        chosen.Verification.GatePassNumber.Should().Be("GP/2026/00046");
        chosen.Verification.DocumentKind.Should().Be(GatePassDocumentKind.Dispatch);
    }

    [Fact]
    public async Task ABlockedRecord_CannotBeChosen()
    {
        var service = GatePassTestKit.LookupService(
            ClientAnswering(GatePassMappingEngineTests.SelectRecordJson), GatePassTestKit.Settings());
        var first = await service.LookupAsync(Vehicle);

        var outcome = await service.ChooseAsync(Vehicle, first.Candidates[2]);

        outcome.Status.Should().Be(GatePassLookupStatus.Blocked);
        outcome.Verification.Should().BeNull();
    }

    [Fact]
    public async Task OnlyOneUsableRecordAmongSeveral_IsVerifiedDirectly()
    {
        var json = GatePassMappingEngineTests.SelectRecordJson.Replace("\"weighbridge_no\":\"WB/2026/00028\",\"state\":\"draft\"", "\"weighbridge_no\":\"WB/2026/00028\",\"state\":\"first_done\"");
        var service = GatePassTestKit.LookupService(ClientAnswering(json), GatePassTestKit.Settings());

        var outcome = await service.LookupAsync(Vehicle);

        outcome.IsVerified.Should().BeTrue(outcome.Message);
        outcome.Verification!.ErpRecordNumber.Should().Be("WB/2026/00027");
    }

    [Fact]
    public async Task GatePassAlreadyWeighed_IsBlocked_SoOldTransactionsCannotBeReusedByAccident()
    {
        var transactions = new Mock<IWeighTransactionRepository>();
        transactions
            .Setup(x => x.FindActiveTransactionNumberForGatePassAsync("GP/2026/00012", It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync("26-00031");
        var service = GatePassTestKit.LookupService(
            ClientAnswering(GatePassMappingEngineTests.CollectionJson), GatePassTestKit.Settings(), transactions: transactions.Object);

        var outcome = await service.LookupAsync(Vehicle);

        outcome.Status.Should().Be(GatePassLookupStatus.Blocked);
        outcome.Message.Should().Contain("26-00031").And.Contain("weighed once");
    }

    [Fact]
    public async Task IntegrationDisabled_IsNotRequired_AndNoRequestIsSent()
    {
        var client = ClientAnswering(GatePassMappingEngineTests.CollectionJson);
        var service = GatePassTestKit.LookupService(client, GatePassTestKit.Settings(enabled: false));

        var outcome = await service.LookupAsync(Vehicle);

        outcome.Status.Should().Be(GatePassLookupStatus.NotRequired);
        client.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task EnabledButWithoutApiKey_IsNotConfigured_AndBlocksWeighing()
    {
        var client = ClientAnswering(GatePassMappingEngineTests.CollectionJson);
        var service = GatePassTestKit.LookupService(client, GatePassTestKit.Settings(apiKey: null));

        var outcome = await service.LookupAsync(Vehicle);

        outcome.Status.Should().Be(GatePassLookupStatus.NotConfigured);
        outcome.Message.Should().Contain("API key");
        client.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task NeverConfigured_ActsAsDisabled()
    {
        var service = GatePassTestKit.LookupService(ClientAnswering("{}"), settings: null);

        (await service.LookupAsync(Vehicle)).Status.Should().Be(GatePassLookupStatus.NotRequired);
    }

    [Fact]
    public async Task UnauthenticatedOrReadOnlyUsers_CannotLookUp()
    {
        var client = ClientAnswering(GatePassMappingEngineTests.CollectionJson);
        var auditor = GatePassTestKit.LookupService(client, GatePassTestKit.Settings(), user: GatePassTestKit.User(roleId: 3));

        (await auditor.LookupAsync(Vehicle)).Status.Should().Be(GatePassLookupStatus.Blocked);
        client.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task Verification_IsSingleUse_AndBoundToTheVehicleAndTheUser()
    {
        var store = new GatePassVerificationStore();
        var sync = new GatePassSyncService(
            GatePassTestKit.SettingsRepository(GatePassTestKit.Settings()).Object,
            Mock.Of<IErpSyncOutboxRepository>(), store, new FixedClock(DateTime.Now));
        var service = GatePassTestKit.LookupService(
            ClientAnswering(GatePassMappingEngineTests.CollectionJson), GatePassTestKit.Settings(), store, user: GatePassTestKit.User(userId: 7));
        var verification = (await service.LookupAsync(Vehicle)).Verification!;

        sync.ValidateVerification(verification.Id, Vehicle, 7).IsSuccess.Should().BeTrue();
        sync.ValidateVerification(verification.Id, "WP OTHER-1", 7).Error.Should().Contain("belongs to vehicle WP CA-1234");
        sync.ValidateVerification(verification.Id, Vehicle, 8).Error.Should().Contain("another user");
        sync.ValidateVerification(null, Vehicle, 7).Error.Should().Contain("verified ERP Gate Pass is required");
        sync.ValidateVerification(Guid.NewGuid(), Vehicle, 7).Error.Should().Contain("expired or was already used");

        sync.ConsumeVerification(verification.Id);

        sync.ValidateVerification(verification.Id, Vehicle, 7).IsSuccess.Should().BeFalse();
    }

    [Fact]
    public void VerificationStore_ExpiresAfterItsLifetime()
    {
        var time = new ManualTimeProvider();
        var store = new GatePassVerificationStore(time, TimeSpan.FromMinutes(30));
        var id = Guid.NewGuid();
        store.Register(new GatePassVerification { Id = id, VehicleNumber = Vehicle, GatePassNumber = "GP/1" });

        store.Peek(id).Should().NotBeNull();
        time.Advance(TimeSpan.FromMinutes(31));

        store.Peek(id).Should().BeNull();
        store.TryConsume(id).Should().BeFalse();
    }
}
