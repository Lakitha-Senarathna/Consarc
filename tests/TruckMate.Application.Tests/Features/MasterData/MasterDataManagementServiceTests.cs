using FluentAssertions;
using Moq;
using TruckMate.Application.Abstractions.MasterData;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Application.Abstractions.Security;
using TruckMate.Application.Abstractions.System;
using TruckMate.Application.Common;
using TruckMate.Application.Features.MasterData.Services;
using TruckMate.Domain.Entities;

namespace TruckMate.Application.Tests.Features.MasterData;

public sealed class MasterDataManagementServiceTests
{
    private static IUserContext AdminContext()
    {
        var context = new Mock<IUserContext>();
        context.Setup(x => x.GetCurrentUser()).Returns(new CurrentUser
        {
            IsAuthenticated = true,
            UserId = 2,
            Username = "admin",
            RoleId = 2
        });
        return context.Object;
    }

    [Fact]
    public async Task SupplierCreate_WhenSaveSucceeds_RefreshesCacheOnceAfterCommit()
    {
        var repository = new Mock<ISupplierRepository>();
        repository.Setup(x => x.GetByCodeAsync("SUP001", It.IsAny<CancellationToken>()))
            .ReturnsAsync((Supplier?)null);
        repository.Setup(x => x.GetByNameAsync("Supplier", It.IsAny<CancellationToken>()))
            .ReturnsAsync((Supplier?)null);
        var unitOfWork = new Mock<IUnitOfWork>();
        var cache = new Mock<IMasterDataLookupCache>();
        var service = new SupplierManagementService(
            repository.Object,
            unitOfWork.Object,
            Mock.Of<IExceptionLogger>(),
            AdminContext(),
            cache.Object);

        var result = await service.CreateAsync("SUP001", "Supplier", null, null);

        result.IsSuccess.Should().BeTrue();
        unitOfWork.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        cache.Verify(x => x.RefreshSuppliersAsync(CancellationToken.None), Times.Once);
    }

    [Fact]
    public async Task MaterialCreate_WhenSaveFails_DoesNotRefreshCache()
    {
        var repository = new Mock<IMaterialRepository>();
        repository.Setup(x => x.GetByCodeAsync("MAT001", It.IsAny<CancellationToken>()))
            .ReturnsAsync((Material?)null);
        repository.Setup(x => x.GetByNameAsync("Material", It.IsAny<CancellationToken>()))
            .ReturnsAsync((Material?)null);
        var unitOfWork = new Mock<IUnitOfWork>();
        unitOfWork.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("save failed"));
        var cache = new Mock<IMasterDataLookupCache>();
        var service = new MaterialManagementService(
            repository.Object,
            unitOfWork.Object,
            Mock.Of<IExceptionLogger>(),
            AdminContext(),
            cache.Object);

        var result = await service.CreateAsync("MAT001", "Material", "General");

        result.IsSuccess.Should().BeFalse();
        cache.Verify(x => x.RefreshMaterialsAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task SupplierCreate_WhenNormalizedNameExists_ReturnsFriendlyDuplicateWithoutSaving()
    {
        var repository = new Mock<ISupplierRepository>();
        repository
            .Setup(x => x.GetByCodeAsync("SUP001", It.IsAny<CancellationToken>()))
            .ReturnsAsync((Supplier?)null);
        repository
            .Setup(x => x.GetByNameAsync("ABC", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Supplier("ABC", null, null));

        var unitOfWork = new Mock<IUnitOfWork>();
        var service = new SupplierManagementService(
            repository.Object,
            unitOfWork.Object,
            Mock.Of<IExceptionLogger>(),
            AdminContext());

        var result = await service.CreateAsync(" SUP001 ", "  ABC  ", null, null);

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Be("A supplier with this name already exists.");
        repository.Verify(x => x.AddAsync(It.IsAny<Supplier>(), It.IsAny<CancellationToken>()), Times.Never);
        unitOfWork.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task SupplierCreate_WhenSaveFails_ClearsTrackingLogsAndReturnsFriendlyFailure()
    {
        var repository = new Mock<ISupplierRepository>();
        repository
            .Setup(x => x.GetByCodeAsync("SUP001", It.IsAny<CancellationToken>()))
            .ReturnsAsync((Supplier?)null);
        repository
            .Setup(x => x.GetByNameAsync("ABC", It.IsAny<CancellationToken>()))
            .ReturnsAsync((Supplier?)null);

        var failure = new InvalidOperationException("database unavailable");
        var unitOfWork = new Mock<IUnitOfWork>();
        unitOfWork
            .Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(failure);

        var logger = new Mock<IExceptionLogger>();
        var service = new SupplierManagementService(
            repository.Object,
            unitOfWork.Object,
            logger.Object,
            AdminContext());

        var result = await service.CreateAsync("SUP001", "ABC", null, null);

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Be("Supplier could not be created. The error was logged.");
        unitOfWork.Verify(x => x.ClearChanges(), Times.Once);
        logger.Verify(x => x.LogAsync(
            failure,
            "Supplier master-data save failed",
            "CreateAsync",
            It.Is<ExceptionLogContext>(context => context.Properties["SupplierName"] == "ABC"),
            CancellationToken.None), Times.Once);
    }

    [Fact]
    public async Task MaterialCreate_WhenNormalizedNameExists_ReturnsFriendlyDuplicateWithoutSaving()
    {
        var repository = new Mock<IMaterialRepository>();
        repository
            .Setup(x => x.GetByCodeAsync("MAT001", It.IsAny<CancellationToken>()))
            .ReturnsAsync((Material?)null);
        repository
            .Setup(x => x.GetByNameAsync("Steel", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Material("STEEL", "General"));

        var unitOfWork = new Mock<IUnitOfWork>();
        var service = new MaterialManagementService(
            repository.Object,
            unitOfWork.Object,
            Mock.Of<IExceptionLogger>(),
            AdminContext());

        var result = await service.CreateAsync(" MAT001 ", "  Steel  ", " General ");

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Be("A material with this name already exists.");
        repository.Verify(x => x.AddAsync(It.IsAny<Material>(), It.IsAny<CancellationToken>()), Times.Never);
        unitOfWork.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task MaterialCreate_WhenSaveFails_ClearsTrackingLogsAndReturnsFriendlyFailure()
    {
        var repository = new Mock<IMaterialRepository>();
        repository
            .Setup(x => x.GetByCodeAsync("MAT001", It.IsAny<CancellationToken>()))
            .ReturnsAsync((Material?)null);
        repository
            .Setup(x => x.GetByNameAsync("Steel", It.IsAny<CancellationToken>()))
            .ReturnsAsync((Material?)null);

        var failure = new InvalidOperationException("database unavailable");
        var unitOfWork = new Mock<IUnitOfWork>();
        unitOfWork
            .Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(failure);

        var logger = new Mock<IExceptionLogger>();
        var service = new MaterialManagementService(
            repository.Object,
            unitOfWork.Object,
            logger.Object,
            AdminContext());

        var result = await service.CreateAsync("MAT001", "Steel", "General");

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Be("Material could not be created. The error was logged.");
        unitOfWork.Verify(x => x.ClearChanges(), Times.Once);
        logger.Verify(x => x.LogAsync(
            failure,
            "Material master-data save failed",
            "CreateAsync",
            It.Is<ExceptionLogContext>(context => context.Properties["MaterialName"] == "Steel"),
            CancellationToken.None), Times.Once);
    }
}
