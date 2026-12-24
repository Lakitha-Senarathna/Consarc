using FluentAssertions;
using Moq;
using TruckMate.Application.Abstractions.Hardware;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Application.Abstractions.Printing;
using TruckMate.Application.Abstractions.System;
using TruckMate.Application.Common;
using TruckMate.Application.Features.Erp.GatePass;
using TruckMate.Application.Features.Transactions.Commands;
using TruckMate.Application.Features.Transactions.Services;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;
using TruckMate.Domain.Services;

namespace TruckMate.Application.Tests.Features.Transactions;

/// <summary>Consarc prints on demand: nothing prints after a weight unless asked, and printing never involves the ERP.</summary>
public sealed partial class TransactionApplicationServiceTests
{
    private static Mock<IServiceToggleRepository> AllPrintTogglesOn()
    {
        var toggles = new Mock<IServiceToggleRepository>();
        foreach (var feature in new[] { FeatureToggleType.PrintService, FeatureToggleType.AutoPrintFirstWeight })
        {
            toggles.Setup(x => x.GetByFeatureAsync(feature, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ServiceToggle(feature, true));
        }

        return toggles;
    }

    private static Mock<ITransactionOutputJobService> OutputJobsAcceptingEverything()
    {
        var jobs = new Mock<ITransactionOutputJobService>();
        jobs.Setup(x => x.EnqueueTicketPrintAsync(
                It.IsAny<WeighTransaction>(), It.IsAny<TicketPrintLayout>(), It.IsAny<TicketPrintJobSource>(),
                It.IsAny<int?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success());
        return jobs;
    }

    [Fact]
    public async Task FirstWeight_DoesNotPrint_WhenAutomaticPrintingIsOff_EvenIfEveryPrintFeatureIsEnabled()
    {
        var txRepository = new Mock<IWeighTransactionRepository>();
        txRepository.Setup(x => x.HasPendingTransactionAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);
        var supplierRepository = new Mock<ISupplierRepository>();
        supplierRepository.Setup(x => x.GetByNameAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(SupplierWithId(31, "ABC"));
        var materialRepository = new Mock<IMaterialRepository>();
        materialRepository.Setup(x => x.GetByNameAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(MaterialWithId(41, "STEEL", "General"));
        var companyProfiles = new Mock<ICompanyProfileRepository>();
        companyProfiles.Setup(x => x.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new CompanyProfile("Consarc", "Yard", null, null, null, null));
        var jobs = OutputJobsAcceptingEverything();
        var service = CreateService(
            txRepository.Object, supplierRepository.Object, materialRepository.Object, companyProfiles.Object,
            CreateIndicatorSettingRepository(), AllPrintTogglesOn().Object, Mock.Of<IIndicatorReader>(),
            Mock.Of<IWeightStabilityPolicy>(), Mock.Of<IPrintService>(), Mock.Of<IExceptionLogger>(), outputJobService: jobs.Object);

        var result = await service.CreateFirstWeightAsync(new CreateFirstWeightCommand
        {
            TransactionNumber = "26-00200",
            VehicleNumber = "ABC-123",
            DirectionType = DirectionType.GR,
            SupplierName = "ABC",
            MaterialName = "Steel",
            ManualWeight = 500m,
            IsManualEntry = true,
            AutoPrintFirstWeight = false,
            CaptureSnapshots = false,
            PrintMode = TicketPrintMode.Split
        });

        result.IsSuccess.Should().BeTrue(result.Error);
        jobs.Verify(x => x.EnqueueTicketPrintAsync(
            It.IsAny<WeighTransaction>(), It.IsAny<TicketPrintLayout>(), It.IsAny<TicketPrintJobSource>(),
            It.IsAny<int?>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task SecondWeight_DoesNotPrint_WhenAutomaticPrintingIsOff_EvenIfEveryPrintFeatureIsEnabled()
    {
        var pending = WeighTransaction.CreateFirstWeight(
            "26-00201", "WP CA-1234", DirectionType.GR, 1, 2, null, null, null, 9000m, true, 1, null, TicketPrintMode.Split,
            new DateTime(2026, 11, 18, 8, 0, 0));
        pending.AttachGatePass("GP/2026/00012", GatePassDocumentKind.Collection, "collection", null, null, null);
        SetLongId(pending, 201);
        var transactions = new Mock<IWeighTransactionRepository>();
        transactions.Setup(x => x.GetByIdAsync(201, It.IsAny<CancellationToken>())).ReturnsAsync(pending);
        transactions.Setup(x => x.GetByTransactionNumberAsync("26-00201", It.IsAny<CancellationToken>())).ReturnsAsync(pending);
        var bagDetails = new Mock<IWeighTransactionBagDetailRepository>();
        bagDetails.Setup(x => x.ExistsForTransactionAsync(It.IsAny<long>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);
        var companyProfiles = new Mock<ICompanyProfileRepository>();
        companyProfiles.Setup(x => x.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new CompanyProfile("Consarc", "Yard", null, null, null, null));
        var jobs = OutputJobsAcceptingEverything();
        var gatePass = new Mock<IGatePassSyncService>();
        var service = CreateService(
            transactions.Object, SupplierRepositoryWithId(1, "Supplier"), MaterialRepositoryWithId(2, "Cinnamon"), companyProfiles.Object,
            CreateIndicatorSettingRepository(), AllPrintTogglesOn().Object, Mock.Of<IIndicatorReader>(),
            Mock.Of<IWeightStabilityPolicy>(), Mock.Of<IPrintService>(), Mock.Of<IExceptionLogger>(),
            bagDetailRepository: bagDetails.Object, outputJobService: jobs.Object, gatePassSyncService: gatePass.Object);

        var result = await service.CompleteSecondWeightAsync(new CompleteSecondWeightCommand
        {
            TransactionId = 201,
            TransactionNumber = "26-00201",
            VehicleNumber = "WP CA-1234",
            ManualWeight = 4000m,
            IsManualEntry = true,
            PrintFinalTicket = false,
            CaptureSnapshots = false
        });

        result.IsSuccess.Should().BeTrue(result.Error);
        jobs.Verify(x => x.EnqueueTicketPrintAsync(
            It.IsAny<WeighTransaction>(), It.IsAny<TicketPrintLayout>(), It.IsAny<TicketPrintJobSource>(),
            It.IsAny<int?>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ManualReprint_OfAGatePassTransaction_UsesOnlyStoredData_AndNeverTouchesTheErp()
    {
        var transaction = WeighTransaction.CreateFirstWeight(
            "26-00202", "WP CA-1234", DirectionType.GR, 1, 2, null, null, "K. Perera", 9000m, false, 1, null,
            TicketPrintMode.Full, new DateTime(2026, 11, 18, 8, 0, 0));
        transaction.AttachGatePass("GP/2026/00012", GatePassDocumentKind.Collection, "collection", null, "WR/2026/00031", null);
        transaction.SetPartySnapshots("ABC Traders", "Cinnamon");
        transaction.CompleteSecondWeight(4000m, 1, null, new DateTime(2026, 11, 18, 9, 0, 0));

        var transactions = new Mock<IWeighTransactionRepository>();
        transactions.Setup(x => x.GetByTransactionNumberAsync("26-00202", It.IsAny<CancellationToken>())).ReturnsAsync(transaction);
        var companyProfiles = new Mock<ICompanyProfileRepository>();
        companyProfiles.Setup(x => x.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new CompanyProfile("Consarc", "Yard", null, null, null, null));
        var jobs = OutputJobsAcceptingEverything();
        var erp = new Mock<IGatePassSyncService>(MockBehavior.Strict);   // any call would fail the test
        var service = CreateService(
            transactions.Object, Mock.Of<ISupplierRepository>(), Mock.Of<IMaterialRepository>(), companyProfiles.Object,
            Mock.Of<IIndicatorSettingRepository>(), Mock.Of<IServiceToggleRepository>(), Mock.Of<IIndicatorReader>(),
            Mock.Of<IWeightStabilityPolicy>(), Mock.Of<IPrintService>(), Mock.Of<IExceptionLogger>(),
            outputJobService: jobs.Object, gatePassSyncService: erp.Object);

        var result = await service.ReprintFinalTicketAsync("26-00202");

        result.IsSuccess.Should().BeTrue(result.Error);
        jobs.Verify(x => x.EnqueueTicketPrintAsync(
            transaction, TicketPrintLayout.FullFinal, TicketPrintJobSource.ReprintFinalTicket,
            It.IsAny<int?>(), It.IsAny<CancellationToken>()), Times.Once);
        erp.VerifyNoOtherCalls();
        transaction.SupplierNameSnapshot.Should().Be("ABC Traders", "the ticket data is stored with the transaction");
        transaction.MaterialNameSnapshot.Should().Be("Cinnamon");
    }
}
