using FluentAssertions;
using Moq;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Application.Abstractions.Pdf;
using TruckMate.Application.Abstractions.Printing;
using TruckMate.Application.Abstractions.System;
using TruckMate.Application.Abstractions.Hardware;
using TruckMate.Application.Features.Erp.GatePass;
using TruckMate.Application.Features.Erp.Services;
using TruckMate.Application.Features.Transactions.Commands;
using TruckMate.Application.Features.Transactions.Services;
using TruckMate.Application.Tests.Features.Erp.GatePass;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;
using TruckMate.Domain.Services;

namespace TruckMate.Application.Tests.Features.Transactions;

/// <summary>The mandatory ERP Gate Pass in First Weight, and the gross / tare jobs queued with the weighings.</summary>
public sealed partial class TransactionApplicationServiceTests
{
    private const string GpVehicle = "WP CA-1234";
    private const int GpUserId = 1;

    private sealed class GpFixture
    {
        public Mock<IWeighTransactionRepository> Transactions { get; } = new();
        public Mock<IErpSyncOutboxRepository> Outbox { get; } = new();
        public List<ErpSyncOutbox> QueuedJobs { get; } = new();
        public List<string> Calls { get; } = new();
        public GatePassVerificationStore Store { get; } = new();
        public WeighTransaction? Created { get; set; }
        public TransactionApplicationService Service { get; private set; } = null!;
        public IGatePassSyncService Sync { get; private set; } = null!;
        public Mock<IErpOutboxService> LegacyOutbox { get; } = new();
        public WeighTransactionBagDetail? SavedBagDetail { get; set; }
        public Mock<ISupplierRepository> SupplierRepo { get; private set; } = null!;
        public Mock<IMaterialRepository> MaterialRepo { get; private set; } = null!;

