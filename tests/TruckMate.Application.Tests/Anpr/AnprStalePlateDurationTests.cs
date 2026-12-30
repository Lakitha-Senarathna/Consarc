using FluentAssertions;
using Moq;
using TruckMate.Application.Abstractions.Anpr;
using TruckMate.Application.Abstractions.Security;
using TruckMate.Application.Anpr;
using TruckMate.Application.Common;
using TruckMate.Application.Features.Anpr.Services;

namespace TruckMate.Application.Tests.Anpr;

/// <summary>The configurable "Stale Plate Protection Duration": limits, who may change it, and how it is applied.</summary>
public sealed class AnprStalePlateDurationTests
{
    private const string Url = "http://192.168.1.100/ISAPI/Event/notification/alertStream";

    // ---- limits ---------------------------------------------------------------------------------------------------

    [Fact]
    public void TheDefault_IsTwoMinutes_AndTheRangeIs15To600Seconds()
    {
        AnprStalePlateProtection.DefaultSeconds.Should().Be(120);
        AnprStalePlateProtection.MinSeconds.Should().Be(15);
        AnprStalePlateProtection.MaxSeconds.Should().Be(600);

        AnprCameraSettings.Disabled.StalePlateProtectionSeconds.Should().Be(120);
        new AnprCameraSettings(true, Url, "u", "p", AnprAuthenticationMode.Digest).StalePlateProtectionSeconds.Should().Be(120);
        AnprServiceStatus.Initial.StalePlateProtectionSeconds.Should().Be(120);
        new AnprConfigurationRequest().StalePlateProtectionSeconds.Should().Be(120);
    }

    [Theory]
    [InlineData(15)]
    [InlineData(16)]
    [InlineData(120)]
    [InlineData(599)]
    [InlineData(600)]
    public void ValuesInsideTheRange_AreAccepted(int seconds)
    {
        AnprSettingsValidator.ValidateStalePlateProtection(seconds).Should().BeNull();
        AnprSettingsValidator.Validate(Settings(seconds), requireComplete: true).IsValid.Should().BeTrue();
    }

