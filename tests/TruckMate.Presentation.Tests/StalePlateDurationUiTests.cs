using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using TruckMate.Application.Abstractions.Anpr;
using TruckMate.Application.Anpr;
using TruckMate.Application.Common;
using TruckMate.Application.DependencyInjection;
using TruckMate.Application.Features.Anpr.Services;
using TruckMate.Application.Features.Settings.Services;
using TruckMate.Application.Features.Transactions.Services;
using TruckMate.Infrastructure.Anpr;
using TruckMate.Infrastructure.DependencyInjection;
using TruckMate.Infrastructure.Hardware.Indicator.State;
using TruckMate.Infrastructure.Tests.Anpr;
using TruckMate.Presentation.Wpf;
using TruckMate.Presentation.Wpf.Services;
using TruckMate.Presentation.Wpf.ViewModels.Admin;
using TruckMate.Presentation.Wpf.ViewModels.Operator;
using TruckMate.Presentation.Wpf.ViewModels.SuperAdmin;
using TruckMate.Presentation.Wpf.Views.Admin;
using TruckMate.Presentation.Wpf.Views.Operator.Pages;
using TruckMate.Presentation.Wpf.Views.SuperAdmin;

namespace TruckMate.Presentation.Tests;

/// <summary>The Stale Plate Protection Duration on the screens: Super Admin tab, Admin page, and the Operation page.</summary>
public sealed class StalePlateDurationUiTests
{
    private const string Url = "http://192.168.1.100/ISAPI/Event/notification/alertStream";

    private static void Layout(FrameworkElement element, double width = 900, double height = 900)
    {
        element.Measure(new Size(width, height));
        element.Arrange(new Rect(0, 0, width, height));
        element.UpdateLayout();
    }

    private static IEnumerable<TextBox> TextBoxes(DependencyObject root)
    {
        if (root is TextBox box)
            yield return box;

        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
            foreach (var nested in TextBoxes(child))
                yield return nested;
    }

    private static InMemoryAnprStore StoreWithCamera() => new()
    {
        Stored = new AnprSettingsLoadResult(
            new AnprCameraSettings(true, Url, "admin", "stored-secret", AnprAuthenticationMode.Digest, 120, snapshotUrl: "http://192.168.1.100/ISAPI/Streaming/channels/101/picture"), null)
    };

    private static TimeSpan CoordinatorWindowOf(OperationPageViewModel viewModel)
    {
        var field = typeof(OperationPageViewModel).GetField("_anprCoordinator", BindingFlags.Instance | BindingFlags.NonPublic)!;
        return ((AnprVehicleNumberCoordinator)field.GetValue(viewModel)!).StalePlateWindow;
    }

    // ---- Super Admin: the ANPR Camera tab ---------------------------------------------------------------------------

    private sealed class SuperAdminTab : IDisposable
    {
        public SuperAdminTab()
        {
            Store = StoreWithCamera();
            Camera = new FakeAnprCamera();
            var service = new AnprConfigurationService(Store, Camera, new FakeUserContext(AccessPolicy.SuperAdminRoleId), new FakeAnprEventLog());
            ViewModel = new AnprCameraSettingsViewModel(service, Camera, new FakeAnprEventLog());
            Panel = new AnprCameraSettingsPanel { DataContext = ViewModel };
            Layout(Panel);
        }

        public InMemoryAnprStore Store { get; }
        public FakeAnprCamera Camera { get; }
        public AnprCameraSettingsViewModel ViewModel { get; }
        public AnprCameraSettingsPanel Panel { get; }

        public async Task SaveAsync()
        {
            ViewModel.SaveCommand.Execute(null);
            for (var i = 0; i < 200 && ViewModel.IsBusy; i++)
                await Task.Delay(10);
            await WpfTestHost.DrainAsync();
        }

        public void Dispose() => ViewModel.Dispose();
    }

    [Fact]
    public Task SuperAdminTab_ShowsTheStoredDuration_AndTheRangeHint() => WpfTestHost.RunAsync(async () =>
    {
        using var tab = new SuperAdminTab();
        tab.Store.Stored = new AnprSettingsLoadResult(tab.Store.Stored.Settings.WithStalePlateProtectionSeconds(240), null);

        await tab.ViewModel.LoadAsync();
        Layout(tab.Panel);

        tab.ViewModel.StalePlateProtectionSecondsText.Should().Be("240");
        TextBoxes(tab.Panel).Select(t => t.Text).Should().Contain("240", "the field is on the existing ANPR Camera tab");
        tab.ViewModel.StalePlateProtectionHint.Should().Contain("15").And.Contain("600").And.Contain("120");
        WpfTestHost.SnapshotIfRequested(tab.Panel, "anpr-tab-stale-plate", 900, 1100);
    });

