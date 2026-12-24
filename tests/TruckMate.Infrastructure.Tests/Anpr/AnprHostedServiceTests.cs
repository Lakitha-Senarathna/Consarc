using System.Diagnostics;
using FluentAssertions;
using TruckMate.Application.Anpr;
using TruckMate.Infrastructure.Anpr;

namespace TruckMate.Infrastructure.Tests.Anpr;

/// <summary>Application start-up and shutdown behaviour of the ANPR service.</summary>
public sealed class AnprHostedServiceTests
{
    [Fact]
    public async Task Start_ReturnsImmediately_EvenWhenLoadingSettingsIsSlow()
    {
        await using var harness = new AnprServiceHarness();
        harness.Store.LoadDelay = TimeSpan.FromSeconds(3);
        using var hosted = new AnprHostedService(harness.Service);

        var timer = Stopwatch.StartNew();
        await hosted.StartAsync(CancellationToken.None);
        timer.Stop();

        timer.ElapsedMilliseconds.Should().BeLessThan(250, "application start-up must never wait for ANPR");

        var stopTimer = Stopwatch.StartNew();
        await hosted.StopAsync(CancellationToken.None);
        stopTimer.Stop();

        stopTimer.ElapsedMilliseconds.Should().BeLessThan(2000, "a slow start is cancelled by shutdown");
        harness.Service.ActiveListenerCount.Should().Be(0);
    }

    [Fact]
    public async Task NoConfiguration_MeansDisabled_AndNoConnectionIsEverMade()
    {
        await using var server = FakeCameraServer.Start();
        await using var harness = new AnprServiceHarness();
        using var hosted = new AnprHostedService(harness.Service);

        await hosted.StartAsync(CancellationToken.None);
        await AnprServiceHarness.EventuallyAsync(() => harness.Store.LoadCalls > 0);
        await Task.Delay(150);
        await hosted.StopAsync(CancellationToken.None);

        harness.Service.Status.State.Should().Be(AnprConnectionState.Disabled);
        harness.Service.ConnectionAttempts.Should().Be(0);
        server.TotalConnections.Should().Be(0);
    }

    [Fact]
    public async Task SavedEnabledConfiguration_StartsAfterStartup_AndShutdownCancelsTheListener()
    {
        await using var server = FakeCameraServer.Start();
        server.Auth = FakeCameraServer.AuthKind.Digest;
        await using var harness = new AnprServiceHarness();
        harness.Store.Stored = new(AnprServiceHarness.Config(server), null);
        using var hosted = new AnprHostedService(harness.Service);

        await hosted.StartAsync(CancellationToken.None);

        (await harness.WaitForStateAsync(AnprConnectionState.Connected)).Should().BeTrue();
        (await server.WaitForActiveStreamsAsync(1)).Should().BeTrue();
        harness.Service.ActiveListenerCount.Should().Be(1);

        var timer = Stopwatch.StartNew();
        await hosted.StopAsync(CancellationToken.None);
        timer.Stop();

        timer.ElapsedMilliseconds.Should().BeLessThan(2000);
        harness.Service.ActiveListenerCount.Should().Be(0);
        (await server.WaitForActiveStreamsAsync(0)).Should().BeTrue("shutdown must close the camera connection");
        harness.Service.Status.State.Should().Be(AnprConnectionState.Disabled);
    }

    [Fact]
    public async Task ShutdownRightAfterStartup_NeverLeavesAListenerBehind()
    {
        await using var server = FakeCameraServer.Start();
        server.Auth = FakeCameraServer.AuthKind.Digest;
        await using var harness = new AnprServiceHarness();
        harness.Store.Stored = new(AnprServiceHarness.Config(server), null);
        harness.Store.LoadDelay = TimeSpan.FromMilliseconds(200);
        using var hosted = new AnprHostedService(harness.Service);

        await hosted.StartAsync(CancellationToken.None);
        await hosted.StopAsync(CancellationToken.None);
        await Task.Delay(500);

        harness.Service.ActiveListenerCount.Should().Be(0);
        server.ActiveStreams.Should().Be(0);
    }

    [Fact]
    public async Task StartupFailure_IsContained_AndDoesNotThrow()
    {
        await using var harness = new AnprServiceHarness();
        using var hosted = new AnprHostedService(new ThrowingService());

        var act = async () =>
        {
            await hosted.StartAsync(CancellationToken.None);
            await Task.Delay(100);
            await hosted.StopAsync(CancellationToken.None);
        };

        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task UnreadableStoredPassword_ShowsAnExplanation_InsteadOfConnecting()
    {
        await using var harness = new AnprServiceHarness();
        harness.Store.Stored = new(
            new AnprCameraSettings(true, "http://192.168.1.100/ISAPI/Event/notification/alertStream", "admin", null, AnprAuthenticationMode.Digest),
            "The saved camera password cannot be read on this computer. Enter the password again and save.");
        using var hosted = new AnprHostedService(harness.Service);

        await hosted.StartAsync(CancellationToken.None);
        (await AnprServiceHarness.EventuallyAsync(() => harness.Service.Status.State == AnprConnectionState.ConnectionError)).Should().BeTrue();
        await hosted.StopAsync(CancellationToken.None);

        harness.Service.ConnectionAttempts.Should().Be(0);
        harness.Statuses.Should().Contain(s => s.LastError != null && s.LastError.Contains("cannot be read on this computer"));
    }

    private sealed class ThrowingService : TruckMate.Application.Abstractions.Anpr.IAnprCameraService
    {
        public AnprServiceStatus Status => AnprServiceStatus.Initial;
        public event EventHandler<AnprPlateDetection>? PlateDetected { add { } remove { } }
        public event EventHandler<AnprServiceStatus>? StatusChanged { add { } remove { } }
        public Task StartAsync(CancellationToken cancellationToken = default) => throw new InvalidOperationException("start failed");
        public Task StopAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task ApplyConfigurationAsync(AnprCameraSettings settings, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<AnprConnectionTestResult> TestConnectionAsync(AnprCameraSettings settings, CancellationToken cancellationToken = default) =>
            Task.FromResult(new AnprConnectionTestResult(AnprTestOutcome.Success, "ok"));
    }
}