        public static GpFixture Create(ErpGatePassSettings? settings, WeighTransaction? pending = null)
        {
            var f = new GpFixture();
            f.Transactions.Setup(x => x.HasPendingTransactionAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);
            f.Transactions
                .Setup(x => x.AddAsync(It.IsAny<WeighTransaction>(), It.IsAny<CancellationToken>()))
                .Callback<WeighTransaction, CancellationToken>((entity, _) =>
                {
                    f.Created = entity;
                    f.Calls.Add("add transaction");
                    SetLongId(entity, 99);
                })
                .Returns(Task.CompletedTask);
            if (pending is not null)
            {
                f.Transactions.Setup(x => x.GetByIdAsync(pending.Id, It.IsAny<CancellationToken>())).ReturnsAsync(pending);
                f.Transactions.Setup(x => x.GetByTransactionNumberAsync(pending.TransactionNumber, It.IsAny<CancellationToken>())).ReturnsAsync(pending);
            }

            f.Outbox
                .Setup(x => x.AddAsync(It.IsAny<ErpSyncOutbox>(), It.IsAny<CancellationToken>()))
                .Callback<ErpSyncOutbox, CancellationToken>((job, _) =>
                {
                    f.QueuedJobs.Add(job);
                    f.Calls.Add("queue " + job.OperationType);
                })
                .Returns(Task.CompletedTask);

            f.Sync = new GatePassSyncService(
                GatePassTestKit.SettingsRepository(settings).Object, f.Outbox.Object, f.Store, new FixedClock(new DateTime(2026, 11, 18, 9, 0, 0)));

            var unitOfWork = new Mock<IUnitOfWork>();
            unitOfWork.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
                .Callback(() => f.Calls.Add("save"))
                .ReturnsAsync(1);
            unitOfWork
                .Setup(x => x.ExecuteInTransactionAsync(It.IsAny<Func<CancellationToken, Task>>(), It.IsAny<CancellationToken>()))
                .Returns<Func<CancellationToken, Task>, CancellationToken>(async (operation, token) =>
                {
                    f.Calls.Add("begin");
                    await operation(token);
                    await unitOfWork.Object.SaveChangesAsync(token);
                    f.Calls.Add("commit");
                });

            var supplierRepository = new Mock<ISupplierRepository>();
            supplierRepository.Setup(x => x.GetByNameAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((string name, CancellationToken _) => SupplierWithId(31, name));
            var materialRepository = new Mock<IMaterialRepository>();
            materialRepository.Setup(x => x.GetByNameAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((string name, CancellationToken _) => MaterialWithId(41, name, "General"));
            f.SupplierRepo = supplierRepository;
            f.MaterialRepo = materialRepository;
            var bagDetails = new Mock<IWeighTransactionBagDetailRepository>();
            bagDetails.Setup(x => x.ExistsForTransactionAsync(It.IsAny<long>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);
            bagDetails.Setup(x => x.AddAsync(It.IsAny<WeighTransactionBagDetail>(), It.IsAny<CancellationToken>()))
                .Callback<WeighTransactionBagDetail, CancellationToken>((detail, _) => f.SavedBagDetail = detail)
                .Returns(Task.CompletedTask);

            f.Service = CreateService(
                f.Transactions.Object,
                supplierRepository.Object,
                materialRepository.Object,
                Mock.Of<ICompanyProfileRepository>(),
                CreateIndicatorSettingRepository(),
                Mock.Of<IServiceToggleRepository>(),
                Mock.Of<IIndicatorReader>(),
                Mock.Of<IWeightStabilityPolicy>(),
                Mock.Of<IPrintService>(),
                Mock.Of<IExceptionLogger>(),
                unitOfWorkOverride: unitOfWork.Object,
                bagDetailRepository: bagDetails.Object,
                erpOutboxService: f.LegacyOutbox.Object,
                gatePassSyncService: f.Sync);
            return f;
        }

        public GatePassVerification Verify(
            string vehicle = GpVehicle,
            string? gatePass = "GP/2026/00012",
            DirectionType direction = DirectionType.GR,
            string kind = GatePassDocumentKind.Collection,
            string? supplier = "ABC Traders",
            string? material = "Cinnamon",
            string? driver = "K. Perera",
            string? erpRecord = null)
        {
            var verification = new GatePassVerification
            {
                Id = Guid.NewGuid(),
                VehicleNumber = vehicle,
                GatePassNumber = gatePass ?? string.Empty,
                DocumentKind = kind,
                Direction = direction,
                ErpFlow = kind == GatePassDocumentKind.Dispatch ? "dispatch" : "collection",
                OperationCode = kind == GatePassDocumentKind.Dispatch ? "outgoing" : null,
                SupplierName = supplier,
                Material = material,
                DriverName = driver,
                ErpRecordNumber = erpRecord,
                ConfigVersion = 1,
                VerifiedByUserId = GpUserId,
                VerifiedAt = new DateTime(2026, 11, 18, 9, 0, 0)
            };
            Store.Register(verification);
            return verification;
        }
    }

    private static CreateFirstWeightCommand GpFirstWeight(Guid? verificationId, DirectionType direction = DirectionType.GD,
        string? supplier = "typed supplier", string? material = "typed material", string? driver = null) => new()
    {
        TransactionNumber = "26-00090",
        VehicleNumber = GpVehicle,
        DirectionType = direction,
        SupplierName = supplier,
        MaterialName = material,
        DriverName = driver,
        ManualWeight = 9000m,
        IsManualEntry = true,
        CaptureSnapshots = false,
        PrintMode = TicketPrintMode.Split,
        GatePassVerificationId = verificationId
    };

    // ---------------------------------------------------------------- First Weight: Gate Pass mandatory

    [Fact]
    public async Task FirstWeight_WithoutAVerifiedGatePass_IsRefused_WhenTheIntegrationIsEnabled()
    {
        var f = GpFixture.Create(GatePassTestKit.Settings());

        var result = await f.Service.CreateFirstWeightAsync(GpFirstWeight(verificationId: null));

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Contain("verified ERP Gate Pass is required");
        f.Created.Should().BeNull("nothing may be saved without a Gate Pass");
        f.QueuedJobs.Should().BeEmpty();
    }

    [Fact]
    public async Task FirstWeight_WithAnUnknownOrExpiredVerification_IsRefused()
    {
        var f = GpFixture.Create(GatePassTestKit.Settings());

        var result = await f.Service.CreateFirstWeightAsync(GpFirstWeight(Guid.NewGuid()));

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Contain("expired or was already used");
        f.Created.Should().BeNull();
    }

    [Fact]
    public async Task FirstWeight_WithAGatePassVerifiedForAnotherVehicle_IsRefused()
    {
        var f = GpFixture.Create(GatePassTestKit.Settings());
        var verification = f.Verify(vehicle: "WP OTHER-1");

        var result = await f.Service.CreateFirstWeightAsync(GpFirstWeight(verification.Id));

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Contain("belongs to vehicle WP OTHER-1");
        f.Created.Should().BeNull();
    }

    [Fact]
    public async Task FirstWeight_WhenTheIntegrationIsEnabledButNotConfigured_IsRefusedWithAClearMessage()
    {
        var f = GpFixture.Create(GatePassTestKit.Settings(apiKey: null));
        var verification = f.Verify();

        var result = await f.Service.CreateFirstWeightAsync(GpFirstWeight(verification.Id));

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Contain("API key").And.Contain("Super Admin");
        f.Created.Should().BeNull();
    }

    [Fact]
    public async Task FirstWeight_WithAVerifiedGatePass_SavesTheErpFacts_AndQueuesTheGrossInTheSameTransaction()
    {
        var f = GpFixture.Create(GatePassTestKit.Settings());
        var verification = f.Verify(erpRecord: "WB/7");

        // The command claims OUT and typed names; the verified Gate Pass decides.
        var result = await f.Service.CreateFirstWeightAsync(GpFirstWeight(verification.Id, DirectionType.GD));

        result.IsSuccess.Should().BeTrue(result.Error);
        var created = f.Created!;
        created.GatePassNumber.Should().Be("GP/2026/00012");
        created.ErpFlow.Should().Be("collection");
        created.ErpDocumentKind.Should().Be(GatePassDocumentKind.Collection);
        created.ErpRecordNumber.Should().Be("WB/7");
        created.DirectionType.Should().Be(DirectionType.GR, "the direction comes from the ERP flow mapping");
        created.DriverName.Should().Be("K. Perera");
        created.SupplierNameSnapshot.Should().Be("ABC Traders");
        created.MaterialNameSnapshot.Should().Be("Cinnamon");
        created.FirstWeight.Should().Be(9000m);

        var gross = f.QueuedJobs.Should().ContainSingle().Subject;
        gross.OperationType.Should().Be(ErpSyncOperationType.GatePassGross);
        gross.GatePassNumber.Should().Be("GP/2026/00012");
        gross.WeighTransactionId.Should().Be(99);
        gross.PayloadSnapshot.Should().Be("""{"gate_pass_no":"GP/2026/00012","gross_weight":9000,"weight_record_no":"WB/7"}""");
        gross.Status.Should().Be(ErpSyncStatus.Pending);

        var order = f.Calls;
        order.IndexOf("add transaction").Should().BeLessThan(order.IndexOf("queue GatePassGross"));
        order.IndexOf("queue GatePassGross").Should().BeLessThan(order.LastIndexOf("save"));
        order.IndexOf("commit").Should().BeGreaterThan(order.IndexOf("queue GatePassGross"), "weighing and job commit together");
        f.Sync.ValidateVerification(verification.Id, GpVehicle, GpUserId).IsSuccess.Should().BeFalse("the verification is single-use");
    }

    [Fact]
    public async Task FirstWeight_ErpValuesWinOverTypedOnes_ButMissingErpValuesAllowManualEntry()
    {
        var f = GpFixture.Create(GatePassTestKit.Settings());
        var verification = f.Verify(supplier: null, material: "Cinnamon", driver: null);

        var result = await f.Service.CreateFirstWeightAsync(
            GpFirstWeight(verification.Id, supplier: "Manual Supplier", material: "Typed Material", driver: "Manual Driver"));

        result.IsSuccess.Should().BeTrue(result.Error);
        f.Created!.SupplierNameSnapshot.Should().Be("Manual Supplier", "the ERP gave none: the operator's entry is used");
        f.Created.MaterialNameSnapshot.Should().Be("Cinnamon", "the ERP value cannot be altered locally");
        f.Created.DriverName.Should().Be("Manual Driver");
    }

    [Fact]
    public async Task FirstWeight_WithoutAnySupplier_ErpOrTyped_IsStillRefused()
    {
        var f = GpFixture.Create(GatePassTestKit.Settings());
        var verification = f.Verify(supplier: null);

        var result = await f.Service.CreateFirstWeightAsync(GpFirstWeight(verification.Id, supplier: null));

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Contain("Supplier is required");
    }

    [Fact]
    public async Task FirstWeight_ForAGatePassThatAlreadyHasATransaction_IsRefused_AndNoJobIsQueued()
    {
        var f = GpFixture.Create(GatePassTestKit.Settings());
        f.Transactions
            .Setup(x => x.FindActiveTransactionNumberForGatePassAsync("GP/2026/00012", It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync("26-00031");
        var verification = f.Verify();

        var result = await f.Service.CreateFirstWeightAsync(GpFirstWeight(verification.Id));

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Contain("26-00031");
        f.QueuedJobs.Should().BeEmpty();
    }

    [Fact]
    public async Task FirstWeight_WhenQueueingTheGrossFails_TheWholeSaveFails_NotJustTheJob()
    {
        var f = GpFixture.Create(GatePassTestKit.Settings());
        f.Outbox.Setup(x => x.AddAsync(It.IsAny<ErpSyncOutbox>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("outbox write failed"));
        var verification = f.Verify();

        var result = await f.Service.CreateFirstWeightAsync(GpFirstWeight(verification.Id));

        result.IsSuccess.Should().BeFalse();
        f.Calls.Should().NotContain("commit", "the transaction must roll back with the failed job");
        f.Sync.ValidateVerification(verification.Id, GpVehicle, GpUserId).IsSuccess.Should().BeTrue("a failed save does not spend the verification");
    }

    [Fact]
    public async Task FirstWeight_WhenTheIntegrationIsDisabled_WorksAsBefore_WithoutAGatePass()
    {
        var f = GpFixture.Create(GatePassTestKit.Settings(enabled: false));

        var result = await f.Service.CreateFirstWeightAsync(GpFirstWeight(verificationId: null, DirectionType.GD));

        result.IsSuccess.Should().BeTrue(result.Error);
        f.Created!.GatePassNumber.Should().BeNull();
        f.Created.DirectionType.Should().Be(DirectionType.GD);
        f.QueuedJobs.Should().BeEmpty();
    }

    [Fact]
    public async Task FirstWeight_WithAnErpDispatchGatePass_UsesTheDispatchEndpointsAndOut()
    {
        var f = GpFixture.Create(GatePassTestKit.Settings());
        var verification = f.Verify(gatePass: "GP/2026/00046", direction: DirectionType.GD, kind: GatePassDocumentKind.Dispatch);

        var result = await f.Service.CreateFirstWeightAsync(GpFirstWeight(verification.Id, DirectionType.GR));

        result.IsSuccess.Should().BeTrue(result.Error);
        f.Created!.DirectionType.Should().Be(DirectionType.GD);
        f.Created.ErpDocumentKind.Should().Be(GatePassDocumentKind.Dispatch);
        f.QueuedJobs.Single().PayloadSnapshot.Should().Contain("GP/2026/00046");
    }

    // ---------------------------------------------------------------- Second Weight: tare job

    private static WeighTransaction PendingGatePassTransaction(decimal firstWeight = 9000m, string kind = GatePassDocumentKind.Collection)
    {
        var transaction = WeighTransaction.CreateFirstWeight(
            "26-00040", GpVehicle, DirectionType.GR, 31, 41, null, null, "K. Perera", firstWeight, true, 1, null,
            TicketPrintMode.Split, new DateTime(2026, 11, 18, 8, 30, 0));
        transaction.AttachGatePass("GP/2026/00012", kind, "collection", null, null, null);
        SetLongId(transaction, 40);
        return transaction;
    }

    private static ErpSyncOutbox GrossJob(WeighTransaction transaction, ErpSyncStatus status, string? record)
    {
        var configuration = GatePassConfiguration.Default();
        var job = ErpSyncOutbox.CreateGatePassJob(
            transaction.Id, transaction.TransactionNumber, ErpSyncOperationType.GatePassGross, transaction.GatePassNumber!, 3, 11,
            "{\"gate_pass_no\":\"GP/2026/00012\",\"gross_weight\":9000}", "{}",
            new GatePassJobConfig { Version = 3, Configuration = configuration }.ToJson(),
            new DateTime(2026, 11, 18, 8, 31, 0), "REF-GROSS");
        if (status == ErpSyncStatus.Succeeded)
        {
            job.MarkProcessing(new DateTime(2026, 11, 18, 8, 32, 0));
            job.MarkSucceeded(200, null, record, new DateTime(2026, 11, 18, 8, 32, 5));
        }

        return job;
    }

    private static CompleteSecondWeightCommand GpSecondWeight(decimal weight) => new()
    {
        TransactionId = 40,
        TransactionNumber = "26-00040",
        VehicleNumber = GpVehicle,
        ManualWeight = weight,
        IsManualEntry = true,
        PurchaseOrderNumber = null,
        QualityDeductionMode = QualityDeductionMode.None,
        PrintFinalTicket = false,
        CaptureSnapshots = false
    };

    [Fact]
    public async Task SecondWeight_CompletesWithoutAPoNumber_AndQueuesTheTareWithTheCompletion()
    {
        var pending = PendingGatePassTransaction();
        var f = GpFixture.Create(GatePassTestKit.Settings(), pending);
        var gross = GrossJob(pending, ErpSyncStatus.Succeeded, "WR/2026/00031");
        f.Outbox.Setup(x => x.GetGatePassJobAsync(40, ErpSyncOperationType.GatePassGross, It.IsAny<CancellationToken>())).ReturnsAsync(gross);

        var result = await f.Service.CompleteSecondWeightAsync(GpSecondWeight(4000m));

        result.IsSuccess.Should().BeTrue(result.Error);
        pending.Status.Should().Be(TransactionStatus.Completed);
        pending.NetWeight.Should().Be(5000m, "the normal TruckMate net calculation is unchanged");
        f.SavedBagDetail!.FinalNetWeightKilograms.Should().Be(5000m);

        var tare = f.QueuedJobs.Should().ContainSingle().Subject;
        tare.OperationType.Should().Be(ErpSyncOperationType.GatePassTare);
        tare.PayloadSnapshot.Should().Be("""{"weight_record_no":"WR/2026/00031","tare_weight":4000}""",
            "the tare references the ERP record the gross created");
        tare.ConfigVersion.Should().Be(3, "the tare uses the same mapping version as its gross");
        f.LegacyOutbox.Verify(x => x.QueueCompletedTransactionAsync(
            It.IsAny<WeighTransaction>(), It.IsAny<WeighTransactionBagDetail>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task SecondWeight_BeforeTheGrossHasReachedTheErp_QueuesATareThatWaitsForTheRecord()
    {
        var pending = PendingGatePassTransaction();
        var f = GpFixture.Create(GatePassTestKit.Settings(), pending);
        var gross = GrossJob(pending, ErpSyncStatus.Pending, null);
        f.Outbox.Setup(x => x.GetGatePassJobAsync(40, ErpSyncOperationType.GatePassGross, It.IsAny<CancellationToken>())).ReturnsAsync(gross);

        var result = await f.Service.CompleteSecondWeightAsync(GpSecondWeight(4000m));

        result.IsSuccess.Should().BeTrue(result.Error);
        var tare = f.QueuedJobs.Single();
        GatePassJobPayloads.IsWaitingForGross(tare.PayloadSnapshot).Should().BeTrue("the tare is never built without the gross's record");
        tare.Status.Should().Be(ErpSyncStatus.Pending);
    }

    [Fact]
    public async Task SecondWeight_StillCompletes_WhenTheIntegrationWasDisabledAfterTheFirstWeight()
    {
        var pending = PendingGatePassTransaction();
        var f = GpFixture.Create(GatePassTestKit.Settings(enabled: false), pending);
        var gross = GrossJob(pending, ErpSyncStatus.Pending, null);
        f.Outbox.Setup(x => x.GetGatePassJobAsync(40, ErpSyncOperationType.GatePassGross, It.IsAny<CancellationToken>())).ReturnsAsync(gross);

        var result = await f.Service.CompleteSecondWeightAsync(GpSecondWeight(4000m));

        result.IsSuccess.Should().BeTrue(result.Error);
        pending.Status.Should().Be(TransactionStatus.Completed);
        f.QueuedJobs.Should().ContainSingle("the tare is queued anyway and waits until the integration is enabled again");
    }

    [Fact]
    public async Task SecondWeight_HeavierThanTheFirst_IsRefused_NotSilentlySwapped()
    {
        var pending = PendingGatePassTransaction(firstWeight: 4000m);
        var f = GpFixture.Create(GatePassTestKit.Settings(), pending);

        var result = await f.Service.CompleteSecondWeightAsync(GpSecondWeight(9000m));

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Contain("not lighter than the first (gross) weight").And.Contain("not saved");
        pending.Status.Should().Be(TransactionStatus.Pending);
        pending.SecondWeight.Should().BeNull();
        f.QueuedJobs.Should().BeEmpty();
    }

    [Fact]
    public async Task SecondWeight_OnATransactionWithoutAGatePass_StillNeedsAPoNumber_AndQueuesNoGatePassJob()
    {
        var legacy = WeighTransaction.CreateFirstWeight(
            "26-00041", GpVehicle, DirectionType.GR, 31, 41, null, null, null, 9000m, true, 1, null, TicketPrintMode.Split);
        SetLongId(legacy, 41);
        var f = GpFixture.Create(GatePassTestKit.Settings(), legacy);

        var result = await f.Service.CompleteSecondWeightAsync(new CompleteSecondWeightCommand
        {
            TransactionId = 41,
            TransactionNumber = "26-00041",
            VehicleNumber = GpVehicle,
            ManualWeight = 4000m,
            IsManualEntry = true,
            CaptureSnapshots = false
        });

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Contain("PO Number is required");
        f.QueuedJobs.Should().BeEmpty();
    }
}
