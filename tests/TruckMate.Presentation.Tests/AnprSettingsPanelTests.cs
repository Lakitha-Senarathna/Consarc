using System.Windows.Controls;
using FluentAssertions;
using TruckMate.Application.Anpr;
using TruckMate.Application.Common;
using TruckMate.Application.Features.Anpr.Services;
using TruckMate.Presentation.Wpf.ViewModels.SuperAdmin;
using TruckMate.Presentation.Wpf.Views.SuperAdmin;

namespace TruckMate.Presentation.Tests;

/// <summary>The ANPR Camera tab of the Super Admin settings screen, using the real panel, view model and service.</summary>
public sealed class AnprSettingsPanelTests
{
    private const string Url = "http://192.168.1.100/ISAPI/Event/notification/alertStream";

    private sealed class Tab : IDisposable
    {
        public Tab(int roleId = AccessPolicy.SuperAdminRoleId)
        {
            Store = new InMemoryAnprStore();
            Camera = new FakeAnprCamera();
            var service = new AnprConfigurationService(Store, Camera, new FakeUserContext(roleId), new FakeAnprEventLog());
            ViewModel = new AnprCameraSettingsViewModel(service, Camera, new FakeAnprEventLog());
            Panel = new AnprCameraSettingsPanel { DataContext = ViewModel };
            PasswordBox = (PasswordBox)Panel.FindName("CameraPasswordBox");

            Panel.Measure(new System.Windows.Size(1100, 900));
            Panel.Arrange(new System.Windows.Rect(0, 0, 1100, 900));
            Panel.UpdateLayout();
        }

        public InMemoryAnprStore Store { get; }
        public FakeAnprCamera Camera { get; }
        public AnprCameraSettingsViewModel ViewModel { get; }
        public AnprCameraSettingsPanel Panel { get; }
        public PasswordBox PasswordBox { get; }

        public void Fill(
            string url = Url,
            string user = "admin",
            string password = "Sup3r-Secret",
            bool enabled = true,
            string snapshotUrl = "http://192.168.1.100/ISAPI/Streaming/channels/101/picture")
        {
            ViewModel.CameraApiUrl = url;
            ViewModel.SnapshotUrl = snapshotUrl;
            ViewModel.Username = user;
            ViewModel.IsEnabled = enabled;
            PasswordBox.Password = password; // raises PasswordChanged, which the panel forwards to the view model
        }

        public async Task SaveAsync()
        {
            ViewModel.SaveCommand.Execute(null);
            await SettleAsync();
        }

        public async Task TestAsync()
        {
            ViewModel.TestCommand.Execute(null);
            await SettleAsync();
        }

        private async Task SettleAsync()
        {
            for (var i = 0; i < 200 && ViewModel.IsBusy; i++)
                await Task.Delay(10);

            await WpfTestHost.DrainAsync();
        }

        public void Dispose() => ViewModel.Dispose();
    }

    [Fact]
    public Task Load_ShowsTheSavedConfiguration_WithoutExposingThePassword() => WpfTestHost.RunAsync(async () =>
    {
        using var tab = new Tab();
        tab.Store.Stored = new(new AnprCameraSettings(true, Url, "admin", "Sup3r-Secret", AnprAuthenticationMode.Basic), null);

        await tab.ViewModel.LoadAsync();

        tab.ViewModel.IsEnabled.Should().BeTrue();
        tab.ViewModel.CameraApiUrl.Should().Be(Url);
        tab.ViewModel.Username.Should().Be("admin");
        tab.ViewModel.AuthenticationMode.Should().Be(AnprAuthenticationMode.Basic);
        tab.ViewModel.HasStoredPassword.Should().BeTrue();
        tab.ViewModel.PasswordHint.Should().Contain("Leave blank to keep");
        tab.PasswordBox.Password.Should().BeEmpty("the saved password is never shown or loaded into the box");
        tab.ViewModel.GetType().GetProperties().Select(p => p.Name).Should().NotContain(n => n.Contains("Password") && n != "PasswordHint" && n != "HasStoredPassword");
    });

    [Fact]
    public Task NothingSaved_DefaultsToDisabled() => WpfTestHost.RunAsync(async () =>
    {
        using var tab = new Tab();

        await tab.ViewModel.LoadAsync();

        tab.ViewModel.IsEnabled.Should().BeFalse();
        tab.ViewModel.StatusText.Should().Be("Disabled");
        tab.ViewModel.HasStoredPassword.Should().BeFalse();
    });

