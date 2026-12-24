using FluentAssertions;
using Moq;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Application.Abstractions.Pdf;
using TruckMate.Application.Abstractions.Printing;
using TruckMate.Application.Abstractions.System;
using TruckMate.Application.Abstractions.Hardware;
using TruckMate.Application.DTOs.Transactions;
using TruckMate.Application.Features.Transactions.Commands;
using TruckMate.Application.Features.Transactions.Services;
using TruckMate.Application.Hardware.Models;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;
using TruckMate.Domain.Services;

namespace TruckMate.Application.Tests.Features.Transactions;

/// <summary>
/// Internal Transfer as a third direction, and bag / quality deductions that are optional.
/// A) IN, no bags, quality None   B) OUT, no bags, no quality   C) Internal Transfer, no bags, quality None
/// D) Internal Transfer with bags and quality: existing deductions calculate as before.
/// </summary>
public sealed partial class TransactionApplicationServiceTests
{
    [Theory]
    [InlineData(DirectionType.GR, 1, "Direct import purchasing")]
    [InlineData(DirectionType.GD, 3, "Sub Factories")]
    [InlineData(DirectionType.IT, 8, "Internal Transfer")]
    public async Task CreateFirstWeightAsync_WithNoBags_SavesTheSelectedDirection(
        DirectionType direction, int optionId, string optionName)
    {
        var txRepository = new Mock<IWeighTransactionRepository>();
        txRepository.Setup(x => x.HasPendingTransactionAsync("ABC-123", It.IsAny<CancellationToken>())).ReturnsAsync(false);
        var supplierRepository = new Mock<ISupplierRepository>();
        supplierRepository.Setup(x => x.GetByNameAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(SupplierWithId(31, "ABC"));
        var materialRepository = new Mock<IMaterialRepository>();
        materialRepository.Setup(x => x.GetByNameAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(MaterialWithId(41, "STEEL", "General"));
        WeighTransaction? created = null;
        txRepository.Setup(x => x.AddAsync(It.IsAny<WeighTransaction>(), It.IsAny<CancellationToken>()))
            .Callback<WeighTransaction, CancellationToken>((entity, _) => created = entity)
            .Returns(Task.CompletedTask);

        var service = CreateService(
            txRepository.Object, supplierRepository.Object, materialRepository.Object,
            Mock.Of<ICompanyProfileRepository>(), CreateIndicatorSettingRepository(), Mock.Of<IServiceToggleRepository>(),
            Mock.Of<IIndicatorReader>(), Mock.Of<IWeightStabilityPolicy>(), Mock.Of<IPrintService>(), Mock.Of<IExceptionLogger>());

        var result = await service.CreateFirstWeightAsync(new CreateFirstWeightCommand
        {
            TransactionNumber = "26-00090",
            VehicleNumber = "ABC-123",
            DirectionType = direction,
            DirectionOptionId = optionId,
            DirectionOptionName = optionName,
            SupplierName = "ABC",
            MaterialName = "Steel",
            ManualWeight = 500m,
            IsManualEntry = true,
            CaptureSnapshots = false,
            PrintMode = TicketPrintMode.Split
        });

        result.IsSuccess.Should().BeTrue(result.Error);
        created.Should().NotBeNull();
        created!.DirectionType.Should().Be(direction);
        created.DirectionOptionId.Should().Be(optionId);
        created.DirectionOptionName.Should().Be(optionName);
        created.BagLines.Should().BeEmpty();
        result.Value!.DirectionType.Should().Be(direction);
    }

    [Fact]
    public async Task GetDirectionOptionsAsync_OffersInternalTransferAlongsideInAndOut()
    {
        var service = CreateService(
            Mock.Of<IWeighTransactionRepository>(), Mock.Of<ISupplierRepository>(), Mock.Of<IMaterialRepository>(),
            Mock.Of<ICompanyProfileRepository>(), CreateIndicatorSettingRepository(), Mock.Of<IServiceToggleRepository>(),
            Mock.Of<IIndicatorReader>(), Mock.Of<IWeightStabilityPolicy>(), Mock.Of<IPrintService>(), Mock.Of<IExceptionLogger>());

        var options = await service.GetDirectionOptionsAsync();

        options.Select(x => x.DirectionType).Distinct().Should().BeEquivalentTo(
            new[] { DirectionType.GR, DirectionType.GD, DirectionType.IT });
        var internalTransfer = options.Single(x => x.DirectionType == DirectionType.IT);
        internalTransfer.Name.Should().Be("Internal Transfer");
        internalTransfer.DisplayDirection.Should().Be("INTERNAL TRANSFER");
        options.Select(x => x.Id).Should().OnlyHaveUniqueItems();
        options.Count(x => x.DirectionType == DirectionType.GR).Should().BeGreaterThan(0);
        options.Count(x => x.DirectionType == DirectionType.GD).Should().BeGreaterThan(0);
    }

    [Fact]
    public void WeighTransactionDto_ShowsInOutAndInternalTransfer_WhereverDirectionIsDisplayed()
    {
        new WeighTransactionDto { DirectionType = DirectionType.GR }.DirectionDisplayValue.Should().Be("IN");
        new WeighTransactionDto { DirectionType = DirectionType.GD }.DirectionDisplayValue.Should().Be("OUT");
        new WeighTransactionDto { DirectionType = DirectionType.IT }.DirectionDisplayValue.Should().Be("INTERNAL TRANSFER");
        new WeighTransactionDto { DirectionType = DirectionType.IT }.Direction.Should().Be("INTERNAL TRANSFER");
    }

    [Theory]
    [InlineData(DirectionType.GR)]
    [InlineData(DirectionType.GD)]
    [InlineData(DirectionType.IT)]
    public async Task CompleteSecondWeightAsync_WithNoBagsAndNoQuality_Succeeds_WithZeroDeductions(DirectionType direction)
    {
        var pending = PendingTransactionFor(direction, 40, "26-00040", "PO-40", bagCount: null, firstWeight: 500m);
        var bagDetailRepository = new Mock<IWeighTransactionBagDetailRepository>();
        bagDetailRepository.Setup(x => x.ExistsForTransactionAsync(40, It.IsAny<CancellationToken>())).ReturnsAsync(false);
        WeighTransactionBagDetail? saved = null;
        bagDetailRepository.Setup(x => x.AddAsync(It.IsAny<WeighTransactionBagDetail>(), It.IsAny<CancellationToken>()))
            .Callback<WeighTransactionBagDetail, CancellationToken>((detail, _) => saved = detail)
            .Returns(Task.CompletedTask);
        var service = CreateSecondWeightService(RepositoryReturning(pending), bagDetailRepository.Object);

        var result = await service.CompleteSecondWeightAsync(new CompleteSecondWeightCommand
        {
            TransactionId = 40,
            TransactionNumber = "26-00040",
            VehicleNumber = "WP CA-1234",
            ManualWeight = 1500m,                     // scale net = |1500 - 500| = 1000 kg
            IsManualEntry = true,
            PurchaseOrderNumber = "PO-40",
            QualityDeductionMode = QualityDeductionMode.None,
            PrintFinalTicket = false,
            CaptureSnapshots = false
        });

        result.IsSuccess.Should().BeTrue(result.Error);
        pending.Status.Should().Be(TransactionStatus.Completed);
        pending.DirectionType.Should().Be(direction);
        pending.BagCount.Should().Be(0);
        saved.Should().NotBeNull();
        saved!.BagDeductionKilograms.Should().Be(0m);
        saved.QualityDeductionKilograms.Should().Be(0m);
        saved.ScaleNetWeightKilograms.Should().Be(1000m);
        saved.NetAfterBagDeductionKilograms.Should().Be(1000m);
        saved.FinalNetWeightKilograms.Should().Be(1000m);
        result.Value!.DirectionType.Should().Be(direction);
    }

    [Fact]
    public async Task CompleteSecondWeightAsync_WithNoBagsButAQualityDeduction_AppliesItToTheScaleNet()
    {
        var pending = PendingTransactionFor(DirectionType.IT, 41, "26-00041", "PO-41", bagCount: null, firstWeight: 500m);
        var bagDetailRepository = new Mock<IWeighTransactionBagDetailRepository>();
        bagDetailRepository.Setup(x => x.ExistsForTransactionAsync(41, It.IsAny<CancellationToken>())).ReturnsAsync(false);
        WeighTransactionBagDetail? saved = null;
        bagDetailRepository.Setup(x => x.AddAsync(It.IsAny<WeighTransactionBagDetail>(), It.IsAny<CancellationToken>()))
            .Callback<WeighTransactionBagDetail, CancellationToken>((detail, _) => saved = detail)
            .Returns(Task.CompletedTask);
        var service = CreateSecondWeightService(RepositoryReturning(pending), bagDetailRepository.Object);

        var result = await service.CompleteSecondWeightAsync(new CompleteSecondWeightCommand
        {
            TransactionId = 41,
            TransactionNumber = "26-00041",
            VehicleNumber = "WP CA-1234",
            ManualWeight = 1500m,
            IsManualEntry = true,
            PurchaseOrderNumber = "PO-41",
            QualityDeductionMode = QualityDeductionMode.Percentage,
            QualityDeductionPercentage = 2m,
            PrintFinalTicket = false,
            CaptureSnapshots = false
        });

        result.IsSuccess.Should().BeTrue(result.Error);
        saved!.BagDeductionKilograms.Should().Be(0m);
        saved.QualityDeductionKilograms.Should().Be(20m);
        saved.FinalNetWeightKilograms.Should().Be(980m);
    }

    [Fact]
    public async Task CompleteSecondWeightAsync_InternalTransferWithBagsAndQuality_CalculatesDeductionsAsBefore()
    {
        var pending = PendingTransactionFor(DirectionType.IT, 42, "26-00042", "PO-42", bagCount: 100, firstWeight: 500m);
        var firstBag = Bag.Create("JUTE", "Jute", 100m, isActive: true);
        var secondBag = Bag.Create("POLY", "Poly", 200m, isActive: true);
        SetId(firstBag, 1);
        SetId(secondBag, 2);
        pending.AddBagLine(WeighTransactionBagLine.Create(42, firstBag, 100, true));
        var bagRepository = new Mock<IBagRepository>();
        bagRepository.Setup(x => x.GetByIdAsync(2, It.IsAny<CancellationToken>())).ReturnsAsync(secondBag);
        var bagDetailRepository = new Mock<IWeighTransactionBagDetailRepository>();
        bagDetailRepository.Setup(x => x.ExistsForTransactionAsync(42, It.IsAny<CancellationToken>())).ReturnsAsync(false);
        WeighTransactionBagDetail? saved = null;
        bagDetailRepository.Setup(x => x.AddAsync(It.IsAny<WeighTransactionBagDetail>(), It.IsAny<CancellationToken>()))
            .Callback<WeighTransactionBagDetail, CancellationToken>((detail, _) => saved = detail)
            .Returns(Task.CompletedTask);
        var service = CreateSecondWeightService(RepositoryReturning(pending), bagDetailRepository.Object, bagRepository.Object);

        var result = await service.CompleteSecondWeightAsync(new CompleteSecondWeightCommand
        {
            TransactionId = 42,
            TransactionNumber = "26-00042",
            VehicleNumber = "WP CA-1234",
            ManualWeight = 1500m,
            IsManualEntry = true,
            PurchaseOrderNumber = "PO-42",
            BagLines = new[] { new BagLineInputDto(2, 50) },
            QualityDeductionMode = QualityDeductionMode.Percentage,
            QualityDeductionPercentage = 2m,
            PrintFinalTicket = false,
            CaptureSnapshots = false
        });

        result.IsSuccess.Should().BeTrue(result.Error);
        pending.DirectionType.Should().Be(DirectionType.IT);
        saved!.BagDeductionKilograms.Should().Be(20m);          // 100 x 100 g + 50 x 200 g
        saved.QualityDeductionKilograms.Should().Be(19.6m);     // 2 % of 980
        saved.FinalNetWeightKilograms.Should().Be(960.4m);
    }

    private static Mock<IWeighTransactionRepository> RepositoryReturning(WeighTransaction pending)
    {
        var repository = new Mock<IWeighTransactionRepository>();
        repository.Setup(x => x.GetByIdAsync(pending.Id, It.IsAny<CancellationToken>())).ReturnsAsync(pending);
        repository.Setup(x => x.GetByTransactionNumberAsync(pending.TransactionNumber, It.IsAny<CancellationToken>())).ReturnsAsync(pending);
        return repository;
    }

    private static TransactionApplicationService CreateSecondWeightService(
        Mock<IWeighTransactionRepository> transactionRepository,
        IWeighTransactionBagDetailRepository bagDetailRepository,
        IBagRepository? bagRepository = null) =>
        CreateService(
            transactionRepository.Object,
            SupplierRepositoryWithId(1, "Supplier One"),
            MaterialRepositoryWithId(2, "Cinnamon"),
            Mock.Of<ICompanyProfileRepository>(),
            CreateIndicatorSettingRepository(),
            Mock.Of<IServiceToggleRepository>(),
            Mock.Of<IIndicatorReader>(),
            Mock.Of<IWeightStabilityPolicy>(),
            Mock.Of<IPrintService>(),
            Mock.Of<IExceptionLogger>(),
            bagDetailRepository: bagDetailRepository,
            bagRepository: bagRepository);

    private static WeighTransaction PendingTransactionFor(
        DirectionType direction, long id, string transactionNumber, string purchaseOrderNumber, int? bagCount, decimal firstWeight)
    {
        var transaction = WeighTransaction.CreateFirstWeight(
            transactionNumber,
            "WP CA-1234",
            direction,
            supplierId: 1,
            materialId: 2,
            transporterId: null,
            driverId: null,
            driverName: null,
            firstWeight: firstWeight,
            isManualEntry: true,
            operatorId: 1,
            remarks: null,
            printMode: TicketPrintMode.Split,
            weighedAt: new DateTime(2026, 7, 22, 9, 30, 0),
            jobNo: null,
            purchaseOrderNumber: purchaseOrderNumber,
            bagCount: bagCount);
        SetLongId(transaction, id);
        return transaction;
    }
}