    [Fact]
    public Task SuperAdminTab_DefaultsTo120_WhenNothingIsStored() => WpfTestHost.RunAsync(async () =>
    {
        using var tab = new SuperAdminTab();
        tab.Store.Stored = AnprSettingsLoadResult.Default;

        await tab.ViewModel.LoadAsync();

        tab.ViewModel.StalePlateProtectionSecondsText.Should().Be("120");
    });

    [Fact]
    public Task SuperAdminTab_SavesTheDuration_AppliesItToTheRunningService_AndKeepsTheCredentials() => WpfTestHost.RunAsync(async () =>
    {
        using var tab = new SuperAdminTab();
        await tab.ViewModel.LoadAsync();
        tab.ViewModel.StalePlateProtectionSecondsText = "300";

        await tab.SaveAsync();

        tab.ViewModel.MessageKind.Should().Be("Success");
        tab.Store.Stored.Settings.StalePlateProtectionSeconds.Should().Be(300);
        tab.Store.Stored.Settings.Password.Should().Be("stored-secret");
        tab.Camera.Applied.Should().ContainSingle().Which.StalePlateProtectionSeconds.Should().Be(300);
    });

    [Theory]
    [InlineData("14")]
    [InlineData("601")]
    [InlineData("0")]
    [InlineData("-5")]
    [InlineData("abc")]
    [InlineData("")]
    [InlineData("12.5")]
    public Task SuperAdminTab_RefusesAnInvalidDuration_WithAFriendlyMessage_AndWritesNothing(string text) => WpfTestHost.RunAsync(async () =>
    {
        using var tab = new SuperAdminTab();
        await tab.ViewModel.LoadAsync();
        tab.ViewModel.StalePlateProtectionSecondsText = text;

        await tab.SaveAsync();

        tab.ViewModel.MessageKind.Should().Be("Error");
        tab.ViewModel.Message.Should().Contain("between 15 and 600 seconds");
        tab.Store.SaveCalls.Should().Be(0);
        tab.Camera.Applied.Should().BeEmpty();
        if (text == "601")
            WpfTestHost.SnapshotIfRequested(tab.Panel, "anpr-tab-stale-plate-invalid", 900, 1100);
    });

    // ---- Admin: the ANPR Protection page --------------------------------------------------------------------------

    private sealed class AdminPage : IDisposable
    {
        public AdminPage(int roleId = AccessPolicy.AdminRoleId)
        {
            Store = StoreWithCamera();
            Camera = new FakeAnprCamera();
            var service = new AnprConfigurationService(Store, Camera, new FakeUserContext(roleId), new FakeAnprEventLog());
            ViewModel = new AdminAnprProtectionViewModel(service, new FakeAnprEventLog());
            View = new AdminAnprProtectionView(ViewModel);
            Layout(View, 900, 600);
        }

        public InMemoryAnprStore Store { get; }
        public FakeAnprCamera Camera { get; }
        public AdminAnprProtectionViewModel ViewModel { get; }
        public AdminAnprProtectionView View { get; }

        public async Task SaveAsync()
        {
            ViewModel.SaveCommand.Execute(null);
            for (var i = 0; i < 200 && ViewModel.IsBusy; i++)
                await Task.Delay(10);
            await WpfTestHost.DrainAsync();
        }

        public void Dispose() => ViewModel.Dispose();
    }

    [Fact]
    public Task AdminPage_LoadsTheCurrentDuration() => WpfTestHost.RunAsync(async () =>
    {
        using var page = new AdminPage();
        page.Store.Stored = new AnprSettingsLoadResult(page.Store.Stored.Settings.WithStalePlateProtectionSeconds(180), null);

        await page.ViewModel.LoadAsync();
        Layout(page.View, 900, 600);

        page.ViewModel.SecondsText.Should().Be("180");
        TextBoxes(page.View).Single().Text.Should().Be("180");
        page.ViewModel.RangeHint.Should().Contain("15").And.Contain("600").And.Contain("120");
        WpfTestHost.SnapshotIfRequested(page.View, "admin-anpr-protection", 900, 600);
    });

