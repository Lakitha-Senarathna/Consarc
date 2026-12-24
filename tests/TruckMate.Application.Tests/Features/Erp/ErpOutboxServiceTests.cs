using System.Reflection;
using System.Text.Json;
using FluentAssertions;
using Moq;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Application.Abstractions.Security;
using TruckMate.Application.Abstractions.Time;
using TruckMate.Application.DTOs.Erp.Sync;
using TruckMate.Application.Features.Erp.Services;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;

namespace TruckMate.Application.Tests.Features.Erp;

public sealed class ErpOutboxServiceTests
{
    private static readonly DateTime NowUtc = new(2026, 7, 27, 10, 45, 0);

    [Fact]
    public async Task QueueCompletedTransactionAsync_ProtectsRealHeaders_AndMasksOnlyTheDisplayCopy()
    {
        var fixture = new Fixture(headersJson: "{\"Authorization\":\"Bearer abc123\",\"X-Trace\":\"on\"}");
        ErpSyncOutbox? queued = null;
        fixture.OutboxRepository
            .Setup(x => x.AddAsync(It.IsAny<ErpSyncOutbox>(), It.IsAny<CancellationToken>()))
            .Callback<ErpSyncOutbox, CancellationToken>((item, _) => queued = item)
            .Returns(Task.CompletedTask);
        var transaction = CreateCompletedTransaction();
        var bagDetail = WeighTransactionBagDetail.Create(transaction.Id, 14500m, 4200m, 0, null, NowUtc);

        (await fixture.Service.QueueCompletedTransactionAsync(transaction, bagDetail)).Should().BeTrue();

        queued.Should().NotBeNull();
        var snapshot = JsonSerializer.Deserialize<ErpProfileSnapshotDto>(queued!.ProfileSnapshotJson, ErpJsonHelper.JsonOptions)!;
        snapshot.TransactionHeadersJson.Should().Contain(ErpJsonHelper.MaskedValue).And.NotContain("abc123");
        snapshot.EncryptedTransactionHeadersJson.Should().StartWith("PROTECTED:");
        queued.ProfileSnapshotJson.Should().NotContain("abc123", "real header values must never be stored as plain text");
        fixture.SecretProtector.Verify(
            x => x.Protect(It.Is<string>(json => json.Contains("Bearer abc123") && json.Contains("X-Trace"))),
            Times.Once);
    }

    [Fact]
    public async Task QueueCompletedTransactionAsync_WithoutCustomHeaders_StoresNoProtectedHeaderBlob()
    {
        var fixture = new Fixture();
        ErpSyncOutbox? queued = null;
        fixture.OutboxRepository
            .Setup(x => x.AddAsync(It.IsAny<ErpSyncOutbox>(), It.IsAny<CancellationToken>()))
            .Callback<ErpSyncOutbox, CancellationToken>((item, _) => queued = item)
            .Returns(Task.CompletedTask);
        var transaction = CreateCompletedTransaction();
        var bagDetail = WeighTransactionBagDetail.Create(transaction.Id, 14500m, 4200m, 0, null, NowUtc);

        await fixture.Service.QueueCompletedTransactionAsync(transaction, bagDetail);

        var snapshot = JsonSerializer.Deserialize<ErpProfileSnapshotDto>(queued!.ProfileSnapshotJson, ErpJsonHelper.JsonOptions)!;
        snapshot.EncryptedTransactionHeadersJson.Should().BeNull();
        fixture.SecretProtector.Verify(x => x.Protect(It.IsAny<string>()), Times.Never);
    }

