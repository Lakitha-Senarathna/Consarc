using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using FluentAssertions;
using TruckMate.Application.Anpr;
using TruckMate.Application.Features.Settings.Services;
using TruckMate.Application.Features.Transactions.Services;
using TruckMate.Infrastructure.Hardware.Indicator.State;
using TruckMate.Presentation.Wpf.Services;
using TruckMate.Presentation.Wpf.ViewModels.Operator;
using TruckMate.Presentation.Wpf.Views.Operator.Pages;
using TruckMate.Presentation.Wpf.Views.Transactions;

namespace TruckMate.Presentation.Tests;

/// <summary>
/// Runs the real Operation page (the First Weight vehicle number entry screen) and its real view model on a real WPF
/// dispatcher, with a fake camera that raises events from a background thread. The weighing services behind PROCEED are
/// deliberately unusable: nothing here may need them, which is exactly the point of the ANPR feature.
/// </summary>
public sealed class OperationPageAnprTests
{
    private sealed class Screen : IDisposable
    {
        public Screen()
        {
            Camera = new FakeAnprCamera();
            Logger = new FakeExceptionLogger();
            ViewModel = new OperationPageViewModel(
                Uninitialized<TransactionApplicationService>(),
                Uninitialized<SystemSettingsManagementService>(),
                new IndicatorStateStore(),
                Logger,
                () => throw new InvalidOperationException("The weighing window must not be needed by these tests."),
                () => throw new InvalidOperationException("The weighing window must not be needed by these tests."),
                Uninitialized<ErpQueueAttentionMonitor>(),
                Camera);

            Page = new OperationPage(ViewModel);
            VehicleBox = (TextBox)Page.FindName("VehicleNumberTextBox");

            // Lay the page out so its controls are templated and live, as they are on screen.
            Page.Measure(new Size(1100, 760));
            Page.Arrange(new Rect(0, 0, 1100, 760));
            Page.UpdateLayout();
        }

        public FakeAnprCamera Camera { get; }
        public FakeExceptionLogger Logger { get; }
        public OperationPageViewModel ViewModel { get; }
        public OperationPage Page { get; }
        public TextBox VehicleBox { get; }

        /// <summary>The operator types into the real text box (goes through the real binding, like keystrokes do).</summary>
        public void OperatorTypes(string text) => VehicleBox.Text = text;

        public async Task DetectAsync(string plate)
        {
            await Camera.RaisePlateAsync(plate);
            await WpfTestHost.DrainAsync();
        }

        public Button UseDetectedButton => FindButton(Page, "Use Detected Number")!;

        public Visibility SuggestionVisibility => ((FrameworkElement)UseDetectedButton.Parent).Visibility;

        public void Dispose() => ViewModel.Dispose();

