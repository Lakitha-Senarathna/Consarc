using FluentAssertions;
using Moq;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Application.Abstractions.Security;
using TruckMate.Application.Features.Security.Services;
using TruckMate.Application.Features.Settings.Services;
using TruckMate.Domain.Entities;

namespace TruckMate.Application.Tests.Features.Security;

/// <summary>Operator / Admin sign-in and the licence gate (UAT QA): no licence, expired, inactive licence and wrong machine.</summary>
public sealed class AuthenticationAndLicenseTests
{
    private const string Machine = "11111111-2222-3333-4444-555555555555";

    private static AuthenticationAppService Service(SystemLicense? license, User? user, bool passwordOk = true, Role? role = null)
    {
        var licenses = new Mock<ISystemLicenseRepository>();
        licenses.Setup(x => x.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(license);
        var users = new Mock<IUserRepository>();
        users.Setup(x => x.GetByUsernameAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(user);
        var roles = new Mock<IRoleRepository>();
        roles.Setup(x => x.GetByIdAsync(It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync(role);
        var hasher = new Mock<IPasswordHasher>();
        hasher.Setup(x => x.Verify(It.IsAny<string>(), It.IsAny<string>())).Returns(passwordOk);
        return new AuthenticationAppService(users.Object, roles.Object, hasher.Object, licenses.Object);
    }

    private static SystemLicense ValidLicense() => SystemLicense.Create(DateTime.UtcNow.AddMonths(-1), 12, Machine);

    private static SystemLicense ExpiredLicense() => SystemLicense.Create(DateTime.UtcNow.AddMonths(-24), 12, Machine);

    private static User Operator(bool active = true) => new("operator1", "hash", 4, active);

    [Fact]
    public async Task Login_WithAValidLicense_AndCorrectPassword_Succeeds()
    {
        var result = await Service(ValidLicense(), Operator(), role: new Role(4, "Operator")).LoginAsync("operator1", "pw");

        result.IsSuccess.Should().BeTrue(result.Error);
        result.Value!.Username.Should().BeEquivalentTo("operator1");
    }

    [Fact]
    public async Task Login_WithoutALicense_IsRefused_WithTheLicenseMessage()
    {
        var result = await Service(null, Operator(), role: new Role(4, "Operator")).LoginAsync("operator1", "pw");

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Contain("license");
    }

    [Fact]
    public async Task Login_WithAnExpiredLicense_IsRefused_EvenWithTheRightPassword()
    {
        var result = await Service(ExpiredLicense(), Operator(), role: new Role(4, "Operator")).LoginAsync("operator1", "pw");

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Contain("license expired");
    }

    [Fact]
    public async Task Login_WithADeactivatedLicense_IsRefused()
    {
        var license = ValidLicense();
        license.SetActive(false);

        var result = await Service(license, Operator(), role: new Role(4, "Operator")).LoginAsync("operator1", "pw");

        result.IsSuccess.Should().BeFalse();
    }

    [Fact]
    public async Task Login_WithAWrongPassword_UnknownUser_OrInactiveUser_IsRefused()
    {
        (await Service(ValidLicense(), Operator(), passwordOk: false, role: new Role(4, "Operator")).LoginAsync("operator1", "bad"))
            .Error.Should().Be("Invalid username or password.");
        (await Service(ValidLicense(), null).LoginAsync("nobody", "pw")).Error.Should().Be("Invalid username or password.");
        (await Service(ValidLicense(), Operator(active: false), role: new Role(4, "Operator")).LoginAsync("operator1", "pw"))
            .Error.Should().Contain("inactive");
    }

    [Fact]
    public async Task Login_ErrorMessages_NeverEchoThePassword()
    {
        var result = await Service(ValidLicense(), Operator(), passwordOk: false).LoginAsync("operator1", "S3cret-Pw!");

        result.Error.Should().NotContain("S3cret-Pw!");
    }

    // ---------------------------------------------------------------- machine / expiry validation (LicenseService)

    private static LicenseService LicenseServiceFor(SystemLicense? license, string currentMachine)
    {
        var repository = new Mock<ISystemLicenseRepository>();
        repository.Setup(x => x.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(license);
        var machine = new Mock<IMachineIdentifierProvider>();
        machine.Setup(x => x.GetMachineUuidAsync()).ReturnsAsync(currentMachine);
        return new LicenseService(repository.Object, machine.Object, Mock.Of<IUnitOfWork>(), Mock.Of<IUserContext>());
    }

    [Fact]
    public async Task ValidateMachine_MatchingAndCurrent_Succeeds()
    {
        (await LicenseServiceFor(ValidLicense(), Machine).ValidateMachineAsync()).IsSuccess.Should().BeTrue();
        (await LicenseServiceFor(ValidLicense(), Machine.ToUpperInvariant()).ValidateMachineAsync()).IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task ValidateMachine_AnotherMachine_ExpiredOrMissing_IsRefused()
    {
        (await LicenseServiceFor(ValidLicense(), "other-machine").ValidateMachineAsync()).Error.Should().Be("Machine not authorized.");
        (await LicenseServiceFor(ExpiredLicense(), Machine).ValidateMachineAsync()).Error.Should().Be("License expired.");
        (await LicenseServiceFor(null, Machine).ValidateMachineAsync()).Error.Should().Be("License not initialized.");
    }

    [Fact]
    public void ALicense_ExpiresAfterItsLastDay_NotOnIt()
    {
        var license = SystemLicense.Create(new DateTime(2026, 1, 15), 12, Machine);

        license.IsExpired(new DateTime(2027, 1, 15, 23, 59, 0)).Should().BeFalse("the expiry day itself is still valid");
        license.IsExpired(new DateTime(2027, 1, 16)).Should().BeTrue();
    }
}