    [Fact]
    public Task Save_PersistsAndRestartsTheListener_ThenClearsThePasswordBox() => WpfTestHost.RunAsync(async () =>
    {
        using var tab = new Tab();
        tab.Fill();

        await tab.SaveAsync();

        tab.Store.SaveCalls.Should().Be(1);
        tab.Store.Stored.Settings.Password.Should().Be("Sup3r-Secret");
        tab.Store.Stored.Settings.IsEnabled.Should().BeTrue();
        tab.Camera.Applied.Should().ContainSingle();
        tab.ViewModel.MessageKind.Should().Be("Success");
        tab.ViewModel.Message.Should().Contain("saved");
        tab.ViewModel.HasStoredPassword.Should().BeTrue();
        tab.PasswordBox.Password.Should().BeEmpty("the password does not stay in the UI after saving");
        WpfTestHost.SnapshotIfRequested(tab.Panel, "anpr-settings-saved", 900, 900);
    });

    [Fact]
    public Task Save_WithBlankPassword_KeepsTheStoredOne() => WpfTestHost.RunAsync(async () =>
    {
        using var tab = new Tab();
        tab.Store.Stored = new(new AnprCameraSettings(true, Url, "admin", "keep-me", AnprAuthenticationMode.Digest, snapshotUrl: "http://192.168.1.100/ISAPI/Streaming/channels/101/picture"), null);
        await tab.ViewModel.LoadAsync();

        tab.ViewModel.Username = "operator";
        await tab.SaveAsync();

        tab.Store.Stored.Settings.Username.Should().Be("operator");
        tab.Store.Stored.Settings.Password.Should().Be("keep-me");
    });

    [Fact]
    public Task Save_WithAnInvalidUrl_ShowsAFriendlyMessage_AndWritesNothing() => WpfTestHost.RunAsync(async () =>
    {
        using var tab = new Tab();
        tab.Fill(url: "192.168.1.100/stream");

        await tab.SaveAsync();

        tab.Store.SaveCalls.Should().Be(0);
        tab.Camera.Applied.Should().BeEmpty();
        tab.ViewModel.MessageKind.Should().Be("Error");
        tab.ViewModel.Message.Should().Contain("Camera API URL");
        WpfTestHost.SnapshotIfRequested(tab.Panel, "anpr-settings-validation", 900, 900);
    });

    [Fact]
    public Task Save_AsAnAdminWhoIsNotSuperAdmin_IsRefused() => WpfTestHost.RunAsync(async () =>
    {
        using var tab = new Tab(AccessPolicy.AdminRoleId);
        tab.Fill();

        await tab.SaveAsync();

        tab.Store.SaveCalls.Should().Be(0);
        tab.Camera.Applied.Should().BeEmpty();
        tab.ViewModel.MessageKind.Should().Be("Error");
    });

    [Fact]
    public Task SavingDisabled_StopsTheService_AndKeepsTheConfiguration() => WpfTestHost.RunAsync(async () =>
    {
        using var tab = new Tab();
        tab.Fill();
        await tab.SaveAsync();

        tab.ViewModel.IsEnabled = false;
        await tab.SaveAsync();

        tab.Camera.Applied.Should().HaveCount(2);
        tab.Camera.Applied[1].IsEnabled.Should().BeFalse();
        tab.Store.Stored.Settings.CameraApiUrl.Should().Be(Url, "the configuration is retained while disabled");
        tab.Store.Stored.Settings.Password.Should().Be("Sup3r-Secret");
        tab.ViewModel.Message.Should().Contain("manual vehicle entry is unaffected");
    });

    [Fact]
    public Task TestConnection_ReportsTheResult_WithoutSavingOrRestarting() => WpfTestHost.RunAsync(async () =>
    {
        using var tab = new Tab();
        tab.Fill();

        await tab.TestAsync();

        tab.Camera.Tested.Should().ContainSingle().Which.Password.Should().Be("Sup3r-Secret");
        tab.Store.SaveCalls.Should().Be(0);
        tab.Camera.Applied.Should().BeEmpty();
        tab.ViewModel.MessageKind.Should().Be("Success");
        tab.ViewModel.Message.Should().Contain("Connected");

        tab.Camera.TestResult = new AnprConnectionTestResult(AnprTestOutcome.AuthenticationFailed, "The camera rejected the user name or password (HTTP 401).");
        await tab.TestAsync();

        tab.ViewModel.MessageKind.Should().Be("Error");
        tab.ViewModel.Message.Should().Contain("rejected");
        WpfTestHost.SnapshotIfRequested(tab.Panel, "anpr-settings-test-failed", 900, 900);
    });

    [Fact]
    public Task TestConnection_WithIncompleteSettings_ExplainsWhatIsMissing() => WpfTestHost.RunAsync(async () =>
    {
        using var tab = new Tab();
        tab.Fill(url: "", user: "", password: "");

        await tab.TestAsync();

        tab.Camera.Tested.Should().BeEmpty();
        tab.ViewModel.MessageKind.Should().Be("Error");
        tab.ViewModel.Message.Should().Contain("required");
    });

