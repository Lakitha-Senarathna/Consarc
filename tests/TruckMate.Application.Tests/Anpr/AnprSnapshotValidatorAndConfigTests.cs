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

        var missingSnapshotUrl = new AnprCameraSettings(
            true,
            "http://192.168.1.100/ISAPI/Event/notification/alertStream",
            "admin",
            "secret",
            AnprAuthenticationMode.Digest,
            snapshotUrl: "");

        var missingResult = AnprSettingsValidator.Validate(missingSnapshotUrl, requireComplete: true);
        missingResult.IsValid.Should().BeFalse();
        missingResult.ErrorText.Should().Contain("Snapshot URL is required");
        AnprSettingsValidator.Validate(missingSnapshotUrl.WithEnabled(false), requireComplete: false).IsValid.Should().BeTrue();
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
    public void TargetSnapshotDimensions_Are640By480()
    {
        AnprSnapshotDimensions.TargetWidth.Should().Be(640);
        AnprSnapshotDimensions.TargetHeight.Should().Be(480);
    }

    [Fact]
    public void Validator_ValidatesBackCameraIndependently()
    {
        var onlyBackEnabled = new AnprCameraSettings(
            isEnabled: false,
            cameraApiUrl: string.Empty,
            username: string.Empty,
            password: null,
            authenticationMode: AnprAuthenticationMode.Digest,
            backCamera: new AnprCameraEndpointSettings(
                isEnabled: true,
                cameraApiUrl: "http://192.168.1.101/ISAPI/Event/notification/alertStream",
                username: "backadmin",
                password: "secret",
                authenticationMode: AnprAuthenticationMode.Digest,
                snapshotUrl: "http://192.168.1.101/ISAPI/Streaming/channels/101/picture"));

        AnprSettingsValidator.Validate(onlyBackEnabled, requireComplete: false).IsValid.Should().BeTrue();

        var invalidBack = new AnprCameraSettings(
            isEnabled: true,
            cameraApiUrl: "http://192.168.1.100/ISAPI/Event/notification/alertStream",
            username: "admin",
            password: "secret",
            authenticationMode: AnprAuthenticationMode.Digest,
            backCamera: new AnprCameraEndpointSettings(
                isEnabled: true,
                cameraApiUrl: "not-a-url",
                username: string.Empty,
                password: null,
                authenticationMode: AnprAuthenticationMode.Digest));

        var result = AnprSettingsValidator.Validate(invalidBack, requireComplete: true);
        result.IsValid.Should().BeFalse();
        result.ErrorText.Should().Contain("Back Camera:");
    }

    [Fact]
    public async Task ConfigurationService_SavesLoadsAndPreservesIndependentFrontAndBackCredentials()
    {
        var store = new MemorySettingsStore();
        var service = new AnprConfigurationService(store, new StubCameraService(), new SuperAdminUserContext(), new StubEventLog());

        var save = await service.SaveAsync(new AnprConfigurationRequest
        {
            IsEnabled = true,
            CameraApiUrl = "http://192.168.1.100/ISAPI/Event/notification/alertStream",
            SnapshotUrl = "http://192.168.1.100/snap1.jpg",
            Username = "frontuser",
            NewPassword = "frontpw",
            AuthenticationMode = AnprAuthenticationMode.Digest,
            BackCamera = new AnprEndpointConfigurationRequest
            {
                IsEnabled = true,
                CameraApiUrl = "http://192.168.1.101/ISAPI/Event/notification/alertStream",
                SnapshotUrl = "http://192.168.1.101/snap2.jpg",
                Username = "backuser",
                NewPassword = "backpw",
                AuthenticationMode = AnprAuthenticationMode.Basic
            }
        });

        save.IsSuccess.Should().BeTrue();
        store.Stored.Password.Should().Be("frontpw");
        store.Stored.BackCamera.Password.Should().Be("backpw");

        // Saving with blank passwords keeps both existing passwords intact.
        var update = await service.SaveAsync(new AnprConfigurationRequest
        {
            IsEnabled = true,
            CameraApiUrl = "http://192.168.1.100/ISAPI/Event/notification/alertStream",
            SnapshotUrl = "http://192.168.1.100/snap1.jpg",
            Username = "frontuser",
            NewPassword = null,
            AuthenticationMode = AnprAuthenticationMode.Digest,
            BackCamera = new AnprEndpointConfigurationRequest
            {
                IsEnabled = true,
                CameraApiUrl = "http://192.168.1.101/ISAPI/Event/notification/alertStream",
                SnapshotUrl = "http://192.168.1.101/snap2.jpg",
                Username = "backuser",
                NewPassword = string.Empty,
                AuthenticationMode = AnprAuthenticationMode.Basic
            }
        });

        update.IsSuccess.Should().BeTrue();
        store.Stored.Password.Should().Be("frontpw");
        store.Stored.BackCamera.Password.Should().Be("backpw");

        var loaded = await service.GetConfigurationAsync();
        loaded.IsSuccess.Should().BeTrue();
        loaded.Value!.BackCamera.Should().NotBeNull();
        loaded.Value!.BackCamera!.IsEnabled.Should().BeTrue();
        loaded.Value!.BackCamera!.HasStoredPassword.Should().BeTrue();
        loaded.Value!.BackCamera!.SnapshotUrl.Should().Be("http://192.168.1.101/snap2.jpg");

        var backTest = await service.TestBackConnectionAsync(new AnprConfigurationRequest
        {
            BackCamera = new AnprEndpointConfigurationRequest
            {
                IsEnabled = true,
                CameraApiUrl = "http://192.168.1.101/ISAPI/Event/notification/alertStream",
                SnapshotUrl = "http://192.168.1.101/snap2.jpg",
                Username = "backuser",
                NewPassword = null,
                AuthenticationMode = AnprAuthenticationMode.Basic
            }
        });
        backTest.IsSuccess.Should().BeTrue();
        backTest.Value!.IsSuccess.Should().BeTrue();
    }
}
