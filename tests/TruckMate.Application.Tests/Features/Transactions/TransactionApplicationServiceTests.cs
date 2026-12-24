using FluentAssertions;
using Moq;
using TruckMate.Application.Abstractions.Files;
using TruckMate.Application.Abstractions.Hardware;
using TruckMate.Application.Abstractions.Mobile;
using TruckMate.Application.Abstractions.MasterData;
using TruckMate.Application.Abstractions.Pdf;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Application.Abstractions.Printing;
using TruckMate.Application.Abstractions.Security;
using TruckMate.Application.Abstractions.System;
using TruckMate.Application.Common;
using TruckMate.Application.DTOs.Transactions;
using TruckMate.Application.Features.Erp.Services;
using TruckMate.Application.Features.Transactions.Commands;
using TruckMate.Application.Features.Transactions.Services;
using TruckMate.Application.Hardware.Models;
using TruckMate.Application.Printing;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;
using TruckMate.Domain.Services;

namespace TruckMate.Application.Tests.Features.Transactions;

public sealed partial class TransactionApplicationServiceTests
{
    [Fact]
    public async Task CreateFirstWeightAsync_WhenPrintFails_KeepsTransactionSuccessfulAndLogsWarning()
    {
        var txRepository = new Mock<IWeighTransactionRepository>();
        txRepository
            .Setup(x => x.HasPendingTransactionAsync("ABC-123", It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        var supplierRepository = new Mock<ISupplierRepository>();
        supplierRepository
            .Setup(x => x.GetByIdAsync(1, It.IsAny<CancellationToken>()))
            .ReturnsAsync(SupplierWithId(1, "Supplier One"));

        var materialRepository = new Mock<IMaterialRepository>();
        materialRepository
            .Setup(x => x.GetByIdAsync(2, It.IsAny<CancellationToken>()))
            .ReturnsAsync(MaterialWithId(2, "Metal", "Raw"));

        var companyProfileRepository = new Mock<ICompanyProfileRepository>();
        companyProfileRepository
            .Setup(x => x.GetAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CompanyProfile("TruckMate", "Yard", null, null, null, null));

        var indicatorSettingRepository = new Mock<IIndicatorSettingRepository>();
        indicatorSettingRepository
            .Setup(x => x.GetActiveAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new IndicatorSetting(
                true,
                IndicatorType.AveryZm510,
                IndicatorCommunicationMode.Network,
                IndicatorProtocolProfile.Zm510Style,
                null,
                null,
                null,
                null,
                null,
                "127.0.0.1",
                3000,
                1000,
                500,
                3000,
                1000,
                0,
                100000,
                false));

        var serviceToggleRepository = new Mock<IServiceToggleRepository>();
        serviceToggleRepository
            .Setup(x => x.GetByFeatureAsync(FeatureToggleType.PrintService, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ServiceToggle(FeatureToggleType.PrintService, true));
        serviceToggleRepository
            .Setup(x => x.GetByFeatureAsync(FeatureToggleType.AutoPrintFirstWeight, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ServiceToggle(FeatureToggleType.AutoPrintFirstWeight, true));
        serviceToggleRepository
            .Setup(x => x.GetByFeatureAsync(FeatureToggleType.PdfAutoSave, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ServiceToggle(FeatureToggleType.PdfAutoSave, false));
        serviceToggleRepository
            .Setup(x => x.GetByFeatureAsync(FeatureToggleType.Cctv, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ServiceToggle(FeatureToggleType.Cctv, false));

        var indicatorReader = new Mock<IIndicatorReader>();
        indicatorReader
            .Setup(x => x.GetCurrentReadingAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new IndicatorReading
            {
                Weight = 1200m,
                DisplayWeight = "1200",
                IsStable = true,
                IsOnline = true,
                HealthStatus = IndicatorHealthStatus.Online,
                ReceivedAtUtc = DateTime.UtcNow
            });

        var stabilityPolicy = new Mock<IWeightStabilityPolicy>();
        stabilityPolicy
            .Setup(x => x.IsStable(It.IsAny<IReadOnlyCollection<decimal>>(), It.IsAny<decimal>()))
            .Returns(true);

        var outputJobService = new Mock<ITransactionOutputJobService>();
        outputJobService
            .Setup(x => x.EnqueueTicketPrintAsync(
                It.IsAny<WeighTransaction>(),
                TicketPrintLayout.SplitFirstPass,
                TicketPrintJobSource.AutoFirstWeight,
                1,
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Queue unavailable"));

        var exceptionLogger = new Mock<IExceptionLogger>();

        var service = CreateService(
            txRepository.Object,
            supplierRepository.Object,
            materialRepository.Object,
            companyProfileRepository.Object,
            indicatorSettingRepository.Object,
            serviceToggleRepository.Object,
            indicatorReader.Object,
            stabilityPolicy.Object,
            Mock.Of<IPrintService>(),
            exceptionLogger.Object,
            outputJobService: outputJobService.Object);

        var result = await service.CreateFirstWeightAsync(new CreateFirstWeightCommand
        {
            TransactionNumber = "26-00001",
            VehicleNumber = "ABC-123",
            DirectionType = DirectionType.GR,
            SupplierId = 1,
            MaterialId = 2,
            IsManualEntry = false,
            AutoPrintFirstWeight = true,
            CaptureSnapshots = false,
            PrintMode = TicketPrintMode.Split
        });

        result.IsSuccess.Should().BeTrue();
        result.State.Should().Be(ResultState.SuccessWithWarnings);
        result.Warnings.Should().ContainSingle(x => x.Contains("print could not be queued", StringComparison.OrdinalIgnoreCase));
        txRepository.Verify(x => x.AddAsync(It.IsAny<WeighTransaction>(), It.IsAny<CancellationToken>()), Times.Once);
        exceptionLogger.Verify(x => x.LogAsync(
            It.IsAny<InvalidOperationException>(),
            "First weight print failed",
            nameof(TransactionApplicationService),
            It.IsAny<CancellationToken>()), Times.Never);
        exceptionLogger.Verify(x => x.LogAsync(
            It.IsAny<InvalidOperationException>(),
            "Print.Failed",
            "TryEnqueueTicketPrintAsync",
            It.IsAny<ExceptionLogContext>(),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task CreateFirstWeightAsync_WhenAPostCommitStepThrows_StillReportsTheSavedWeighing_NotAFailure()
    {
        var txRepository = new Mock<IWeighTransactionRepository>();
        txRepository
            .Setup(x => x.HasPendingTransactionAsync("ABC-123", It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        var supplierRepository = new Mock<ISupplierRepository>();
        supplierRepository
            .Setup(x => x.GetByIdAsync(1, It.IsAny<CancellationToken>()))
            .ReturnsAsync(SupplierWithId(1, "Supplier One"));

        var materialRepository = new Mock<IMaterialRepository>();
        materialRepository
            .Setup(x => x.GetByIdAsync(2, It.IsAny<CancellationToken>()))
            .ReturnsAsync(MaterialWithId(2, "Metal", "Raw"));

        var companyProfileRepository = new Mock<ICompanyProfileRepository>();
        companyProfileRepository
            .Setup(x => x.GetAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Company profile lookup failed after the commit"));

        var indicatorSettingRepository = new Mock<IIndicatorSettingRepository>();
        indicatorSettingRepository
            .Setup(x => x.GetActiveAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new IndicatorSetting(
                true,
                IndicatorType.AveryZm510,
                IndicatorCommunicationMode.Network,
                IndicatorProtocolProfile.Zm510Style,
                null,
                null,
                null,
                null,
                null,
                "127.0.0.1",
                3000,
                1000,
                500,
                3000,
                1000,
                0,
                100000,
                false));

        var serviceToggleRepository = new Mock<IServiceToggleRepository>();
        serviceToggleRepository
            .Setup(x => x.GetByFeatureAsync(FeatureToggleType.PrintService, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ServiceToggle(FeatureToggleType.PrintService, true));
        serviceToggleRepository
            .Setup(x => x.GetByFeatureAsync(FeatureToggleType.AutoPrintFirstWeight, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ServiceToggle(FeatureToggleType.AutoPrintFirstWeight, true));
        serviceToggleRepository
            .Setup(x => x.GetByFeatureAsync(FeatureToggleType.PdfAutoSave, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ServiceToggle(FeatureToggleType.PdfAutoSave, false));
        serviceToggleRepository
            .Setup(x => x.GetByFeatureAsync(FeatureToggleType.Cctv, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ServiceToggle(FeatureToggleType.Cctv, false));

        var indicatorReader = new Mock<IIndicatorReader>();
        indicatorReader
            .Setup(x => x.GetCurrentReadingAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new IndicatorReading
            {
                Weight = 1200m,
                DisplayWeight = "1200",
                IsStable = true,
                IsOnline = true,
                HealthStatus = IndicatorHealthStatus.Online,
                ReceivedAtUtc = DateTime.UtcNow
            });

        var stabilityPolicy = new Mock<IWeightStabilityPolicy>();
        stabilityPolicy
            .Setup(x => x.IsStable(It.IsAny<IReadOnlyCollection<decimal>>(), It.IsAny<decimal>()))
            .Returns(true);

        var outputJobService = new Mock<ITransactionOutputJobService>();
        outputJobService
            .Setup(x => x.EnqueueTicketPrintAsync(
                It.IsAny<WeighTransaction>(),
                TicketPrintLayout.SplitFirstPass,
                TicketPrintJobSource.AutoFirstWeight,
                1,
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Queue unavailable"));

        var exceptionLogger = new Mock<IExceptionLogger>();

        var service = CreateService(
            txRepository.Object,
            supplierRepository.Object,
            materialRepository.Object,
            companyProfileRepository.Object,
            indicatorSettingRepository.Object,
            serviceToggleRepository.Object,
            indicatorReader.Object,
            stabilityPolicy.Object,
            Mock.Of<IPrintService>(),
            exceptionLogger.Object,
            outputJobService: outputJobService.Object);

        var result = await service.CreateFirstWeightAsync(new CreateFirstWeightCommand
        {
            TransactionNumber = "26-00001",
            VehicleNumber = "ABC-123",
            DirectionType = DirectionType.GR,
            SupplierId = 1,
            MaterialId = 2,
            IsManualEntry = false,
            AutoPrintFirstWeight = true,
            CaptureSnapshots = false,
            PrintMode = TicketPrintMode.Split
        });

        // The weighing was committed before the failing step: it must be reported as saved, with a safe warning,
        // never as "could not save" (which would invite the operator to save the same weighing again).
        result.IsSuccess.Should().BeTrue(result.Error);
        result.Value.Should().NotBeNull();
        result.Value!.TransactionNumber.Should().Be("26-00001");
        result.Warnings.Should().ContainSingle(x => x.Contains("Do not save it again", StringComparison.OrdinalIgnoreCase));
        txRepository.Verify(x => x.AddAsync(It.IsAny<WeighTransaction>(), It.IsAny<CancellationToken>()), Times.Once);
        exceptionLogger.Verify(x => x.LogAsync(
            It.IsAny<InvalidOperationException>(),
            "Post-commit step failed after first weight was saved",
            nameof(TransactionApplicationService.CreateFirstWeightAsync),
            It.IsAny<ExceptionLogContext>(),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task CreateFirstWeightAsync_WhenPendingVehicleConstraintFails_ReturnsFriendlyFailure()
    {
        var txRepository = new Mock<IWeighTransactionRepository>();
        txRepository
            .Setup(x => x.HasPendingTransactionAsync("ABC-123", It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        var supplierRepository = new Mock<ISupplierRepository>();
        supplierRepository
            .Setup(x => x.GetByIdAsync(1, It.IsAny<CancellationToken>()))
            .ReturnsAsync(SupplierWithId(1, "Supplier One"));

        var materialRepository = new Mock<IMaterialRepository>();
        materialRepository
            .Setup(x => x.GetByIdAsync(2, It.IsAny<CancellationToken>()))
            .ReturnsAsync(MaterialWithId(2, "Metal", "Raw"));

        var indicatorSettingRepository = new Mock<IIndicatorSettingRepository>();
        indicatorSettingRepository
            .Setup(x => x.GetActiveAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new IndicatorSetting(
                true,
                IndicatorType.AveryZm510,
                IndicatorCommunicationMode.Network,
                IndicatorProtocolProfile.Zm510Style,
                null,
                null,
                null,
                null,
                null,
                "127.0.0.1",
                3000,
                1000,
                500,
                3000,
                1000,
                0,
                100000,
                false));

        var indicatorReader = new Mock<IIndicatorReader>();
        indicatorReader
            .Setup(x => x.GetCurrentReadingAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new IndicatorReading
            {
                Weight = 1200m,
                DisplayWeight = "1200",
                IsStable = true,
                IsOnline = true,
                HealthStatus = IndicatorHealthStatus.Online,
                ReceivedAtUtc = DateTime.UtcNow
            });

        var stabilityPolicy = new Mock<IWeightStabilityPolicy>();
        stabilityPolicy
            .Setup(x => x.IsStable(It.IsAny<IReadOnlyCollection<decimal>>(), It.IsAny<decimal>()))
            .Returns(true);

        var unitOfWork = new Mock<IUnitOfWork>();
        unitOfWork
            .Setup(x => x.ExecuteInTransactionAsync(
                It.IsAny<Func<CancellationToken, Task>>(),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("UX_WeighTransactions_OnePendingPerVehicle"));

        var databaseFailureClassifier = new Mock<IDatabaseFailureClassifier>();
        databaseFailureClassifier
            .Setup(x => x.Classify(It.IsAny<Exception>()))
            .Returns(DatabaseFailureKind.DuplicatePendingVehicle);

        var service = CreateService(
            txRepository.Object,
            supplierRepository.Object,
            materialRepository.Object,
            Mock.Of<ICompanyProfileRepository>(),
            indicatorSettingRepository.Object,
            Mock.Of<IServiceToggleRepository>(),
            indicatorReader.Object,
            stabilityPolicy.Object,
            Mock.Of<IPrintService>(),
            Mock.Of<IExceptionLogger>(),
            unitOfWork.Object,
            databaseFailureClassifier.Object);

        var result = await service.CreateFirstWeightAsync(new CreateFirstWeightCommand
        {
            TransactionNumber = "26-00001",
            VehicleNumber = "ABC-123",
            DirectionType = DirectionType.GR,
            SupplierId = 1,
            MaterialId = 2,
            IsManualEntry = false,
            CaptureSnapshots = false,
            PrintMode = TicketPrintMode.Split
        });

        result.IsSuccess.Should().BeFalse();
        result.State.Should().Be(ResultState.Failure);
        result.Error.Should().Be("A pending transaction already exists for this vehicle.");
        unitOfWork.Verify(x => x.ClearChanges(), Times.AtLeastOnce);
    }

    [Fact]
    public async Task CreateFirstWeightAsync_WithNewTrimmedSupplierAndMaterial_SavesAllInsideOneTransaction()
    {
        var txRepository = new Mock<IWeighTransactionRepository>();
        txRepository
            .Setup(x => x.HasPendingTransactionAsync("ABC-123", It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        Supplier? createdSupplier = null;
        Material? createdMaterial = null;
        WeighTransaction? createdTransaction = null;
        var insideTransaction = false;
        var allAddsWereTransactional = true;
        var allCacheRefreshesWerePostCommit = true;
        var masterDataCache = new Mock<IMasterDataLookupCache>();
        masterDataCache.Setup(x => x.RefreshSuppliersAsync(CancellationToken.None))
            .Callback(() => allCacheRefreshesWerePostCommit &= !insideTransaction)
            .Returns(Task.CompletedTask);
        masterDataCache.Setup(x => x.RefreshMaterialsAsync(CancellationToken.None))
            .Callback(() => allCacheRefreshesWerePostCommit &= !insideTransaction)
            .Returns(Task.CompletedTask);

        var supplierRepository = new Mock<ISupplierRepository>();
        supplierRepository
            .Setup(x => x.GetByNameAsync("New Supplier", It.IsAny<CancellationToken>()))
            .ReturnsAsync((Supplier?)null);
        supplierRepository
            .Setup(x => x.AddAsync(It.IsAny<Supplier>(), It.IsAny<CancellationToken>()))
            .Callback<Supplier, CancellationToken>((entity, _) =>
            {
                createdSupplier = entity;
                allAddsWereTransactional &= insideTransaction;
            })
            .Returns(Task.CompletedTask);

        var materialRepository = new Mock<IMaterialRepository>();
        materialRepository
            .Setup(x => x.GetByNameAsync("New Material", It.IsAny<CancellationToken>()))
            .ReturnsAsync((Material?)null);
        materialRepository
            .Setup(x => x.AddAsync(It.IsAny<Material>(), It.IsAny<CancellationToken>()))
            .Callback<Material, CancellationToken>((entity, _) =>
            {
                createdMaterial = entity;
                allAddsWereTransactional &= insideTransaction;
            })
            .Returns(Task.CompletedTask);

        txRepository
            .Setup(x => x.AddAsync(It.IsAny<WeighTransaction>(), It.IsAny<CancellationToken>()))
            .Callback<WeighTransaction, CancellationToken>((entity, _) =>
            {
                createdTransaction = entity;
                allAddsWereTransactional &= insideTransaction;
            })
            .Returns(Task.CompletedTask);

        var unitOfWork = new Mock<IUnitOfWork>();
        unitOfWork
            .Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(() =>
            {
                if (createdSupplier is not null && createdSupplier.Id == 0)
                    SetId(createdSupplier, 11);
                if (createdMaterial is not null && createdMaterial.Id == 0)
                    SetId(createdMaterial, 22);
                return 1;
            });
        unitOfWork
            .Setup(x => x.ExecuteInTransactionAsync(
                It.IsAny<Func<CancellationToken, Task>>(),
                It.IsAny<CancellationToken>()))
            .Returns<Func<CancellationToken, Task>, CancellationToken>(async (operation, cancellationToken) =>
            {
                insideTransaction = true;
                try
                {
                    await operation(cancellationToken);
                    await unitOfWork.Object.SaveChangesAsync(cancellationToken);
                }
                finally
                {
                    insideTransaction = false;
                }
            });

        var service = CreateService(
            txRepository.Object,
            supplierRepository.Object,
            materialRepository.Object,
            Mock.Of<ICompanyProfileRepository>(),
            CreateIndicatorSettingRepository(),
            Mock.Of<IServiceToggleRepository>(),
            Mock.Of<IIndicatorReader>(),
            Mock.Of<IWeightStabilityPolicy>(),
            Mock.Of<IPrintService>(),
            Mock.Of<IExceptionLogger>(),
            unitOfWork.Object,
            masterDataCache: masterDataCache.Object);

        var result = await service.CreateFirstWeightAsync(new CreateFirstWeightCommand
        {
            TransactionNumber = "26-00002",
            VehicleNumber = "ABC-123",
            DirectionType = DirectionType.GR,
            SupplierName = "  New Supplier  ",
            MaterialName = "  New Material  ",
            JobNo = null,
            ManualWeight = 1200m,
            IsManualEntry = true,
            CaptureSnapshots = false,
            PrintMode = TicketPrintMode.Split
        });

        result.IsSuccess.Should().BeTrue();
        createdSupplier.Should().NotBeNull();
        createdSupplier!.Name.Should().Be("New Supplier");
        createdMaterial.Should().NotBeNull();
        createdMaterial!.Name.Should().Be("New Material");
        createdTransaction.Should().NotBeNull();
        createdTransaction!.SupplierId.Should().Be(11);
        createdTransaction.MaterialId.Should().Be(22);
        createdTransaction.JobNo.Should().BeNull();
        allAddsWereTransactional.Should().BeTrue();
        allCacheRefreshesWerePostCommit.Should().BeTrue();
        masterDataCache.Verify(x => x.RefreshSuppliersAsync(CancellationToken.None), Times.Once);
        masterDataCache.Verify(x => x.RefreshMaterialsAsync(CancellationToken.None), Times.Once);
        unitOfWork.Verify(x => x.ExecuteInTransactionAsync(
            It.IsAny<Func<CancellationToken, Task>>(),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task CreateFirstWeightAsync_WithDifferentCaseNames_ReusesExistingRows()
    {
        var txRepository = new Mock<IWeighTransactionRepository>();
        txRepository
            .Setup(x => x.HasPendingTransactionAsync("ABC-123", It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        var supplierRepository = new Mock<ISupplierRepository>();
        supplierRepository
            .Setup(x => x.GetByNameAsync(
                It.Is<string>(name => string.Equals(name, "ABC", StringComparison.OrdinalIgnoreCase)),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(SupplierWithId(31, "ABC"));

        var materialRepository = new Mock<IMaterialRepository>();
        materialRepository
            .Setup(x => x.GetByNameAsync(
                It.Is<string>(name => string.Equals(name, "STEEL", StringComparison.OrdinalIgnoreCase)),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(MaterialWithId(41, "STEEL", "General"));

        WeighTransaction? createdTransaction = null;
        txRepository
            .Setup(x => x.AddAsync(It.IsAny<WeighTransaction>(), It.IsAny<CancellationToken>()))
            .Callback<WeighTransaction, CancellationToken>((entity, _) => createdTransaction = entity)
            .Returns(Task.CompletedTask);

        var service = CreateService(
            txRepository.Object,
            supplierRepository.Object,
            materialRepository.Object,
            Mock.Of<ICompanyProfileRepository>(),
            CreateIndicatorSettingRepository(),
            Mock.Of<IServiceToggleRepository>(),
            Mock.Of<IIndicatorReader>(),
            Mock.Of<IWeightStabilityPolicy>(),
            Mock.Of<IPrintService>(),
            Mock.Of<IExceptionLogger>());

        var result = await service.CreateFirstWeightAsync(new CreateFirstWeightCommand
        {
            TransactionNumber = "26-00003",
            VehicleNumber = "ABC-123",
            DirectionType = DirectionType.GD,
            SupplierName = " abc ",
            MaterialName = "Steel",
            ManualWeight = 900m,
            IsManualEntry = true,
            CaptureSnapshots = false,
            PrintMode = TicketPrintMode.Split
        });

        result.IsSuccess.Should().BeTrue();
        createdTransaction.Should().NotBeNull();
        createdTransaction!.SupplierId.Should().Be(31);
        createdTransaction.MaterialId.Should().Be(41);
        supplierRepository.Verify(x => x.AddAsync(It.IsAny<Supplier>(), It.IsAny<CancellationToken>()), Times.Never);
        materialRepository.Verify(x => x.AddAsync(It.IsAny<Material>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task CreateFirstWeightAsync_WhenDatabaseFails_ReturnsFriendlyFailureAndLogsFullContext()
    {
        var txRepository = new Mock<IWeighTransactionRepository>();
        txRepository
            .Setup(x => x.HasPendingTransactionAsync("ABC-123", It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        var supplierRepository = new Mock<ISupplierRepository>();
        supplierRepository
            .Setup(x => x.GetByNameAsync("Supplier One", It.IsAny<CancellationToken>()))
            .ReturnsAsync(SupplierWithId(1, "Supplier One"));

        var materialRepository = new Mock<IMaterialRepository>();
        materialRepository
            .Setup(x => x.GetByNameAsync("Metal", It.IsAny<CancellationToken>()))
            .ReturnsAsync(MaterialWithId(2, "Metal", "Raw"));

        var unitOfWork = new Mock<IUnitOfWork>();
        unitOfWork
            .Setup(x => x.ExecuteInTransactionAsync(
                It.IsAny<Func<CancellationToken, Task>>(),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Database connection unavailable."));

        var exceptionLogger = new Mock<IExceptionLogger>();
        var service = CreateService(
            txRepository.Object,
            supplierRepository.Object,
            materialRepository.Object,
            Mock.Of<ICompanyProfileRepository>(),
            CreateIndicatorSettingRepository(),
            Mock.Of<IServiceToggleRepository>(),
            Mock.Of<IIndicatorReader>(),
            Mock.Of<IWeightStabilityPolicy>(),
            Mock.Of<IPrintService>(),
            exceptionLogger.Object,
            unitOfWork.Object);

        var result = await service.CreateFirstWeightAsync(new CreateFirstWeightCommand
        {
            TransactionNumber = "26-00004",
            VehicleNumber = "ABC-123",
            DirectionType = DirectionType.GR,
            SupplierName = "Supplier One",
            MaterialName = "Metal",
            ManualWeight = 1000m,
            IsManualEntry = true,
            CaptureSnapshots = false,
            PrintMode = TicketPrintMode.Split
        });

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Be("Could not save first weight. The software will remain open.");
        unitOfWork.Verify(x => x.ClearChanges(), Times.Once);
        exceptionLogger.Verify(x => x.LogAsync(
            It.Is<InvalidOperationException>(ex => ex.Message.Contains("connection unavailable")),
            "Create first weight persistence failed",
            "CreateFirstWeightAsync",
            It.Is<ExceptionLogContext>(context =>
                context.TransactionNumber == "26-00004" &&
                context.VehicleNumber == "ABC-123" &&
                context.Properties["SupplierName"] == "Supplier One" &&
                context.Properties["SupplierId"] == "0" &&
                context.Properties["MaterialName"] == "Metal"),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task CreateFirstWeightAsync_WhenSupplierInsertLosesDuplicateRace_RequeriesAndCompletes()
    {
        var txRepository = new Mock<IWeighTransactionRepository>();
        txRepository
            .Setup(x => x.HasPendingTransactionAsync("ABC-123", It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        var supplierRepository = new Mock<ISupplierRepository>();
        supplierRepository
            .SetupSequence(x => x.GetByNameAsync("ABC", It.IsAny<CancellationToken>()))
            .ReturnsAsync((Supplier?)null)
            .ReturnsAsync(SupplierWithId(51, "ABC"));
        supplierRepository
            .Setup(x => x.AddAsync(It.IsAny<Supplier>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var materialRepository = new Mock<IMaterialRepository>();
        materialRepository
            .Setup(x => x.GetByNameAsync("Steel", It.IsAny<CancellationToken>()))
            .ReturnsAsync(MaterialWithId(52, "Steel", "General"));

        WeighTransaction? createdTransaction = null;
        txRepository
            .Setup(x => x.AddAsync(It.IsAny<WeighTransaction>(), It.IsAny<CancellationToken>()))
            .Callback<WeighTransaction, CancellationToken>((entity, _) => createdTransaction = entity)
            .Returns(Task.CompletedTask);

        var unitOfWork = new Mock<IUnitOfWork>();
        unitOfWork
            .SetupSequence(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("IX_Suppliers_Name"))
            .ReturnsAsync(1);
        unitOfWork
            .Setup(x => x.ExecuteInTransactionAsync(
                It.IsAny<Func<CancellationToken, Task>>(),
                It.IsAny<CancellationToken>()))
            .Returns<Func<CancellationToken, Task>, CancellationToken>(async (operation, cancellationToken) =>
            {
                await operation(cancellationToken);
                await unitOfWork.Object.SaveChangesAsync(cancellationToken);
            });

        var databaseFailureClassifier = new Mock<IDatabaseFailureClassifier>();
        databaseFailureClassifier
            .Setup(x => x.Classify(It.IsAny<Exception>()))
            .Returns(DatabaseFailureKind.DuplicateSupplierName);

        var service = CreateService(
            txRepository.Object,
            supplierRepository.Object,
            materialRepository.Object,
            Mock.Of<ICompanyProfileRepository>(),
            CreateIndicatorSettingRepository(),
            Mock.Of<IServiceToggleRepository>(),
            Mock.Of<IIndicatorReader>(),
            Mock.Of<IWeightStabilityPolicy>(),
            Mock.Of<IPrintService>(),
            Mock.Of<IExceptionLogger>(),
            unitOfWork.Object,
            databaseFailureClassifier.Object);

        var result = await service.CreateFirstWeightAsync(new CreateFirstWeightCommand
        {
            TransactionNumber = "26-00005",
            VehicleNumber = "ABC-123",
            DirectionType = DirectionType.GR,
            SupplierName = "ABC",
            MaterialName = "Steel",
            ManualWeight = 1000m,
            IsManualEntry = true,
            CaptureSnapshots = false,
            PrintMode = TicketPrintMode.Split
        });

        result.IsSuccess.Should().BeTrue();
        createdTransaction.Should().NotBeNull();
        createdTransaction!.SupplierId.Should().Be(51);
        createdTransaction.MaterialId.Should().Be(52);
        unitOfWork.Verify(x => x.ClearChanges(), Times.Once);
        unitOfWork.Verify(x => x.ExecuteInTransactionAsync(
            It.IsAny<Func<CancellationToken, Task>>(),
            It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Fact]
    public async Task CreateFirstWeightAsync_WithZeroManualWeight_IsRejectedBeforePersistence()
    {
        var transactionRepository = new Mock<IWeighTransactionRepository>();
        transactionRepository
            .Setup(x => x.HasPendingTransactionAsync("ABC-123", It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        var unitOfWork = new Mock<IUnitOfWork>();
        var service = CreateService(
            transactionRepository.Object,
            Mock.Of<ISupplierRepository>(),
            Mock.Of<IMaterialRepository>(),
            Mock.Of<ICompanyProfileRepository>(),
            CreateIndicatorSettingRepository(),
            Mock.Of<IServiceToggleRepository>(),
            Mock.Of<IIndicatorReader>(),
            Mock.Of<IWeightStabilityPolicy>(),
            Mock.Of<IPrintService>(),
            Mock.Of<IExceptionLogger>(),
            unitOfWork.Object);

        var result = await service.CreateFirstWeightAsync(new CreateFirstWeightCommand
        {
            TransactionNumber = "26-00006",
            VehicleNumber = "ABC-123",
            DirectionType = DirectionType.GR,
            SupplierName = "Supplier",
            MaterialName = "Material",
            ManualWeight = 0m,
            IsManualEntry = true,
            PrintMode = TicketPrintMode.Split
        });

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Be("Weight must be greater than zero.");
        unitOfWork.Verify(x => x.ExecuteInTransactionAsync(
            It.IsAny<Func<CancellationToken, Task>>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task CreateFirstWeightAsync_WithStableZeroIndicatorReading_IsRejectedBeforePersistence()
    {
        var transactionRepository = new Mock<IWeighTransactionRepository>();
        transactionRepository
            .Setup(x => x.HasPendingTransactionAsync("ABC-123", It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        var indicatorReader = new Mock<IIndicatorReader>();
        indicatorReader
            .Setup(x => x.GetCurrentReadingAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new IndicatorReading
            {
                Weight = 0m,
                DisplayWeight = "0",
                IsStable = true,
                IsOnline = true,
                HealthStatus = IndicatorHealthStatus.Online,
                ReceivedAtUtc = DateTime.UtcNow
            });

        var unitOfWork = new Mock<IUnitOfWork>();
        var service = CreateService(
            transactionRepository.Object,
            Mock.Of<ISupplierRepository>(),
            Mock.Of<IMaterialRepository>(),
            Mock.Of<ICompanyProfileRepository>(),
            CreateIndicatorSettingRepository(),
            Mock.Of<IServiceToggleRepository>(),
            indicatorReader.Object,
            Mock.Of<IWeightStabilityPolicy>(),
            Mock.Of<IPrintService>(),
            Mock.Of<IExceptionLogger>(),
            unitOfWork.Object);

        var result = await service.CreateFirstWeightAsync(new CreateFirstWeightCommand
        {
            TransactionNumber = "26-00007",
            VehicleNumber = "ABC-123",
            DirectionType = DirectionType.GR,
            SupplierName = "Supplier",
            MaterialName = "Material",
            IsManualEntry = false,
            PrintMode = TicketPrintMode.Split
        });

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Be("Indicator weight must be greater than zero.");
        unitOfWork.Verify(x => x.ExecuteInTransactionAsync(
            It.IsAny<Func<CancellationToken, Task>>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task CompleteSecondWeightAsync_WithPositiveBagCount_StoresBagSnapshotAtomically()
    {
        var pending = PendingTransactionWithId(10, "26-00008", purchaseOrderNumber: null, bagCount: null);
        var activeBag = Bag.Create("BAG001", "Standard Bag", 100m, isActive: true);
        SetId(activeBag, 3);

        WeighTransactionBagDetail? capturedDetail = null;

        var transactionRepository = new Mock<IWeighTransactionRepository>();
        transactionRepository
            .Setup(x => x.GetByTransactionNumberAsync("26-00008", It.IsAny<CancellationToken>()))
            .ReturnsAsync(pending);

        var bagDetailRepository = new Mock<IWeighTransactionBagDetailRepository>();
        bagDetailRepository
            .Setup(x => x.ExistsForTransactionAsync(10, It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        bagDetailRepository
            .Setup(x => x.AddAsync(It.IsAny<WeighTransactionBagDetail>(), It.IsAny<CancellationToken>()))
            .Callback<WeighTransactionBagDetail, CancellationToken>((detail, _) => capturedDetail = detail)
            .Returns(Task.CompletedTask);

        var bagRepository = new Mock<IBagRepository>();
        bagRepository
            .Setup(x => x.GetActiveAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(activeBag);

        var service = CreateService(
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
            bagDetailRepository: bagDetailRepository.Object,
            bagRepository: bagRepository.Object);

        var result = await service.CompleteSecondWeightAsync(new CompleteSecondWeightCommand
        {
            TransactionNumber = "26-00008",
            VehicleNumber = "WP CA-1234",
            ManualWeight = 4200m,
            IsManualEntry = true,
            PurchaseOrderNumber = "PO00012",
            BagCount = 3,
            PrintFinalTicket = false,
            CaptureSnapshots = false
        });

        result.IsSuccess.Should().BeTrue();
        pending.Status.Should().Be(TransactionStatus.Completed);
        pending.NetWeight.Should().Be(10300m);
        pending.PurchaseOrderNumber.Should().Be("PO00012");
        pending.BagCount.Should().Be(3);

        capturedDetail.Should().NotBeNull();
        capturedDetail!.WeighTransactionId.Should().Be(10);
        capturedDetail.BagId.Should().Be(3);
        capturedDetail.BagCount.Should().Be(3);
        capturedDetail.BagUnitWeightGrams.Should().Be(100m);
        capturedDetail.BagDeductionKilograms.Should().Be(0.3m);
        capturedDetail.ScaleNetWeightKilograms.Should().Be(10300m);
        capturedDetail.FinalNetWeightKilograms.Should().Be(10299.7m);
    }

    [Fact]
    public async Task CompleteSecondWeightAsync_WithPositiveBagCountAndNoActiveBag_BlocksSaveBeforeCompletion()
    {
        var pending = PendingTransactionWithId(11, "26-00009", purchaseOrderNumber: null, bagCount: null);

        var transactionRepository = new Mock<IWeighTransactionRepository>();
        transactionRepository
            .Setup(x => x.GetByTransactionNumberAsync("26-00009", It.IsAny<CancellationToken>()))
            .ReturnsAsync(pending);

        var bagDetailRepository = new Mock<IWeighTransactionBagDetailRepository>();
        bagDetailRepository
            .Setup(x => x.ExistsForTransactionAsync(11, It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        var bagRepository = new Mock<IBagRepository>();
        bagRepository
            .Setup(x => x.GetActiveAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync((Bag?)null);

        var service = CreateService(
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
            bagDetailRepository: bagDetailRepository.Object,
            bagRepository: bagRepository.Object);

        var result = await service.CompleteSecondWeightAsync(new CompleteSecondWeightCommand
        {
            TransactionNumber = "26-00009",
            VehicleNumber = "WP CA-1234",
            ManualWeight = 4200m,
            IsManualEntry = true,
            PurchaseOrderNumber = "PO00013",
            BagCount = 1,
            PrintFinalTicket = false,
            CaptureSnapshots = false
        });

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Be("Select an active Bag Type for this legacy Bag Count before final save.");
        pending.Status.Should().Be(TransactionStatus.Pending);
        pending.SecondWeight.Should().BeNull();
        pending.NetWeight.Should().BeNull();
        bagDetailRepository.Verify(x => x.AddAsync(It.IsAny<WeighTransactionBagDetail>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task CompleteSecondWeightAsync_WithFirstWeightCommercialDetails_PreservesLockedValues()
    {
        var pending = PendingTransactionWithId(12, "26-00010", " PO-LOCKED ", 0);
        var transactionRepository = new Mock<IWeighTransactionRepository>();
        transactionRepository
            .Setup(x => x.GetByIdAsync(12, It.IsAny<CancellationToken>()))
            .ReturnsAsync(pending);
        transactionRepository
            .Setup(x => x.GetByTransactionNumberAsync("26-00010", It.IsAny<CancellationToken>()))
            .ReturnsAsync(pending);
        var bagDetailRepository = new Mock<IWeighTransactionBagDetailRepository>();
        bagDetailRepository
            .Setup(x => x.ExistsForTransactionAsync(12, It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        bagDetailRepository
            .Setup(x => x.AddAsync(It.IsAny<WeighTransactionBagDetail>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var service = CreateService(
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
            bagDetailRepository: bagDetailRepository.Object);

        var result = await service.CompleteSecondWeightAsync(new CompleteSecondWeightCommand
        {
            TransactionId = 12,
            TransactionNumber = "26-00010",
            VehicleNumber = "WP CA-1234",
            ManualWeight = 4200m,
            IsManualEntry = true,
            PurchaseOrderNumber = null,
            BagCount = null,
            PrintFinalTicket = false,
            CaptureSnapshots = false
        });

        result.IsSuccess.Should().BeTrue();
        pending.PurchaseOrderNumber.Should().Be("PO-LOCKED");
        pending.BagCount.Should().Be(0);
        pending.Status.Should().Be(TransactionStatus.Completed);
        transactionRepository.Verify(x => x.GetByIdAsync(12, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData("PO001", 20, "PO001", 20, "PO001", 20)]
    [InlineData("PO001", null, "PO001", 20, "PO001", 20)]
    [InlineData(null, 20, "PO002", 20, "PO002", 20)]
    [InlineData(null, null, "PO002", 20, "PO002", 20)]
    public async Task CompleteSecondWeightAsync_ForAllCommercialDetailOrigins_PersistsResolvedValuesAndQueuesFinalSnapshot(
        string? firstWeightPo,
        int? firstWeightBagCount,
        string submittedPo,
        int submittedBagCount,
        string expectedPo,
        int expectedBagCount)
    {
        var pending = PendingTransactionWithId(17, "26-00015", firstWeightPo, firstWeightBagCount);
        var activeBag = Bag.Create("BAG001", "Standard Bag", 100m, isActive: true);
        SetId(activeBag, 3);

        WeighTransactionBagDetail? capturedDetail = null;
        WeighTransaction? capturedOutboxTransaction = null;
        WeighTransactionBagDetail? capturedOutboxDetail = null;

        var transactionRepository = new Mock<IWeighTransactionRepository>();
        transactionRepository
            .Setup(x => x.GetByIdAsync(17, It.IsAny<CancellationToken>()))
            .ReturnsAsync(pending);
        transactionRepository
            .Setup(x => x.GetByTransactionNumberAsync("26-00015", It.IsAny<CancellationToken>()))
            .ReturnsAsync(pending);

        var bagDetailRepository = new Mock<IWeighTransactionBagDetailRepository>();
        bagDetailRepository
            .Setup(x => x.ExistsForTransactionAsync(17, It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        bagDetailRepository
            .Setup(x => x.AddAsync(It.IsAny<WeighTransactionBagDetail>(), It.IsAny<CancellationToken>()))
            .Callback<WeighTransactionBagDetail, CancellationToken>((detail, _) => capturedDetail = detail)
            .Returns(Task.CompletedTask);

        var bagRepository = new Mock<IBagRepository>();
        bagRepository
            .Setup(x => x.GetActiveAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(activeBag);

        var erpOutboxService = new Mock<IErpOutboxService>();
        erpOutboxService
            .Setup(x => x.QueueCompletedTransactionAsync(
                It.IsAny<WeighTransaction>(),
                It.IsAny<WeighTransactionBagDetail>(),
                It.IsAny<CancellationToken>()))
            .Callback<WeighTransaction, WeighTransactionBagDetail, CancellationToken>((transaction, detail, _) =>
            {
                capturedOutboxTransaction = transaction;
                capturedOutboxDetail = detail;
            })
            .ReturnsAsync(true);

        var service = CreateService(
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
            bagDetailRepository: bagDetailRepository.Object,
            bagRepository: bagRepository.Object,
            erpOutboxService: erpOutboxService.Object);

        var result = await service.CompleteSecondWeightAsync(new CompleteSecondWeightCommand
        {
            TransactionId = 17,
            TransactionNumber = "26-00015",
            VehicleNumber = "WP CA-1234",
            ManualWeight = 4200m,
            IsManualEntry = true,
            PurchaseOrderNumber = submittedPo,
            BagCount = submittedBagCount,
            PrintFinalTicket = false,
            CaptureSnapshots = false
        });

        result.IsSuccess.Should().BeTrue();
        pending.PurchaseOrderNumber.Should().Be(expectedPo);
        pending.BagCount.Should().Be(expectedBagCount);
        pending.Status.Should().Be(TransactionStatus.Completed);

        capturedDetail.Should().NotBeNull();
        capturedDetail!.BagCount.Should().Be(expectedBagCount);
        capturedDetail.BagDeductionKilograms.Should().Be(2m);
        capturedDetail.ScaleNetWeightKilograms.Should().Be(10300m);
        capturedDetail.FinalNetWeightKilograms.Should().Be(10298m);

        capturedOutboxTransaction.Should().BeSameAs(pending);
        capturedOutboxTransaction!.PurchaseOrderNumber.Should().Be(expectedPo);
        capturedOutboxTransaction.BagCount.Should().Be(expectedBagCount);
        capturedOutboxDetail.Should().BeSameAs(capturedDetail);
        capturedOutboxDetail!.FinalNetWeightKilograms.Should().Be(10298m);
    }

    [Fact]
    public async Task CompleteSecondWeightAsync_AddsSecondBagAndQualityInsideCompletion()
    {
        var pending = PendingTransactionWithId(30, "26-00030", "PO-LOCKED", 100);
        var firstBag = Bag.Create("JUTE", "Jute", 100m, isActive: true);
        var secondBag = Bag.Create("POLY", "Poly", 200m, isActive: true);
        SetId(firstBag, 1);
        SetId(secondBag, 2);
        pending.AddBagLine(WeighTransactionBagLine.Create(30, firstBag, 100, true));

        var transactionRepository = new Mock<IWeighTransactionRepository>();
        transactionRepository.Setup(x => x.GetByIdAsync(30, It.IsAny<CancellationToken>()))
            .ReturnsAsync(pending);
        transactionRepository.Setup(x => x.GetByTransactionNumberAsync("26-00030", It.IsAny<CancellationToken>()))
            .ReturnsAsync(pending);
        var bagRepository = new Mock<IBagRepository>();
        bagRepository.Setup(x => x.GetByIdAsync(2,It.IsAny<CancellationToken>()))
            .ReturnsAsync(secondBag);
        var bagDetailRepository = new Mock<IWeighTransactionBagDetailRepository>();
        bagDetailRepository.Setup(x => x.ExistsForTransactionAsync(30, It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        WeighTransactionBagDetail? savedDetail = null;
        bagDetailRepository.Setup(x => x.AddAsync(It.IsAny<WeighTransactionBagDetail>(), It.IsAny<CancellationToken>()))
            .Callback<WeighTransactionBagDetail, CancellationToken>((detail, _) => savedDetail = detail)
            .Returns(Task.CompletedTask);

        var service = CreateService(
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
            bagDetailRepository: bagDetailRepository.Object,
            bagRepository: bagRepository.Object);

        var result = await service.CompleteSecondWeightAsync(new CompleteSecondWeightCommand
        {
            TransactionId = 30,
            TransactionNumber = "26-00030",
            VehicleNumber = "WP CA-1234",
            ManualWeight = 13500m,
            IsManualEntry = true,
            PurchaseOrderNumber = "PO-LOCKED",
            BagLines = new[] { new BagLineInputDto(2, 50) },
            QualityDeductionMode = QualityDeductionMode.Percentage,
            QualityDeductionPercentage = 2m,
            PrintFinalTicket = false,
            CaptureSnapshots = false
        });

        result.IsSuccess.Should().BeTrue(result.Error);
        pending.Status.Should().Be(TransactionStatus.Completed);
        transactionRepository.Verify(x => x.GetByIdAsync(30, It.IsAny<CancellationToken>()), Times.AtLeastOnce);
        pending.BagLines.Should().HaveCount(2);
        pending.BagLines.Single(x => x.BagId == 1).IsFirstWeightLine.Should().BeTrue();
        savedDetail!.BagDeductionKilograms.Should().Be(20m);
        savedDetail.QualityDeductionKilograms.Should().Be(19.6m);
        savedDetail.FinalNetWeightKilograms.Should().Be(960.4m);
    }

    [Theory]
    [InlineData(null, 0, null, 0, "PO Number is required to complete this transaction.")]
    public async Task CompleteSecondWeightAsync_WhenRequiredSecondWeightCommercialDetailIsMissing_RejectsCompletion(
        string? firstWeightPo,
        int? firstWeightBagCount,
        string? submittedPo,
        int? submittedBagCount,
        string expectedError)
    {
        var pending = PendingTransactionWithId(13, "26-00011", firstWeightPo, firstWeightBagCount);
        var transactionRepository = new Mock<IWeighTransactionRepository>();
        transactionRepository
            .Setup(x => x.GetByIdAsync(13, It.IsAny<CancellationToken>()))
            .ReturnsAsync(pending);
        transactionRepository
            .Setup(x => x.GetByTransactionNumberAsync("26-00011", It.IsAny<CancellationToken>()))
            .ReturnsAsync(pending);
        var bagDetailRepository = new Mock<IWeighTransactionBagDetailRepository>();
        bagDetailRepository
            .Setup(x => x.ExistsForTransactionAsync(13, It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        var service = CreateService(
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
            bagDetailRepository: bagDetailRepository.Object);

        var result = await service.CompleteSecondWeightAsync(new CompleteSecondWeightCommand
        {
            TransactionId = 13,
            TransactionNumber = "26-00011",
            VehicleNumber = "WP CA-1234",
            ManualWeight = 4200m,
            IsManualEntry = true,
            PurchaseOrderNumber = submittedPo,
            BagCount = submittedBagCount,
            PrintFinalTicket = false,
            CaptureSnapshots = false
        });

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Be(expectedError);
        pending.Status.Should().Be(TransactionStatus.Pending);
        bagDetailRepository.Verify(
            x => x.AddAsync(It.IsAny<WeighTransactionBagDetail>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task CompleteSecondWeightAsync_WhenPersistedTransactionIsNoLongerPending_RejectsById()
    {
        var cancelled = PendingTransactionWithId(14, "26-00012", "PO-123", 0);
        cancelled.Cancel("Cancelled before completion");
        var transactionRepository = new Mock<IWeighTransactionRepository>();
        transactionRepository
            .Setup(x => x.GetByIdAsync(14, It.IsAny<CancellationToken>()))
            .ReturnsAsync(cancelled);
        transactionRepository
            .Setup(x => x.GetByTransactionNumberAsync("26-00012", It.IsAny<CancellationToken>()))
            .ReturnsAsync(cancelled);
        var service = CreateService(
            transactionRepository.Object,
            SupplierRepositoryWithId(1, "Supplier One"),
            MaterialRepositoryWithId(2, "Cinnamon"),
            Mock.Of<ICompanyProfileRepository>(),
            CreateIndicatorSettingRepository(),
            Mock.Of<IServiceToggleRepository>(),
            Mock.Of<IIndicatorReader>(),
            Mock.Of<IWeightStabilityPolicy>(),
            Mock.Of<IPrintService>(),
            Mock.Of<IExceptionLogger>());

        var result = await service.CompleteSecondWeightAsync(new CompleteSecondWeightCommand
        {
            TransactionId = 14,
            TransactionNumber = "26-00012",
            VehicleNumber = "WP CA-1234",
            ManualWeight = 4200m,
            IsManualEntry = true,
            PurchaseOrderNumber = "PO-123",
            BagCount = 0,
            PrintFinalTicket = false,
            CaptureSnapshots = false
        });

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Be("This transaction can no longer be completed. Please refresh.");
        cancelled.Status.Should().Be(TransactionStatus.Cancelled);
    }

    [Fact]
    public async Task CompleteSecondWeightAsync_WhenLockedFirstWeightValueIsChanged_RejectsManipulation()
    {
        var pending = PendingTransactionWithId(15, "26-00013", "PO-LOCKED", 4);
        var transactionRepository = new Mock<IWeighTransactionRepository>();
        transactionRepository
            .Setup(x => x.GetByIdAsync(15, It.IsAny<CancellationToken>()))
            .ReturnsAsync(pending);
        transactionRepository
            .Setup(x => x.GetByTransactionNumberAsync("26-00013", It.IsAny<CancellationToken>()))
            .ReturnsAsync(pending);
        var bagDetailRepository = new Mock<IWeighTransactionBagDetailRepository>();
        bagDetailRepository
            .Setup(x => x.ExistsForTransactionAsync(15, It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        var service = CreateService(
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
            bagDetailRepository: bagDetailRepository.Object);

        var result = await service.CompleteSecondWeightAsync(new CompleteSecondWeightCommand
        {
            TransactionId = 15,
            TransactionNumber = "26-00013",
            VehicleNumber = "WP CA-1234",
            ManualWeight = 4200m,
            IsManualEntry = true,
            PurchaseOrderNumber = "PO-CHANGED",
            BagCount = 4,
            PrintFinalTicket = false,
            CaptureSnapshots = false
        });

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Be("The PO Number entered during First Weight cannot be changed.");
        pending.PurchaseOrderNumber.Should().Be("PO-LOCKED");
        pending.Status.Should().Be(TransactionStatus.Pending);
    }

    [Fact]
    public async Task CompleteSecondWeightAsync_WhenLockedFirstWeightBagCountIsChanged_RejectsManipulation()
    {
        var pending = PendingTransactionWithId(18, "26-00016", "PO-LOCKED", 4);
        var transactionRepository = new Mock<IWeighTransactionRepository>();
        transactionRepository
            .Setup(x => x.GetByIdAsync(18, It.IsAny<CancellationToken>()))
            .ReturnsAsync(pending);
        transactionRepository
            .Setup(x => x.GetByTransactionNumberAsync("26-00016", It.IsAny<CancellationToken>()))
            .ReturnsAsync(pending);
        var bagDetailRepository = new Mock<IWeighTransactionBagDetailRepository>();
        bagDetailRepository
            .Setup(x => x.ExistsForTransactionAsync(18, It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        var service = CreateService(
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
            bagDetailRepository: bagDetailRepository.Object);

        var result = await service.CompleteSecondWeightAsync(new CompleteSecondWeightCommand
        {
            TransactionId = 18,
            TransactionNumber = "26-00016",
            VehicleNumber = "WP CA-1234",
            ManualWeight = 4200m,
            IsManualEntry = true,
            PurchaseOrderNumber = "PO-LOCKED",
            BagCount = 5,
            PrintFinalTicket = false,
            CaptureSnapshots = false
        });

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Be("The Bag Count entered during First Weight cannot be changed.");
        pending.BagCount.Should().Be(4);
        pending.Status.Should().Be(TransactionStatus.Pending);
    }

    [Fact]
    public async Task CompleteSecondWeightAsync_WhenCompletionSucceeds_QueuesOutboxExactlyOnceInsideCompletionTransaction()
    {
        var pending = PendingTransactionWithId(16, "26-00014", null, 0);
        var transactionRepository = new Mock<IWeighTransactionRepository>();
        transactionRepository
            .Setup(x => x.GetByIdAsync(16, It.IsAny<CancellationToken>()))
            .ReturnsAsync(pending);
        transactionRepository
            .Setup(x => x.GetByTransactionNumberAsync("26-00014", It.IsAny<CancellationToken>()))
            .ReturnsAsync(pending);
        var bagDetailRepository = new Mock<IWeighTransactionBagDetailRepository>();
        bagDetailRepository
            .Setup(x => x.ExistsForTransactionAsync(16, It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        bagDetailRepository
            .Setup(x => x.AddAsync(It.IsAny<WeighTransactionBagDetail>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        var erpOutboxService = new Mock<IErpOutboxService>();
        erpOutboxService
            .Setup(x => x.QueueCompletedTransactionAsync(
                pending,
                It.IsAny<WeighTransactionBagDetail>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        var service = CreateService(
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
            bagDetailRepository: bagDetailRepository.Object,
            erpOutboxService: erpOutboxService.Object);

        var result = await service.CompleteSecondWeightAsync(new CompleteSecondWeightCommand
        {
            TransactionId = 16,
            TransactionNumber = "26-00014",
            VehicleNumber = "WP CA-1234",
            ManualWeight = 4200m,
            IsManualEntry = true,
            PurchaseOrderNumber = "PO-ERP",
            BagCount = 0,
            PrintFinalTicket = false,
            CaptureSnapshots = false
        });

        result.IsSuccess.Should().BeTrue();
        pending.Status.Should().Be(TransactionStatus.Completed);
        erpOutboxService.Verify(x => x.QueueCompletedTransactionAsync(
            pending,
            It.IsAny<WeighTransactionBagDetail>(),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task GetPendingForSecondWeightAsync_WhenPending_LoadsCurrentTransactionById()
    {
        var pending = PendingTransactionWithId(42, "26-00042", null, null);
        var transactionRepository = new Mock<IWeighTransactionRepository>();
        transactionRepository
            .Setup(x => x.GetByIdReadOnlyAsync(42, It.IsAny<CancellationToken>()))
            .ReturnsAsync(pending);
        var supplierRepository = new Mock<ISupplierRepository>();
        supplierRepository.Setup(x => x.GetByIdAsync(pending.SupplierId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(SupplierWithId(pending.SupplierId, "Supplier"));
        var materialRepository = new Mock<IMaterialRepository>();
        materialRepository.Setup(x => x.GetByIdAsync(pending.MaterialId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(MaterialWithId(pending.MaterialId, "Material", "General"));
        var service = CreateService(
            transactionRepository.Object,
            supplierRepository.Object,
            materialRepository.Object,
            Mock.Of<ICompanyProfileRepository>(),
            Mock.Of<IIndicatorSettingRepository>(),
            Mock.Of<IServiceToggleRepository>(),
            Mock.Of<IIndicatorReader>(),
            Mock.Of<IWeightStabilityPolicy>(),
            Mock.Of<IPrintService>(),
            Mock.Of<IExceptionLogger>());

        var result = await service.GetPendingForSecondWeightAsync(42);

        result.IsSuccess.Should().BeTrue();
        result.Value!.Id.Should().Be(42);
        transactionRepository.Verify(
            x => x.GetByIdReadOnlyAsync(42, It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Theory]
    [InlineData(" PO001 ", 20, "PO001", 20, true, true)]
    [InlineData(" PO001 ", null, "PO001", null, true, false)]
    [InlineData(null, 20, null, 20, false, true)]
    [InlineData(null, null, null, null, false, false)]
    public async Task GetPendingForSecondWeightAsync_MapsPersistedCommercialDetailsForAllFourCases(
        string? persistedPo,
        int? persistedBagCount,
        string? expectedPo,
        int? expectedBagCount,
        bool expectedPoLocked,
        bool expectedBagLocked)
    {
        var pending = PendingTransactionWithId(44, "26-00044", persistedPo, persistedBagCount);
        var transactionRepository = new Mock<IWeighTransactionRepository>();
        transactionRepository
            .Setup(x => x.GetByIdReadOnlyAsync(44, It.IsAny<CancellationToken>()))
            .ReturnsAsync(pending);
        var service = CreateService(
            transactionRepository.Object,
            SupplierRepositoryWithId(1, "Supplier"),
            MaterialRepositoryWithId(2, "Material"),
            Mock.Of<ICompanyProfileRepository>(),
            Mock.Of<IIndicatorSettingRepository>(),
            Mock.Of<IServiceToggleRepository>(),
            Mock.Of<IIndicatorReader>(),
            Mock.Of<IWeightStabilityPolicy>(),
            Mock.Of<IPrintService>(),
            Mock.Of<IExceptionLogger>());

        var result = await service.GetPendingForSecondWeightAsync(44);

        result.IsSuccess.Should().BeTrue();
        result.Value!.PurchaseOrderNumber.Should().Be(expectedPo);
        result.Value.BagCount.Should().Be(expectedBagCount);
        result.Value.IsPurchaseOrderNumberLocked.Should().Be(expectedPoLocked);
        result.Value.IsBagCountLocked.Should().Be(expectedBagLocked);
    }

    [Fact]
    public async Task GetPendingForSecondWeightAsync_WhenRowIsNoLongerPending_RejectsStaleSelection()
    {
        var cancelled = PendingTransactionWithId(43, "26-00043", null, null);
        cancelled.Cancel("Cancelled before double-click completed");
        var transactionRepository = new Mock<IWeighTransactionRepository>();
        transactionRepository
            .Setup(x => x.GetByIdReadOnlyAsync(43, It.IsAny<CancellationToken>()))
            .ReturnsAsync(cancelled);
        var service = CreateService(
            transactionRepository.Object,
            Mock.Of<ISupplierRepository>(),
            Mock.Of<IMaterialRepository>(),
            Mock.Of<ICompanyProfileRepository>(),
            Mock.Of<IIndicatorSettingRepository>(),
            Mock.Of<IServiceToggleRepository>(),
            Mock.Of<IIndicatorReader>(),
            Mock.Of<IWeightStabilityPolicy>(),
            Mock.Of<IPrintService>(),
            Mock.Of<IExceptionLogger>());

        var result = await service.GetPendingForSecondWeightAsync(43);

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Be("This transaction is no longer pending.");
    }

    [Theory]
    [InlineData(4, false)]
    [InlineData(3, false)]
    [InlineData(2, true)]
    [InlineData(1, true)]
    [InlineData(-1, true)]
    public async Task CancelTransactionAsync_EnforcesAdminOrAboveInTheApplicationLayer(int roleId, bool allowed)
    {
        var pending = PendingTransactionWithId(60, "26-00060", "PO-60", 0);
        var transactionRepository = new Mock<IWeighTransactionRepository>();
        transactionRepository
            .Setup(x => x.GetByTransactionNumberAsync("26-00060", It.IsAny<CancellationToken>()))
            .ReturnsAsync(pending);
        var service = CreateService(
            transactionRepository.Object,
            Mock.Of<ISupplierRepository>(),
            Mock.Of<IMaterialRepository>(),
            Mock.Of<ICompanyProfileRepository>(),
            Mock.Of<IIndicatorSettingRepository>(),
            Mock.Of<IServiceToggleRepository>(),
            Mock.Of<IIndicatorReader>(),
            Mock.Of<IWeightStabilityPolicy>(),
            Mock.Of<IPrintService>(),
            Mock.Of<IExceptionLogger>(),
            currentUserRoleId: roleId);

        var result = await service.CancelTransactionAsync(new CancelTransactionCommand
        {
            TransactionNumber = "26-00060",
            Reason = "Cancelled by test"
        });

        result.IsSuccess.Should().Be(allowed);
        if (allowed)
        {
            pending.Status.Should().Be(TransactionStatus.Cancelled);
        }
        else
        {
            result.Error.Should().Be("Only Admin or Super Admin users can perform this action.");
            pending.Status.Should().Be(TransactionStatus.Pending);
            transactionRepository.Verify(
                x => x.GetByTransactionNumberAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()),
                Times.Never);
        }
    }

    [Fact]
    public async Task AppendRemarkAsync_AllowsPendingTransactionButRejectsCompletedOne()
    {
        var pending = PendingTransactionWithId(61, "26-00061", "PO-61", 0);
        var completed = PendingTransactionWithId(62, "26-00062", "PO-62", 0);
        completed.CompleteSecondWeight(4200m, 1, null, new DateTime(2026, 7, 22, 10, 30, 0));
        var transactionRepository = new Mock<IWeighTransactionRepository>();
        transactionRepository
            .Setup(x => x.GetByTransactionNumberAsync("26-00061", It.IsAny<CancellationToken>()))
            .ReturnsAsync(pending);
        transactionRepository
            .Setup(x => x.GetByTransactionNumberAsync("26-00062", It.IsAny<CancellationToken>()))
            .ReturnsAsync(completed);
        var service = CreateService(
            transactionRepository.Object,
            Mock.Of<ISupplierRepository>(),
            Mock.Of<IMaterialRepository>(),
            Mock.Of<ICompanyProfileRepository>(),
            Mock.Of<IIndicatorSettingRepository>(),
            Mock.Of<IServiceToggleRepository>(),
            Mock.Of<IIndicatorReader>(),
            Mock.Of<IWeightStabilityPolicy>(),
            Mock.Of<IPrintService>(),
            Mock.Of<IExceptionLogger>(),
            currentUserRoleId: 4);

        var onPending = await service.AppendRemarkAsync(new AppendTransactionRemarkCommand
        {
            TransactionNumber = "26-00061",
            Remark = "Driver waiting"
        });
        var onCompleted = await service.AppendRemarkAsync(new AppendTransactionRemarkCommand
        {
            TransactionNumber = "26-00062",
            Remark = "Late change"
        });

        onPending.IsSuccess.Should().BeTrue(onPending.Error);
        pending.Remarks.Should().Contain(x => x.Text == "Driver waiting");
        onCompleted.IsSuccess.Should().BeFalse();
        onCompleted.Error.Should().Be("Remarks can only be added to a pending transaction.");
        completed.Remarks.Should().NotContain(x => x.Text == "Late change");
    }

    private static (TransactionApplicationService Service, Mock<ITransactionOutputJobService> Jobs) CreateReprintService(
        WeighTransaction transaction,
        int roleId)
    {
        var transactionRepository = new Mock<IWeighTransactionRepository>();
        transactionRepository
            .Setup(x => x.GetByTransactionNumberAsync(transaction.TransactionNumber, It.IsAny<CancellationToken>()))
            .ReturnsAsync(transaction);
        var companyProfiles = new Mock<ICompanyProfileRepository>();
        companyProfiles
            .Setup(x => x.GetAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CompanyProfile("Eco Spices", "Colombo", null, null, null, null));
        var jobs = new Mock<ITransactionOutputJobService>();
        jobs.Setup(x => x.EnqueueTicketPrintAsync(
                It.IsAny<WeighTransaction>(),
                It.IsAny<TicketPrintLayout>(),
                It.IsAny<TicketPrintJobSource>(),
                It.IsAny<int?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success());

        var service = CreateService(
            transactionRepository.Object,
            Mock.Of<ISupplierRepository>(),
            Mock.Of<IMaterialRepository>(),
            companyProfiles.Object,
            Mock.Of<IIndicatorSettingRepository>(),
            Mock.Of<IServiceToggleRepository>(),
            Mock.Of<IIndicatorReader>(),
            Mock.Of<IWeightStabilityPolicy>(),
            Mock.Of<IPrintService>(),
            Mock.Of<IExceptionLogger>(),
            outputJobService: jobs.Object,
            currentUserRoleId: roleId);

        return (service, jobs);
    }

    private static WeighTransaction ReprintTransaction(string number, TicketPrintMode mode, bool completed)
    {
        var transaction = WeighTransaction.CreateFirstWeight(
            number, "WP CA-1234", DirectionType.GR, 1, 2, null, null, null,
            14500m, false, 1, null, mode,
            new DateTime(2026, 7, 22, 9, 30, 0), purchaseOrderNumber: "PO-REPRINT", bagCount: 0);
        if (completed)
            transaction.CompleteSecondWeight(4200m, 1, null, new DateTime(2026, 7, 22, 10, 30, 0));
        return transaction;
    }

    [Theory]
    [InlineData(TicketPrintMode.Full)]
    [InlineData(TicketPrintMode.Split)]
    public async Task ReprintFinalTicketAsync_ForAdmin_IsAlwaysTheFullFinalDuplicate(TicketPrintMode mode)
    {
        var transaction = ReprintTransaction("26-00070", mode, completed: true);
        var (service, jobs) = CreateReprintService(transaction, roleId: 2);

        var result = await service.ReprintFinalTicketAsync("26-00070");

        result.IsSuccess.Should().BeTrue(result.Error);
        jobs.Verify(x => x.EnqueueTicketPrintAsync(
            transaction,
            TicketPrintLayout.FullFinal,
            TicketPrintJobSource.ReprintFinalTicket,
            It.IsAny<int?>(),
            It.IsAny<CancellationToken>()), Times.Once);
        jobs.Verify(x => x.EnqueueTicketPrintAsync(
            It.IsAny<WeighTransaction>(),
            TicketPrintLayout.SplitSecondPass,
            It.IsAny<TicketPrintJobSource>(),
            It.IsAny<int?>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData(TicketPrintMode.Full)]
    [InlineData(TicketPrintMode.Split)]
    public async Task AdminAndOperatorFinalReprint_QueueTheSameLayout(TicketPrintMode mode)
    {
        var adminTransaction = ReprintTransaction("26-00071", mode, completed: true);
        var operatorTransaction = ReprintTransaction("26-00072", mode, completed: true);
        var (adminService, adminJobs) = CreateReprintService(adminTransaction, roleId: 2);
        var (operatorService, operatorJobs) = CreateReprintService(operatorTransaction, roleId: 4);

        await adminService.ReprintFinalTicketAsync("26-00071");
        await operatorService.ReprintDuplicateFullTicketAsync("26-00072");

        adminJobs.Invocations.Single(x => x.Method.Name == nameof(ITransactionOutputJobService.EnqueueTicketPrintAsync))
            .Arguments[1].Should().Be(TicketPrintLayout.FullFinal);
        operatorJobs.Invocations.Single(x => x.Method.Name == nameof(ITransactionOutputJobService.EnqueueTicketPrintAsync))
            .Arguments[1].Should().Be(TicketPrintLayout.FullFinal);
    }

    [Fact]
    public async Task ReprintFinalTicketAsync_WhenPrintingIsDisabledOrTransactionIsPending_QueuesNothing()
    {
        var disabled = ReprintTransaction("26-00073", TicketPrintMode.None, completed: true);
        var pending = ReprintTransaction("26-00074", TicketPrintMode.Split, completed: false);
        var (disabledService, disabledJobs) = CreateReprintService(disabled, roleId: 2);
        var (pendingService, pendingJobs) = CreateReprintService(pending, roleId: 2);

        (await disabledService.ReprintFinalTicketAsync("26-00073")).IsSuccess.Should().BeFalse();
        (await pendingService.ReprintFinalTicketAsync("26-00074")).IsSuccess.Should().BeFalse();

        disabledJobs.VerifyNoOtherCalls();
        pendingJobs.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task ReprintFirstWeightAsync_IsOnlyForSplitTransactionsAndUsesTheFirstPassLayout()
    {
        var split = ReprintTransaction("26-00075", TicketPrintMode.Split, completed: false);
        var full = ReprintTransaction("26-00076", TicketPrintMode.Full, completed: false);
        var (splitService, splitJobs) = CreateReprintService(split, roleId: 2);
        var (fullService, fullJobs) = CreateReprintService(full, roleId: 2);

        (await splitService.ReprintFirstWeightAsync("26-00075")).IsSuccess.Should().BeTrue();
        (await fullService.ReprintFirstWeightAsync("26-00076")).IsSuccess.Should().BeFalse();

        splitJobs.Verify(x => x.EnqueueTicketPrintAsync(
            split,
            TicketPrintLayout.SplitFirstPass,
            TicketPrintJobSource.ReprintFirstWeight,
            It.IsAny<int?>(),
            It.IsAny<CancellationToken>()), Times.Once);
        fullJobs.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Reprint_ReloadsTheTransactionFromTheDatabaseForEveryOperation()
    {
        var transaction = ReprintTransaction("26-00080", TicketPrintMode.Full, completed: true);
        var calls = new List<string>();
        var repository = new Mock<IWeighTransactionRepository>();
        repository
            .Setup(x => x.GetByTransactionNumberAsync("26-00080", It.IsAny<CancellationToken>()))
            .Callback(() => calls.Add("load"))
            .ReturnsAsync(transaction);
        var unitOfWork = new Mock<IUnitOfWork>();
        unitOfWork.Setup(x => x.ClearChanges()).Callback(() => calls.Add("clear"));
        var companyProfiles = new Mock<ICompanyProfileRepository>();
        companyProfiles
            .Setup(x => x.GetAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CompanyProfile("Eco Spices", "Colombo", null, null, null, null));
        var jobs = new Mock<ITransactionOutputJobService>();
        jobs.Setup(x => x.EnqueueTicketPrintAsync(
                It.IsAny<WeighTransaction>(),
                It.IsAny<TicketPrintLayout>(),
                It.IsAny<TicketPrintJobSource>(),
                It.IsAny<int?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success());
        var service = CreateService(
            repository.Object,
            Mock.Of<ISupplierRepository>(),
            Mock.Of<IMaterialRepository>(),
            companyProfiles.Object,
            Mock.Of<IIndicatorSettingRepository>(),
            Mock.Of<IServiceToggleRepository>(),
            Mock.Of<IIndicatorReader>(),
            Mock.Of<IWeightStabilityPolicy>(),
            Mock.Of<IPrintService>(),
            Mock.Of<IExceptionLogger>(),
            unitOfWorkOverride: unitOfWork.Object,
            outputJobService: jobs.Object,
            currentUserRoleId: 4);

        var result = await service.ReprintDuplicateFullTicketAsync("26-00080");

        result.IsSuccess.Should().BeTrue(result.Error);
        calls.Take(2).Should().Equal("clear", "load");
    }

    [Fact]
    public async Task SearchReprintTickets_ReturnsTheJustCompletedTransaction_WithTheLimitAppliedByTheQuery()
    {
        var justCompleted = ReprintTransaction("26-00081", TicketPrintMode.Full, completed: true);
        var repository = new Mock<IWeighTransactionRepository>();
        repository
            .Setup(x => x.SearchRecentAsync(It.IsAny<TruckMate.Application.DTOs.Reports.TransactionReportFilter>(), 50, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { justCompleted });
        var service = CreateServiceForRole(repository.Object, roleId: 4);

        var results = await service.SearchReprintTicketsAsync(null, null, TransactionStatus.Completed, 50);

        results.Should().ContainSingle(x => x.TransactionNumber == "26-00081");
        repository.Verify(
            x => x.SearchRecentAsync(
                It.Is<TruckMate.Application.DTOs.Reports.TransactionReportFilter>(f => f.Status == TransactionStatus.Completed),
                50,
                It.IsAny<CancellationToken>()),
            Times.Once);
        // The whole history is never materialized and then cut down in memory.
        repository.Verify(
            x => x.SearchReportAsync(It.IsAny<TruckMate.Application.DTOs.Reports.TransactionReportFilter>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task CheckVehicleEntryState_ReadsThePendingTransactionFresh()
    {
        var calls = new List<string>();
        var repository = new Mock<IWeighTransactionRepository>();
        repository
            .Setup(x => x.GetPendingByVehicleNumberAsync("WP CA-1234", It.IsAny<CancellationToken>()))
            .Callback(() => calls.Add("load"))
            .ReturnsAsync((WeighTransaction?)null);
        var unitOfWork = new Mock<IUnitOfWork>();
        unitOfWork.Setup(x => x.ClearChanges()).Callback(() => calls.Add("clear"));
        var service = CreateService(
            repository.Object,
            Mock.Of<ISupplierRepository>(),
            Mock.Of<IMaterialRepository>(),
            Mock.Of<ICompanyProfileRepository>(),
            Mock.Of<IIndicatorSettingRepository>(),
            Mock.Of<IServiceToggleRepository>(),
            Mock.Of<IIndicatorReader>(),
            Mock.Of<IWeightStabilityPolicy>(),
            Mock.Of<IPrintService>(),
            Mock.Of<IExceptionLogger>(),
            unitOfWorkOverride: unitOfWork.Object,
            currentUserRoleId: 4);

        var result = await service.CheckVehicleEntryStateAsync("WP CA-1234");

        result.IsSuccess.Should().BeTrue(result.Error);
        calls.Should().Equal("clear", "load");
    }

    private static TransactionApplicationService CreateServiceForRole(
        IWeighTransactionRepository transactionRepository,
        int roleId)
    {
        return CreateService(
            transactionRepository,
            Mock.Of<ISupplierRepository>(),
            Mock.Of<IMaterialRepository>(),
            Mock.Of<ICompanyProfileRepository>(),
            Mock.Of<IIndicatorSettingRepository>(),
            Mock.Of<IServiceToggleRepository>(),
            Mock.Of<IIndicatorReader>(),
            Mock.Of<IWeightStabilityPolicy>(),
            Mock.Of<IPrintService>(),
            Mock.Of<IExceptionLogger>(),
            currentUserRoleId: roleId);
    }

    [Theory]
    [InlineData(3, false)]
    [InlineData(4, true)]
    [InlineData(2, true)]
    [InlineData(1, true)]
    [InlineData(-1, true)]
    public async Task CreateFirstWeightAsync_AuditorIsRefusedInTheApplicationLayer(int roleId, bool guardPasses)
    {
        var repository = new Mock<IWeighTransactionRepository>();
        var service = CreateServiceForRole(repository.Object, roleId);

        // An empty vehicle number is the first validation after the guard, so it distinguishes "guard refused" from "guard passed".
        var result = await service.CreateFirstWeightAsync(new CreateFirstWeightCommand());

        result.IsSuccess.Should().BeFalse();
        if (guardPasses)
            result.Error.Should().Be("Vehicle number is required.");
        else
            result.Error.Should().Be(AccessPolicy.OperationalUserMessage);
        repository.Verify(
            x => x.HasPendingTransactionAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Theory]
    [InlineData(3, false)]
    [InlineData(4, true)]
    [InlineData(2, true)]
    [InlineData(1, true)]
    [InlineData(-1, true)]
    public async Task CompleteSecondWeightAsync_AuditorIsRefusedInTheApplicationLayer(int roleId, bool guardPasses)
    {
        var repository = new Mock<IWeighTransactionRepository>();
        var service = CreateServiceForRole(repository.Object, roleId);

        var result = await service.CompleteSecondWeightAsync(new CompleteSecondWeightCommand { VehicleNumber = "WP AB-1234" });

        result.IsSuccess.Should().BeFalse();
        if (guardPasses)
        {
            result.Error.Should().Be("Pending transaction not found for this vehicle.");
        }
        else
        {
            result.Error.Should().Be(AccessPolicy.OperationalUserMessage);
            repository.Verify(
                x => x.GetPendingByVehicleNumberAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()),
                Times.Never);
        }
    }

    [Fact]
    public async Task AuditorCannotAppendRemarksOrReprintTickets()
    {
        var repository = new Mock<IWeighTransactionRepository>();
        var service = CreateServiceForRole(repository.Object, roleId: 3);

        var remark = await service.AppendRemarkAsync(new AppendTransactionRemarkCommand { TransactionNumber = "26-00001", Remark = "x" });
        var reprint = await service.ReprintDuplicateFullTicketAsync("26-00001");
        var reprintFirst = await service.ReprintFirstWeightAsync("26-00001");

        remark.Error.Should().Be(AccessPolicy.OperationalUserMessage);
        reprint.Error.Should().Be(AccessPolicy.OperationalUserMessage);
        reprintFirst.Error.Should().Be(AccessPolicy.OperationalUserMessage);
        repository.Verify(
            x => x.GetByTransactionNumberAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task PublicEnsureHelpersAndNumberAllocation_AreNotAnAuthorizationBypass()
    {
        var service = CreateServiceForRole(Mock.Of<IWeighTransactionRepository>(), roleId: 3);

        Func<Task> supplier = () => service.EnsureSupplierAsync("ABC Traders");
        Func<Task> material = () => service.EnsureMaterialAsync("Cinnamon");
        Func<Task> transporter = () => service.EnsureTransporterAsync("Fast Haulage");
        Func<Task> number = () => service.GenerateTransactionNumberAsync();

        await supplier.Should().ThrowAsync<UnauthorizedAccessException>();
        await material.Should().ThrowAsync<UnauthorizedAccessException>();
        await transporter.Should().ThrowAsync<UnauthorizedAccessException>();
        await number.Should().ThrowAsync<UnauthorizedAccessException>();
    }

    private static TransactionApplicationService CreateService(
        IWeighTransactionRepository transactionRepository,
        ISupplierRepository supplierRepository,
        IMaterialRepository materialRepository,
        ICompanyProfileRepository companyProfileRepository,
        IIndicatorSettingRepository indicatorSettingRepository,
        IServiceToggleRepository serviceToggleRepository,
        IIndicatorReader indicatorReader,
        IWeightStabilityPolicy stabilityPolicy,
        IPrintService printService,
        IExceptionLogger exceptionLogger,
        IUnitOfWork? unitOfWorkOverride = null,
        IDatabaseFailureClassifier? databaseFailureClassifierOverride = null,
        ITransactionOutputJobService? outputJobService = null,
        IWeighTransactionBagDetailRepository? bagDetailRepository = null,
        IBagRepository? bagRepository = null,
        IMasterDataLookupCache? masterDataCache = null,
        IErpOutboxService? erpOutboxService = null,
        int currentUserRoleId = 1,
        TruckMate.Application.Features.Erp.GatePass.IGatePassSyncService? gatePassSyncService = null)
    {
        var userContext = new Mock<IUserContext>();
        userContext
            .Setup(x => x.GetCurrentUser())
            .Returns(new CurrentUser
            {
                UserId = 1,
                Username = "operator",
                RoleId = currentUserRoleId,
                IsAuthenticated = true
            });

        var unitOfWork = unitOfWorkOverride;
        if (unitOfWork is null)
        {
            var unitOfWorkMock = new Mock<IUnitOfWork>();
            unitOfWorkMock
                .Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
                .ReturnsAsync(1);
            unitOfWorkMock
                .Setup(x => x.ExecuteInTransactionAsync(
                    It.IsAny<Func<CancellationToken, Task>>(),
                    It.IsAny<CancellationToken>()))
                .Returns<Func<CancellationToken, Task>, CancellationToken>(async (operation, cancellationToken) =>
                {
                    await operation(cancellationToken);
                    await unitOfWorkMock.Object.SaveChangesAsync(cancellationToken);
                });
            unitOfWork = unitOfWorkMock.Object;
        }

        return new TransactionApplicationService(
            transactionRepository,
            bagDetailRepository ?? Mock.Of<IWeighTransactionBagDetailRepository>(),
            supplierRepository,
            materialRepository,
            bagRepository ?? Mock.Of<IBagRepository>(),
            Mock.Of<ITransporterRepository>(),
            Mock.Of<IDriverRepository>(),
            Mock.Of<IUserRepository>(),
            Mock.Of<IVehicleRepository>(),
            companyProfileRepository,
            Mock.Of<IPrinterSettingRepository>(),
            indicatorSettingRepository,
            serviceToggleRepository,
            Mock.Of<ICameraSettingRepository>(),
            Mock.Of<IAuditTrailRepository>(),
            Mock.Of<IHardwareLogRepository>(),
            unitOfWork,
            indicatorReader,
            Mock.Of<ICameraService>(),
            Mock.Of<IBarrierController>(),
            Mock.Of<ITrafficLightController>(),
            Mock.Of<IPdfGenerator>(),
            printService,
            Mock.Of<IFileStorage>(),
            Mock.Of<IFilePathProvider>(),
            userContext.Object,
            stabilityPolicy,
            Mock.Of<ITransactionNumberAllocator>(),
            databaseFailureClassifierOverride ?? Mock.Of<IDatabaseFailureClassifier>(),
            Mock.Of<IMobileSyncQueueService>(),
            exceptionLogger,
            outputJobService ?? Mock.Of<ITransactionOutputJobService>(),
            erpOutboxService: erpOutboxService,
            masterDataCache: masterDataCache,
            gatePassSyncService: gatePassSyncService);
    }

    private static IIndicatorSettingRepository CreateIndicatorSettingRepository()
    {
        var repository = new Mock<IIndicatorSettingRepository>();
        repository
            .Setup(x => x.GetActiveAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new IndicatorSetting(
                true,
                IndicatorType.AveryZm510,
                IndicatorCommunicationMode.Network,
                IndicatorProtocolProfile.Zm510Style,
                null,
                null,
                null,
                null,
                null,
                "127.0.0.1",
                3000,
                1000,
                500,
                3000,
                1000,
                0,
                100000,
                false));
        return repository.Object;
    }

    private static Supplier SupplierWithId(int id, string name)
    {
        var supplier = new Supplier(name, null, null);
        SetId(supplier, id);
        return supplier;
    }

    private static Material MaterialWithId(int id, string name, string materialType)
    {
        var material = new Material(name, materialType);
        SetId(material, id);
        return material;
    }

    private static ISupplierRepository SupplierRepositoryWithId(int id, string name)
    {
        var repository = new Mock<ISupplierRepository>();
        repository
            .Setup(x => x.GetByIdAsync(id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(SupplierWithId(id, name));
        return repository.Object;
    }

    private static IMaterialRepository MaterialRepositoryWithId(int id, string name)
    {
        var repository = new Mock<IMaterialRepository>();
        repository
            .Setup(x => x.GetByIdAsync(id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(MaterialWithId(id, name, "General"));
        return repository.Object;
    }

    private static WeighTransaction PendingTransactionWithId(
        long id,
        string transactionNumber,
        string? purchaseOrderNumber,
        int? bagCount)
    {
        var transaction = WeighTransaction.CreateFirstWeight(
            transactionNumber,
            "WP CA-1234",
            DirectionType.GR,
            supplierId: 1,
            materialId: 2,
            transporterId: null,
            driverId: null,
            driverName: null,
            firstWeight: 14500m,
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

    private static void SetId<T>(T entity, int id)
        where T : class
    {
        var property = typeof(T).GetProperty(nameof(Supplier.Id));
        property?.SetValue(entity, id);
    }

    private static void SetLongId<T>(T entity, long id)
        where T : class
    {
        var property = typeof(T).GetProperty(nameof(WeighTransaction.Id));
        property?.SetValue(entity, id);
    }
}
