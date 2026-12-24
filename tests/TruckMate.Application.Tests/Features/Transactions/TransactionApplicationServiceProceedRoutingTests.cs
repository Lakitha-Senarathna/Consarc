using FluentAssertions;
using Moq;
using TruckMate.Application.Abstractions.Hardware;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Application.DTOs.Transactions;
using TruckMate.Application.Features.Erp.GatePass;
using TruckMate.Application.Features.Transactions.Services;
using TruckMate.Application.Tests.Features.Erp.GatePass;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;

namespace TruckMate.Application.Tests.Features.Transactions;

/// <summary>
/// PROCEED: the LOCAL database decides first (open transaction -> Second Weight), the ERP is only involved in a new First
/// Weight; "Pending Second Weight" and "ERP Sync Pending" are separate states; ERP names never create master records.
/// </summary>
public sealed partial class TransactionApplicationServiceTests
{
    private static IIndicatorReader EmptyDeckReader()
    {
        var reader = new Mock<IIndicatorReader>();
        reader.Setup(x => x.GetCurrentWeightAsync(It.IsAny<CancellationToken>())).ReturnsAsync(0m);
        return reader.Object;
    }

    private static WeighTransaction OpenGatePassTransaction(long id, string number, string gatePass, string vehicle = "WP CA-1234")
    {
        var transaction = WeighTransaction.CreateFirstWeight(
            number, vehicle, DirectionType.GR, 31, 41, null, null, "K. Perera", 9000m, false, 1, null, TicketPrintMode.Split,
            new DateTime(2026, 11, 18, 8, 0, 0).AddMinutes(id));
        transaction.AttachGatePass(gatePass, GatePassDocumentKind.Collection, "collection", null, null, null);
        SetLongId(transaction, id);
        return transaction;
    }

    private static TransactionApplicationService CheckStateService(
        Mock<IWeighTransactionRepository> repository,
        Mock<IGatePassSyncService> gatePass) =>
        CreateService(
            repository.Object, Mock.Of<ISupplierRepository>(), Mock.Of<IMaterialRepository>(), Mock.Of<ICompanyProfileRepository>(),
            CreateIndicatorSettingRepository(), Mock.Of<IServiceToggleRepository>(), EmptyDeckReader(),
            Mock.Of<TruckMate.Domain.Services.IWeightStabilityPolicy>(), Mock.Of<TruckMate.Application.Abstractions.Printing.IPrintService>(),
            Mock.Of<TruckMate.Application.Abstractions.System.IExceptionLogger>(), gatePassSyncService: gatePass.Object);

    // ---------------------------------------------------------------- local pending first

