using FluentAssertions;
using Moq;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Application.Abstractions.Security;
using TruckMate.Application.Common;
using TruckMate.Application.Features.Security.Services;
using TruckMate.Application.Features.Settings.Services;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;

namespace TruckMate.Application.Tests.Features.Settings;

/// <summary>
/// Models a brand-new database with stateful in-memory repositories, then runs the startup seed and the Super Admin
/// bootstrap more than once to prove nothing is duplicated and nothing is reset.
/// </summary>
public sealed class FreshDatabaseSeedAndBootstrapTests
{
    [Fact]
    public async Task Seed_OnABrandNewDatabase_CreatesEveryRequiredRecord_AndASecondRunCreatesNothing()
    {
        var db = new FakeSettingsDatabase();
        var service = db.CreateService();

        var first = await service.ValidateAndRepairAsync();
        var afterFirst = db.Snapshot();
        var second = await service.ValidateAndRepairAsync();
        var afterSecond = db.Snapshot();

        first.IsSuccess.Should().BeTrue();
        afterFirst.Toggles.Should().Be(Enum.GetValues<FeatureToggleType>().Length);
        afterFirst.CompanyProfiles.Should().Be(1);
        afterFirst.IndicatorSettings.Should().Be(1);
        afterFirst.PrinterSettings.Should().Be(1);

        second.IsSuccess.Should().BeTrue();
        second.Warnings.Should().BeEmpty("the second start has nothing left to seed");
        afterSecond.Should().Be(afterFirst, "repeat startup must not create duplicate settings");
    }

    [Fact]
    public void Seed_DoesNotSeedBusinessMasterData()
    {
        // The seed service only has settings repositories; it cannot create suppliers, materials, vehicles, bags,
        // transactions or ERP rows. This guards the constructor surface against growing such a dependency.
        typeof(SettingsStartupValidationService).GetConstructors().Single().GetParameters()
            .Select(x => x.ParameterType.Name)
            .Should().BeEquivalentTo(
                nameof(IServiceToggleRepository),
                nameof(ICompanyProfileRepository),
                nameof(IIndicatorSettingRepository),
                nameof(IPrinterSettingRepository),
                nameof(IUnitOfWork));
    }

    [Fact]
    public async Task SuperAdminLogin_OnABrandNewDatabase_Works_CreatesExactlyOneAccessState_AndDoesNotChangeTheConfiguredPassword()
    {
        var states = new List<SuperAdminAccessState>();
        var repository = new Mock<ISuperAdminAccessStateRepository>();
        repository.Setup(x => x.GetAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => states.SingleOrDefault());
        repository.Setup(x => x.AddAsync(It.IsAny<SuperAdminAccessState>(), It.IsAny<CancellationToken>()))
            .Callback<SuperAdminAccessState, CancellationToken>((state, _) => states.Add(state))
            .Returns(Task.CompletedTask);

        var hasher = new Mock<IPasswordHasher>();
        hasher.Setup(x => x.Verify("correct-password", "configured-hash")).Returns(true);
        hasher.Setup(x => x.Verify(It.Is<string>(p => p != "correct-password"), It.IsAny<string>())).Returns(false);

        var settings = new SuperAdminSettings
        {
            Username = "MASTERADMIN",
            PasswordHash = "configured-hash",
            MaxFailedAttempts = 5,
            LockoutHours = 24
        };
        var service = new SuperAdminAuthenticationService(
            hasher.Object, repository.Object, Mock.Of<IUnitOfWork>(), settings);

        var first = await service.LoginAsync("masteradmin", "correct-password");
        var second = await service.LoginAsync("MASTERADMIN", "correct-password");

        first.IsSuccess.Should().BeTrue();
        first.Value!.RoleId.Should().Be(-1, "the Super Admin is the embedded -1 role, not a row that could be duplicated");
        second.IsSuccess.Should().BeTrue();
        states.Should().HaveCount(1, "repeat logins must not create a second access-state row");
        hasher.Verify(x => x.Hash(It.IsAny<string>()), Times.Never);
        settings.PasswordHash.Should().Be("configured-hash");
    }

