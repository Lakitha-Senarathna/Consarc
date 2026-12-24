using System.Text.Json;
using FluentAssertions;
using Moq;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Application.Abstractions.Security;
using TruckMate.Application.Abstractions.Time;
using TruckMate.Application.Common;
using TruckMate.Application.DTOs.Erp.Sync;
using TruckMate.Application.Features.Erp.Services;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;

namespace TruckMate.Application.Tests.Features.Erp;

public sealed class ErpFinalNetPayloadTests
{
    private static readonly DateTime NowUtc = new(2026, 7, 27, 10, 45, 0);

    // Scale 1000 - bags 20 - quality 19.6 = 960.4. ERP code must read the persisted value, never recompute it.
    private static ErpCompletedTransactionSnapshotDto Snapshot(decimal? finalNet = 960.4m) => new()
    {
        NetWeight = 1000m,
        ScaleNetWeightKilograms = 1000m,
        TotalBagDeductionKilograms = 20m,
        BagDeductionKilograms = 20m,
        NetAfterBagDeductionKilograms = 980m,
        QualityDeductionKilograms = 19.6m,
        FinalNetWeightKilograms = finalNet
    };

    [Fact]
    public void Snapshot_WhenNetWeightMapsToFinalNet_SendsPostDeductionValue()
    {
        var result = CreateBuilder().BuildFromSnapshot(Profile("""{"net_weight":"FinalNetWeightKilograms"}"""), Snapshot());

        result.IsSuccess.Should().BeTrue(result.Error);
        using var payload = JsonDocument.Parse(result.Value!.JsonPayload);
        payload.RootElement.GetProperty("net_weight").GetDecimal().Should().Be(960.4m);
    }

    [Fact]
    public void Snapshot_WhenNetWeightMapsToNetWeight_IsRejectedInsteadOfSendingScaleNet()
    {
        var result = CreateBuilder().BuildFromSnapshot(Profile("""{"net_weight":"NetWeight"}"""), Snapshot());

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Contain("net_weight").And.Contain("FinalNetWeightKilograms");
    }

    [Fact]
    public void Snapshot_NetWeightAndFinalNetWeightKilograms_RemainIndependentSources()
    {
        var result = CreateBuilder().BuildFromSnapshot(
            Profile("""{"net_weight":"FinalNetWeightKilograms","scale_net_weight":"NetWeight"}"""), Snapshot());

        result.IsSuccess.Should().BeTrue(result.Error);
        using var payload = JsonDocument.Parse(result.Value!.JsonPayload);
        payload.RootElement.GetProperty("net_weight").GetDecimal().Should().Be(960.4m);
        payload.RootElement.GetProperty("scale_net_weight").GetDecimal().Should().Be(1000m);
    }

    [Fact]
    public void Snapshot_WhenFinalNetIsMissing_FailsInsteadOfFallingBackToNetWeight()
    {
        var result = CreateBuilder().BuildFromSnapshot(
            Profile("""{"net_weight":"FinalNetWeightKilograms"}"""), Snapshot(finalNet: null));

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Contain("net_weight").And.Contain("not used as a fallback");
    }

    [Fact]
    public void Snapshot_SerializedWithoutFinalNet_DeserializesAsMissingNotZero()
    {
        var json = JsonSerializer.Serialize(Snapshot(finalNet: null), ErpJsonHelper.JsonOptions);
        var snapshot = JsonSerializer.Deserialize<ErpCompletedTransactionSnapshotDto>(json, ErpJsonHelper.JsonOptions);

        snapshot!.FinalNetWeightKilograms.Should().BeNull();
    }

