using FluentAssertions;
using Moq;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Application.DTOs.Transactions;
using TruckMate.Application.Features.Erp.GatePass;
using TruckMate.Application.Features.Reports.Services;
using TruckMate.Application.Mappings;
using TruckMate.Application.Tests.Features.Erp.GatePass;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;

namespace TruckMate.Application.Tests.Features.Transactions;

/// <summary>
/// Final correctness checks of the Gate Pass integration: (1) the real ERP / operator supplier and material names are what
/// every transaction view shows - never the fixed internal placeholder master rows; (2) "Pending Second Weight" routing is
/// decided by the local database only and does not depend on the ERP delivery state.
/// </summary>
public sealed partial class TransactionApplicationServiceTests
{
    private const string ErpPartner = "Lanka Coir Exports (Pvt) Ltd";
    private const string ErpMaterial = "Coconut Fibre Grade A";

    private static WeighTransaction CompletedErpTransaction(long id = 50)
    {
        var transaction = WeighTransaction.CreateFirstWeight(
            "26-00050", "WP CA-1234", DirectionType.GR, 31, 41, null, null, "K. Perera", 9000m, false, 1, null, TicketPrintMode.Split,
            new DateTime(2026, 11, 18, 8, 0, 0));
        transaction.AttachGatePass("GP/2026/00012", GatePassDocumentKind.Collection, "collection", null, "WR/2026/00031", null);
        transaction.SetPartySnapshots(ErpPartner, ErpMaterial);
        transaction.CompleteSecondWeight(4000m, 1, null, new DateTime(2026, 11, 18, 9, 0, 0));
        SetLongId(transaction, id);
        return transaction;
    }

    // ---------------------------------------------------------------- names (transactions, reports, ticket / PDF data)

    [Fact]
    public void TransactionDto_ShowsTheErpNames_NotThePlaceholderMasterRows_EvenWhenTheCallerPassesThePlaceholder()
    {
        var transaction = CompletedErpTransaction();

        var dto = transaction.ToDto(GatePassPlaceholders.SupplierName, GatePassPlaceholders.MaterialName);

        dto.SupplierName.Should().Be(ErpPartner);
        dto.MaterialName.Should().Be(ErpMaterial);
        dto.SupplierName.Should().NotBe(GatePassPlaceholders.SupplierName);
    }

    [Fact]
    public void TransactionDto_WithoutSnapshots_KeepsUsingTheMasterNames_SoOrdinaryTransactionsAreUnchanged()
    {
        var ordinary = WeighTransaction.CreateFirstWeight(
            "26-00051", "WP CA-9999", DirectionType.GR, 7, 8, null, null, null, 5000m, false, 1, null, TicketPrintMode.Split,
            new DateTime(2026, 11, 18, 8, 0, 0));

        var dto = ordinary.ToDto("Local Supplier", "Local Material");

        dto.SupplierName.Should().Be("Local Supplier");
        dto.MaterialName.Should().Be("Local Material");
    }