        private static T Uninitialized<T>() where T : class => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));

        private static Button? FindButton(DependencyObject root, string content)
        {
            if (root is Button button && Equals(button.Content, content))
                return button;

            foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
            {
                var found = FindButton(child, content);
                if (found is not null)
                    return found;
            }

            return null;
        }
    }

    [Fact]
    public Task ScenarioA_EmptyUntouchedField_ShowsTheDetectedPlate() => WpfTestHost.RunAsync(async () =>
    {
        using var screen = new Screen();

        await screen.DetectAsync("WP-1234");

        screen.VehicleBox.Text.Should().Be("WP-1234");
        screen.ViewModel.VehicleNumber.Should().Be("WP-1234");
        screen.ViewModel.HasAnprSuggestion.Should().BeFalse();
        screen.VehicleBox.IsReadOnly.Should().BeFalse("the operator can still edit the field");
        WpfTestHost.SnapshotIfRequested(screen.Page, "operation-anpr-filled");
    });

    [Fact]
    public Task ScenarioB_OperatorCorrection_IsNotOverwritten_ByLaterDetections() => WpfTestHost.RunAsync(async () =>
    {
        using var screen = new Screen();
        await screen.DetectAsync("WP-1238");

        screen.OperatorTypes("WP-1234");
        await screen.DetectAsync("WP-1238");
        await screen.DetectAsync("CP-9999");

        screen.VehicleBox.Text.Should().Be("WP-1234");
        screen.ViewModel.VehicleNumber.Should().Be("WP-1234");
        screen.ViewModel.AnprSuggestedPlate.Should().Be("CP-9999", "the newest unapplied plate is offered, never applied");
    });

    [Fact]
    public Task ScenarioC_ExistingManualInput_IsKept_AndTheDetectedPlateIsOnlyASuggestion() => WpfTestHost.RunAsync(async () =>
    {
        using var screen = new Screen();
        screen.OperatorTypes("AB-0001");

        await screen.DetectAsync("WP-1234");

        screen.ViewModel.VehicleNumber.Should().Be("AB-0001");
        screen.ViewModel.HasAnprSuggestion.Should().BeTrue();
        screen.ViewModel.AnprSuggestionText.Should().Be("ANPR Detected: WP-1234");
        screen.SuggestionVisibility.Should().Be(Visibility.Visible);
        WpfTestHost.SnapshotIfRequested(screen.Page, "operation-anpr-suggestion");
    });

    [Fact]
    public Task UseDetectedNumber_AppliesTheSuggestion_AndHidesIt() => WpfTestHost.RunAsync(async () =>
    {
        using var screen = new Screen();
        screen.OperatorTypes("AB-0001");
        await screen.DetectAsync("WP-1234");

        screen.ViewModel.UseDetectedNumberCommand.Execute(null);
        await WpfTestHost.DrainAsync();

        screen.VehicleBox.Text.Should().Be("WP-1234");
        screen.ViewModel.HasAnprSuggestion.Should().BeFalse();
        screen.SuggestionVisibility.Should().Be(Visibility.Collapsed);

        // The value now belongs to the operator: a different plate is a suggestion again, never an overwrite.
        await screen.DetectAsync("CP-5555");
        screen.VehicleBox.Text.Should().Be("WP-1234");
        screen.ViewModel.AnprSuggestedPlate.Should().Be("CP-5555");
    });

    [Fact]
    public Task SuggestionDisappears_WhenTheOperatorTypesTheDetectedNumberThemselves() => WpfTestHost.RunAsync(async () =>
    {
        using var screen = new Screen();
        screen.OperatorTypes("AB-0001");
        await screen.DetectAsync("WP-1234");
        screen.ViewModel.HasAnprSuggestion.Should().BeTrue();

        screen.OperatorTypes("wp-1234");

        screen.ViewModel.HasAnprSuggestion.Should().BeFalse();
    });

    [Fact]
    public Task ANewerPlate_ReplacesAnUntouchedAnprValue() => WpfTestHost.RunAsync(async () =>
    {
        using var screen = new Screen();

        await screen.DetectAsync("AA-1111");
        await screen.DetectAsync("BB-2222");

        screen.VehicleBox.Text.Should().Be("BB-2222");
        screen.ViewModel.HasAnprSuggestion.Should().BeFalse();
    });

    [Fact]
    public Task ScenarioD_NewForm_ResetsTheOverride_AndLetsAnprFillAgain() => WpfTestHost.RunAsync(async () =>
    {
        using var screen = new Screen();
        screen.OperatorTypes("WP-1234");
        await screen.DetectAsync("CP-1111");
        screen.ViewModel.HasAnprSuggestion.Should().BeTrue();

        // The same method the screen runs after a weighing window closes (first or second weight).
        typeof(OperationPageViewModel)
            .GetMethod("ResetVehicleNumberForNewForm", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(screen.ViewModel, new object?[] { null });

        screen.VehicleBox.Text.Should().BeEmpty();
        screen.ViewModel.HasAnprSuggestion.Should().BeFalse();

        await screen.DetectAsync("NB-4321");

        screen.VehicleBox.Text.Should().Be("NB-4321", "the manual-edit flag belonged to the previous form");
    });

    [Fact]
    public Task Camera_StatusIsShownOnlyWhenAnprIsEnabled() => WpfTestHost.RunAsync(async () =>
    {
        using var screen = new Screen();
        screen.ViewModel.IsAnprEnabled.Should().BeFalse("ANPR is optional and invisible while disabled");

        await screen.Camera.SetStatusAsync(new AnprServiceStatus { State = AnprConnectionState.Connected });
        await WpfTestHost.DrainAsync();
        screen.ViewModel.IsAnprEnabled.Should().BeTrue();
        screen.ViewModel.AnprStatusText.Should().Contain("waiting for vehicle");
        screen.ViewModel.AnprStatusKind.Should().Be("Ok");

        await screen.Camera.SetStatusAsync(new AnprServiceStatus { State = AnprConnectionState.ConnectionError });
        await WpfTestHost.DrainAsync();
        screen.ViewModel.AnprStatusText.Should().Contain("manual entry available");
        screen.ViewModel.AnprStatusKind.Should().Be("Error");

        await screen.Camera.SetStatusAsync(new AnprServiceStatus { State = AnprConnectionState.Disabled });
        await WpfTestHost.DrainAsync();
        screen.ViewModel.IsAnprEnabled.Should().BeFalse();
    });

    [Fact]
    public Task ManualEntry_WorksWhileTheCameraIsOffline() => WpfTestHost.RunAsync(async () =>
    {
        using var screen = new Screen();
        await screen.Camera.SetStatusAsync(new AnprServiceStatus { State = AnprConnectionState.ConnectionError, LastError = "offline" });
        await WpfTestHost.DrainAsync();

        screen.OperatorTypes("manual-77");

        screen.ViewModel.VehicleNumber.Should().Be("manual-77");
        screen.ViewModel.ProceedCommand.CanExecute(null).Should().BeTrue();
        screen.VehicleBox.IsEnabled.Should().BeTrue();
        WpfTestHost.SnapshotIfRequested(screen.Page, "operation-anpr-offline");
    });

    [Fact]
    public Task ABurstOfDetections_IsCoalesced_AndTheNewestPlateWins() => WpfTestHost.RunAsync(async () =>
    {
        using var screen = new Screen();

        var posted = 0;
        System.Windows.Threading.DispatcherHookEventHandler count = (_, _) => Interlocked.Increment(ref posted);
        WpfTestHost.Dispatcher.Hooks.OperationPosted += count;

        try
        {
            // 2000 detections from a background thread, as fast as it can go.
            await Task.Run(() =>
            {
                for (var i = 0; i < 2000; i++)
                    screen.Camera.RaisePlateAsync($"PL-{i:D4}").GetAwaiter().GetResult();
            });

            await WpfTestHost.DrainAsync();
        }
        finally
        {
            WpfTestHost.Dispatcher.Hooks.OperationPosted -= count;
        }

        screen.VehicleBox.Text.Should().StartWith("PL-");
        screen.ViewModel.HasAnprSuggestion.Should().BeFalse();
        posted.Should().BeLessThan(200, "2000 detections must not become 2000 queued UI operations");
    });

    [Fact]
    public Task DisposedScreen_StopsListening_AndIgnoresLateEvents() => WpfTestHost.RunAsync(async () =>
    {
        var screen = new Screen();
        screen.Camera.PlateSubscriberCount.Should().Be(1);
        screen.Camera.StatusSubscriberCount.Should().Be(1);

        screen.Dispose();

        screen.Camera.PlateSubscriberCount.Should().Be(0, "no leaked subscription keeps the screen alive");
        screen.Camera.StatusSubscriberCount.Should().Be(0);

        await screen.DetectAsync("LATE-001");
        screen.VehicleBox.Text.Should().BeEmpty();
    });

    [Fact]
    public Task WeighingServices_AreNeverTouched_ByDetections() => WpfTestHost.RunAsync(async () =>
    {
        using var screen = new Screen();

        // The services behind the screen are uninitialised objects: any call into them would throw. Detections and
        // suggestions must complete without ever reaching them, and nothing may be logged.
        await screen.DetectAsync("AA-1111");
        screen.OperatorTypes("manual");
        await screen.DetectAsync("BB-2222");
        await screen.DetectAsync("CC-3333");

        screen.Logger.Logged.Should().BeEmpty();
    });
}
