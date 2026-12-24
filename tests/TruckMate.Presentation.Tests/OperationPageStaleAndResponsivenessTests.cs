using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using FluentAssertions;
using TruckMate.Application.Abstractions.Anpr;
using TruckMate.Application.Anpr;
using TruckMate.Application.Features.Settings.Services;
using TruckMate.Application.Features.Transactions.Services;
using TruckMate.Infrastructure.Anpr;
using TruckMate.Infrastructure.Hardware.Indicator.State;
using TruckMate.Infrastructure.Tests.Anpr;
using TruckMate.Presentation.Wpf.Services;
using TruckMate.Presentation.Wpf.ViewModels.Operator;
using TruckMate.Presentation.Wpf.Views.Operator.Pages;

namespace TruckMate.Presentation.Tests;

/// <summary>
/// UI-level checks for stale detections (the vehicle that was just weighed is still in front of the camera) and for the
/// requirement that camera trouble can never freeze the WPF application. The responsiveness test drives the real ANPR
/// service against a misbehaving fake camera while measuring how long the real UI dispatcher takes to run a queued item.
/// </summary>
public sealed class OperationPageStaleAndResponsivenessTests
{
    private sealed class Screen : IDisposable
    {
        public Screen(IAnprCameraService camera)
        {
            ViewModel = new OperationPageViewModel(
                (TransactionApplicationService)RuntimeHelpers.GetUninitializedObject(typeof(TransactionApplicationService)),
                (SystemSettingsManagementService)RuntimeHelpers.GetUninitializedObject(typeof(SystemSettingsManagementService)),
                new IndicatorStateStore(),
                new FakeExceptionLogger(),
                () => throw new InvalidOperationException("not needed"),
                () => throw new InvalidOperationException("not needed"),
                (ErpQueueAttentionMonitor)RuntimeHelpers.GetUninitializedObject(typeof(ErpQueueAttentionMonitor)),
                camera);

            Page = new OperationPage(ViewModel);
            VehicleBox = (TextBox)Page.FindName("VehicleNumberTextBox");
            Page.Measure(new Size(1100, 760));
            Page.Arrange(new Rect(0, 0, 1100, 760));
            Page.UpdateLayout();
        }

        public OperationPageViewModel ViewModel { get; }
        public OperationPage Page { get; }
        public TextBox VehicleBox { get; }

        public void OperatorTypes(string text) => VehicleBox.Text = text;

        /// <summary>What the screen does when a weighing window closes (first or second weight).</summary>
        public void FinishWeighing(string? handledVehicle) =>
            typeof(OperationPageViewModel)
                .GetMethod("ResetVehicleNumberForNewForm", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(ViewModel, new object?[] { handledVehicle });

        public void Dispose() => ViewModel.Dispose();
    }

    private static async Task DetectAsync(FakeAnprCamera camera, string plate)
    {
        await camera.RaisePlateAsync(plate);
        await WpfTestHost.DrainAsync();
    }

    // ---- stale detections ---------------------------------------------------------------------------------------

    [Fact]
    public Task TheVehicleJustWeighed_DoesNotPopulateTheNextForm() => WpfTestHost.RunAsync(async () =>
    {
        var camera = new FakeAnprCamera();
        using var screen = new Screen(camera);
        await DetectAsync(camera, "WP-1234");
        screen.VehicleBox.Text.Should().Be("WP-1234");

        screen.FinishWeighing("WP-1234");
        await DetectAsync(camera, "WP-1234"); // the truck is still on the scale and the camera sees it again

        screen.VehicleBox.Text.Should().BeEmpty();
        screen.ViewModel.HasAnprSuggestion.Should().BeFalse("a stale plate is not suggested either");

        await DetectAsync(camera, "CP-5555"); // the next truck arrives
        screen.VehicleBox.Text.Should().Be("CP-5555");
    });

    [Fact]
    public Task ACancelledWeighing_DoesNotMarkTheVehicleStale() => WpfTestHost.RunAsync(async () =>
    {
        var camera = new FakeAnprCamera();
        using var screen = new Screen(camera);
        await DetectAsync(camera, "WP-1234");

        screen.FinishWeighing(null); // the window was closed without saving: the vehicle is still waiting
        await DetectAsync(camera, "WP-1234");

        screen.VehicleBox.Text.Should().Be("WP-1234");
    });

    [Fact]
    public Task ManualEntry_OfTheStalePlate_StillWorks() => WpfTestHost.RunAsync(async () =>
    {
        var camera = new FakeAnprCamera();
        using var screen = new Screen(camera);
        screen.FinishWeighing("WP-1234");

        screen.OperatorTypes("WP-1234");
        await DetectAsync(camera, "WP-1234");
        await DetectAsync(camera, "CP-9999");

        screen.VehicleBox.Text.Should().Be("WP-1234", "manual input has priority over every ANPR rule");
        screen.ViewModel.ProceedCommand.CanExecute(null).Should().BeTrue();
        screen.ViewModel.AnprSuggestedPlate.Should().Be("CP-9999");
    });

    // ---- the UI never freezes -----------------------------------------------------------------------------------

    private static readonly byte[] Heartbeat = AnprTestData.XmlPart(AnprTestData.HeartbeatXml());

