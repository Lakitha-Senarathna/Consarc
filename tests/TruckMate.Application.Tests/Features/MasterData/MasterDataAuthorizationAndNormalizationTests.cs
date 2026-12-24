using FluentAssertions;
using Moq;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Application.Abstractions.Security;
using TruckMate.Application.Abstractions.System;
using TruckMate.Application.Common;
using TruckMate.Application.Features.MasterData.Services;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Services;

namespace TruckMate.Application.Tests.Features.MasterData;

public sealed class MasterDataAuthorizationAndNormalizationTests
{
    // ------------------------------------------------------------------ authorization matrix

    [Theory]
    [InlineData(4, false)]
    [InlineData(3, false)]
    [InlineData(2, true)]
    [InlineData(1, true)]
    [InlineData(-1, true)]
    public async Task SupplierManagement_CreateAndUpdate_AreAdminOrAboveOnly(int roleId, bool allowed)
    {
        var repository = new Mock<ISupplierRepository>();
        var unitOfWork = new Mock<IUnitOfWork>();
        var service = new SupplierManagementService(
            repository.Object, unitOfWork.Object, Mock.Of<IExceptionLogger>(), UserContext(roleId));

        var create = await service.CreateAsync("SUP900", "New Supplier", null, null);
        var update = await service.UpdateAsync(7, "SUP900", "New Supplier", null, null, true);

        AssertAuthorization(create, allowed);
        update.IsSuccess.Should().Be(allowed && update.IsSuccess);
        if (!allowed)
        {
            update.Error.Should().Be(AccessPolicy.AdminOrSuperAdminMessage);
            repository.Verify(x => x.AddAsync(It.IsAny<Supplier>(), It.IsAny<CancellationToken>()), Times.Never);
            repository.Verify(x => x.GetByIdAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
            unitOfWork.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }
    }

    [Theory]
    [InlineData(4, false)]
    [InlineData(3, false)]
    [InlineData(2, true)]
    [InlineData(1, true)]
    [InlineData(-1, true)]
    public async Task MaterialManagement_CreateAndUpdate_AreAdminOrAboveOnly(int roleId, bool allowed)
    {
        var repository = new Mock<IMaterialRepository>();
        var unitOfWork = new Mock<IUnitOfWork>();
        var service = new MaterialManagementService(
            repository.Object, unitOfWork.Object, Mock.Of<IExceptionLogger>(), UserContext(roleId));

        var create = await service.CreateAsync("MAT900", "New Material", "General");
        var update = await service.UpdateAsync(7, "MAT900", "New Material", "General", true);

        AssertAuthorization(create, allowed);
        update.IsSuccess.Should().Be(allowed && update.IsSuccess);
        if (!allowed)
        {
            update.Error.Should().Be(AccessPolicy.AdminOrSuperAdminMessage);
            repository.Verify(x => x.AddAsync(It.IsAny<Material>(), It.IsAny<CancellationToken>()), Times.Never);
            unitOfWork.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }
    }

    [Theory]
    [InlineData(-1, true)]
    [InlineData(1, true)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    [InlineData(3, false)]
    [InlineData(0, false)]
    public void WeighingRoles_ExcludeAuditor(int roleId, bool allowed)
    {
        AccessPolicy.IsOperationalUser(new CurrentUser { IsAuthenticated = true, RoleId = roleId }).Should().Be(allowed);
    }

    [Fact]
    public void WeighingRoles_RequireAnAuthenticatedUser()
    {
        AccessPolicy.IsOperationalUser(new CurrentUser { IsAuthenticated = false, RoleId = 4 }).Should().BeFalse();
    }

    // ------------------------------------------------------------------ duplicate normalization

    [Theory]
    [InlineData("ABC Traders")]
    [InlineData("ABC  Traders")]
    [InlineData(" abc traders ")]
    [InlineData("ABC\tTRADERS")]
    [InlineData("  Abc   Traders  ")]
    public void Normalizer_TreatsWhitespaceAndCaseVariantsAsTheSameName(string typed)
    {
        MasterDataNormalizer.NormalizeNameKey(typed).Should().Be("ABC TRADERS");
        MasterDataNormalizer.AreSameName(typed, "ABC Traders").Should().BeTrue();
    }

    [Fact]
    public void Normalizer_DoesNotChangeMeaningfulPunctuation_AndKeepsDisplayCase()
    {
        MasterDataNormalizer.NormalizeName("  Ceylon  Eco-Spices (Pvt)  Ltd. ").Should().Be("Ceylon Eco-Spices (Pvt) Ltd.");
        MasterDataNormalizer.AreSameName("A&B Traders", "A B Traders").Should().BeFalse();
    }

    [Fact]
    public void LocalCodeDerivedFromTheName_IsIdenticalForWhitespaceVariants()
    {
        new Supplier("ABC  Traders", null, null).Code.Should().Be(new Supplier("ABC Traders", null, null).Code);
        new Supplier(" abc traders ", null, null).Code.Should().Be(new Supplier("ABC Traders", null, null).Code);
        new Material("ABC  Traders", Material.LocalDefaultMaterialType).Code
            .Should().Be(new Material("ABC Traders", Material.LocalDefaultMaterialType).Code);
    }

    [Theory]
    [InlineData("ABC Traders")]
    [InlineData("ABC  Traders")]
    [InlineData(" abc traders ")]
    public async Task SupplierCreate_WhitespaceVariantOfAnExistingName_IsRejectedAsADuplicate(string typed)
    {
        var existing = new Supplier("ABC Traders", null, null);
        var repository = new Mock<ISupplierRepository>();
        repository.Setup(x => x.GetByCodeAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Supplier?)null);
        // The service hands the repository a trimmed, whitespace-collapsed name; the repository compares it case-insensitively,
        // so the fake answers for any name that normalizes to the same key.
        repository.Setup(x => x.GetByNameAsync(
                It.Is<string>(name => MasterDataNormalizer.AreSameName(name, "ABC Traders") && !name.Contains("  ") && name == name.Trim()),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(existing);
        var unitOfWork = new Mock<IUnitOfWork>();
        var service = new SupplierManagementService(
            repository.Object, unitOfWork.Object, Mock.Of<IExceptionLogger>(), UserContext(2));

        var result = await service.CreateAsync("SUP777", typed, null, null);

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Be("A supplier with this name already exists.");
        repository.Verify(x => x.AddAsync(It.IsAny<Supplier>(), It.IsAny<CancellationToken>()), Times.Never);
        unitOfWork.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData("ABC Traders")]
    [InlineData("ABC  Traders")]
    [InlineData(" abc traders ")]
    public async Task MaterialCreate_WhitespaceVariantOfAnExistingName_IsRejectedAsADuplicate(string typed)
    {
        var existing = new Material("ABC Traders", Material.LocalDefaultMaterialType);
        var repository = new Mock<IMaterialRepository>();
        repository.Setup(x => x.GetByCodeAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Material?)null);
        repository.Setup(x => x.GetByNameAsync(
                It.Is<string>(name => MasterDataNormalizer.AreSameName(name, "ABC Traders") && !name.Contains("  ") && name == name.Trim()),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(existing);
        var unitOfWork = new Mock<IUnitOfWork>();
        var service = new MaterialManagementService(
            repository.Object, unitOfWork.Object, Mock.Of<IExceptionLogger>(), UserContext(2));

        var result = await service.CreateAsync("MAT777", typed, "General");

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Be("A material with this name already exists.");
        repository.Verify(x => x.AddAsync(It.IsAny<Material>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    private static void AssertAuthorization(Result create, bool allowed)
    {
        if (allowed)
        {
            create.IsSuccess.Should().BeTrue();
        }
        else
        {
            create.IsSuccess.Should().BeFalse();
            create.Error.Should().Be(AccessPolicy.AdminOrSuperAdminMessage);
        }
    }

    private static IUserContext UserContext(int roleId)
    {
        var context = new Mock<IUserContext>();
        context.Setup(x => x.GetCurrentUser()).Returns(new CurrentUser
        {
            IsAuthenticated = true,
            UserId = roleId > 0 ? roleId : 1,
            Username = "tester",
            RoleId = roleId
        });
        return context.Object;
    }
}