    [Theory]
    [InlineData("{\"net_weight\":\"NetWeight\"}")]
    [InlineData("{\"net_weight\":\"FinalNetWeightKg\"}")]
    [InlineData("{\"supplier_code\":\"SupplierCode\"}")]
    public async Task QueueCompletedTransactionAsync_WithInvalidNetWeightMapping_DoesNotBlockTheWeighing_AndQueuesAnAttentionRow(string mappingJson)
    {
        var fixture = new Fixture(mappingJson: mappingJson);
        ErpSyncOutbox? queued = null;
        fixture.OutboxRepository
            .Setup(x => x.AddAsync(It.IsAny<ErpSyncOutbox>(), It.IsAny<CancellationToken>()))
            .Callback<ErpSyncOutbox, CancellationToken>((item, _) => queued = item)
            .Returns(Task.CompletedTask);
        var transaction = CreateCompletedTransaction();
        var bagDetail = WeighTransactionBagDetail.Create(transaction.Id, 14500m, 4200m, 0, null, NowUtc);

        // No exception: the valid local weighing is not rolled back by an ERP configuration problem.
        var result = await fixture.Service.QueueCompletedTransactionAsync(transaction, bagDetail);

        result.Should().BeTrue();
        queued.Should().NotBeNull();

        // Visible attention: PermanentlyFailed is counted by the Odoo Sync badge, and the worker never claims it.
        queued!.Status.Should().Be(ErpSyncStatus.PermanentlyFailed);
        queued.LastErrorMessage.Should().StartWith(ErpOutboxPayloads.ConfigurationErrorPrefix);

        // Never sent as-is and never a NetWeight fallback: the body is a placeholder, not an ERP payload.
        ErpOutboxPayloads.IsPayloadNotGenerated(queued.PayloadSnapshot).Should().BeTrue();
        queued.PayloadSnapshot.Should().NotContain("10300").And.NotContain("net_weight\": ");

        // The immutable canonical snapshot is kept so Regenerate can rebuild the payload after the fix.
        var snapshot = JsonSerializer.Deserialize<ErpCompletedTransactionSnapshotDto>(
            queued.CanonicalTransactionSnapshotJson, ErpJsonHelper.JsonOptions);
        snapshot!.TransactionNumber.Should().Be(transaction.TransactionNumber);
        snapshot.FinalNetWeightKilograms.Should().Be(bagDetail.FinalNetWeightKilograms);
    }

    [Fact]
    public async Task QueueCompletedTransactionAsync_WithValidMapping_StillQueuesAPendingRealPayload()
    {
        var fixture = new Fixture();
        ErpSyncOutbox? queued = null;
        fixture.OutboxRepository
            .Setup(x => x.AddAsync(It.IsAny<ErpSyncOutbox>(), It.IsAny<CancellationToken>()))
            .Callback<ErpSyncOutbox, CancellationToken>((item, _) => queued = item)
            .Returns(Task.CompletedTask);
        var transaction = CreateCompletedTransaction();
        var bagDetail = WeighTransactionBagDetail.Create(transaction.Id, 14500m, 4200m, 0, null, NowUtc);

        await fixture.Service.QueueCompletedTransactionAsync(transaction, bagDetail);

        queued!.Status.Should().Be(ErpSyncStatus.Pending);
        ErpOutboxPayloads.IsPayloadNotGenerated(queued.PayloadSnapshot).Should().BeFalse();
        queued.PayloadSnapshot.Should().Contain("net_weight");
    }