    [Fact]
    public Task LiveStatus_FollowsTheBackgroundService_WithoutBlocking() => WpfTestHost.RunAsync(async () =>
    {
        using var tab = new Tab();

        await tab.Camera.SetStatusAsync(new AnprServiceStatus { State = AnprConnectionState.Connecting });
        await WpfTestHost.DrainAsync();
        tab.ViewModel.StatusText.Should().Be("Connecting");
        tab.ViewModel.StatusKind.Should().Be("Warning");

        var detected = new DateTime(2026, 11, 17, 10, 15, 30, DateTimeKind.Utc);
        await tab.Camera.SetStatusAsync(new AnprServiceStatus
        {
            State = AnprConnectionState.Connected,
            LastPlate = "WP-1234",
            LastDetectedAtUtc = detected
        });
        await WpfTestHost.DrainAsync();
        tab.ViewModel.StatusText.Should().Be("Connected - Waiting for Vehicle");
        tab.ViewModel.StatusKind.Should().Be("Ok");
        tab.ViewModel.LastDetectedPlateText.Should().Be("WP-1234");
        tab.ViewModel.LastDetectedAtText.Should().Be(detected.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"));
        WpfTestHost.SnapshotIfRequested(tab.Panel, "anpr-settings-connected", 900, 900);

        await tab.Camera.SetStatusAsync(new AnprServiceStatus
        {
            State = AnprConnectionState.Reconnecting,
            LastPlate = "WP-1234",
            LastDetectedAtUtc = detected,
            LastError = "The connection to the camera was lost.",
            LastErrorAtUtc = DateTime.UtcNow
        });
        await WpfTestHost.DrainAsync();
        tab.ViewModel.StatusText.Should().Be("Reconnecting");
        tab.ViewModel.LastErrorText.Should().Contain("connection to the camera was lost");

        await tab.Camera.SetStatusAsync(new AnprServiceStatus { State = AnprConnectionState.AuthenticationFailed, LastError = "rejected" });
        await WpfTestHost.DrainAsync();
        tab.ViewModel.StatusText.Should().Be("Authentication Failed");
        tab.ViewModel.StatusKind.Should().Be("Error");

        await tab.Camera.SetStatusAsync(new AnprServiceStatus { State = AnprConnectionState.ConnectionError, LastError = "offline" });
        await WpfTestHost.DrainAsync();
        tab.ViewModel.StatusText.Should().Be("Connection Error");
        WpfTestHost.SnapshotIfRequested(tab.Panel, "anpr-settings-error", 900, 900);

        await tab.Camera.SetStatusAsync(new AnprServiceStatus { State = AnprConnectionState.Disabled });
        await WpfTestHost.DrainAsync();
        tab.ViewModel.StatusText.Should().Be("Disabled");
    });

    [Fact]
    public Task Buttons_AreDisabled_WhileASaveIsInFlight() => WpfTestHost.RunAsync(async () =>
    {
        var gate = new TaskCompletionSource();
        using var tab = new Tab();
        var slowStore = new GatedStore(gate.Task);
        var service = new AnprConfigurationService(slowStore, tab.Camera, new FakeUserContext(), new FakeAnprEventLog());
        using var vm = new AnprCameraSettingsViewModel(service, tab.Camera, new FakeAnprEventLog())
        {
            CameraApiUrl = Url,
            SnapshotUrl = "http://192.168.1.100/ISAPI/Streaming/channels/101/picture",
            Username = "admin",
            IsEnabled = true
        };
        vm.SetNewPassword("pw");

        vm.SaveCommand.Execute(null);
        await Task.Delay(50);

        vm.IsBusy.Should().BeTrue();
        vm.SaveCommand.CanExecute(null).Should().BeFalse();
        vm.TestCommand.CanExecute(null).Should().BeFalse();

        gate.SetResult();
        for (var i = 0; i < 200 && vm.IsBusy; i++)
            await Task.Delay(10);

        vm.SaveCommand.CanExecute(null).Should().BeTrue();
    });

    [Fact]
    public Task Dispose_StopsListeningToTheService() => WpfTestHost.RunAsync(() =>
    {
        var tab = new Tab();
        tab.Camera.StatusSubscriberCount.Should().Be(1);

        tab.Dispose();

        tab.Camera.StatusSubscriberCount.Should().Be(0);
        return Task.CompletedTask;
    });

    private sealed class GatedStore : TruckMate.Application.Abstractions.Anpr.IAnprSettingsStore
    {
        private readonly Task _gate;

        public GatedStore(Task gate)
        {
            _gate = gate;
        }

        public Task<TruckMate.Application.Abstractions.Anpr.AnprSettingsLoadResult> LoadAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(TruckMate.Application.Abstractions.Anpr.AnprSettingsLoadResult.Default);

        public async Task SaveAsync(AnprCameraSettings settings, CancellationToken cancellationToken = default) => await _gate;
    }
}
