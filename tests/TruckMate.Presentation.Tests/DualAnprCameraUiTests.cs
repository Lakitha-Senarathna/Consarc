using System.Windows.Controls;
using FluentAssertions;
using TruckMate.Application.Anpr;
using TruckMate.Application.Common;
using TruckMate.Application.Features.Anpr.Services;
using TruckMate.Presentation.Wpf.ViewModels.SuperAdmin;
using TruckMate.Presentation.Wpf.Views.SuperAdmin;

namespace TruckMate.Presentation.Tests;

public sealed class DualAnprCameraUiTests
{
    [Fact]
    public Task SuperAdminPanel_SavesLoadsAndClearsIndependentBackCameraPassword() => WpfTestHost.RunAsync(async () =>
    {
        var store = new InMemoryAnprStore();
        var camera = new FakeAnprCamera();
        var service = new AnprConfigurationService(store, camera, new FakeUserContext(AccessPolicy.SuperAdminRoleId), new FakeAnprEventLog());
        using var vm = new AnprCameraSettingsViewModel(service, camera, new FakeAnprEventLog());
        var panel = new AnprCameraSettingsPanel { DataContext = vm };
        var frontBox = (PasswordBox)panel.FindName("CameraPasswordBox");
        var backBox = (PasswordBox)panel.FindName("BackCameraPasswordBox");

        panel.Measure(new System.Windows.Size(1100, 1400));
        panel.Arrange(new System.Windows.Rect(0, 0, 1100, 1400));
        panel.UpdateLayout();

        vm.IsEnabled = true;
        vm.CameraApiUrl = "http://192.168.1.100/ISAPI/Event/notification/alertStream";
        vm.SnapshotUrl = "http://192.168.1.100/ISAPI/Streaming/channels/101/picture";
        vm.Username = "frontadmin";
        frontBox.Password = "Front-Secret";

        vm.BackCamera.IsEnabled = true;
        vm.BackCamera.CameraApiUrl = "http://192.168.1.101/ISAPI/Event/notification/alertStream";
        vm.BackCamera.SnapshotUrl = "http://192.168.1.101/ISAPI/Streaming/channels/101/picture";
        vm.BackCamera.Username = "backadmin";
        backBox.Password = "Back-Secret";

        await vm.SaveCommand.ExecuteAsync(null);
        await WpfTestHost.DrainAsync();

        store.Stored.Settings.Password.Should().Be("Front-Secret");
        store.Stored.Settings.BackCamera.IsEnabled.Should().BeTrue();
        store.Stored.Settings.BackCamera.Username.Should().Be("backadmin");
        store.Stored.Settings.BackCamera.Password.Should().Be("Back-Secret");
        frontBox.Password.Should().BeEmpty();
        backBox.Password.Should().BeEmpty();
        vm.BackCamera.HasStoredPassword.Should().BeTrue();

        await camera.SetStatusAsync(new AnprServiceStatus
        {
            State = AnprConnectionState.Connected,
            BackCamera = new AnprEndpointStatus { State = AnprConnectionState.Connected, LastPlate = "BACK-9" }
        });
        await WpfTestHost.DrainAsync();

        vm.StatusText.Should().Contain("Connected");
        vm.BackCamera.StatusText.Should().Contain("Connected");
        vm.BackCamera.LastDetectedPlateText.Should().Be("BACK-9");
    });
}
