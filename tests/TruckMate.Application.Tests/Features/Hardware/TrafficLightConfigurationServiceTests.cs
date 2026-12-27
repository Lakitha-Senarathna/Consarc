using FluentAssertions;
using Moq;
using TruckMate.Application.Abstractions.Hardware;
using TruckMate.Application.Abstractions.Security;
using TruckMate.Application.Abstractions.System;
using TruckMate.Application.Common;
using TruckMate.Application.Features.Hardware.Services;
using TruckMate.Application.Hardware.Lights;

namespace TruckMate.Application.Tests.Features.Hardware;

public sealed class TrafficLightConfigurationServiceTests
{
    private sealed class InMemoryTrafficLightSettingsStore : ITrafficLightSettingsStore
    {
        public TrafficLightSettings Stored { get; private set; } = TrafficLightSettings.Disabled;
        public int SaveCount { get; private set; }

        public Task<TrafficLightSettingsLoadResult> LoadAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new TrafficLightSettingsLoadResult(Stored, null));

        public Task SaveAsync(TrafficLightSettings settings, CancellationToken cancellationToken = default)
        {
            Stored = settings;
            SaveCount++;
            return Task.CompletedTask;
        }
    }

    private static IUserContext UserWithRole(int roleId)
    {
        var mock = new Mock<IUserContext>();
        mock.Setup(x => x.GetCurrentUser()).Returns(new CurrentUser
        {
            UserId = 1,
            Username = "user",
            RoleId = roleId,
            IsAuthenticated = true
        });
        return mock.Object;
    }

    [Fact]
    public async Task NonSuperAdmin_CannotReadOrSaveTrafficLightSettings()
    {
        var store = new InMemoryTrafficLightSettingsStore();
        var lightService = new Mock<ITrafficLightService>();
        var sut = new TrafficLightConfigurationService(
            store,
            lightService.Object,
            UserWithRole(AccessPolicy.AdminRoleId),
            Mock.Of<IExceptionLogger>());

        var load = await sut.GetConfigurationAsync();
        load.IsSuccess.Should().BeFalse();

        var save = await sut.SaveAsync(new TrafficLightConfigurationRequest
        {
            IsEnabled = true,
            PortName = "COM3",
            BaudRate = 115200
        });
        save.IsSuccess.Should().BeFalse();
        store.SaveCount.Should().Be(0);
        lightService.Verify(x => x.ApplyConfigurationAsync(It.IsAny<TrafficLightSettings>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task SaveAsync_WhenEnabledWithoutPort_FailsValidation()
    {
        var store = new InMemoryTrafficLightSettingsStore();
        var lightService = new Mock<ITrafficLightService>();
        var sut = new TrafficLightConfigurationService(
            store,
            lightService.Object,
            UserWithRole(AccessPolicy.SuperAdminRoleId),
            Mock.Of<IExceptionLogger>());

        var result = await sut.SaveAsync(new TrafficLightConfigurationRequest
        {
            IsEnabled = true,
            PortName = "   ",
            BaudRate = 115200
        });

        result.IsSuccess.Should().BeFalse();
        store.SaveCount.Should().Be(0);
    }

    [Fact]
    public async Task SaveAsync_WhenValid_PersistsAndAppliesConfiguration()
    {
        var store = new InMemoryTrafficLightSettingsStore();
        var appliedStatus = new TrafficLightStatus
        {
            ConnectionState = TrafficLightConnectionState.Connected,
            PortName = "COM4",
            BaudRate = 115200
        };
        var lightService = new Mock<ITrafficLightService>();
        lightService.Setup(x => x.Status).Returns(appliedStatus);

        var sut = new TrafficLightConfigurationService(
            store,
            lightService.Object,
            UserWithRole(AccessPolicy.SuperAdminRoleId),
            Mock.Of<IExceptionLogger>());

        var result = await sut.SaveAsync(new TrafficLightConfigurationRequest
        {
            IsEnabled = true,
            PortName = " COM4 ",
            BaudRate = 115200
        });

        result.IsSuccess.Should().BeTrue();
        result.Value.Should().Be(appliedStatus);
        store.SaveCount.Should().Be(1);
        store.Stored.IsEnabled.Should().BeTrue();
        store.Stored.PortName.Should().Be("COM4");
        store.Stored.BaudRate.Should().Be(115200);
        lightService.Verify(
            x => x.ApplyConfigurationAsync(
                It.Is<TrafficLightSettings>(s => s.IsEnabled && s.PortName == "COM4" && s.BaudRate == 115200),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task TestSignalAsync_DelegatesToTrafficLightService()
    {
        var store = new InMemoryTrafficLightSettingsStore();
        var lightService = new Mock<ITrafficLightService>();
        var expected = new TrafficLightCommandResult(
            true,
            "Sent \"LEFT\" to ESP32 (COM4).",
            new TrafficLightStatus
            {
                ConnectionState = TrafficLightConnectionState.Connected,
                ActiveSignal = TrafficLightSignalState.LeftGreen,
                PortName = "COM4"
            });
        lightService
            .Setup(x => x.SendSignalAsync(TrafficLightSignalState.LeftGreen, It.IsAny<CancellationToken>()))
            .ReturnsAsync(expected);

        var sut = new TrafficLightConfigurationService(
            store,
            lightService.Object,
            UserWithRole(AccessPolicy.SuperAdminRoleId),
            Mock.Of<IExceptionLogger>());

        var result = await sut.TestSignalAsync(TrafficLightSignalState.LeftGreen);

        result.IsSuccess.Should().BeTrue();
        result.Value.Should().Be(expected);
    }
}