    [Fact]
    public async Task QueueCompletedTransactionAsync_CreatesOutboxWithImmutableSnapshots()
    {
        var fixture = new Fixture();
        var transaction = CreateCompletedTransaction();
        var bagDetail = WeighTransactionBagDetail.Create(transaction.Id, 14500m, 4200m, 2, CreateActiveBag(), NowUtc);

        var result = await fixture.Service.QueueCompletedTransactionAsync(transaction, bagDetail);

        result.Should().BeTrue();
        fixture.OutboxRepository.Verify(x => x.AddAsync(It.Is<ErpSyncOutbox>(outbox =>
            outbox.WeighTransactionId == transaction.Id &&
            outbox.TransactionNumber == transaction.TransactionNumber &&
            outbox.Status == ErpSyncStatus.Pending &&
            outbox.AttemptCount == 0 &&
            outbox.MaxRetryCount == 4 &&
            outbox.EncryptedCredentialSnapshot == "encrypted-api-key" &&
            outbox.ExternalReference == "TRUCKMATE-10-26-00001" &&
            outbox.PayloadSnapshot.Contains("SUP001") &&
            outbox.PayloadSnapshot.Contains("MAT001") &&
            ContainsFinalNetWeight(outbox.PayloadSnapshot) &&
            outbox.PayloadHash.Length == 64 &&
            outbox.ProfileSnapshotJson.Contains("Odoo") &&
            ContainsCanonicalSnapshot(outbox.CanonicalTransactionSnapshotJson)),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task QueueCompletedTransactionAsync_DoesNotCreateDuplicateOutbox()
    {
        var fixture = new Fixture();
        fixture.OutboxRepository
            .Setup(x => x.ExistsForTransactionAsync(
                It.IsAny<long>(),
                ErpSyncOperationType.CompletedWeighTransaction,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        var transaction = CreateCompletedTransaction();
        var bagDetail = WeighTransactionBagDetail.Create(transaction.Id, 14500m, 4200m, 0, null, NowUtc);

        var result = await fixture.Service.QueueCompletedTransactionAsync(transaction, bagDetail);

        result.Should().BeFalse();
        fixture.OutboxRepository.Verify(x => x.AddAsync(It.IsAny<ErpSyncOutbox>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task QueueCompletedTransactionAsync_UsesPostBagPostQualityFinalNet()
    {
        var fixture = new Fixture();
        var bag = CreateActiveBag();
        var transaction = WeighTransaction.CreateFirstWeight(
            "26-00002", "WP CA-1234", DirectionType.GR, 1, 2, null, null, null,
            1000m, false, 7, null, TicketPrintMode.Full, NowUtc.AddHours(-1),
            purchaseOrderNumber: "PO-2", bagCount: 200);
        SetId(transaction, 11L);
        transaction.AddBagLine(WeighTransactionBagLine.Create(11, bag, 80, true, NowUtc));
        transaction.CompleteSecondWeight(0m, 8, null, NowUtc);
        var detail = WeighTransactionBagDetail.CreateFromLines(
            11, 1000m, 0m, transaction.BagLines, QualityDeductionMode.Percentage, 2m, null, NowUtc);
        ErpSyncOutbox? queued = null;
        fixture.OutboxRepository.Setup(x => x.AddAsync(It.IsAny<ErpSyncOutbox>(), It.IsAny<CancellationToken>()))
            .Callback<ErpSyncOutbox, CancellationToken>((item, _) => queued = item)
            .Returns(Task.CompletedTask);

        (await fixture.Service.QueueCompletedTransactionAsync(transaction, detail)).Should().BeTrue();

        queued.Should().NotBeNull();
        using var payload = JsonDocument.Parse(queued!.PayloadSnapshot);
        payload.RootElement.GetProperty("net_weight").GetDecimal().Should().Be(960.4m);
        var snapshot = JsonSerializer.Deserialize<ErpCompletedTransactionSnapshotDto>(
            queued.CanonicalTransactionSnapshotJson, ErpJsonHelper.JsonOptions);
        snapshot!.BagLines.Should().ContainSingle();
        snapshot.QualityDeductionKilograms.Should().Be(19.6m);
        snapshot.FinalNetWeightKilograms.Should().Be(960.4m);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task QueueCompletedTransactionAsync_WhenOutboundIsDisabled_DoesNotCreateOutbox(
        bool profileEnabled,
        bool transactionPostEnabled)
    {
        var fixture = new Fixture(profileEnabled, transactionPostEnabled);
        var transaction = CreateCompletedTransaction();
        var bagDetail = WeighTransactionBagDetail.Create(transaction.Id, 14500m, 4200m, 0, null, NowUtc);

        var result = await fixture.Service.QueueCompletedTransactionAsync(transaction, bagDetail);

        result.Should().BeFalse();
        fixture.OutboxRepository.Verify(
            x => x.AddAsync(It.IsAny<ErpSyncOutbox>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    private static bool ContainsCanonicalSnapshot(string json)
    {
        var snapshot = JsonSerializer.Deserialize<ErpCompletedTransactionSnapshotDto>(json, ErpJsonHelper.JsonOptions);
        return snapshot is not null &&
            snapshot.TransactionNumber == "26-00001" &&
            snapshot.SupplierCode == "SUP001" &&
            snapshot.MaterialCode == "MAT001" &&
            snapshot.BagCount == 2 &&
            snapshot.FinalNetWeightKilograms == 10299.5m;
    }

    private static bool ContainsFinalNetWeight(string json)
    {
        using var payload = JsonDocument.Parse(json);
        return payload.RootElement.GetProperty("net_weight").GetDecimal() == 10299.5m;
    }

    private static WeighTransaction CreateCompletedTransaction()
    {
        var transaction = WeighTransaction.CreateFirstWeight(
            "26-00001",
            "WP CA-1234",
            DirectionType.GR,
            1,
            2,
            null,
            null,
            null,
            14500m,
            false,
            7,
            null,
            TicketPrintMode.Full,
            NowUtc.AddHours(-1),
            purchaseOrderNumber: "PO00012",
            bagCount: 2);

        SetId(transaction, 10L);
        transaction.CompleteSecondWeight(4200m, 8, null, NowUtc);
        return transaction;
    }

    private static Supplier CreateSupplier()
    {
        var supplier = Supplier.CreateLocal("SUP001", "Demo Supplier Ltd", null, null);
        SetId(supplier, 1);
        return supplier;
    }

    private static Material CreateMaterial()
    {
        var material = Material.CreateLocal("MAT001", "Ceylon Cinnamon Grade A", "Spice");
        SetId(material, 2);
        return material;
    }

    private static Bag CreateActiveBag()
    {
        var bag = Bag.Create("BAG001", "Woven Bag", 250m, true, NowUtc);
        SetId(bag, 3);
        return bag;
    }

    private static ErpIntegrationProfile CreateProfile(
        bool profileEnabled = true,
        bool transactionPostEnabled = true,
        string headersJson = "{}",
        string? mappingJson = null)
    {
        var profile = ErpIntegrationProfile.Create("Odoo", isEnabled: profileEnabled, isActive: true, createdAt: NowUtc);
        SetId(profile, 5);
        profile.ConfigureTransactionEndpoint(
            transactionPostEnabled,
            "https://example.test/api/v1/weighbridge/transaction",
            "POST",
            headersJson,
            mappingJson ?? "{\"supplier_code\":\"SupplierCode\",\"material_code\":\"MaterialCode\",\"net_weight\":\"FinalNetWeightKilograms\"}");
        profile.StoreEncryptedApiKey("encrypted-api-key");
        return profile;
    }

    private static void SetId<TId>(object entity, TId id)
    {
        var property = entity.GetType().GetProperty("Id", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("Id property was not found.");
        property.SetValue(entity, id);
    }

    private sealed class Fixture
    {
        public Mock<IErpSyncOutboxRepository> OutboxRepository { get; } = new();
        public Mock<ISecretProtector> SecretProtector { get; } = new();
        public ErpOutboxService Service { get; }

        public Fixture(
            bool profileEnabled = true,
            bool transactionPostEnabled = true,
            string headersJson = "{}",
            string? mappingJson = null)
        {
            SecretProtector
                .Setup(x => x.Protect(It.IsAny<string>()))
                .Returns<string>(plain => "PROTECTED:" + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(plain)));

            var profileRepository = new Mock<IErpIntegrationProfileRepository>();
            profileRepository
                .Setup(x => x.GetActiveAsync(It.IsAny<CancellationToken>()))
                .ReturnsAsync(CreateProfile(profileEnabled, transactionPostEnabled, headersJson, mappingJson));

            var supplierRepository = new Mock<ISupplierRepository>();
            supplierRepository.Setup(x => x.GetByIdAsync(1, It.IsAny<CancellationToken>())).ReturnsAsync(CreateSupplier());

            var materialRepository = new Mock<IMaterialRepository>();
            materialRepository.Setup(x => x.GetByIdAsync(2, It.IsAny<CancellationToken>())).ReturnsAsync(CreateMaterial());

            var timeZoneConverter = new Mock<ISriLankaTimeZoneConverter>();
            timeZoneConverter.Setup(x => x.ToSriLankaTime(It.IsAny<DateTime>())).Returns<DateTime>(x => x);

            var payloadBuilder = new ErpTransactionPayloadBuilder(
                Mock.Of<IWeighTransactionRepository>(),
                supplierRepository.Object,
                materialRepository.Object,
                timeZoneConverter.Object);

            var clock = new Mock<IDateTimeProvider>();
            clock.Setup(x => x.UtcNow).Returns(NowUtc);
            clock.Setup(x => x.Now).Returns(NowUtc);

            Service = new ErpOutboxService(
                profileRepository.Object,
                OutboxRepository.Object,
                supplierRepository.Object,
                materialRepository.Object,
                payloadBuilder,
                clock.Object,
                SecretProtector.Object);
        }
    }
}