    [Fact]
    public Task CameraTrouble_NeverFreezesTheUiThread() => WpfTestHost.RunAsync(async () =>
    {
        int closedPort;
        await using (var probe = FakeCameraServer.Start())
            closedPort = probe.Port;

        await using var good = FakeCameraServer.Start();
        good.Auth = FakeCameraServer.AuthKind.Digest;
        await using var hung = FakeCameraServer.Start();
        hung.BlackHole = true;
        await using var rejecting = FakeCameraServer.Start();
        rejecting.Auth = FakeCameraServer.AuthKind.Digest;
        await using var failing = FakeCameraServer.Start();
        failing.FixedStatus = 503;

        var options = new AnprServiceOptions
        {
            ConnectTimeout = TimeSpan.FromMilliseconds(600),
            TestTimeout = TimeSpan.FromMilliseconds(600),
            IdleTimeout = TimeSpan.FromSeconds(5),
            ReconnectDelays = new[] { TimeSpan.FromMilliseconds(10), TimeSpan.FromMilliseconds(20) },
            JitterFraction = 0,
            MaxJitter = TimeSpan.Zero,
            AuthFailureRetryDelay = TimeSpan.FromMilliseconds(30),
            MaxAuthFailures = 100000, // keep hammering so the UI is exercised for the whole phase
            DuplicateWindow = TimeSpan.FromMilliseconds(10)
        };

        await using var service = new AnprCameraService(new InMemoryAnprStore(), options);
        using var screen = new Screen(service);

        // ---- a probe that measures how long the real dispatcher takes to run a queued item ----------------------
        var latencies = new List<double>();
        using var stop = new CancellationTokenSource();
        var dispatcher = WpfTestHost.Dispatcher;
        var probeTask = Task.Run(async () =>
        {
            var watch = new Stopwatch();
            while (!stop.IsCancellationRequested)
            {
                watch.Restart();
                await dispatcher.InvokeAsync(() => { }, DispatcherPriority.Normal);
                lock (latencies)
                    latencies.Add(watch.Elapsed.TotalMilliseconds);
                await Task.Delay(5);
            }
        });

        AnprCameraSettings Config(FakeCameraServer? server, string password = "secret", int? port = null) => new(
            true,
            port is { } p ? $"http://127.0.0.1:{p}/ISAPI/Event/notification/alertStream" : server!.Url.ToString(),
            "admin",
            password,
            AnprAuthenticationMode.Digest);

        var applyTimes = new List<double>();

        async Task PhaseAsync(AnprCameraSettings settings, Func<Task>? whileRunning = null, int ms = 1200)
        {
            // Called from the UI thread, exactly like the Save button: it must come back quickly.
            var timer = Stopwatch.StartNew();
            await service.ApplyConfigurationAsync(settings);
            applyTimes.Add(timer.Elapsed.TotalMilliseconds);

            var end = Environment.TickCount64 + ms;
            while (Environment.TickCount64 < end)
            {
                if (whileRunning is not null)
                    await whileRunning();
                await Task.Delay(10);
            }
        }

        // 1) camera switched off / cable out: connection refused, reconnecting in a tight loop
        await PhaseAsync(Config(null, port: closedPort));

        // 2) camera hangs: accepts the connection but never answers
        await PhaseAsync(Config(hung));

        // 3) wrong password: authentication failures in a loop
        await PhaseAsync(Config(rejecting, password: "wrong"));

        // 4) camera answering HTTP 503 repeatedly
        await PhaseAsync(Config(failing));

        // 5) healthy camera that floods events and is cut off again and again
        var plateNumber = 0;
        await PhaseAsync(Config(good), async () =>
        {
            await good.BroadcastAsync(AnprTestData.Concat(
                AnprTestData.AnprEventWithPicture($"FL-{plateNumber++:D5}", 3000),
                Heartbeat));
            if (plateNumber % 25 == 0)
                good.DropAllStreams();
        }, ms: 2500);

        // 6) Test Connection against the hung camera (finite timeout) while the listener keeps running
        var test = await service.TestConnectionAsync(Config(hung));
        test.Outcome.Should().Be(AnprTestOutcome.Timeout);

        // 7) disable, as the operator does from the settings screen
        await service.ApplyConfigurationAsync(Config(good).WithEnabled(false));
        await WpfTestHost.DrainAsync();

        stop.Cancel();
        await probeTask;

        // ---- verdict --------------------------------------------------------------------------------------------
        double[] sorted;
        lock (latencies)
            sorted = latencies.OrderBy(x => x).ToArray();

        sorted.Length.Should().BeGreaterThan(200, "the probe ran continuously for the whole test");
        var p99 = sorted[(int)(sorted.Length * 0.99)];
        var max = sorted[^1];

        p99.Should().BeLessThan(100, "p99 UI dispatcher latency while the camera misbehaves");
        max.Should().BeLessThan(400, "no UI stall longer than a blink, whatever the camera does");
        applyTimes.Max().Should().BeLessThan(500, "Save and Enable come back at once; connecting happens in the background");
        service.ActiveListenerCount.Should().Be(0);
        good.ActiveStreams.Should().Be(0);
        screen.ViewModel.IsAnprEnabled.Should().BeFalse();
    });
}
