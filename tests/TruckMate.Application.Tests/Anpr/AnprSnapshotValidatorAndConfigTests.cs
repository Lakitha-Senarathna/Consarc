using FluentAssertions;
using TruckMate.Application.Abstractions.Anpr;
using TruckMate.Application.Abstractions.Security;
using TruckMate.Application.Anpr;
using TruckMate.Application.Common;
using TruckMate.Application.Features.Anpr.Services;

namespace TruckMate.Application.Tests.Anpr;

public sealed class AnprSnapshotValidatorAndConfigTests
{
    private sealed class MemorySettingsStore : IAnprSettingsStore
    {
        public AnprCameraSettings Stored { get; private set; } = AnprCameraSettings.Disabled;

        public Task<AnprSettingsLoadResult> LoadAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new AnprSettingsLoadResult(Stored, null));

        public Task SaveAsync(AnprCameraSettings settings, CancellationToken cancellationToken = default)
        {
            Stored = settings;
            return Task.CompletedTask;
        }
    }

    private sealed class StubCameraService : IAnprCameraService
    {
        public AnprServiceStatus Status => AnprServiceStatus.Initial;
        public event EventHandler<AnprPlateDetection>? PlateDetected { add { } remove { } }
        public event EventHandler<AnprServiceStatus>? StatusChanged { add { } remove { } }
        public Task StartAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task StopAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task ApplyConfigurationAsync(AnprCameraSettings settings, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<AnprConnectionTestResult> TestConnectionAsync(AnprCameraSettings settings, CancellationToken cancellationToken = default) =>
            Task.FromResult(new AnprConnectionTestResult(AnprTestOutcome.Success, "OK"));
    }

    private sealed class StubEventLog : IAnprEventLog
    {
        public void Info(string message) { }
        public void Error(string message, Exception? exception = null) { }
    }

    private sealed class SuperAdminUserContext : IUserContext
    {
        public CurrentUser GetCurrentUser() => new()
        {
            UserId = 1,
            Username = "super",
            RoleId = AccessPolicy.SuperAdminRoleId,
            IsAuthenticated = true
        };
        public void SetCurrentUser(CurrentUser user) { }
        public void Clear() { }
    }

    [Fact]
    public void Validator_AcceptsValidSnapshotUrl_AndRejectsInvalidOnes()
    {
        var valid = new AnprCameraSettings(
            true,
            "http://192.168.1.100/ISAPI/Event/notification/alertStream",
            "admin",
            "secret",
            AnprAuthenticationMode.Digest,
            snapshotUrl: "http://192.168.1.100/ISAPI/Streaming/channels/101/picture");

        AnprSettingsValidator.Validate(valid, requireComplete: true).IsValid.Should().BeTrue();

        var badScheme = new AnprCameraSettings(
            true,
            "http://192.168.1.100/ISAPI/Event/notification/alertStream",
            "admin",
            "secret",
            AnprAuthenticationMode.Digest,
            snapshotUrl: "ftp://192.168.1.100/pic.jpg");

        AnprSettingsValidator.Validate(badScheme, requireComplete: true).IsValid.Should().BeFalse();

        var withCredentials = new AnprCameraSettings(
            true,
            "http://192.168.1.100/ISAPI/Event/notification/alertStream",
            "admin",
            "secret",
            AnprAuthenticationMode.Digest,
            snapshotUrl: "http://admin:secret@192.168.1.100/pic.jpg");

        AnprSettingsValidator.Validate(withCredentials, requireComplete: true).IsValid.Should().BeFalse();
    }

    [Fact]
    public async Task ConfigurationService_SavesAndReturnsSnapshotUrl()
    {
        var store = new MemorySettingsStore();
        var service = new AnprConfigurationService(store, new StubCameraService(), new SuperAdminUserContext(), new StubEventLog());

        var save = await service.SaveAsync(new AnprConfigurationRequest
        {
            IsEnabled = true,
            CameraApiUrl = "http://192.168.1.100/ISAPI/Event/notification/alertStream",
            SnapshotUrl = "http://192.168.1.100/ISAPI/Streaming/channels/101/picture",
            Username = "admin",
            NewPassword = "pw",
            AuthenticationMode = AnprAuthenticationMode.Digest
        });

        save.IsSuccess.Should().BeTrue();
        var loaded = await service.GetConfigurationAsync();
        loaded.IsSuccess.Should().BeTrue();
        loaded.Value!.SnapshotUrl.Should().Be("http://192.168.1.100/ISAPI/Streaming/channels/101/picture");
    }

    [Fact]
    public void TargetSnapshotDimensions_Are224By224()
    {
        AnprSnapshotDimensions.TargetWidth.Should().Be(224);
        AnprSnapshotDimensions.TargetHeight.Should().Be(224);
    }
}