    [Fact]
    public async Task Proceed_WithAnOpenTransaction_RoutesToItsSecondWeight_WithoutAskingTheErp()
    {
        var open = OpenGatePassTransaction(7, "26-00007", "GP/2026/00012");
        var repository = new Mock<IWeighTransactionRepository>();
        repository.Setup(x => x.GetPendingByVehicleNumberAsync("WP CA-1234", It.IsAny<CancellationToken>())).ReturnsAsync(open);
        repository.Setup(x => x.GetPendingListByVehicleNumberAsync("WP CA-1234", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<WeighTransaction> { open });
        var gatePass = new Mock<IGatePassSyncService>(MockBehavior.Strict);   // only the delivery state may be read
        gatePass.Setup(x => x.GetSyncStatesAsync(It.IsAny<IReadOnlyCollection<long>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<long, string> { [7] = ErpSyncStateText.Pending });

        var result = await CheckStateService(repository, gatePass).CheckVehicleEntryStateAsync("WP CA-1234");

        result.IsSuccess.Should().BeTrue(result.Error);
        result.Value!.HasPendingTransaction.Should().BeTrue();
        result.Value.PendingTransactionId.Should().Be(7);
        result.Value.HasSeveralPendingTransactions.Should().BeFalse();
        result.Value.PendingTransactions.Single().GatePassNumber.Should().Be("GP/2026/00012");
        gatePass.Verify(x => x.GetModeAsync(It.IsAny<CancellationToken>()), Times.Never);
        gatePass.Verify(x => x.GetSyncStatesAsync(It.IsAny<IReadOnlyCollection<long>>(), It.IsAny<CancellationToken>()), Times.Once);
        gatePass.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Proceed_WithNoOpenTransaction_GoesToANewFirstWeight()
    {
        var repository = new Mock<IWeighTransactionRepository>();
        var gatePass = new Mock<IGatePassSyncService>(MockBehavior.Strict);

        var result = await CheckStateService(repository, gatePass).CheckVehicleEntryStateAsync("WP CA-1234");

        result.Value!.HasPendingTransaction.Should().BeFalse();
        result.Value.PendingTransactionId.Should().BeNull();
        result.Value.PendingTransactions.Should().BeEmpty();
        gatePass.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Proceed_WithSeveralOpenTransactions_NeverPicksOne_ItOffersAllOfThem()
    {
        var first = OpenGatePassTransaction(7, "26-00007", "GP/2026/00012");
        var second = OpenGatePassTransaction(8, "26-00008", "GP/2026/00099");
        var repository = new Mock<IWeighTransactionRepository>();
        repository.Setup(x => x.GetPendingByVehicleNumberAsync("WP CA-1234", It.IsAny<CancellationToken>())).ReturnsAsync(first);
        repository.Setup(x => x.GetPendingListByVehicleNumberAsync("WP CA-1234", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<WeighTransaction> { first, second });
        var gatePass = new Mock<IGatePassSyncService>();
        gatePass.Setup(x => x.GetSyncStatesAsync(It.IsAny<IReadOnlyCollection<long>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<long, string>());

        var result = await CheckStateService(repository, gatePass).CheckVehicleEntryStateAsync("WP CA-1234");

        result.Value!.HasPendingTransaction.Should().BeTrue();
        result.Value.PendingTransactionId.Should().BeNull("an ambiguous match must be chosen by the operator");
        result.Value.HasSeveralPendingTransactions.Should().BeTrue();
        result.Value.PendingTransactions.Select(x => x.GatePassNumber).Should().Equal("GP/2026/00012", "GP/2026/00099");
    }

    [Fact]
    public async Task SameVehicleWithAnotherGatePass_CannotStartASecondFirstWeight_WhileOneIsOpen()
    {
        var f = GpFixture.Create(GatePassTestKit.Settings());
        f.Transactions.Setup(x => x.HasPendingTransactionAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
        var verification = f.Verify(gatePass: "GP/2026/00099");

        var result = await f.Service.CreateFirstWeightAsync(GpFirstWeight(verification.Id));

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Contain("pending transaction already exists");
        f.Created.Should().BeNull();
        f.QueuedJobs.Should().BeEmpty();
    }

    [Fact]
    public async Task DoubleSave_WithTheSameVerification_CreatesOnlyOneTransactionAndOneGrossJob()
    {
        var f = GpFixture.Create(GatePassTestKit.Settings());
        var verification = f.Verify();

        var first = await f.Service.CreateFirstWeightAsync(GpFirstWeight(verification.Id));
        var second = await f.Service.CreateFirstWeightAsync(GpFirstWeight(verification.Id));

        first.IsSuccess.Should().BeTrue(first.Error);
        second.IsSuccess.Should().BeFalse();
        second.Error.Should().Contain("expired or was already used");
        f.QueuedJobs.Should().ContainSingle();
    }

    // ---------------------------------------------------------------- two separate statuses

    [Fact]
    public async Task PendingList_ShowsTheLocalStatusAndTheErpDeliveryStateSeparately()
    {
        var waitingForGross = OpenGatePassTransaction(7, "26-00007", "GP/2026/00012");
        var grossSynced = OpenGatePassTransaction(8, "26-00008", "GP/2026/00013", "WP LB-5555");
        var legacy = WeighTransaction.CreateFirstWeight(
            "26-00009", "WP XY-1", DirectionType.GR, 31, 41, null, null, null, 5000m, false, 1, null, TicketPrintMode.Split,
            new DateTime(2026, 11, 18, 9, 0, 0));
        SetLongId(legacy, 9);
        var repository = new Mock<IWeighTransactionRepository>();
        repository.Setup(x => x.SearchAsync(null, TransactionStatus.Pending, It.IsAny<CancellationToken>(), It.IsAny<int?>()))
            .ReturnsAsync(new List<WeighTransaction> { waitingForGross, grossSynced, legacy });
        var gatePass = new Mock<IGatePassSyncService>();
        gatePass.Setup(x => x.GetSyncStatesAsync(It.IsAny<IReadOnlyCollection<long>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<long, string> { [7] = ErpSyncStateText.Pending, [8] = ErpSyncStateText.Synced });

        var list = await CheckStateService(repository, gatePass).GetPendingTransactionsAsync();

        list.Should().HaveCount(3);
        list.Should().OnlyContain(x => x.LocalStatus == PendingTransactionListItemDto.PendingSecondWeightLabel);
        list.Single(x => x.Id == 7).ErpSyncState.Should().Be("ERP Sync Pending");
        list.Single(x => x.Id == 8).ErpSyncState.Should().Be("ERP Synced");
        list.Single(x => x.Id == 9).ErpSyncState.Should().Be(ErpSyncStateText.NotApplicable, "a transaction without a Gate Pass is not sent to the ERP");
    }

    [Fact]
    public void ErpSyncStateWording_IsDistinctFromTheLocalStatus()
    {
        ErpSyncStateText.For(ErpSyncStatus.Pending).Should().Be("ERP Sync Pending");
        ErpSyncStateText.For(ErpSyncStatus.Failed).Should().Be("ERP Sync Pending", "a retrying item is still pending");
        ErpSyncStateText.For(ErpSyncStatus.Processing).Should().Be("ERP Sync Pending");
        ErpSyncStateText.For(ErpSyncStatus.Succeeded).Should().Be("ERP Synced");
        ErpSyncStateText.For(ErpSyncStatus.NeedsReview).Should().Be("ERP Needs Review");
        ErpSyncStateText.For(ErpSyncStatus.PermanentlyFailed).Should().Be("ERP Sync Failed");
        ErpSyncStateText.For(null).Should().Be("-");
        PendingTransactionListItemDto.PendingSecondWeightLabel.Should().NotContain("ERP");
    }

    [Fact]
    public async Task EveryWorstCase_OfTheGrossAndTareJobs_DecidesTheSummary()
    {
        var repository = new Mock<IErpSyncOutboxRepository>();
        repository.Setup(x => x.GetGatePassJobStatesAsync(It.IsAny<IReadOnlyCollection<long>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<GatePassJobState>
            {
                new(1, ErpSyncOperationType.GatePassGross, ErpSyncStatus.Succeeded),
                new(1, ErpSyncOperationType.GatePassTare, ErpSyncStatus.Succeeded),
                new(2, ErpSyncOperationType.GatePassGross, ErpSyncStatus.Succeeded),
                new(2, ErpSyncOperationType.GatePassTare, ErpSyncStatus.Pending),
                new(3, ErpSyncOperationType.GatePassGross, ErpSyncStatus.NeedsReview),
                new(3, ErpSyncOperationType.GatePassTare, ErpSyncStatus.Pending),
                new(4, ErpSyncOperationType.GatePassGross, ErpSyncStatus.PermanentlyFailed)
            });
        var sync = new GatePassSyncService(
            GatePassTestKit.SettingsRepository(null).Object, repository.Object, new GatePassVerificationStore(), new FixedClock(DateTime.Now));

        var states = await sync.GetSyncStatesAsync(new long[] { 1, 2, 3, 4, 5 });

        states[1].Should().Be("ERP Synced");
        states[2].Should().Be("ERP Sync Pending");
        states[3].Should().Be("ERP Needs Review");
        states[4].Should().Be("ERP Sync Failed");
        states.Should().NotContainKey(5);
    }

    // ---------------------------------------------------------------- minimum master data

    [Fact]
    public async Task UnknownErpNames_DoNotCreateSuppliersOrMaterials_OnlyOneFixedPlaceholderIsUsed()
    {
        var f = GpFixture.Create(GatePassTestKit.Settings());
        f.SupplierRepo.Setup(x => x.GetByNameAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync((Supplier?)null);
        f.MaterialRepo.Setup(x => x.GetByNameAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync((Material?)null);
        var addedSuppliers = new List<Supplier>();
        var addedMaterials = new List<Material>();
        f.SupplierRepo.Setup(x => x.GetByCodeAsync(GatePassPlaceholders.Code, It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => addedSuppliers.FirstOrDefault());
        f.MaterialRepo.Setup(x => x.GetByCodeAsync(GatePassPlaceholders.Code, It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => addedMaterials.FirstOrDefault());
        f.SupplierRepo.Setup(x => x.AddAsync(It.IsAny<Supplier>(), It.IsAny<CancellationToken>()))
            .Callback<Supplier, CancellationToken>((s, _) => { SetId(s, 90); addedSuppliers.Add(s); }).Returns(Task.CompletedTask);
        f.MaterialRepo.Setup(x => x.AddAsync(It.IsAny<Material>(), It.IsAny<CancellationToken>()))
            .Callback<Material, CancellationToken>((m, _) => { SetId(m, 91); addedMaterials.Add(m); }).Returns(Task.CompletedTask);

        var first = f.Verify(vehicle: "WP CA-1234", gatePass: "GP/2026/00012", supplier: "Brand New Partner Ltd", material: "Brand New Material");
        var second = f.Verify(vehicle: "WP LB-5555", gatePass: "GP/2026/00013", supplier: "Another New Partner", material: "Another Material");

        (await f.Service.CreateFirstWeightAsync(GpFirstWeight(first.Id))).IsSuccess.Should().BeTrue();
        f.Created!.SupplierNameSnapshot.Should().Be("Brand New Partner Ltd");
        f.Created.MaterialNameSnapshot.Should().Be("Brand New Material");

        var secondCommand = GpFirstWeight(second.Id);
        (await f.Service.CreateFirstWeightAsync(new TruckMate.Application.Features.Transactions.Commands.CreateFirstWeightCommand
        {
            TransactionNumber = "26-00091", VehicleNumber = "WP LB-5555", DirectionType = DirectionType.GR,
            SupplierName = "x", MaterialName = "y", ManualWeight = 8000m, IsManualEntry = true, CaptureSnapshots = false,
            PrintMode = TicketPrintMode.Split, GatePassVerificationId = second.Id
        })).IsSuccess.Should().BeTrue();

        addedSuppliers.Should().ContainSingle("only the single fixed placeholder, never one per ERP name");
        addedSuppliers[0].Code.Should().Be(GatePassPlaceholders.Code);
        addedMaterials.Should().ContainSingle();
        f.Created.SupplierNameSnapshot.Should().Be("Another New Partner");
        secondCommand.Should().NotBeNull();
    }

    [Fact]
    public async Task AnErpNameThatMatchesAnExistingSupplier_UsesThatSupplier_AndCreatesNothing()
    {
        var f = GpFixture.Create(GatePassTestKit.Settings());
        var existing = SupplierWithId(31, "ABC Traders");
        f.SupplierRepo.Setup(x => x.GetByNameAsync("ABC Traders", It.IsAny<CancellationToken>())).ReturnsAsync(existing);
        var verification = f.Verify(supplier: "ABC Traders");

        var result = await f.Service.CreateFirstWeightAsync(GpFirstWeight(verification.Id));

        result.IsSuccess.Should().BeTrue(result.Error);
        f.Created!.SupplierId.Should().Be(31);
        f.SupplierRepo.Verify(x => x.AddAsync(It.IsAny<Supplier>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public void SnapshotNames_WinOverTheMasterRecord_InTheDto()
    {
        var transaction = OpenGatePassTransaction(7, "26-00007", "GP/2026/00012");
        transaction.SetPartySnapshots("Name from the ERP", "Material from the ERP");

        var dto = TruckMate.Application.Mappings.ApplicationMapper.ToDto(transaction);

        dto.SupplierName.Should().Be("Name from the ERP");
        dto.MaterialName.Should().Be("Material from the ERP");
        dto.GatePassNumber.Should().Be("GP/2026/00012");
    }

    // ---------------------------------------------------------------- weights

    [Fact]
    public async Task SecondWeight_EqualToTheFirst_IsRefused_BecauseTareMustBeLessThanGross()
    {
        var pending = PendingGatePassTransaction(firstWeight: 5000m);
        var f = GpFixture.Create(GatePassTestKit.Settings(), pending);

        var result = await f.Service.CompleteSecondWeightAsync(GpSecondWeight(5000m));

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Contain("less than gross");
        pending.Status.Should().Be(TransactionStatus.Pending);
        f.QueuedJobs.Should().BeEmpty();
    }
}
