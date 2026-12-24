using FluentAssertions;
using Moq;
using TruckMate.Application.Abstractions.Hardware;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Application.Abstractions.Printing;
using TruckMate.Application.Abstractions.Security;
using TruckMate.Application.Abstractions.System;
using TruckMate.Application.Common;
using TruckMate.Application.DTOs.Settings;
using TruckMate.Application.Features.Security.Services;
using TruckMate.Application.Features.Settings.Services;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;
using SuperAdminLicenseService = TruckMate.Application.Features.SuperAdmin.Services.LicenseService;

namespace TruckMate.Application.Tests.Features.Security;

/// <summary>
/// Role matrix for the services that used to rely on WPF visibility only.
/// Role ids: -1 embedded super admin, 1 SuperAdmin, 2 Admin, 3 Auditor, 4 Operator.
/// </summary>
public sealed class ApplicationServiceAuthorizationTests
{
    private const string SuperAdminOnly = "Only Super Admin users can perform this action.";
    private const string AdminOrSuperAdmin = "Only Admin or Super Admin users can perform this action.";

    private static IUserContext UserContext(int roleId, bool authenticated = true)
    {
        var context = new Mock<IUserContext>();
        context.Setup(x => x.GetCurrentUser()).Returns(new CurrentUser
        {
            IsAuthenticated = authenticated,
            UserId = roleId < 0 ? -1 : 10,
            RoleId = roleId,
            Username = "tester"
        });
        return context.Object;
    }

    // ---------------------------------------------------------------- UserManagementService

    private static (UserManagementService Service, Mock<IUserRepository> Users, Mock<IRoleRepository> Roles) CreateUserService(
        int callerRoleId,
        bool authenticated = true)
    {
        var users = new Mock<IUserRepository>();
        var roles = new Mock<IRoleRepository>();
        roles.Setup(x => x.GetByIdAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Role("Any"));
        roles.Setup(x => x.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { new Role("Operator") });
        users.Setup(x => x.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<User>());
        var hasher = new Mock<IPasswordHasher>();
        hasher.Setup(x => x.Hash(It.IsAny<string>())).Returns("hash");

        return (new UserManagementService(
            users.Object, roles.Object, hasher.Object, Mock.Of<IUnitOfWork>(), UserContext(callerRoleId, authenticated)),
            users,
            roles);
    }