    [Fact]
    public Task AnAdmin_SavesTheDuration_AndItIsAppliedAtOnce() => WpfTestHost.RunAsync(async () =>
    {
        using var page = new AdminPage();
        await page.ViewModel.LoadAsync();
        page.ViewModel.SecondsText = "90";

        await page.SaveAsync();

        page.ViewModel.MessageKind.Should().Be("Success");
        page.ViewModel.Message.Should().Contain("90 seconds").And.Contain("immediately");
        page.Store.Stored.Settings.StalePlateProtectionSeconds.Should().Be(90);
        page.Store.Stored.Settings.Password.Should().Be("stored-secret", "an Admin never sees or loses the camera credentials");
        page.Store.Stored.Settings.CameraApiUrl.Should().Be(Url);
        page.Camera.Applied.Should().ContainSingle().Which.StalePlateProtectionSeconds.Should().Be(90);
        WpfTestHost.SnapshotIfRequested(page.View, "admin-anpr-protection-saved", 900, 600);
    });

    [Theory]
    [InlineData("10")]
    [InlineData("700")]
    [InlineData("soon")]
    public Task AnAdmin_IsToldTheAllowedRange_ForAnInvalidValue(string text) => WpfTestHost.RunAsync(async () =>
    {
        using var page = new AdminPage();
        await page.ViewModel.LoadAsync();
        page.ViewModel.SecondsText = text;

        await page.SaveAsync();

        page.ViewModel.MessageKind.Should().Be("Error");
        page.ViewModel.Message.Should().Contain("between 15 and 600 seconds");
        page.Store.SaveCalls.Should().Be(0);
    });

    [Theory]
    [InlineData(AccessPolicy.OperatorRoleId)]
    [InlineData(AccessPolicy.AuditorRoleId)]
    public Task OtherRoles_AreRefused(int roleId) => WpfTestHost.RunAsync(async () =>
    {
        using var page = new AdminPage(roleId);
        page.ViewModel.SecondsText = "90";

        await page.SaveAsync();

        page.ViewModel.MessageKind.Should().Be("Error");
        page.Store.SaveCalls.Should().Be(0);
        page.Camera.Applied.Should().BeEmpty();
    });

    [Fact]
    public Task TheAdminPage_ShowsNoCameraAddress_UserName_OrPassword() => WpfTestHost.RunAsync(async () =>
    {
        using var page = new AdminPage();
        await page.ViewModel.LoadAsync();

        page.ViewModel.GetType().GetProperties().Select(p => p.Name)
            .Should().NotContain(n => n.Contains("Password") || n.Contains("Username") || n.Contains("Url"));
        TextBoxes(page.View).Should().ContainSingle("the only field is the duration");
    });

    // ---- Operation page: a changed duration applies without a restart ---------------------------------------------

    private static OperationPageViewModel NewOperationScreen(IAnprCameraService camera, out OperationPage page)
    {
        var viewModel = new OperationPageViewModel(
            (TransactionApplicationService)RuntimeHelpers.GetUninitializedObject(typeof(TransactionApplicationService)),
            (SystemSettingsManagementService)RuntimeHelpers.GetUninitializedObject(typeof(SystemSettingsManagementService)),
            new IndicatorStateStore(),
            new FakeExceptionLogger(),
            () => throw new InvalidOperationException("not needed"),
            () => throw new InvalidOperationException("not needed"),
            (ErpQueueAttentionMonitor)RuntimeHelpers.GetUninitializedObject(typeof(ErpQueueAttentionMonitor)),
            camera);
        page = new OperationPage(viewModel);
        return viewModel;
    }

    [Fact]
    public Task TheOperationScreen_StartsWith120Seconds_AndFollowsTheStatus_WithoutARestart() => WpfTestHost.RunAsync(async () =>
    {
        var camera = new FakeAnprCamera();
        var viewModel = NewOperationScreen(camera, out _);
        using var viewModelGuard = viewModel;

        CoordinatorWindowOf(viewModel).Should().Be(TimeSpan.FromSeconds(120));

        await camera.SetStatusAsync(new AnprServiceStatus { State = AnprConnectionState.Connected, StalePlateProtectionSeconds = 45 });
        await WpfTestHost.DrainAsync();
        CoordinatorWindowOf(viewModel).Should().Be(TimeSpan.FromSeconds(45));

        await camera.SetStatusAsync(new AnprServiceStatus { State = AnprConnectionState.Connected, StalePlateProtectionSeconds = 600 });
        await WpfTestHost.DrainAsync();
        CoordinatorWindowOf(viewModel).Should().Be(TimeSpan.FromSeconds(600));

        await camera.SetStatusAsync(new AnprServiceStatus { State = AnprConnectionState.Disabled, StalePlateProtectionSeconds = 15 });
        await WpfTestHost.DrainAsync();
        CoordinatorWindowOf(viewModel).Should().Be(TimeSpan.FromSeconds(15), "the value follows the setting even while ANPR is disabled");
    });