    [Theory]
    [InlineData(14)]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(601)]
    [InlineData(100000)]
    public void ValuesOutsideTheRange_AreRejected_WithAFriendlyMessage(int seconds)
    {
        AnprSettingsValidator.ValidateStalePlateProtection(seconds).Should().Contain("between 15 and 600 seconds");

        var result = AnprSettingsValidator.Validate(Settings(seconds), requireComplete: true);
        result.IsValid.Should().BeFalse();
        result.ErrorText.Should().Contain("Stale Plate Protection Duration");
    }

    [Fact]
    public void TheRange_IsAlsoChecked_WhenTheServiceIsDisabledAndIncomplete()
    {
        var disabled = new AnprCameraSettings(false, string.Empty, string.Empty, null, AnprAuthenticationMode.Digest, 5);

        AnprSettingsValidator.Validate(disabled, requireComplete: false).IsValid.Should().BeFalse();
    }

    [Fact]
    public void SettingsKeepTheDuration_WhenOtherPartsChange_AndSameConnectionIgnoresIt()
    {
        var a = Settings(300);

        a.WithPassword("x").StalePlateProtectionSeconds.Should().Be(300);
        a.WithEnabled(false).StalePlateProtectionSeconds.Should().Be(300);
        a.WithStalePlateProtectionSeconds(45).StalePlateProtectionSeconds.Should().Be(45);

        a.SameConnectionAs(a.WithStalePlateProtectionSeconds(45)).Should().BeTrue("only the duration differs");
        a.SameConnectionAs(a.WithPassword("different")).Should().BeFalse();
        a.SameConnectionAs(a.WithEnabled(false)).Should().BeFalse();
    }

    // ---- the coordinator honours a configured / changed duration -------------------------------------------------

    private sealed class Clock
    {
        public DateTime Now { get; set; } = new(2026, 11, 17, 10, 0, 0, DateTimeKind.Utc);
        public void Advance(int seconds) => Now = Now.AddSeconds(seconds);
    }

    [Theory]
    [InlineData(15)]
    [InlineData(120)]
    [InlineData(600)]
    public void TheSamePlate_IsIgnoredUntilTheConfiguredDurationHasPassedWithoutASighting(int seconds)
    {
        var clock = new Clock();
        var coordinator = new AnprVehicleNumberCoordinator(() => clock.Now, stalePlateWindow: TimeSpan.FromSeconds(seconds));
        coordinator.StartNewForm("WP-1234");

        clock.Advance(seconds - 1);
        coordinator.OnPlateDetected("WP-1234", string.Empty).Action.Should().Be(AnprFieldAction.Ignore, "still inside the protection window");

        // The sighting above renewed the window; let a full window pass in silence.
        clock.Advance(seconds + 1);
        coordinator.OnPlateDetected("WP-1234", string.Empty).Action.Should().Be(AnprFieldAction.FillField, "the window ended");
    }

    [Fact]
    public void ChangingTheDuration_AtRuntime_AppliesToTheNextDetection_WithoutANewCoordinator()
    {
        var clock = new Clock();
        var coordinator = new AnprVehicleNumberCoordinator(() => clock.Now); // default 120 s
        coordinator.StalePlateWindow.Should().Be(TimeSpan.FromSeconds(120));
        coordinator.StartNewForm("WP-1234");

        clock.Advance(60);
        coordinator.OnPlateDetected("WP-1234", string.Empty).Action.Should().Be(AnprFieldAction.Ignore);

        coordinator.StalePlateWindow = TimeSpan.FromSeconds(30); // an Admin shortens it while the app is running
        clock.Advance(31);
        coordinator.OnPlateDetected("WP-1234", string.Empty).Action.Should().Be(AnprFieldAction.FillField, "the shorter window applies at once");

        coordinator.StartNewForm("WP-1234");
        coordinator.StalePlateWindow = TimeSpan.FromSeconds(600); // and lengthens it again
        clock.Advance(300);
        coordinator.OnPlateDetected("WP-1234", string.Empty).Action.Should().Be(AnprFieldAction.Ignore, "the longer window applies at once");
    }

    [Fact]
    public void ADifferentVehicle_IsAccepted_Immediately_WhateverTheDuration()
    {
        var clock = new Clock();
        var coordinator = new AnprVehicleNumberCoordinator(() => clock.Now, stalePlateWindow: TimeSpan.FromSeconds(600));
        coordinator.StartNewForm("WP-1234");

        coordinator.OnPlateDetected("CP-5555", string.Empty).Action.Should().Be(AnprFieldAction.FillField);
    }

    [Fact]
    public void ManualEntry_IsNeverBlocked_NorAnOperatorCorrectionOverridden_ByTheProtection()
    {
        var clock = new Clock();
        var coordinator = new AnprVehicleNumberCoordinator(() => clock.Now, stalePlateWindow: TimeSpan.FromSeconds(600));
        coordinator.StartNewForm("WP-1234");

        coordinator.OnOperatorEdit("WP-1234"); // the operator deliberately re-weighs the same truck
        coordinator.OnPlateDetected("WP-1234", "WP-1234").Action.Should().Be(AnprFieldAction.Ignore, "already what the operator typed");
        coordinator.OnPlateDetected("CP-5555", "WP-1234").Action.Should().Be(AnprFieldAction.ShowSuggestion, "never overwrites the correction");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void ANonPositiveWindow_IsRejected(int seconds)
    {
        var coordinator = new AnprVehicleNumberCoordinator();

        var act = () => coordinator.StalePlateWindow = TimeSpan.FromSeconds(seconds);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    // ---- who may change it, and how --------------------------------------------------------------------------------

    private sealed class FakeStore : IAnprSettingsStore
    {
        public AnprSettingsLoadResult Stored { get; set; } = AnprSettingsLoadResult.Default;
        public int SaveCalls { get; private set; }
        public AnprCameraSettings? LastSaved { get; private set; }

        public Task<AnprSettingsLoadResult> LoadAsync(CancellationToken cancellationToken = default) => Task.FromResult(Stored);

        public Task SaveAsync(AnprCameraSettings settings, CancellationToken cancellationToken = default)
        {
            SaveCalls++;
            LastSaved = settings;
            Stored = new AnprSettingsLoadResult(settings, null);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeCamera : IAnprCameraService
    {
        public AnprServiceStatus Status => AnprServiceStatus.Initial;
        public event EventHandler<AnprPlateDetection>? PlateDetected { add { } remove { } }
        public event EventHandler<AnprServiceStatus>? StatusChanged { add { } remove { } }
        public List<AnprCameraSettings> Applied { get; } = new();
        public int Tests { get; private set; }

        public Task StartAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task StopAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task ApplyConfigurationAsync(AnprCameraSettings settings, CancellationToken cancellationToken = default)
        {
            Applied.Add(settings);
            return Task.CompletedTask;
        }

        public Task<AnprConnectionTestResult> TestConnectionAsync(AnprCameraSettings settings, CancellationToken cancellationToken = default)
        {
            Tests++;
            return Task.FromResult(new AnprConnectionTestResult(AnprTestOutcome.Success, "ok"));
        }
    }

    private sealed class NullLog : IAnprEventLog
    {
        public void Info(string message) { }
        public void Error(string message, Exception? exception = null) { }
    }

    private static (AnprConfigurationService Service, FakeStore Store, FakeCamera Camera) Create(int roleId)
    {
        var store = new FakeStore
        {
            Stored = new AnprSettingsLoadResult(new AnprCameraSettings(true, Url, "admin", "stored-secret", AnprAuthenticationMode.Digest), null)
        };
        var camera = new FakeCamera();
        var user = new Mock<IUserContext>();
        user.Setup(u => u.GetCurrentUser()).Returns(new CurrentUser { UserId = 1, Username = "u", RoleId = roleId, IsAuthenticated = true });

        return (new AnprConfigurationService(store, camera, user.Object, new NullLog()), store, camera);
    }

    [Theory]
    [InlineData(AccessPolicy.AdminRoleId)]
    [InlineData(AccessPolicy.SuperAdminRoleId)]
    [InlineData(AccessPolicy.EmbeddedSuperAdminRoleId)]
    public async Task AdminAndSuperAdmin_CanChangeTheDuration_AndEverythingElseIsCarriedOver(int roleId)
    {
        var (service, store, camera) = Create(roleId);

        var result = await service.SaveStalePlateProtectionSecondsAsync(300);

        result.IsSuccess.Should().BeTrue(result.Error);
        store.LastSaved!.StalePlateProtectionSeconds.Should().Be(300);
        store.LastSaved.CameraApiUrl.Should().Be(Url);
        store.LastSaved.Username.Should().Be("admin");
        store.LastSaved.Password.Should().Be("stored-secret", "the credentials are carried over untouched");
        store.LastSaved.IsEnabled.Should().BeTrue();
        camera.Applied.Should().ContainSingle().Which.StalePlateProtectionSeconds.Should().Be(300);
    }

    [Theory]
    [InlineData(AccessPolicy.AuditorRoleId)]
    [InlineData(AccessPolicy.OperatorRoleId)]
    public async Task AuditorAndOperator_CannotChangeOrReadTheDuration(int roleId)
    {
        var (service, store, camera) = Create(roleId);

        (await service.SaveStalePlateProtectionSecondsAsync(300)).IsSuccess.Should().BeFalse();
        (await service.GetStalePlateProtectionSecondsAsync()).IsSuccess.Should().BeFalse();

        store.SaveCalls.Should().Be(0);
        camera.Applied.Should().BeEmpty();
    }

    [Theory]
    [InlineData(14)]
    [InlineData(601)]
    [InlineData(-1)]
    public async Task OutOfRangeValues_AreRefused_WithoutWritingAnything(int seconds)
    {
        var (service, store, camera) = Create(AccessPolicy.AdminRoleId);

        var result = await service.SaveStalePlateProtectionSecondsAsync(seconds);

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Contain("between 15 and 600 seconds");
        store.SaveCalls.Should().Be(0);
        camera.Applied.Should().BeEmpty();
    }

    [Fact]
    public async Task AnAdmin_CanReadTheCurrentDuration()
    {
        var (service, store, _) = Create(AccessPolicy.AdminRoleId);
        store.Stored = new AnprSettingsLoadResult(store.Stored.Settings.WithStalePlateProtectionSeconds(240), null);

        var result = await service.GetStalePlateProtectionSecondsAsync();

        result.IsSuccess.Should().BeTrue();
        result.Value.Should().Be(240);
    }

    [Fact]
    public async Task WithNothingStored_TheAdminSeesTheDefault_AndCanStillSetIt()
    {
        var (service, store, _) = Create(AccessPolicy.AdminRoleId);
        store.Stored = AnprSettingsLoadResult.Default;

        (await service.GetStalePlateProtectionSecondsAsync()).Value.Should().Be(120);
        (await service.SaveStalePlateProtectionSecondsAsync(90)).IsSuccess.Should().BeTrue();

        store.LastSaved!.IsEnabled.Should().BeFalse("ANPR stays disabled until a Super Admin configures the camera");
        store.LastSaved.StalePlateProtectionSeconds.Should().Be(90);
    }

    [Fact]
    public async Task WhenTheStoredSettingsHaveAProblem_TheAdminChangeIsRefused_SoCredentialsAreNeverWipedOut()
    {
        var (service, store, camera) = Create(AccessPolicy.AdminRoleId);
        store.Stored = new AnprSettingsLoadResult(
            new AnprCameraSettings(true, Url, string.Empty, null, AnprAuthenticationMode.Digest),
            "The saved camera credentials cannot be read on this computer. Enter the user name and password again and save.");

        var result = await service.SaveStalePlateProtectionSecondsAsync(300);

        result.IsSuccess.Should().BeFalse();
        result.Error.Should().Contain("Super Admin");
        store.SaveCalls.Should().Be(0);
        camera.Applied.Should().BeEmpty();
    }

    [Fact]
    public async Task AdminCannotChangeTheCameraConfiguration_OrTestTheConnection_OnlyTheDuration()
    {
        var (service, store, camera) = Create(AccessPolicy.AdminRoleId);
        var request = new AnprConfigurationRequest
        {
            IsEnabled = true, CameraApiUrl = Url, Username = "admin", NewPassword = "x", StalePlateProtectionSeconds = 200
        };

        (await service.SaveAsync(request)).IsSuccess.Should().BeFalse();
        (await service.TestConnectionAsync(request)).IsSuccess.Should().BeFalse();
        (await service.GetConfigurationAsync()).IsSuccess.Should().BeFalse();

        store.SaveCalls.Should().Be(0);
        camera.Applied.Should().BeEmpty();
        camera.Tests.Should().Be(0);
    }

    [Fact]
    public async Task SuperAdmin_SavesTheDuration_WithTheRestOfTheConfiguration_AndSeesItWhenLoading()
    {
        var (service, store, camera) = Create(AccessPolicy.SuperAdminRoleId);

        var saved = await service.SaveAsync(new AnprConfigurationRequest
        {
            IsEnabled = true, CameraApiUrl = Url, SnapshotUrl = "http://192.168.1.100/ISAPI/Streaming/channels/101/picture", Username = "admin", NewPassword = null, StalePlateProtectionSeconds = 45
        });

        saved.IsSuccess.Should().BeTrue(saved.Error);
        store.LastSaved!.StalePlateProtectionSeconds.Should().Be(45);
        store.LastSaved.Password.Should().Be("stored-secret");
        camera.Applied.Single().StalePlateProtectionSeconds.Should().Be(45);

        (await service.GetConfigurationAsync()).Value!.StalePlateProtectionSeconds.Should().Be(45);
    }

    [Fact]
    public async Task SuperAdminSave_WithAnOutOfRangeDuration_IsRefused_WithTheRangeMessage()
    {
        var (service, store, _) = Create(AccessPolicy.SuperAdminRoleId);

        var saved = await service.SaveAsync(new AnprConfigurationRequest
        {
            IsEnabled = true, CameraApiUrl = Url, Username = "admin", StalePlateProtectionSeconds = 10
        });

        saved.IsSuccess.Should().BeFalse();
        saved.Error.Should().Contain("between 15 and 600 seconds");
        store.SaveCalls.Should().Be(0);
    }

    [Fact]
    public async Task AnAccessPolicyError_FromTheStore_IsReportedFriendly_AndNothingIsApplied()
    {
        var (service, store, camera) = Create(AccessPolicy.SuperAdminRoleId);
        var failing = new FailingAccessStore(store);
        var user = new Mock<IUserContext>();
        user.Setup(u => u.GetCurrentUser()).Returns(new CurrentUser { UserId = 1, Username = "u", RoleId = AccessPolicy.SuperAdminRoleId, IsAuthenticated = true });
        var guarded = new AnprConfigurationService(failing, camera, user.Object, new NullLog());

        var saved = await guarded.SaveAsync(new AnprConfigurationRequest
        {
            IsEnabled = true,
            CameraApiUrl = Url,
            SnapshotUrl = "http://192.168.1.100/ISAPI/Streaming/channels/101/picture",
            Username = "admin"
        });

        saved.IsSuccess.Should().BeFalse();
        saved.Error.Should().Contain("Anpr:OperatorGroup");
        camera.Applied.Should().BeEmpty();
    }

    private sealed class FailingAccessStore : IAnprSettingsStore
    {
        private readonly FakeStore _inner;

        public FailingAccessStore(FakeStore inner) => _inner = inner;

        public Task<AnprSettingsLoadResult> LoadAsync(CancellationToken cancellationToken = default) => _inner.LoadAsync(cancellationToken);

        public Task SaveAsync(AnprCameraSettings settings, CancellationToken cancellationToken = default) =>
            throw new AnprSettingsAccessException("The Windows group 'X' configured as Anpr:OperatorGroup cannot be resolved on this computer.");
    }

    private static AnprCameraSettings Settings(int seconds) =>
        new(true, Url, "admin", "secret", AnprAuthenticationMode.Digest, seconds, snapshotUrl: "http://192.168.1.100/ISAPI/Streaming/channels/101/picture");
}