    [Fact]
    public async Task Reports_ShowTheErpNames_NotThePlaceholderMasterRows()
    {
        var transaction = CompletedErpTransaction();
        var transactions = new Mock<IWeighTransactionRepository>();
        transactions.Setup(x => x.SearchReportAsync(It.IsAny<TruckMate.Application.DTOs.Reports.TransactionReportFilter>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<WeighTransaction> { transaction });
        var service = new ReportsService(
            transactions.Object,
            SupplierRepositoryWithId(31, GatePassPlaceholders.SupplierName),
            MaterialRepositoryWithId(41, GatePassPlaceholders.MaterialName),
            Mock.Of<ITransporterRepository>(),
            Mock.Of<IDriverRepository>(),
            Mock.Of<IUserRepository>());

        var report = await service.GetTransactionReportAsync(new TruckMate.Application.DTOs.Reports.TransactionReportFilter());

        var row = report.Items.Should().ContainSingle().Subject;
        row.SupplierName.Should().Be(ErpPartner);
        row.MaterialName.Should().Be(ErpMaterial);
    }

    [Fact]
    public async Task PendingTransactionDetails_ShowTheErpNames_NotThePlaceholderMasterRows()
    {
        var pending = WeighTransaction.CreateFirstWeight(
            "26-00052", "WP CA-1234", DirectionType.GR, 31, 41, null, null, "K. Perera", 9000m, false, 1, null, TicketPrintMode.Split,
            new DateTime(2026, 11, 18, 8, 0, 0));
        pending.AttachGatePass("GP/2026/00012", GatePassDocumentKind.Collection, "collection", null, null, null);
        pending.SetPartySnapshots(ErpPartner, ErpMaterial);
        SetLongId(pending, 52);
        var transactions = new Mock<IWeighTransactionRepository>();
        transactions.Setup(x => x.GetByIdAsync(52, It.IsAny<CancellationToken>())).ReturnsAsync(pending);
        transactions.Setup(x => x.GetPendingByVehicleNumberAsync("WP CA-1234", It.IsAny<CancellationToken>())).ReturnsAsync(pending);
        var service = CreateService(
            transactions.Object,
            SupplierRepositoryWithId(31, GatePassPlaceholders.SupplierName),
            MaterialRepositoryWithId(41, GatePassPlaceholders.MaterialName),
            Mock.Of<ICompanyProfileRepository>(), CreateIndicatorSettingRepository(), Mock.Of<IServiceToggleRepository>(), EmptyDeckReader(),
            Mock.Of<TruckMate.Domain.Services.IWeightStabilityPolicy>(), Mock.Of<TruckMate.Application.Abstractions.Printing.IPrintService>(),
            Mock.Of<TruckMate.Application.Abstractions.System.IExceptionLogger>());

        var dto = await service.GetPendingTransactionByVehicleNumberAsync("WP CA-1234");

        dto!.SupplierName.Should().Be(ErpPartner);
        dto.MaterialName.Should().Be(ErpMaterial);
    }

    // ---------------------------------------------------------------- Pending Second Weight is independent of the ERP

    [Theory]
    [InlineData(ErpSyncStatus.Pending)]
    [InlineData(ErpSyncStatus.Processing)]
    [InlineData(ErpSyncStatus.Failed)]
    [InlineData(ErpSyncStatus.NeedsReview)]
    [InlineData(ErpSyncStatus.PermanentlyFailed)]
    [InlineData(ErpSyncStatus.Succeeded)]
    public async Task Proceed_RoutesToTheSecondWeight_WhateverTheErpDeliveryStateOfTheGross(ErpSyncStatus erpState)
    {
        var open = OpenGatePassTransaction(7, "26-00007", "GP/2026/00012");
        var repository = new Mock<IWeighTransactionRepository>();
        repository.Setup(x => x.GetPendingByVehicleNumberAsync("WP CA-1234", It.IsAny<CancellationToken>())).ReturnsAsync(open);
        repository.Setup(x => x.GetPendingListByVehicleNumberAsync("WP CA-1234", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<WeighTransaction> { open });
        var gatePass = new Mock<IGatePassSyncService>();
        gatePass.Setup(x => x.GetSyncStatesAsync(It.IsAny<IReadOnlyCollection<long>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<long, string> { [7] = ErpSyncStateText.For(erpState) });

        var result = await CheckStateService(repository, gatePass).CheckVehicleEntryStateAsync("WP CA-1234");

        result.IsSuccess.Should().BeTrue(result.Error);
        result.Value!.HasPendingTransaction.Should().BeTrue();
        result.Value.PendingTransactionId.Should().Be(7);
        result.Value.PendingTransactions.Single().ErpSyncState.Should().Be(ErpSyncStateText.For(erpState), "shown, but only as information");
        result.Value.PendingTransactions.Single().LocalStatus.Should().Be(PendingTransactionListItemDto.PendingSecondWeightLabel);
    }

    [Fact]
    public async Task Proceed_StillRoutesToTheSecondWeight_WhenTheErpDeliveryStateCannotBeRead()
    {
        var open = OpenGatePassTransaction(7, "26-00007", "GP/2026/00012");
        var repository = new Mock<IWeighTransactionRepository>();
        repository.Setup(x => x.GetPendingByVehicleNumberAsync("WP CA-1234", It.IsAny<CancellationToken>())).ReturnsAsync(open);
        repository.Setup(x => x.GetPendingListByVehicleNumberAsync("WP CA-1234", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<WeighTransaction> { open });
        var gatePass = new Mock<IGatePassSyncService>();
        gatePass.Setup(x => x.GetSyncStatesAsync(It.IsAny<IReadOnlyCollection<long>>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("the outbox could not be read"));

        var result = await CheckStateService(repository, gatePass).CheckVehicleEntryStateAsync("WP CA-1234");

        result.IsSuccess.Should().BeTrue(result.Error);
        result.Value!.HasPendingTransaction.Should().BeTrue();
        result.Value.PendingTransactionId.Should().Be(7);
    }

    [Fact]
    public async Task Proceed_StillRoutesToTheSecondWeight_WhenThereIsNoErpServiceAtAll()
    {
        var open = OpenGatePassTransaction(7, "26-00007", "GP/2026/00012");
        var repository = new Mock<IWeighTransactionRepository>();
        repository.Setup(x => x.GetPendingByVehicleNumberAsync("WP CA-1234", It.IsAny<CancellationToken>())).ReturnsAsync(open);
        repository.Setup(x => x.GetPendingListByVehicleNumberAsync("WP CA-1234", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<WeighTransaction> { open });
        var service = CreateService(
            repository.Object, Mock.Of<ISupplierRepository>(), Mock.Of<IMaterialRepository>(), Mock.Of<ICompanyProfileRepository>(),
            CreateIndicatorSettingRepository(), Mock.Of<IServiceToggleRepository>(), EmptyDeckReader(),
            Mock.Of<TruckMate.Domain.Services.IWeightStabilityPolicy>(), Mock.Of<TruckMate.Application.Abstractions.Printing.IPrintService>(),
            Mock.Of<TruckMate.Application.Abstractions.System.IExceptionLogger>(), gatePassSyncService: null);

        var result = await service.CheckVehicleEntryStateAsync("WP CA-1234");

        result.IsSuccess.Should().BeTrue(result.Error);
        result.Value!.PendingTransactionId.Should().Be(7);
    }

    [Theory]
    [InlineData(ErpSyncStatus.NeedsReview)]
    [InlineData(ErpSyncStatus.PermanentlyFailed)]
    [InlineData(ErpSyncStatus.Failed)]
    [InlineData(ErpSyncStatus.Pending)]
    public async Task SecondWeight_Completes_WhateverTheErpStateOfTheGross_AndQueuesTheTareBehindIt(ErpSyncStatus grossState)
    {
        var pending = PendingGatePassTransaction();
        var f = GpFixture.Create(GatePassTestKit.Settings(), pending);
        var gross = GrossJob(pending, ErpSyncStatus.Pending, null);
        switch (grossState)
        {
            case ErpSyncStatus.NeedsReview:
                gross.MarkProcessing(new DateTime(2026, 11, 18, 8, 39, 0));
                gross.MarkNeedsReview(409, "A person must look at this", null, new DateTime(2026, 11, 18, 8, 40, 0));
                break;
            case ErpSyncStatus.PermanentlyFailed:
                gross.MarkPermanentlyFailed("The ERP key was rejected", new DateTime(2026, 11, 18, 8, 40, 0));
                break;
            case ErpSyncStatus.Failed:
                gross.MarkProcessing(new DateTime(2026, 11, 18, 8, 40, 0));
                gross.MarkFailed(null, "not reachable", null, new DateTime(2026, 11, 18, 8, 40, 5));
                break;
        }

        gross.Status.Should().Be(grossState);
        f.Outbox.Setup(x => x.GetGatePassJobAsync(40, ErpSyncOperationType.GatePassGross, It.IsAny<CancellationToken>())).ReturnsAsync(gross);

        var result = await f.Service.CompleteSecondWeightAsync(GpSecondWeight(4000m));

        result.IsSuccess.Should().BeTrue(result.Error);
        pending.Status.Should().Be(TransactionStatus.Completed, "the local weighing never waits for the ERP");
        pending.NetWeight.Should().Be(5000m);
        var tare = f.QueuedJobs.Should().ContainSingle().Subject;
        tare.OperationType.Should().Be(ErpSyncOperationType.GatePassTare);
        GatePassJobPayloads.IsWaitingForGross(tare.PayloadSnapshot).Should().BeTrue("the tare waits for a Synced gross");
    }
}