    [Theory]
    [InlineData(4)]
    [InlineData(3)]
    public async Task UserManagement_AllOperations_AreDeniedForOperatorAndAuditor_BeforeAnyRepositoryAccess(int roleId)
    {
        var (service, users, roles) = CreateUserService(roleId);

        (await service.GetAllAsync()).IsSuccess.Should().BeFalse();
        (await service.GetRolesAsync()).IsSuccess.Should().BeFalse();
        (await service.CreateAsync("new", "pw", 4, true)).Error.Should().Be(AdminOrSuperAdmin);
        (await service.UpdateAsync(5, 4, true)).Error.Should().Be(AdminOrSuperAdmin);
        (await service.ResetPasswordAsync(5, "pw")).Error.Should().Be(AdminOrSuperAdmin);

        users.VerifyNoOtherCalls();
        roles.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task UserManagement_UnauthenticatedCaller_IsDenied()
    {
        var (service, users, _) = CreateUserService(callerRoleId: 1, authenticated: false);

        var result = await service.CreateAsync("new", "pw", 4, true);

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Be("User is not authenticated.");
        users.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Admin_CanCreateOperatorButNotHigherRoles()
    {
        var (service, users, _) = CreateUserService(callerRoleId: 2);

        var operatorResult = await service.CreateAsync("op1", "pw", 4, true);
        var adminResult = await service.CreateAsync("adm", "pw", 2, true);
        var superAdminResult = await service.CreateAsync("sa", "pw", 1, true);

        operatorResult.IsSuccess.Should().BeTrue(operatorResult.Error);
        adminResult.Error.Should().Be("Admin users can only assign the Operator role.");
        superAdminResult.Error.Should().Be("Admin users can only assign the Operator role.");
        users.Verify(x => x.AddAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Admin_CannotModifyOrResetPasswordOfNonOperatorAccounts()
    {
        var (service, users, _) = CreateUserService(callerRoleId: 2);
        users.Setup(x => x.GetByIdAsync(7, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new User("boss", "hash", roleId: 1));
        users.Setup(x => x.GetByIdAsync(8, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new User("op", "hash", roleId: 4));

        (await service.ResetPasswordAsync(7, "new-pw")).Error.Should().Be("Admin users can only manage Operator accounts.");
        (await service.UpdateAsync(7, 4, false)).Error.Should().Be("Admin users can only manage Operator accounts.");
        (await service.UpdateAsync(8, 1, true)).Error.Should().Be("Admin users can only assign the Operator role.");

        (await service.ResetPasswordAsync(8, "new-pw")).IsSuccess.Should().BeTrue();
        (await service.UpdateAsync(8, 4, false)).IsSuccess.Should().BeTrue();
    }

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public async Task SuperAdmin_CanManageEveryRole(int roleId)
    {
        var (service, users, _) = CreateUserService(roleId);
        users.Setup(x => x.GetByIdAsync(7, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new User("boss", "hash", roleId: 1));

        (await service.CreateAsync("sa2", "pw", 1, true)).IsSuccess.Should().BeTrue();
        (await service.ResetPasswordAsync(7, "pw")).IsSuccess.Should().BeTrue();
        (await service.UpdateAsync(7, 2, true)).IsSuccess.Should().BeTrue();
        (await service.GetAllAsync()).IsSuccess.Should().BeTrue();
    }

    // ---------------------------------------------------------------- SystemSettingsManagementService

    private static SystemSettingsManagementService CreateSettingsService(int callerRoleId)
    {
        return new SystemSettingsManagementService(
            Mock.Of<IServiceToggleRepository>(),
            Mock.Of<IIndicatorSettingRepository>(),
            Mock.Of<ICameraSettingRepository>(),
            Mock.Of<IPrinterSettingRepository>(),
            Mock.Of<IPrinterDiscoveryService>(),
            Mock.Of<IUnitOfWork>(),
            Mock.Of<IExceptionLogger>(),
            Mock.Of<IIndicatorAgent>(),
            UserContext(callerRoleId));
    }

    [Theory]
    [InlineData(4)]
    [InlineData(2)]
    public async Task SystemSettings_SuperAdminOnlyMutations_AreDeniedForOperatorAndAdmin(int roleId)
    {
        var service = CreateSettingsService(roleId);

        (await service.SaveFeatureTogglesAsync(new[] { new ServiceToggleDto() })).Error.Should().Be(SuperAdminOnly);
        (await service.SaveFeatureToggleAsync(FeatureToggleType.Cctv, false)).Error.Should().Be(SuperAdminOnly);
        (await service.SaveIndicatorAsync(new IndicatorSettingDto())).Error.Should().Be(SuperAdminOnly);
        (await service.SaveCameraAsync(null, "cam", "rtsp://x", true, false, 1)).Error.Should().Be(SuperAdminOnly);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public async Task SystemSettings_SuperAdmin_PassesTheGuard(int roleId)
    {
        var service = CreateSettingsService(roleId);

        // An empty toggle list is rejected by validation, which proves the authorization guard was passed.
        var result = await service.SaveFeatureTogglesAsync(Array.Empty<ServiceToggleDto>());

        result.Error.Should().Be("At least one feature toggle is required.");
    }

    [Theory]
    [InlineData(4, false)]
    [InlineData(3, false)]
    [InlineData(2, true)]
    [InlineData(1, true)]
    [InlineData(-1, true)]
    public async Task SystemSettings_PrinterSetting_IsAdminOrAbove(int roleId, bool allowed)
    {
        var service = CreateSettingsService(roleId);

        // A blank printer name is rejected by validation after the guard, so allowed roles see that message.
        var result = await service.SavePrinterSettingAsync(" ");

        if (allowed)
            result.Error.Should().Be("Printer name is required.");
        else
            result.Error.Should().Be(AdminOrSuperAdmin);
    }

    [Fact]
    public async Task SystemSettings_ReadsStayAvailableToOperators()
    {
        var indicators = new Mock<IIndicatorSettingRepository>();
        var service = new SystemSettingsManagementService(
            Mock.Of<IServiceToggleRepository>(),
            indicators.Object,
            Mock.Of<ICameraSettingRepository>(),
            Mock.Of<IPrinterSettingRepository>(),
            Mock.Of<IPrinterDiscoveryService>(),
            Mock.Of<IUnitOfWork>(),
            Mock.Of<IExceptionLogger>(),
            Mock.Of<IIndicatorAgent>(),
            UserContext(roleId: 4));

        var result = await service.GetIndicatorAsync();

        // Weighing needs the indicator limits; the missing-settings message shows the read was not blocked.
        result.Error.Should().NotBe(AdminOrSuperAdmin).And.NotBe(SuperAdminOnly);
        indicators.Verify(x => x.GetCurrentAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    // ---------------------------------------------------------------- CompanyProfileService

    [Theory]
    [InlineData(4, false)]
    [InlineData(2, false)]
    [InlineData(1, true)]
    [InlineData(-1, true)]
    public async Task CompanyProfile_Save_IsSuperAdminOnly(int roleId, bool allowed)
    {
        var repository = new Mock<ICompanyProfileRepository>();
        var service = new CompanyProfileService(repository.Object, Mock.Of<IUnitOfWork>(), UserContext(roleId));

        var result = await service.SaveAsync(
            new CompanyProfileDto { Name = "Eco Spices", Address = "Colombo" },
            CancellationToken.None);

        result.IsSuccess.Should().Be(allowed, result.Error);
        if (!allowed)
        {
            result.Error.Should().Be(SuperAdminOnly);
            repository.Verify(x => x.GetAsync(It.IsAny<CancellationToken>()), Times.Never);
        }
    }

    [Fact]
    public async Task CompanyProfile_Read_StaysAvailableToOperators()
    {
        var repository = new Mock<ICompanyProfileRepository>();
        var service = new CompanyProfileService(repository.Object, Mock.Of<IUnitOfWork>(), UserContext(roleId: 4));

        await service.GetAsync(CancellationToken.None);

        repository.Verify(x => x.GetAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    // ---------------------------------------------------------------- LicenseService (two copies exist)

    [Theory]
    [InlineData(4, false)]
    [InlineData(2, false)]
    [InlineData(1, true)]
    [InlineData(-1, true)]
    public async Task SuperAdminLicenseService_Initialize_IsSuperAdminOnly(int roleId, bool allowed)
    {
        var repository = new Mock<ISystemLicenseRepository>();
        var machine = new Mock<IMachineIdentifierProvider>();
        machine.Setup(x => x.GetMachineUuidAsync()).ReturnsAsync("MACHINE-1");
        var service = new SuperAdminLicenseService(repository.Object, machine.Object, Mock.Of<IUnitOfWork>(), UserContext(roleId));

        var result = await service.InitializeAsync(new DateTime(2026, 1, 1), 12);

        result.IsSuccess.Should().Be(allowed, result.Error);
        if (!allowed)
        {
            result.Error.Should().Be(SuperAdminOnly);
            repository.Verify(x => x.AddAsync(It.IsAny<SystemLicense>(), It.IsAny<CancellationToken>()), Times.Never);
        }
    }

    [Theory]
    [InlineData(4, false)]
    [InlineData(2, false)]
    [InlineData(1, true)]
    public async Task GlobalLicenseService_Initialize_IsSuperAdminOnly(int roleId, bool allowed)
    {
        var repository = new Mock<ISystemLicenseRepository>();
        var machine = new Mock<IMachineIdentifierProvider>();
        machine.Setup(x => x.GetMachineUuidAsync()).ReturnsAsync("MACHINE-1");
        var service = new global::LicenseService(repository.Object, machine.Object, Mock.Of<IUnitOfWork>(), UserContext(roleId));

        var result = await service.InitializeAsync(new DateTime(2026, 1, 1), 12);

        result.IsSuccess.Should().Be(allowed, result.Error);
        if (!allowed)
            result.Error.Should().Be(SuperAdminOnly);
    }
}
