using System.Reflection;
using FluentAssertions;
using Moq;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Application.Abstractions.Security;
using TruckMate.Application.Abstractions.System;
using TruckMate.Application.Common;
using TruckMate.Application.DTOs.Bags;
using TruckMate.Application.Features.Bags.Services;
using TruckMate.Domain.Entities;

namespace TruckMate.Application.Tests.Features.Bags;

public sealed class BagManagementServiceTests
{
    [Fact]
    public async Task Search_ReturnsBagsWithUsageState()
    {
        var active = Bag.Create("BG01", "Active", 100m, true);
        SetId(active, 1);
        var inactive = Bag.Create("BG02", "Inactive", 125m, false);
        SetId(inactive, 2);

        var repository = new Mock<IBagRepository>();
        repository
            .Setup(x => x.SearchAsync("BG", true, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { active, inactive });
        repository
            .Setup(x => x.GetUsedBagIdsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new HashSet<int> { 2 });

        var service = CreateService(repository: repository.Object);

        var result = await service.SearchAsync("BG", includeInactive: true);

        result.IsSuccess.Should().BeTrue();
        result.Value.Should().NotBeNull();
        result.Value!.Should().HaveCount(2);
        result.Value.Single(x => x.Id == 2).IsUsedInTransactions.Should().BeTrue();
    }

    [Fact]
    public async Task GetActive_WhenNoActiveBag_ReturnsSuccessfulNull()
    {
        var repository = new Mock<IBagRepository>();
        repository
            .Setup(x => x.GetActiveAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync((Bag?)null);

        var service = CreateService(repository: repository.Object);

        var result = await service.GetActiveAsync();

        result.IsSuccess.Should().BeTrue();
        result.Value.Should().BeNull();
    }

    [Fact]
    public async Task Search_WhenUserIsOperator_ReturnsPermissionFailureWithoutRepositoryAccess()
    {
        var repository = new Mock<IBagRepository>(MockBehavior.Strict);
        var service = CreateService(repository: repository.Object, roleId: 4);

        var result = await service.SearchAsync(null, includeInactive: true);

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Be("Only Admin and Super Admin can manage bags.");
        repository.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Create_WhenValid_TrimsFieldsAddsBagAuditsAndSaves()
    {
        Bag? captured = null;
        var repository = new Mock<IBagRepository>();
        repository
            .Setup(x => x.ExistsWithNormalizedCodeAsync("PP-01", null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        repository
            .Setup(x => x.AddAsync(It.IsAny<Bag>(), It.IsAny<CancellationToken>()))
            .Callback<Bag, CancellationToken>((bag, _) => captured = bag)
            .Returns(Task.CompletedTask);

        var auditRepository = new Mock<IAuditTrailRepository>();
        var unitOfWork = new Mock<IUnitOfWork>();
        unitOfWork
            .Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);

        var service = CreateService(
            repository: repository.Object,
            auditRepository: auditRepository.Object,
            unitOfWork: unitOfWork.Object);

        var result = await service.CreateAsync(new CreateBagRequest
        {
            Code = " PP-01 ",
            Name = " Standard PP Bag ",
            UnitWeightGrams = 150.500m
        });

        result.IsSuccess.Should().BeTrue();
        captured.Should().NotBeNull();
        captured!.Code.Should().Be("PP-01");
        captured.Name.Should().Be("Standard PP Bag");
        captured.UnitWeightGrams.Should().Be(150.500m);
        auditRepository.Verify(x => x.AddAsync(It.Is<AuditTrail>(audit => audit.ActionType == "CreateBag"), It.IsAny<CancellationToken>()), Times.Once);
        unitOfWork.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Create_WhenNormalizedCodeExists_ReturnsDuplicateWithoutSaving()
    {
        var repository = new Mock<IBagRepository>();
        repository
            .Setup(x => x.ExistsWithNormalizedCodeAsync("BG01", null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        var unitOfWork = new Mock<IUnitOfWork>();
        var service = CreateService(repository: repository.Object, unitOfWork: unitOfWork.Object);

        var result = await service.CreateAsync(new CreateBagRequest
        {
            Code = " bg01 ",
            Name = "Large sack",
            UnitWeightGrams = 125.250m
        });

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Be("A bag with this code already exists.");
        repository.Verify(x => x.AddAsync(It.IsAny<Bag>(), It.IsAny<CancellationToken>()), Times.Never);
        unitOfWork.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData("", "Large sack", 125, "Bag code is required.")]
    [InlineData("BG02", "", 125, "Bag name is required.")]
    [InlineData("BG02", "Large sack", 0, "Bag unit weight must be greater than zero.")]
    [InlineData("BG02", "Large sack", -1, "Bag unit weight must be greater than zero.")]
    public async Task Create_WhenInputIsInvalid_ReturnsValidationFailure(
        string code,
        string name,
        decimal unitWeightGrams,
        string expectedErrorStart)
    {
        var repository = new Mock<IBagRepository>();
        var unitOfWork = new Mock<IUnitOfWork>();
        var service = CreateService(repository: repository.Object, unitOfWork: unitOfWork.Object);

        var result = await service.CreateAsync(new CreateBagRequest
        {
            Code = code,
            Name = name,
            UnitWeightGrams = unitWeightGrams
        });

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().StartWith(expectedErrorStart);
        repository.Verify(x => x.AddAsync(It.IsAny<Bag>(), It.IsAny<CancellationToken>()), Times.Never);
        unitOfWork.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Create_WhenDecimalScaleExceedsThreePlaces_ReturnsValidationFailure()
    {
        var repository = new Mock<IBagRepository>();
        var unitOfWork = new Mock<IUnitOfWork>();
        var service = CreateService(repository: repository.Object, unitOfWork: unitOfWork.Object);

        var result = await service.CreateAsync(new CreateBagRequest
        {
            Code = "BG02",
            Name = "Fine scale bag",
            UnitWeightGrams = 1.2345m
        });

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Be("Bag unit weight can have at most 3 decimal places. (Parameter 'unitWeightGrams')");
        repository.Verify(x => x.AddAsync(It.IsAny<Bag>(), It.IsAny<CancellationToken>()), Times.Never);
        unitOfWork.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Update_WhenInactiveBagIsValid_UpdatesAuditsAndSaves()
    {
        var bag = Bag.Create("BG04", "Old", 100m, false);
        SetId(bag, 4);

        var repository = new Mock<IBagRepository>();
        repository
            .Setup(x => x.GetByIdAsync(4, It.IsAny<CancellationToken>()))
            .ReturnsAsync(bag);
        repository
            .Setup(x => x.ExistsWithNormalizedCodeAsync("BG05", 4, It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        var auditRepository = new Mock<IAuditTrailRepository>();
        var unitOfWork = new Mock<IUnitOfWork>();
        unitOfWork
            .Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);

        var service = CreateService(
            repository: repository.Object,
            auditRepository: auditRepository.Object,
            unitOfWork: unitOfWork.Object);

        var result = await service.UpdateAsync(new UpdateBagRequest
        {
            Id = 4,
            Code = " BG05 ",
            Name = " New name ",
            UnitWeightGrams = 110m
        });

        result.IsSuccess.Should().BeTrue();
        bag.Code.Should().Be("BG05");
        bag.Name.Should().Be("New name");
        bag.UnitWeightGrams.Should().Be(110m);
        auditRepository.Verify(x => x.AddAsync(It.Is<AuditTrail>(audit => audit.ActionType == "UpdateBag"), It.IsAny<CancellationToken>()), Times.Once);
        unitOfWork.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Update_WhenActiveBagNameChangesOnly_AllowsUpdate()
    {
        var bag = Bag.Create("BG06", "Old active", 130m, true);
        SetId(bag, 6);

        var repository = new Mock<IBagRepository>();
        repository
            .Setup(x => x.GetByIdAsync(6, It.IsAny<CancellationToken>()))
            .ReturnsAsync(bag);
        repository
            .Setup(x => x.ExistsWithNormalizedCodeAsync("BG06", 6, It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        var unitOfWork = new Mock<IUnitOfWork>();
        unitOfWork
            .Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);

        var service = CreateService(repository: repository.Object, unitOfWork: unitOfWork.Object);

        var result = await service.UpdateAsync(new UpdateBagRequest
        {
            Id = 6,
            Code = "BG06",
            Name = "Renamed active",
            UnitWeightGrams = 130m
        });

        result.IsSuccess.Should().BeTrue();
        bag.Name.Should().Be("Renamed active");
    }

    [Theory]
    [InlineData("BG08", 130)]
    [InlineData("BG07", 131)]
    public async Task Update_WhenActiveBagCodeOrWeightChanges_ReturnsFailure(string code, decimal weight)
    {
        var bag = Bag.Create("BG07", "Active", 130m, true);
        SetId(bag, 7);

        var repository = new Mock<IBagRepository>();
        repository
            .Setup(x => x.GetByIdAsync(7, It.IsAny<CancellationToken>()))
            .ReturnsAsync(bag);

        var unitOfWork = new Mock<IUnitOfWork>();
        var service = CreateService(repository: repository.Object, unitOfWork: unitOfWork.Object);

        var result = await service.UpdateAsync(new UpdateBagRequest
        {
            Id = 7,
            Code = code,
            Name = "Active",
            UnitWeightGrams = weight
        });

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Be("Active bag code and unit weight cannot be changed. Deactivate it first.");
        unitOfWork.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Update_WhenCodeIsDuplicate_ReturnsFailure()
    {
        var bag = Bag.Create("BG09", "Inactive", 130m, false);
        SetId(bag, 9);

        var repository = new Mock<IBagRepository>();
        repository
            .Setup(x => x.GetByIdAsync(9, It.IsAny<CancellationToken>()))
            .ReturnsAsync(bag);
        repository
            .Setup(x => x.ExistsWithNormalizedCodeAsync("BG10", 9, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        var unitOfWork = new Mock<IUnitOfWork>();
        var service = CreateService(repository: repository.Object, unitOfWork: unitOfWork.Object);

        var result = await service.UpdateAsync(new UpdateBagRequest
        {
            Id = 9,
            Code = "BG10",
            Name = "Inactive",
            UnitWeightGrams = 130m
        });

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Be("A bag with this code already exists.");
        unitOfWork.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Update_WhenBagIsMissing_ReturnsFailure()
    {
        var repository = new Mock<IBagRepository>();
        repository
            .Setup(x => x.GetByIdAsync(404, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Bag?)null);

        var service = CreateService(repository: repository.Object);

        var result = await service.UpdateAsync(new UpdateBagRequest
        {
            Id = 404,
            Code = "BG404",
            Name = "Missing",
            UnitWeightGrams = 100m
        });

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Be("Bag not found.");
    }

    [Fact]
    public async Task Activate_KeepsExistingBagActive()
    {
        var currentActive = Bag.Create("BG01", "Current active", 100m, true);
        SetId(currentActive, 1);
        var target = Bag.Create("BG02", "Replacement", 120m, false);
        SetId(target, 2);

        var repository = new Mock<IBagRepository>();
        repository
            .Setup(x => x.GetByIdAsync(2, It.IsAny<CancellationToken>()))
            .ReturnsAsync(target);
        repository
            .Setup(x => x.GetActiveAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(currentActive);

        var unitOfWork = new Mock<IUnitOfWork>();
        unitOfWork
            .Setup(x => x.ExecuteInTransactionAsync(It.IsAny<Func<CancellationToken, Task>>(), It.IsAny<CancellationToken>()))
            .Returns<Func<CancellationToken, Task>, CancellationToken>((operation, token) => operation(token));

        var service = CreateService(repository: repository.Object, unitOfWork: unitOfWork.Object);

        var result = await service.ActivateAsync(2, Array.Empty<byte>());

        result.IsSuccess.Should().BeTrue();
        currentActive.IsActive.Should().BeTrue();
        target.IsActive.Should().BeTrue();
        unitOfWork.Verify(x => x.ExecuteInTransactionAsync(It.IsAny<Func<CancellationToken, Task>>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Activate_WhenBagAlreadyActive_IsIdempotent()
    {
        var target = Bag.Create("BG11", "Already active", 100m, true);
        SetId(target, 11);

        var repository = new Mock<IBagRepository>();
        repository
            .Setup(x => x.GetByIdAsync(11, It.IsAny<CancellationToken>()))
            .ReturnsAsync(target);

        var unitOfWork = new Mock<IUnitOfWork>();
        unitOfWork
            .Setup(x => x.ExecuteInTransactionAsync(It.IsAny<Func<CancellationToken, Task>>(), It.IsAny<CancellationToken>()))
            .Returns<Func<CancellationToken, Task>, CancellationToken>((operation, token) => operation(token));

        var service = CreateService(repository: repository.Object, unitOfWork: unitOfWork.Object);

        var result = await service.ActivateAsync(11, Array.Empty<byte>());

        result.IsSuccess.Should().BeTrue();
        unitOfWork.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Deactivate_WhenBagIsActive_DeactivatesAndSaves()
    {
        var bag = Bag.Create("BG12", "Active", 100m, true);
        SetId(bag, 12);

        var repository = new Mock<IBagRepository>();
        repository
            .Setup(x => x.GetByIdAsync(12, It.IsAny<CancellationToken>()))
            .ReturnsAsync(bag);

        var unitOfWork = new Mock<IUnitOfWork>();
        unitOfWork
            .Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);

        var service = CreateService(repository: repository.Object, unitOfWork: unitOfWork.Object);

        var result = await service.DeactivateAsync(12, Array.Empty<byte>());

        result.IsSuccess.Should().BeTrue();
        bag.IsActive.Should().BeFalse();
        unitOfWork.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Deactivate_WhenBagIsInactive_IsSafeNoChange()
    {
        var bag = Bag.Create("BG13", "Inactive", 100m, false);
        SetId(bag, 13);

        var repository = new Mock<IBagRepository>();
        repository
            .Setup(x => x.GetByIdAsync(13, It.IsAny<CancellationToken>()))
            .ReturnsAsync(bag);

        var unitOfWork = new Mock<IUnitOfWork>();
        var service = CreateService(repository: repository.Object, unitOfWork: unitOfWork.Object);

        var result = await service.DeactivateAsync(13, Array.Empty<byte>());

        result.IsSuccess.Should().BeTrue();
        unitOfWork.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task DeleteUnusedInactive_WhenBagIsActive_ReturnsFailureWithoutRemoving()
    {
        var bag = Bag.Create("BG14", "Active", 90m, true);
        SetId(bag, 14);

        var repository = new Mock<IBagRepository>();
        repository
            .Setup(x => x.GetByIdAsync(14, It.IsAny<CancellationToken>()))
            .ReturnsAsync(bag);

        var unitOfWork = new Mock<IUnitOfWork>();
        var service = CreateService(repository: repository.Object, unitOfWork: unitOfWork.Object);

        var result = await service.DeleteUnusedInactiveAsync(14, Array.Empty<byte>());

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Be("Active bags cannot be deleted. Deactivate it first.");
        repository.Verify(x => x.Remove(It.IsAny<Bag>()), Times.Never);
        unitOfWork.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task DeleteUnusedInactive_WhenBagWasUsed_ReturnsFailureWithoutRemoving()
    {
        var bag = Bag.Create("BG03", "Used inactive", 90m, false);
        SetId(bag, 3);

        var repository = new Mock<IBagRepository>();
        repository
            .Setup(x => x.GetByIdAsync(3, It.IsAny<CancellationToken>()))
            .ReturnsAsync(bag);
        repository
            .Setup(x => x.IsUsedInTransactionsAsync(3, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        var unitOfWork = new Mock<IUnitOfWork>();
        var service = CreateService(repository: repository.Object, unitOfWork: unitOfWork.Object);

        var result = await service.DeleteUnusedInactiveAsync(3, Array.Empty<byte>());

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Be("This bag has been used in transactions and cannot be deleted.");
        repository.Verify(x => x.Remove(It.IsAny<Bag>()), Times.Never);
        unitOfWork.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task DeleteUnusedInactive_WhenBagIsUnusedAndInactive_RemovesAndSaves()
    {
        var bag = Bag.Create("BG15", "Unused inactive", 90m, false);
        SetId(bag, 15);

        var repository = new Mock<IBagRepository>();
        repository
            .Setup(x => x.GetByIdAsync(15, It.IsAny<CancellationToken>()))
            .ReturnsAsync(bag);
        repository
            .Setup(x => x.IsUsedInTransactionsAsync(15, It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        var unitOfWork = new Mock<IUnitOfWork>();
        unitOfWork
            .Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(1);

        var service = CreateService(repository: repository.Object, unitOfWork: unitOfWork.Object);

        var result = await service.DeleteUnusedInactiveAsync(15, Array.Empty<byte>());

        result.IsSuccess.Should().BeTrue();
        repository.Verify(x => x.Remove(bag), Times.Once);
        unitOfWork.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task DeleteUnusedInactive_WhenBagIsMissing_ReturnsFailure()
    {
        var repository = new Mock<IBagRepository>();
        repository
            .Setup(x => x.GetByIdAsync(404, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Bag?)null);

        var service = CreateService(repository: repository.Object);

        var result = await service.DeleteUnusedInactiveAsync(404, Array.Empty<byte>());

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Be("Bag not found.");
    }

    private static BagManagementService CreateService(
        IBagRepository? repository = null,
        IAuditTrailRepository? auditRepository = null,
        IUnitOfWork? unitOfWork = null,
        int roleId = 2)
    {
        var userContext = new Mock<IUserContext>();
        userContext
            .Setup(x => x.GetCurrentUser())
            .Returns(new CurrentUser
            {
                UserId = 7,
                Username = "admin",
                RoleId = roleId,
                IsAuthenticated = true
            });

        return new BagManagementService(
            repository ?? Mock.Of<IBagRepository>(),
            auditRepository ?? Mock.Of<IAuditTrailRepository>(),
            unitOfWork ?? Mock.Of<IUnitOfWork>(),
            userContext.Object,
            Mock.Of<IExceptionLogger>());
    }

    private static void SetId(Bag bag, int id)
    {
        var property = typeof(Bag)
            .GetProperty(nameof(Bag.Id), BindingFlags.Instance | BindingFlags.Public)!;
        property.SetValue(bag, id);
    }
}