    [Fact]
    public Task AnInvalidValueInAStatus_IsIgnored_TheCurrentDurationStays() => WpfTestHost.RunAsync(async () =>
    {
        var camera = new FakeAnprCamera();
        var viewModel = NewOperationScreen(camera, out _);
        using var viewModelGuard = viewModel;
        await camera.SetStatusAsync(new AnprServiceStatus { State = AnprConnectionState.Connected, StalePlateProtectionSeconds = 200 });
        await WpfTestHost.DrainAsync();

        await camera.SetStatusAsync(new AnprServiceStatus { State = AnprConnectionState.Connected, StalePlateProtectionSeconds = 3 });
        await WpfTestHost.DrainAsync();

        CoordinatorWindowOf(viewModel).Should().Be(TimeSpan.FromSeconds(200));
    });

    [Fact]
    public Task AnAdminChange_WhileTheCameraIsConnected_ReachesTheOperationScreen_WithoutAnyReconnect() => WpfTestHost.RunAsync(async () =>
    {
        // Real service, real configuration service and a fake camera on a socket; no restart anywhere.
        await using var server = FakeCameraServer.Start();
        server.Auth = FakeCameraServer.AuthKind.Digest;
        var store = new InMemoryAnprStore
        {
            Stored = new AnprSettingsLoadResult(
                new AnprCameraSettings(true, server.Url.ToString(), "admin", "secret", AnprAuthenticationMode.Digest, 120, snapshotUrl: $"http://127.0.0.1:{server.Port}/ISAPI/Streaming/channels/101/picture"), null)
        };
        await using var service = new AnprCameraService(store, new AnprServiceOptions
        {
            ConnectTimeout = TimeSpan.FromSeconds(3),
            IdleTimeout = TimeSpan.FromSeconds(30),
            ReconnectDelays = new[] { TimeSpan.FromMilliseconds(30) },
            JitterFraction = 0,
            MaxJitter = TimeSpan.Zero
        });
        await service.StartAsync();
        for (var i = 0; i < 300 && service.Status.State != AnprConnectionState.Connected; i++)
            await Task.Delay(10);
        service.Status.State.Should().Be(AnprConnectionState.Connected);

        var viewModel = NewOperationScreen(service, out _);
        using var viewModelGuard = viewModel;
        CoordinatorWindowOf(viewModel).Should().Be(TimeSpan.FromSeconds(120));
        var attempts = service.ConnectionAttempts;

        var admin = new AnprConfigurationService(store, service, new FakeUserContext(AccessPolicy.AdminRoleId), new FakeAnprEventLog());
        (await admin.SaveStalePlateProtectionSecondsAsync(30)).IsSuccess.Should().BeTrue();
        for (var i = 0; i < 300 && CoordinatorWindowOf(viewModel) != TimeSpan.FromSeconds(30); i++)
        {
            await Task.Delay(10);
            await WpfTestHost.DrainAsync();
        }

        CoordinatorWindowOf(viewModel).Should().Be(TimeSpan.FromSeconds(30), "applied without restarting the application");
        service.ConnectionAttempts.Should().Be(attempts, "and without reconnecting the camera");
        server.ActiveStreams.Should().Be(1);
        store.Stored.Settings.StalePlateProtectionSeconds.Should().Be(30);
    });

    // ---- wiring ---------------------------------------------------------------------------------------------------

    [Fact]
    public Task TheAdminPage_IsRegisteredInTheRealComposition() => WpfTestHost.RunAsync(() =>
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = "Server=(localdb)\\unused;Database=unused;Trusted_Connection=True",
                ["SuperAdmin:Username"] = "MASTERADMIN"
            })
            .Build();
        var services = new ServiceCollection();
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        services.AddApplication();
        services.AddInfrastructure(configuration);
        typeof(App).GetMethod("RegisterPresentation", BindingFlags.Static | BindingFlags.NonPublic)!
            .Invoke(null, new object[] { services, configuration });
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        using var scope = provider.CreateScope();

        scope.ServiceProvider.GetRequiredService<AdminAnprProtectionViewModel>().Should().NotBeNull();
        scope.ServiceProvider.GetRequiredService<AdminAnprProtectionView>().Should().NotBeNull();
        scope.ServiceProvider.GetRequiredService<Func<AdminAnprProtectionView>>().Should().NotBeNull();
        return Task.CompletedTask;
    });
}
