using FluentAssertions;
using TruckMate.Application.Anpr;
using TruckMate.Infrastructure.Anpr;

namespace TruckMate.Infrastructure.Tests.Anpr;

/// <summary>How the running ANPR service applies a changed Stale Plate Protection Duration: live, without a reconnect.</summary>
public sealed class AnprStalePlateServiceTests
{
    private static AnprCameraSettings Config(FakeCameraServer server, int seconds, string password = "secret") =>
        new(true, server.Url.ToString(), "admin", password, AnprAuthenticationMode.Digest, seconds);

    private static async Task<(AnprServiceHarness Harness, FakeCameraServer Server)> ConnectedAsync(int seconds = 120)
    {
        var server = FakeCameraServer.Start();
        server.Auth = FakeCameraServer.AuthKind.Digest;
        var harness = new AnprServiceHarness();
        await harness.Service.ApplyConfigurationAsync(Config(server, seconds));
        (await harness.WaitForStateAsync(AnprConnectionState.Connected)).Should().BeTrue();
        return (harness, server);
    }

    [Fact]
    public async Task TheStatus_CarriesTheConfiguredDuration_FromTheFirstMoment()
    {
        var (harness, server) = await ConnectedAsync(seconds: 300);
        await using var _h = harness;
        await using var _s = server;

        harness.Service.Status.StalePlateProtectionSeconds.Should().Be(300);
    }

    [Fact]
    public async Task ChangingOnlyTheDuration_UpdatesTheStatusImmediately_AndKeepsTheConnection()
    {
        var (harness, server) = await ConnectedAsync(seconds: 120);
        await using var _h = harness;
        await using var _s = server;
        var attempts = harness.Service.ConnectionAttempts;
        var opened = server.StreamsOpened;
        var statusEvents = harness.Statuses.Count;

        await harness.Service.ApplyConfigurationAsync(Config(server, 45));

        harness.Service.Status.StalePlateProtectionSeconds.Should().Be(45, "the new value is in effect straight away");
        harness.Service.Status.State.Should().Be(AnprConnectionState.Connected);
        harness.Service.ConnectionAttempts.Should().Be(attempts, "no reconnect for a duration change");
        server.StreamsOpened.Should().Be(opened);
        server.ActiveStreams.Should().Be(1);
        harness.Service.ActiveListenerCount.Should().Be(1);
        harness.Statuses.Skip(statusEvents).Should().ContainSingle().Which.StalePlateProtectionSeconds.Should().Be(45,
            "screens are told through the normal status event");
    }

    [Fact]
    public async Task AFastDurationChange_DoesNotDisturbDetections()
    {
        var (harness, server) = await ConnectedAsync();
        await using var _h = harness;
        await using var _s = server;

        await server.BroadcastAsync(AnprTestData.AnprEventWithPicture("one-0001"));
        await harness.Service.ApplyConfigurationAsync(Config(server, 30));
        await server.BroadcastAsync(AnprTestData.AnprEventWithPicture("two-0002"));

        (await harness.WaitForPlatesAsync(2)).Should().BeTrue();
        harness.Service.ConnectionAttempts.Should().Be(1);
    }

    [Fact]
    public async Task ChangingTheCredentials_StillRestartsTheListener()
    {
        var (harness, server) = await ConnectedAsync();
        await using var _h = harness;
        await using var _s = server;
        server.Password = "new-secret";

        await harness.Service.ApplyConfigurationAsync(Config(server, 120, password: "new-secret"));

        (await harness.WaitForStateAsync(AnprConnectionState.Connected)).Should().BeTrue();
        (await AnprServiceHarness.EventuallyAsync(() => harness.Service.ConnectionAttempts >= 2)).Should().BeTrue("a real connection change reconnects");
        harness.Service.ActiveListenerCount.Should().Be(1);
        (await server.WaitForActiveStreamsAsync(1)).Should().BeTrue();
    }

    [Fact]
    public async Task WhenTheCameraIsNotConnected_ASave_StillRestartsTheAttempt_EvenIfOnlyTheDurationChanged()
    {
        await using var server = FakeCameraServer.Start();
        server.Auth = FakeCameraServer.AuthKind.Digest;
        await using var harness = new AnprServiceHarness(AnprServiceHarness.FastOptions(maxAuthFailures: 1));

        await harness.Service.ApplyConfigurationAsync(Config(server, 120, password: "wrong"));
        (await AnprServiceHarness.EventuallyAsync(() => harness.Service.ActiveListenerCount == 0
                                                         && harness.Service.Status.State == AnprConnectionState.AuthenticationFailed)).Should().BeTrue();
        var attempts = harness.Service.ConnectionAttempts;

        await harness.Service.ApplyConfigurationAsync(Config(server, 200, password: "wrong"));

        (await AnprServiceHarness.EventuallyAsync(() => harness.Service.ConnectionAttempts > attempts)).Should().BeTrue(
            "saving again is how an operator retries after the service gave up");
    }

    [Fact]
    public async Task WhenDisabled_TheDurationIsStillPublished_SoTheScreensAreReadyWhenAnprIsEnabled()
    {
        await using var server = FakeCameraServer.Start();
        await using var harness = new AnprServiceHarness();

        await harness.Service.ApplyConfigurationAsync(Config(server, 240).WithEnabled(false));

        harness.Service.Status.State.Should().Be(AnprConnectionState.Disabled);
        harness.Service.Status.StalePlateProtectionSeconds.Should().Be(240);
        harness.Service.ActiveListenerCount.Should().Be(0);
        server.TotalConnections.Should().Be(0);
    }

    [Fact]
    public async Task AnOutOfRangeDuration_ReachingTheService_IsNeverPublished()
    {
        await using var server = FakeCameraServer.Start();
        await using var harness = new AnprServiceHarness();

        await harness.Service.ApplyConfigurationAsync(Config(server, 5).WithEnabled(false));

        harness.Service.Status.StalePlateProtectionSeconds.Should().Be(120, "an invalid value falls back to the default");
    }

    [Fact]
    public async Task ChangingTheDuration_NeverTouchesPersistence()
    {
        var (harness, server) = await ConnectedAsync();
        await using var _h = harness;
        await using var _s = server;

        for (var seconds = 20; seconds <= 600; seconds += 40)
            await harness.Service.ApplyConfigurationAsync(Config(server, seconds));

        harness.Store.SaveCalls.Should().Be(0, "the service itself never writes settings; saving is the configuration service's job");
        harness.Service.ActiveListenerCount.Should().Be(1);
    }
}