    [Fact]
    public async Task Preview_WhenCompletedTransactionHasNoPersistedFinalNet_FailsWithoutNetWeightFallback()
    {
        var transaction = WeighTransaction.CreateFirstWeight(
            "26-00001", "WP CA-1234", DirectionType.GR, 1, 2, null, null, null,
            14500m, false, 7, null, TicketPrintMode.Full, NowUtc.AddHours(-1));
        transaction.CompleteSecondWeight(4200m, 8, null, NowUtc);

        var transactionRepository = new Mock<IWeighTransactionRepository>();
        transactionRepository.Setup(x => x.GetByIdAsync(5, It.IsAny<CancellationToken>())).ReturnsAsync(transaction);
        var supplierRepository = new Mock<ISupplierRepository>();
        supplierRepository.Setup(x => x.GetByIdAsync(1, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Supplier.CreateLocal("SUP001", "Demo Supplier Ltd", null, null));
        var materialRepository = new Mock<IMaterialRepository>();
        materialRepository.Setup(x => x.GetByIdAsync(2, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Material.CreateLocal("MAT001", "Ceylon Cinnamon Grade A", "Spice"));
        var builder = CreateBuilder(transactionRepository.Object, supplierRepository.Object, materialRepository.Object);

        var result = await builder.BuildAsync(Profile("""{"net_weight":"FinalNetWeightKilograms"}"""), 5);

        transaction.NetWeight.Should().NotBeNull();
        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Contain("not used as a fallback");
    }

    [Fact]
    public async Task Regenerate_UsesSameResolverAndRewritesOnlyWhenExplicitlyInvoked()
    {
        var profile = Profile("""{"net_weight":"FinalNetWeightKilograms"}""");
        var item = CreateQueuedItem(JsonSerializer.Serialize(Snapshot(), ErpJsonHelper.JsonOptions), "{\"net_weight\":1000}");
        var service = CreateQueueService(item, profile);

        item.PayloadSnapshot.Should().Be("{\"net_weight\":1000}", "creating the service must not touch queued history");

        var result = await service.RegenerateAsync(10);

        result.IsSuccess.Should().BeTrue(result.Error);
        using var payload = JsonDocument.Parse(item.PayloadSnapshot);
        payload.RootElement.GetProperty("net_weight").GetDecimal().Should().Be(960.4m);
    }

    [Fact]
    public async Task Regenerate_WhenCanonicalSnapshotHasNoFinalNet_FailsAndLeavesQueuedPayloadUntouched()
    {
        var profile = Profile("""{"net_weight":"FinalNetWeightKilograms"}""");
        var item = CreateQueuedItem(JsonSerializer.Serialize(Snapshot(finalNet: null), ErpJsonHelper.JsonOptions), "{\"net_weight\":1000}");
        var service = CreateQueueService(item, profile);

        var result = await service.RegenerateAsync(10);

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Contain("not used as a fallback");
        item.PayloadSnapshot.Should().Be("{\"net_weight\":1000}");
    }

    private static ErpIntegrationProfile Profile(string mappingJson)
    {
        var profile = ErpIntegrationProfile.Create("Default");
        profile.ConfigureTransactionEndpoint(true, "https://example.test/transactions", "POST", "{}", mappingJson);
        return profile;
    }

    private static ErpSyncOutbox CreateQueuedItem(string canonicalJson, string payload)
    {
        var item = new ErpSyncOutbox(
            10, "26-00010", 1, ErpSyncOperationType.CompletedWeighTransaction, 4,
            payload, "hash", canonicalJson, "{}", null, NowUtc);
        item.MarkProcessing(NowUtc);
        item.MarkFailed(500, "ERP unavailable", null, NowUtc);
        return item;
    }

    private static ErpSyncQueueService CreateQueueService(ErpSyncOutbox item, ErpIntegrationProfile profile)
    {
        var outboxRepository = new Mock<IErpSyncOutboxRepository>();
        outboxRepository.Setup(x => x.GetByIdForUpdateAsync(10, It.IsAny<CancellationToken>())).ReturnsAsync(item);
        var profileRepository = new Mock<IErpIntegrationProfileRepository>();
        profileRepository.Setup(x => x.GetByIdAsync(1, It.IsAny<CancellationToken>())).ReturnsAsync(profile);
        var userContext = new Mock<IUserContext>();
        userContext.Setup(x => x.GetCurrentUser()).Returns(new CurrentUser
        {
            UserId = 10,
            Username = "admin",
            RoleId = 1,
            IsAuthenticated = true
        });
        var auditTrailRepository = new Mock<IAuditTrailRepository>();
        auditTrailRepository.Setup(x => x.AddAsync(It.IsAny<AuditTrail>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        var unitOfWork = new Mock<IUnitOfWork>();
        unitOfWork.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(1);
        var clock = new Mock<IDateTimeProvider>();
        clock.Setup(x => x.UtcNow).Returns(NowUtc);

        return new ErpSyncQueueService(
            outboxRepository.Object,
            Mock.Of<IErpSyncAttemptHistoryRepository>(),
            profileRepository.Object,
            auditTrailRepository.Object,
            unitOfWork.Object,
            userContext.Object,
            clock.Object,
            CreateBuilder(),
            Mock.Of<ISecretProtector>());
    }

    private static ErpTransactionPayloadBuilder CreateBuilder(
        IWeighTransactionRepository? transactionRepository = null,
        ISupplierRepository? supplierRepository = null,
        IMaterialRepository? materialRepository = null)
    {
        var timeZoneConverter = new Mock<ISriLankaTimeZoneConverter>();
        timeZoneConverter.Setup(x => x.ToSriLankaTime(It.IsAny<DateTime>())).Returns<DateTime>(x => x);

        return new ErpTransactionPayloadBuilder(
            transactionRepository ?? Mock.Of<IWeighTransactionRepository>(),
            supplierRepository ?? Mock.Of<ISupplierRepository>(),
            materialRepository ?? Mock.Of<IMaterialRepository>(),
            timeZoneConverter.Object);
    }
}
