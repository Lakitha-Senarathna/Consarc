using FluentAssertions;
using Moq;
using TruckMate.Application.Abstractions.Persistence;
using TruckMate.Application.Common;
using TruckMate.Application.Features.Settings.Services;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;

namespace TruckMate.Application.Tests.Features.Settings;

public sealed class SettingsStartupValidationServiceTests
{
    [Fact]
    public async Task ValidateAndRepairAsync_WhenOptionalSettingsAreMissing_RepairsRequiredDefaultsWithoutRequiringConfiguredPrinter()
    {
        var toggles = new Mock<IServiceToggleRepository>();
        toggles
            .Setup(x => x.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<ServiceToggle>());
        toggles
            .Setup(x => x.GetByFeatureAsync(FeatureToggleType.PrintService, It.IsAny<CancellationToken>()))
            .ReturnsAsync((ServiceToggle?)null);

        var companyProfiles = new Mock<ICompanyProfileRepository>();
        companyProfiles
            .Setup(x => x.GetAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync((CompanyProfile?)null);

        var indicatorSettings = new Mock<IIndicatorSettingRepository>();
        indicatorSettings
            .Setup(x => x.GetCurrentAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync((IndicatorSetting?)null);

        var printerSettings = new Mock<IPrinterSettingRepository>();
        printerSettings
            .Setup(x => x.GetAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync((PrinterSetting?)null);

        var unitOfWork = new Mock<IUnitOfWork>();
        unitOfWork
            .Setup(x => x.ExecuteInTransactionAsync(
                It.IsAny<Func<CancellationToken, Task>>(),
                It.IsAny<CancellationToken>()))
            .Returns<Func<CancellationToken, Task>, CancellationToken>((operation, ct) => operation(ct));

        var service = new SettingsStartupValidationService(
            toggles.Object,
            companyProfiles.Object,
            indicatorSettings.Object,
            printerSettings.Object,
            unitOfWork.Object);

        var result = await service.ValidateAndRepairAsync();

        result.IsSuccess.Should().BeTrue();
        result.State.Should().Be(ResultState.SuccessWithWarnings);
        result.Warnings.Should().Contain(x => x.Contains("Company profile", StringComparison.OrdinalIgnoreCase));
        result.Warnings.Should().Contain(x => x.Contains("Indicator settings", StringComparison.OrdinalIgnoreCase));
        result.Warnings.Should().Contain(x => x.Contains("Printer settings", StringComparison.OrdinalIgnoreCase));

        toggles.Verify(x => x.AddAsync(It.IsAny<ServiceToggle>(), It.IsAny<CancellationToken>()), Times.Exactly(6));
        companyProfiles.Verify(x => x.AddAsync(
            It.Is<CompanyProfile>(profile => profile.Name == "Company" && profile.Address == string.Empty),
            It.IsAny<CancellationToken>()), Times.Once);
        indicatorSettings.Verify(x => x.AddAsync(
            It.Is<IndicatorSetting>(setting =>
                !setting.IsEnabled &&
                setting.IndicatorType == IndicatorType.Unknown &&
                setting.SerialPortName == null &&
                setting.IpAddress == null),
            It.IsAny<CancellationToken>()), Times.Once);
        printerSettings.Verify(x => x.AddAsync(
            It.Is<PrinterSetting>(setting => setting.PrinterName == string.Empty),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ValidateAndRepairAsync_WhenDefaultsAlreadyExist_IsIdempotent()
    {
        var toggles = new Mock<IServiceToggleRepository>();
        toggles
            .Setup(x => x.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Enum.GetValues<FeatureToggleType>()
                .Select(feature => new ServiceToggle(feature, false))
                .ToArray());

        var companyProfiles = new Mock<ICompanyProfileRepository>();
        companyProfiles
            .Setup(x => x.GetAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CompanyProfile("Company", string.Empty, null, null, null, null));

        var indicatorSettings = new Mock<IIndicatorSettingRepository>();
        indicatorSettings
            .Setup(x => x.GetCurrentAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateDisabledIndicatorSetting());

        var printerSettings = new Mock<IPrinterSettingRepository>();
        printerSettings
            .Setup(x => x.GetAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PrinterSetting(string.Empty));

        var unitOfWork = new Mock<IUnitOfWork>();
        var service = new SettingsStartupValidationService(
            toggles.Object,
            companyProfiles.Object,
            indicatorSettings.Object,
            printerSettings.Object,
            unitOfWork.Object);

        var result = await service.ValidateAndRepairAsync();

        result.IsSuccess.Should().BeTrue();
        result.State.Should().Be(ResultState.Success);
        result.Warnings.Should().BeEmpty();
        unitOfWork.Verify(x => x.ExecuteInTransactionAsync(
            It.IsAny<Func<CancellationToken, Task>>(),
            It.IsAny<CancellationToken>()), Times.Never);
        toggles.Verify(x => x.AddAsync(It.IsAny<ServiceToggle>(), It.IsAny<CancellationToken>()), Times.Never);
        companyProfiles.Verify(x => x.AddAsync(It.IsAny<CompanyProfile>(), It.IsAny<CancellationToken>()), Times.Never);
        indicatorSettings.Verify(x => x.AddAsync(It.IsAny<IndicatorSetting>(), It.IsAny<CancellationToken>()), Times.Never);
        printerSettings.Verify(x => x.AddAsync(It.IsAny<PrinterSetting>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ValidateAndRepairAsync_WhenDatabaseWriteFails_DoesNotReportSuccessfulRepair()
    {
        var toggles = new Mock<IServiceToggleRepository>();
        toggles
            .Setup(x => x.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<ServiceToggle>());
        var companyProfiles = new Mock<ICompanyProfileRepository>();
        var indicatorSettings = new Mock<IIndicatorSettingRepository>();
        var printerSettings = new Mock<IPrinterSettingRepository>();
        var unitOfWork = new Mock<IUnitOfWork>();
        unitOfWork
            .Setup(x => x.ExecuteInTransactionAsync(
                It.IsAny<Func<CancellationToken, Task>>(),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Database write failed."));
        var service = new SettingsStartupValidationService(
            toggles.Object,
            companyProfiles.Object,
            indicatorSettings.Object,
            printerSettings.Object,
            unitOfWork.Object);

        Func<Task> action = async () => await service.ValidateAndRepairAsync();

        await action.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("Database write failed.");
    }

    private static IndicatorSetting CreateDisabledIndicatorSetting()
    {
        return new IndicatorSetting(
            isEnabled: false,
            indicatorType: IndicatorType.Unknown,
            communicationMode: IndicatorCommunicationMode.Serial,
            protocolProfile: IndicatorProtocolProfile.Default,
            serialPortName: null,
            baudRate: null,
            parity: null,
            dataBits: null,
            stopBits: null,
            ipAddress: null,
            port: null,
            stableHoldMilliseconds: 2000,
            readTimeoutMilliseconds: 500,
            maxReadingAgeMilliseconds: 3000,
            reconnectDelayMilliseconds: 3000,
            minAllowedWeight: 0,
            maxAllowedWeight: 60000,
            enableRawLogging: false);
    }
}