    [Fact]
    public async Task SuperAdminLogin_WithAWrongPassword_IsRejected()
    {
        var states = new List<SuperAdminAccessState>();
        var repository = new Mock<ISuperAdminAccessStateRepository>();
        repository.Setup(x => x.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => states.SingleOrDefault());
        repository.Setup(x => x.AddAsync(It.IsAny<SuperAdminAccessState>(), It.IsAny<CancellationToken>()))
            .Callback<SuperAdminAccessState, CancellationToken>((state, _) => states.Add(state))
            .Returns(Task.CompletedTask);
        var hasher = new Mock<IPasswordHasher>();
        hasher.Setup(x => x.Verify(It.IsAny<string>(), It.IsAny<string>())).Returns(false);
        var service = new SuperAdminAuthenticationService(
            hasher.Object,
            repository.Object,
            Mock.Of<IUnitOfWork>(),
            new SuperAdminSettings { Username = "MASTERADMIN", PasswordHash = "configured-hash" });

        var result = await service.LoginAsync("MASTERADMIN", "wrong");

        result.IsSuccess.Should().BeFalse();
    }

    private sealed record SettingsCounts(int Toggles, int CompanyProfiles, int IndicatorSettings, int PrinterSettings);

    private sealed class FakeSettingsDatabase
    {
        private readonly List<ServiceToggle> _toggles = new();
        private readonly List<CompanyProfile> _companyProfiles = new();
        private readonly List<IndicatorSetting> _indicatorSettings = new();
        private readonly List<PrinterSetting> _printerSettings = new();

        public SettingsCounts Snapshot() => new(
            _toggles.Count, _companyProfiles.Count, _indicatorSettings.Count, _printerSettings.Count);

        public SettingsStartupValidationService CreateService()
        {
            var toggles = new Mock<IServiceToggleRepository>();
            toggles.Setup(x => x.GetAllAsync(It.IsAny<CancellationToken>()))
                .ReturnsAsync(() => _toggles.ToArray());
            toggles.Setup(x => x.AddAsync(It.IsAny<ServiceToggle>(), It.IsAny<CancellationToken>()))
                .Callback<ServiceToggle, CancellationToken>((entity, _) => _toggles.Add(entity))
                .Returns(Task.CompletedTask);

            var companyProfiles = new Mock<ICompanyProfileRepository>();
            companyProfiles.Setup(x => x.GetAsync(It.IsAny<CancellationToken>()))
                .ReturnsAsync(() => _companyProfiles.SingleOrDefault());
            companyProfiles.Setup(x => x.AddAsync(It.IsAny<CompanyProfile>(), It.IsAny<CancellationToken>()))
                .Callback<CompanyProfile, CancellationToken>((entity, _) => _companyProfiles.Add(entity))
                .Returns(Task.CompletedTask);

            var indicators = new Mock<IIndicatorSettingRepository>();
            indicators.Setup(x => x.GetCurrentAsync(It.IsAny<CancellationToken>()))
                .ReturnsAsync(() => _indicatorSettings.SingleOrDefault());
            indicators.Setup(x => x.AddAsync(It.IsAny<IndicatorSetting>(), It.IsAny<CancellationToken>()))
                .Callback<IndicatorSetting, CancellationToken>((entity, _) => _indicatorSettings.Add(entity))
                .Returns(Task.CompletedTask);

            var printers = new Mock<IPrinterSettingRepository>();
            printers.Setup(x => x.GetAsync(It.IsAny<CancellationToken>()))
                .ReturnsAsync(() => _printerSettings.SingleOrDefault());
            printers.Setup(x => x.AddAsync(It.IsAny<PrinterSetting>(), It.IsAny<CancellationToken>()))
                .Callback<PrinterSetting, CancellationToken>((entity, _) => _printerSettings.Add(entity))
                .Returns(Task.CompletedTask);

            var unitOfWork = new Mock<IUnitOfWork>();
            unitOfWork.Setup(x => x.ExecuteInTransactionAsync(
                    It.IsAny<Func<CancellationToken, Task>>(), It.IsAny<CancellationToken>()))
                .Returns<Func<CancellationToken, Task>, CancellationToken>((operation, ct) => operation(ct));

            return new SettingsStartupValidationService(
                toggles.Object, companyProfiles.Object, indicators.Object, printers.Object, unitOfWork.Object);
        }
    }
}
