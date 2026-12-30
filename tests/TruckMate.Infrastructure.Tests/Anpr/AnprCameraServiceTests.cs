using System.Diagnostics;
using FluentAssertions;
using TruckMate.Application.Anpr;
using TruckMate.Infrastructure.Anpr;

namespace TruckMate.Infrastructure.Tests.Anpr;

/// <summary>
/// Drives the real service, HTTP stack, Digest/Basic authentication and stream reader against a raw-socket fake camera.
/// No physical camera and no database are involved.
/// </summary>
public sealed class AnprCameraServiceTests
{
    private static byte[] Event(string plate) => AnprTestData.AnprEventWithPicture(plate);

    private static async Task<(AnprServiceHarness Harness, FakeCameraServer Server)> ConnectedAsync(
        AnprServiceOptions? options = null,
        FakeCameraServer.AuthKind auth = FakeCameraServer.AuthKind.Digest)
    {
        var server = FakeCameraServer.Start();
        server.Auth = auth;
        var harness = new AnprServiceHarness(options);
        await harness.Service.ApplyConfigurationAsync(AnprServiceHarness.Config(
            server,
            mode: auth == FakeCameraServer.AuthKind.Basic ? AnprAuthenticationMode.Basic : AnprAuthenticationMode.Digest));
        (await harness.WaitForStateAsync(AnprConnectionState.Connected)).Should().BeTrue("the listener should connect");
        return (harness, server);
    }

    // ---- detection ---------------------------------------------------------------------------------------------

    [Fact]
    public async Task ValidAnprEvent_IsPublished_WithNormalisedPlate_AndStatusUpdated()
    {
        var (harness, server) = await ConnectedAsync();
        await using var _h = harness;
        await using var _s = server;

        await server.BroadcastAsync(Event("wp-1234"));

        (await harness.WaitForPlatesAsync(1)).Should().BeTrue();
        var detection = harness.Plates.Single();
        detection.Plate.Should().Be("WP-1234");
        detection.RawPlate.Should().Be("wp-1234");
        detection.Confidence.Should().Be(95);
        harness.Service.Status.LastPlate.Should().Be("WP-1234");
        harness.Service.Status.LastDetectedAtUtc.Should().NotBeNull();
        harness.Service.Status.State.Should().Be(AnprConnectionState.Connected);
    }

    [Fact]
    public async Task JsonEvent_InAMultipartStream_IsPublished()
    {
        var (harness, server) = await ConnectedAsync();
        await using var _h = harness;
        await using var _s = server;

        await server.BroadcastAsync(AnprTestData.JsonPart(AnprTestData.AnprJson("ab-5555")));

        (await harness.WaitForPlatesAsync(1)).Should().BeTrue();
        harness.Plates.Single().Plate.Should().Be("AB-5555");
    }

    [Fact]
    public async Task FragmentedNetworkWrites_StillProduceTheEvent()
    {
        var (harness, server) = await ConnectedAsync();
        await using var _h = harness;
        await using var _s = server;

        await server.BroadcastFragmentedAsync(Event("fr-0001"), chunkSize: 7, delayMs: 0);
        await server.BroadcastFragmentedAsync(Event("fr-0002"), chunkSize: 1, delayMs: 0);

        (await harness.WaitForPlatesAsync(2)).Should().BeTrue();
        harness.Plates.Select(p => p.Plate).Should().Equal("FR-0001", "FR-0002");
    }

    [Fact]
    public async Task HeartbeatsAndOtherAlarms_AreIgnored()
    {
        var (harness, server) = await ConnectedAsync();
        await using var _h = harness;
        await using var _s = server;

        await server.BroadcastAsync(AnprTestData.XmlPart(AnprTestData.HeartbeatXml()));
        await server.BroadcastAsync(AnprTestData.XmlPart(AnprTestData.AnprXml("ABC1234", eventType: "VMD")));
        await server.BroadcastAsync(AnprTestData.XmlPart(AnprTestData.AnprXml("ABC1234", eventState: "inactive")));
        await server.BroadcastAsync(Event("ok-9999"));

        (await harness.WaitForPlatesAsync(1)).Should().BeTrue();
        harness.Plates.Select(p => p.Plate).Should().Equal("OK-9999");
        harness.Service.HeartbeatsReceived.Should().Be(1);
        harness.Service.IgnoredEvents.Should().Be(2);
    }

    [Fact]
    public async Task InvalidAndEmptyPlates_AreNotPublished_AndDoNotBreakTheStream()
    {
        var (harness, server) = await ConnectedAsync();
        await using var _h = harness;
        await using var _s = server;

        await server.BroadcastAsync(AnprTestData.XmlPart(AnprTestData.AnprXml("unknown")));
        await server.BroadcastAsync(AnprTestData.XmlPart(AnprTestData.AnprXml(null)));
        await server.BroadcastAsync(AnprTestData.XmlPart(AnprTestData.AnprXml("")));
        await server.BroadcastAsync(Event("good-123"));

        (await harness.WaitForPlatesAsync(1)).Should().BeTrue();
        harness.Plates.Select(p => p.Plate).Should().Equal("GOOD-123");
        harness.Service.RejectedEvents.Should().Be(3);
        harness.Service.ConnectionAttempts.Should().Be(1, "bad events must not cost a reconnect");
    }

    [Fact]
    public async Task MalformedXml_DoesNotKillTheConnection()
    {
        var (harness, server) = await ConnectedAsync();
        await using var _h = harness;
        await using var _s = server;

        await server.BroadcastAsync(AnprTestData.XmlPart(AnprTestData.Utf8("<EventNotificationAlert><eventType>ANPR")));
        await server.BroadcastAsync(Event("aft-0001"));

        (await harness.WaitForPlatesAsync(1)).Should().BeTrue();
        harness.Service.ConnectionAttempts.Should().Be(1);
    }

    [Fact]
    public async Task DuplicateDetections_AreSuppressed_AndRepublishedAfterTheWindow()
    {
        var (harness, server) = await ConnectedAsync(AnprServiceHarness.FastOptions(duplicateWindow: TimeSpan.FromMilliseconds(400)));
        await using var _h = harness;
        await using var _s = server;

        for (var i = 0; i < 5; i++)
            await server.BroadcastAsync(Event("dup-0001"));

        (await AnprServiceHarness.EventuallyAsync(() => harness.Service.PartsReceived >= 10)).Should().BeTrue();
        harness.Plates.Should().HaveCount(1);
        harness.Service.DuplicatesSuppressed.Should().Be(4);

        await server.BroadcastAsync(Event("dup-0002"));
        (await harness.WaitForPlatesAsync(2)).Should().BeTrue("a different plate is never a duplicate");

        await Task.Delay(600); // longer than the duplicate window with nothing seen
        await server.BroadcastAsync(Event("dup-0002"));
        (await harness.WaitForPlatesAsync(3)).Should().BeTrue("the same plate returning after the window is a new detection");
    }

    [Fact]
    public async Task DetectionEvents_NeverTouchPersistence()
    {
        var (harness, server) = await ConnectedAsync();
        await using var _h = harness;
        await using var _s = server;

        for (var i = 0; i < 50; i++)
            await server.BroadcastAsync(Event($"PL-{i:D4}"));

        (await harness.WaitForPlatesAsync(50)).Should().BeTrue();
        harness.Store.SaveCalls.Should().Be(0);

        typeof(AnprCameraService).GetConstructors().Single().GetParameters()
            .Select(p => p.ParameterType.Name)
            .Should().NotContain(n => n.Contains("DbContext") || n.Contains("UnitOfWork") || n.Contains("Repository"));
    }

    // ---- lifecycle ---------------------------------------------------------------------------------------------

    [Fact]
    public async Task Enable_ReturnsImmediately_AndStartsExactlyOneListener()
    {
        await using var server = FakeCameraServer.Start();
        server.Auth = FakeCameraServer.AuthKind.Digest;
        await using var harness = new AnprServiceHarness();

        var timer = Stopwatch.StartNew();
        await harness.Service.ApplyConfigurationAsync(AnprServiceHarness.Config(server));
        timer.Stop();

        timer.ElapsedMilliseconds.Should().BeLessThan(1000, "applying must not wait for the endless stream");
        (await harness.WaitForStateAsync(AnprConnectionState.Connected)).Should().BeTrue();
        (await server.WaitForActiveStreamsAsync(1)).Should().BeTrue();
        harness.Service.ActiveListenerCount.Should().Be(1);
    }

    [Fact]
    public async Task ApplyingTheSameConfigurationRepeatedly_NeverLeavesMoreThanOneListener()
    {
        var (harness, server) = await ConnectedAsync();
        await using var _h = harness;
        await using var _s = server;
        var config = AnprServiceHarness.Config(server);

        var maxListeners = 0;
        using var sampling = new CancellationTokenSource();
        var sampler = Task.Run(async () =>
        {
            while (!sampling.IsCancellationRequested)
            {
                maxListeners = Math.Max(maxListeners, harness.Service.ActiveListenerCount);
                await Task.Delay(1);
            }
        });

        (await AnprServiceHarness.EventuallyAsync(() => maxListeners == 1)).Should().BeTrue("the sampler has seen the running listener");

        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => harness.Service.ApplyConfigurationAsync(config)));
        (await harness.WaitForStateAsync(AnprConnectionState.Connected)).Should().BeTrue();
        (await server.WaitForActiveStreamsAsync(1)).Should().BeTrue();

        sampling.Cancel();
        await sampler;

        maxListeners.Should().Be(1);
        harness.Service.ActiveListenerCount.Should().Be(1);
        server.ActiveStreams.Should().Be(1, "every restart must close the previous connection");
    }

    [Fact]
    public async Task ConcurrentApplies_ThatReallyRestartTheConnection_NeverLeaveMoreThanOneListener()
    {
        await using var server = FakeCameraServer.Start(); // no authentication: any password connects, so each apply is a real restart
        await using var harness = new AnprServiceHarness();
        await harness.Service.ApplyConfigurationAsync(new AnprCameraSettings(true, server.Url.ToString(), "admin", "pw-0", AnprAuthenticationMode.Digest, snapshotUrl: $"http://127.0.0.1:{server.Port}/snap.jpg"));
        (await harness.WaitForStateAsync(AnprConnectionState.Connected)).Should().BeTrue();

        var maxListeners = 0;
        using var sampling = new CancellationTokenSource();
        var sampler = Task.Run(async () =>
        {
            while (!sampling.IsCancellationRequested)
            {
                maxListeners = Math.Max(maxListeners, harness.Service.ActiveListenerCount);
                await Task.Delay(1);
            }
        });

        await Task.WhenAll(Enumerable.Range(1, 8).Select(i => harness.Service.ApplyConfigurationAsync(
            new AnprCameraSettings(true, server.Url.ToString(), "admin", $"pw-{i}", AnprAuthenticationMode.Digest, snapshotUrl: $"http://127.0.0.1:{server.Port}/snap.jpg"))));
        (await harness.WaitForStateAsync(AnprConnectionState.Connected)).Should().BeTrue();
        (await server.WaitForActiveStreamsAsync(1)).Should().BeTrue();

        sampling.Cancel();
        await sampler;

        maxListeners.Should().Be(1);
        harness.Service.ActiveListenerCount.Should().Be(1);
        server.ActiveStreams.Should().Be(1, "every restart closed the previous connection");
    }

    [Fact]
    public async Task Disable_StopsTheListener_ClosesTheConnection_AndStopsFieldUpdates()
    {
        var (harness, server) = await ConnectedAsync();
        await using var _h = harness;
        await using var _s = server;

        await harness.Service.ApplyConfigurationAsync(AnprServiceHarness.Config(server, enabled: false));

        harness.Service.Status.State.Should().Be(AnprConnectionState.Disabled);
        (await server.WaitForActiveStreamsAsync(0)).Should().BeTrue("the stream connection must be closed");
        harness.Service.ActiveListenerCount.Should().Be(0);

        await server.BroadcastAsync(Event("late-0001"));
        await Task.Delay(100);
        harness.Plates.Should().BeEmpty();
    }

    [Fact]
    public async Task Disable_WhileReconnecting_StopsFurtherAttempts()
    {
        await using var server = FakeCameraServer.Start();
        await using var harness = new AnprServiceHarness();
        var config = AnprServiceHarness.Config(server);
        server.FixedStatus = 503;

        await harness.Service.ApplyConfigurationAsync(config);
        (await AnprServiceHarness.EventuallyAsync(() => harness.Service.ConnectionAttempts >= 3)).Should().BeTrue();

        await harness.Service.ApplyConfigurationAsync(config.WithEnabled(false));
        var attemptsAtDisable = harness.Service.ConnectionAttempts;
        await Task.Delay(400);

        harness.Service.ConnectionAttempts.Should().Be(attemptsAtDisable);
        harness.Service.ActiveListenerCount.Should().Be(0);
        harness.Service.Status.State.Should().Be(AnprConnectionState.Disabled);
    }

    [Fact]
    public async Task ConfigurationUpdate_SwapsTheConnection_WithoutOverlap()
    {
        await using var first = FakeCameraServer.Start();
        await using var second = FakeCameraServer.Start();
        second.User = "operator";
        second.Password = "other";
        second.Auth = FakeCameraServer.AuthKind.Digest;
        first.Auth = FakeCameraServer.AuthKind.Digest;
        await using var harness = new AnprServiceHarness();

        await harness.Service.ApplyConfigurationAsync(AnprServiceHarness.Config(first));
        (await harness.WaitForStateAsync(AnprConnectionState.Connected)).Should().BeTrue();
        (await first.WaitForActiveStreamsAsync(1)).Should().BeTrue();

        await harness.Service.ApplyConfigurationAsync(AnprServiceHarness.Config(second, password: "other", user: "operator"));

        (await harness.WaitForStateAsync(AnprConnectionState.Connected)).Should().BeTrue();
        (await second.WaitForActiveStreamsAsync(1)).Should().BeTrue();
        (await first.WaitForActiveStreamsAsync(0)).Should().BeTrue("the old camera connection must be closed");
        harness.Service.ActiveListenerCount.Should().Be(1);

        await second.BroadcastAsync(Event("new-0001"));
        (await harness.WaitForPlatesAsync(1)).Should().BeTrue();
    }

    [Fact]
    public async Task Stop_CancelsTheListener_AndReleasesTheConnection()
    {
        var (harness, server) = await ConnectedAsync();
        await using var _h = harness;
        await using var _s = server;

        await harness.Service.StopAsync();

        harness.Service.ActiveListenerCount.Should().Be(0);
        (await server.WaitForActiveStreamsAsync(0)).Should().BeTrue();
        harness.Service.Status.State.Should().Be(AnprConnectionState.Disabled);
    }

    [Fact]
    public async Task EnableDisableCycles_LeakNeitherListenersNorConnections()
    {
        await using var server = FakeCameraServer.Start();
        server.Auth = FakeCameraServer.AuthKind.Digest;
        await using var harness = new AnprServiceHarness();
        var config = AnprServiceHarness.Config(server);

        for (var i = 0; i < 25; i++)
        {
            await harness.Service.ApplyConfigurationAsync(config);
            await Task.Delay(i % 3 * 10); // sometimes stop mid-connect, sometimes after connecting
            await harness.Service.ApplyConfigurationAsync(config.WithEnabled(false));
            harness.Service.ActiveListenerCount.Should().Be(0);
        }

        (await server.WaitForActiveStreamsAsync(0)).Should().BeTrue();
        harness.Service.ActiveListenerCount.Should().Be(0);

        await harness.Service.DisposeAsync();
        harness.Service.ActiveListenerCount.Should().Be(0);

        var act = async () => await harness.Service.ApplyConfigurationAsync(config);
        await act.Should().ThrowAsync<ObjectDisposedException>();
    }

    [Fact]
    public async Task Dispose_WhileConnected_CompletesQuickly_AndClosesTheConnection()
    {
        var (harness, server) = await ConnectedAsync();
        await using var _s = server;

        var timer = Stopwatch.StartNew();
        await harness.DisposeAsync();
        timer.Stop();

        timer.ElapsedMilliseconds.Should().BeLessThan(2000);
        (await server.WaitForActiveStreamsAsync(0)).Should().BeTrue();
        harness.Service.ActiveListenerCount.Should().Be(0);
    }

    // ---- failure and recovery ----------------------------------------------------------------------------------

    [Fact]
    public async Task Disconnect_IsRecoveredAutomatically()
    {
        var (harness, server) = await ConnectedAsync();
        await using var _h = harness;
        await using var _s = server;

        await server.BroadcastAsync(Event("one-0001"));
        (await harness.WaitForPlatesAsync(1)).Should().BeTrue();

        server.DropAllStreams();

        (await AnprServiceHarness.EventuallyAsync(() => harness.Statuses.Any(s => s.State == AnprConnectionState.Reconnecting)))
            .Should().BeTrue("the drop must be visible as Reconnecting");
        (await server.WaitForActiveStreamsAsync(1)).Should().BeTrue("the service must reconnect on its own");
        (await harness.WaitForStateAsync(AnprConnectionState.Connected)).Should().BeTrue();

        await server.BroadcastAsync(Event("two-0002"));
        (await harness.WaitForPlatesAsync(2)).Should().BeTrue();
        harness.Service.ConnectionAttempts.Should().BeGreaterThanOrEqualTo(2);
        harness.Service.ActiveListenerCount.Should().Be(1);
    }

    [Fact]
    public async Task LocalLog_RecordsStateChanges_WithEachErrorOnlyOnce_AndNeverAPlateOrPassword()
    {
        var (harness, server) = await ConnectedAsync();
        await using var _h = harness;
        await using var _s = server;

        await server.BroadcastAsync(Event("log-0001"));
        (await harness.WaitForPlatesAsync(1)).Should().BeTrue();
        server.DropAllStreams();
        (await AnprServiceHarness.EventuallyAsync(() => harness.Service.ConnectionAttempts >= 2)).Should().BeTrue();
        (await harness.WaitForStateAsync(AnprConnectionState.Connected)).Should().BeTrue();
        await harness.Service.StopAsync();

        var lines = harness.EventLog.Lines.ToArray();
        lines.Should().Contain("State: Connected");
        lines.Count(l => l.Contains("camera closed the event stream") || l.Contains("connection to the camera was lost"))
            .Should().Be(1, "the same error is not repeated on the lines that follow");
        lines.Should().NotContain(l => l.Contains("LOG-0001") || l.Contains("secret"));
        lines.Last().Should().Be("State: Disabled");
    }

    [Fact]
    public async Task CameraOffline_ShowsConnectionError_ThenRecoversWhenItComesBack()
    {
        int port;
        await using (var probe = FakeCameraServer.Start())
            port = probe.Port;

        await using var harness = new AnprServiceHarness();
        var config = new AnprCameraSettings(true, $"http://127.0.0.1:{port}/ISAPI/Event/notification/alertStream", "admin", "secret", AnprAuthenticationMode.Digest, snapshotUrl: $"http://127.0.0.1:{port}/ISAPI/Streaming/channels/101/picture");

        await harness.Service.ApplyConfigurationAsync(config);

        (await AnprServiceHarness.EventuallyAsync(() => harness.Service.ConnectionAttempts >= 3)).Should().BeTrue("it keeps trying with back-off");
        harness.Statuses.Should().Contain(s => s.State == AnprConnectionState.ConnectionError);
        harness.Service.Status.LastError.Should().NotBeNullOrWhiteSpace();
        harness.Service.Status.LastError.Should().NotContain("secret");

        await using var camera = FakeCameraServer.Start(port);
        camera.Auth = FakeCameraServer.AuthKind.Digest;

        (await harness.WaitForStateAsync(AnprConnectionState.Connected)).Should().BeTrue("the camera is back");
        (await camera.WaitForActiveStreamsAsync(1)).Should().BeTrue();
    }

    [Fact]
    public async Task WrongPassword_ReportsAuthenticationFailed_AndStopsHammeringTheCamera()
    {
        await using var server = FakeCameraServer.Start();
        server.Auth = FakeCameraServer.AuthKind.Digest;
        await using var harness = new AnprServiceHarness();

        await harness.Service.ApplyConfigurationAsync(AnprServiceHarness.Config(server, password: "wrong-password"));

        (await harness.WaitForStateAsync(AnprConnectionState.AuthenticationFailed)).Should().BeTrue();
        (await AnprServiceHarness.EventuallyAsync(() => harness.Service.ActiveListenerCount == 0)).Should().BeTrue(
            "after a few rejected logins the listener gives up instead of locking the camera account");

        // Each attempt = one challenge (no credentials) + one rejected answer.
        server.UnauthorizedResponses.Should().Be(6);
        server.AuthenticatedRequests.Should().Be(0);
        harness.Service.Status.State.Should().Be(AnprConnectionState.AuthenticationFailed);
        harness.Service.Status.LastError.Should().Contain("Automatic retries have stopped");
        harness.Service.Status.LastError.Should().NotContain("wrong-password");

        var attempts = harness.Service.ConnectionAttempts;
        await Task.Delay(500);
        harness.Service.ConnectionAttempts.Should().Be(attempts, "no further attempts after giving up");
    }

    [Fact]
    public async Task AfterAuthenticationFailure_SavingCorrectCredentials_Reconnects()
    {
        await using var server = FakeCameraServer.Start();
        server.Auth = FakeCameraServer.AuthKind.Digest;
        await using var harness = new AnprServiceHarness(AnprServiceHarness.FastOptions(maxAuthFailures: 1));

        await harness.Service.ApplyConfigurationAsync(AnprServiceHarness.Config(server, password: "wrong"));
        (await AnprServiceHarness.EventuallyAsync(() => harness.Service.ActiveListenerCount == 0
                                                         && harness.Service.Status.State == AnprConnectionState.AuthenticationFailed)).Should().BeTrue();

        await harness.Service.ApplyConfigurationAsync(AnprServiceHarness.Config(server));

        (await harness.WaitForStateAsync(AnprConnectionState.Connected)).Should().BeTrue();
    }

    [Fact]
    public async Task DigestConfigured_NeverDowngradesToBasic()
    {
        await using var server = FakeCameraServer.Start();
        server.Auth = FakeCameraServer.AuthKind.Basic;
        await using var harness = new AnprServiceHarness(AnprServiceHarness.FastOptions(maxAuthFailures: 1));

        await harness.Service.ApplyConfigurationAsync(AnprServiceHarness.Config(server, mode: AnprAuthenticationMode.Digest));

        (await harness.WaitForStateAsync(AnprConnectionState.AuthenticationFailed)).Should().BeTrue();
        server.AuthorizationSchemes.Should().NotContain("Basic", "the password must never be sent in clear text when Digest was chosen");
    }

    [Fact]
    public async Task BasicAuthentication_WorksWhenExplicitlyConfigured()
    {
        var (harness, server) = await ConnectedAsync(auth: FakeCameraServer.AuthKind.Basic);
        await using var _h = harness;
        await using var _s = server;

        server.AuthorizationSchemes.Should().Contain("Basic");
        await server.BroadcastAsync(Event("bas-0001"));
        (await harness.WaitForPlatesAsync(1)).Should().BeTrue();
    }

    [Fact]
    public async Task UnknownEndpoint_404_IsReportedAndRetriedWithBackoff()
    {
        await using var server = FakeCameraServer.Start();
        await using var harness = new AnprServiceHarness();
        var config = new AnprCameraSettings(true, $"http://127.0.0.1:{server.Port}/wrong/path", "admin", "secret", AnprAuthenticationMode.Digest, snapshotUrl: $"http://127.0.0.1:{server.Port}/ISAPI/Streaming/channels/101/picture");

        await harness.Service.ApplyConfigurationAsync(config);

        (await AnprServiceHarness.EventuallyAsync(() => harness.Service.ConnectionAttempts >= 3)).Should().BeTrue();
        harness.Service.Status.State.Should().BeOneOf(AnprConnectionState.ConnectionError, AnprConnectionState.Reconnecting);
        harness.Service.Status.LastError.Should().Contain("does not provide this event stream");
    }

    [Fact]
    public async Task NonStreamResponse_Html200_IsReportedAsUnexpected()
    {
        await using var server = FakeCameraServer.Start();
        server.StreamContentType = "text/html";
        await using var harness = new AnprServiceHarness();

        await harness.Service.ApplyConfigurationAsync(AnprServiceHarness.Config(server));

        (await AnprServiceHarness.EventuallyAsync(() => harness.Service.Status.LastError?.Contains("camera event stream") == true))
            .Should().BeTrue();
    }

    [Fact]
    public async Task InvalidUrl_NeverStartsAListener_AndExplainsWhy()
    {
        await using var harness = new AnprServiceHarness();

        await harness.Service.ApplyConfigurationAsync(new AnprCameraSettings(true, "ftp://192.168.1.100/stream", "admin", "secret", AnprAuthenticationMode.Digest));

        harness.Service.ActiveListenerCount.Should().Be(0);
        harness.Service.ConnectionAttempts.Should().Be(0);
        harness.Service.Status.State.Should().Be(AnprConnectionState.ConnectionError);
        harness.Service.Status.LastError.Should().Contain("Camera API URL");
    }

    [Fact]
    public async Task SilentStream_HeartbeatLoss_TriggersAReconnect()
    {
        await using var server = FakeCameraServer.Start();
        server.Auth = FakeCameraServer.AuthKind.Digest;
        await using var harness = new AnprServiceHarness(AnprServiceHarness.FastOptions(idle: TimeSpan.FromMilliseconds(300)));

        await harness.Service.ApplyConfigurationAsync(AnprServiceHarness.Config(server));

        (await AnprServiceHarness.EventuallyAsync(() => harness.Service.ConnectionAttempts >= 2, 4000)).Should().BeTrue(
            "no data and no heartbeat means the stream is dead");
        harness.Service.Status.LastError.Should().Contain("No data or heartbeat");
    }

    [Fact]
    public async Task Heartbeats_KeepAnOtherwiseQuietStreamAlive()
    {
        var (harness, server) = await ConnectedAsync(AnprServiceHarness.FastOptions(idle: TimeSpan.FromMilliseconds(400)));
        await using var _h = harness;
        await using var _s = server;

        for (var i = 0; i < 12; i++)
        {
            await server.BroadcastAsync(AnprTestData.XmlPart(AnprTestData.HeartbeatXml()));
            await Task.Delay(100);
        }

        harness.Service.ConnectionAttempts.Should().Be(1, "heartbeats arrive inside the idle limit");
        harness.Service.HeartbeatsReceived.Should().Be(12);
    }

    [Fact]
    public async Task CorruptFraming_ForcesAReconnect_ThenRecovers()
    {
        var (harness, server) = await ConnectedAsync();
        await using var _h = harness;
        await using var _s = server;

        await server.BroadcastAsync(AnprTestData.Utf8(string.Join("\r\n", Enumerable.Range(0, 40).Select(i => $"garbage line {i}")) + "\r\n"));

        (await AnprServiceHarness.EventuallyAsync(() => harness.Service.ConnectionAttempts >= 2)).Should().BeTrue();
        (await harness.WaitForStateAsync(AnprConnectionState.Connected)).Should().BeTrue();
        (await server.WaitForActiveStreamsAsync(1)).Should().BeTrue();
        await server.BroadcastAsync(Event("rec-0001"));
        (await harness.WaitForPlatesAsync(1)).Should().BeTrue();
    }

    [Fact]
    public async Task ThrowingSubscriber_DoesNotBreakTheListener()
    {
        var (harness, server) = await ConnectedAsync();
        await using var _h = harness;
        await using var _s = server;
        harness.Service.PlateDetected += (_, _) => throw new InvalidOperationException("subscriber bug");

        await server.BroadcastAsync(Event("sub-0001"));
        await server.BroadcastAsync(Event("sub-0002"));

        (await harness.WaitForPlatesAsync(2)).Should().BeTrue();
        harness.Service.ConnectionAttempts.Should().Be(1);
    }

    // ---- secrets -----------------------------------------------------------------------------------------------

    [Fact]
    public async Task Password_NeverAppearsInStatusErrorsOrLogs()
    {
        await using var server = FakeCameraServer.Start();
        server.Auth = FakeCameraServer.AuthKind.Digest;
        await using var harness = new AnprServiceHarness(AnprServiceHarness.FastOptions(maxAuthFailures: 2));
        const string secret = "Sup3r-Secret-Pw";

        await harness.Service.ApplyConfigurationAsync(AnprServiceHarness.Config(server, password: secret));
        (await AnprServiceHarness.EventuallyAsync(() => harness.Service.ActiveListenerCount == 0)).Should().BeTrue();

        var test = await harness.Service.TestConnectionAsync(AnprServiceHarness.Config(server, password: secret));

        harness.Service.Status.LastError.Should().NotContain(secret);
        harness.Statuses.Select(s => s.LastError ?? string.Empty).Should().NotContain(e => e.Contains(secret));
        test.Message.Should().NotContain(secret);
        harness.AllLogText.Should().NotContain(secret);
        AnprServiceHarness.Config(server, password: secret).ToString().Should().NotContain(secret);
    }

    // ---- Test Connection ---------------------------------------------------------------------------------------

    [Fact]
    public async Task TestConnection_Success_UsesATemporaryConnection_AndLeavesTheListenerAlone()
    {
        var (harness, server) = await ConnectedAsync();
        await using var _h = harness;
        await using var _s = server;
        var opened = server.StreamsOpened;

        var result = await harness.Service.TestConnectionAsync(AnprServiceHarness.Config(server));

        result.IsSuccess.Should().BeTrue(result.Message);
        server.StreamsOpened.Should().Be(opened + 1, "the test opens its own short-lived connection");
        (await server.WaitForActiveStreamsAsync(1)).Should().BeTrue("the temporary connection must be closed again");
        harness.Service.ActiveListenerCount.Should().Be(1);
        harness.Service.ConnectionAttempts.Should().Be(1);
        harness.Service.Status.State.Should().Be(AnprConnectionState.Connected);

        await server.BroadcastAsync(Event("tst-0001"));
        (await harness.WaitForPlatesAsync(1)).Should().BeTrue("the real listener keeps working");
    }

    [Fact]
    public async Task TestConnection_WhileDisabled_DoesNotCreateAListener_OrLeaveAConnection()
    {
        await using var server = FakeCameraServer.Start();
        server.Auth = FakeCameraServer.AuthKind.Digest;
        await using var harness = new AnprServiceHarness();

        var result = await harness.Service.TestConnectionAsync(AnprServiceHarness.Config(server));

        result.IsSuccess.Should().BeTrue(result.Message);
        harness.Service.ActiveListenerCount.Should().Be(0);
        (await server.WaitForActiveStreamsAsync(0)).Should().BeTrue();
        harness.Service.Status.State.Should().Be(AnprConnectionState.Disabled);
    }

    [Fact]
    public async Task TestConnection_ReportsAuthenticationFailure()
    {
        await using var server = FakeCameraServer.Start();
        server.Auth = FakeCameraServer.AuthKind.Digest;
        await using var harness = new AnprServiceHarness();

        var result = await harness.Service.TestConnectionAsync(AnprServiceHarness.Config(server, password: "nope"));

        result.Outcome.Should().Be(AnprTestOutcome.AuthenticationFailed);
        result.Message.Should().Contain("rejected");
    }

    [Fact]
    public async Task TestConnection_ReportsUnknownEndpoint()
    {
        await using var server = FakeCameraServer.Start();
        await using var harness = new AnprServiceHarness();

        var result = await harness.Service.TestConnectionAsync(
            new AnprCameraSettings(true, $"http://127.0.0.1:{server.Port}/nothing", "admin", "secret", AnprAuthenticationMode.Digest, snapshotUrl: $"http://127.0.0.1:{server.Port}/ISAPI/Streaming/channels/101/picture"));

        result.Outcome.Should().Be(AnprTestOutcome.EndpointNotFound);
    }

    [Fact]
    public async Task TestConnection_ReportsUnreachableCamera()
    {
        int port;
        await using (var probe = FakeCameraServer.Start())
            port = probe.Port;

        await using var harness = new AnprServiceHarness();

        var result = await harness.Service.TestConnectionAsync(
            new AnprCameraSettings(true, $"http://127.0.0.1:{port}/x", "admin", "secret", AnprAuthenticationMode.Digest, snapshotUrl: $"http://127.0.0.1:{port}/ISAPI/Streaming/channels/101/picture"));

        result.Outcome.Should().Be(AnprTestOutcome.Unreachable);
    }

    [Fact]
    public async Task TestConnection_HasAFiniteTimeout_WhenTheCameraNeverAnswers()
    {
        await using var server = FakeCameraServer.Start();
        server.BlackHole = true;
        await using var harness = new AnprServiceHarness(AnprServiceHarness.FastOptions(testTimeout: TimeSpan.FromMilliseconds(400)));

        var timer = Stopwatch.StartNew();
        var result = await harness.Service.TestConnectionAsync(AnprServiceHarness.Config(server));
        timer.Stop();

        result.Outcome.Should().Be(AnprTestOutcome.Timeout);
        timer.ElapsedMilliseconds.Should().BeLessThan(3000);
    }

    [Fact]
    public async Task TestConnection_Cancellation_IsHonoured()
    {
        await using var server = FakeCameraServer.Start();
        server.BlackHole = true;
        await using var harness = new AnprServiceHarness(AnprServiceHarness.FastOptions(testTimeout: TimeSpan.FromSeconds(30)));
        using var cts = new CancellationTokenSource(150);

        var act = async () => await harness.Service.TestConnectionAsync(AnprServiceHarness.Config(server), cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    [Theory]
    [InlineData("", "admin", "pw")]
    [InlineData("not a url", "admin", "pw")]
    [InlineData("http://192.168.1.100/x", "", "pw")]
    [InlineData("http://192.168.1.100/x", "admin", "")]
    public async Task TestConnection_InvalidConfiguration_IsReportedWithoutConnecting(string url, string user, string password)
    {
        await using var harness = new AnprServiceHarness();

        var result = await harness.Service.TestConnectionAsync(new AnprCameraSettings(true, url, user, password, AnprAuthenticationMode.Digest));

        result.Outcome.Should().Be(AnprTestOutcome.InvalidConfiguration);
        harness.Service.ConnectionAttempts.Should().Be(0);
    }

    [Fact]
    public async Task TestConnection_HttpsToAPlainHttpPort_FailsWithoutDisablingCertificateChecks()
    {
        await using var server = FakeCameraServer.Start();
        await using var harness = new AnprServiceHarness(AnprServiceHarness.FastOptions(testTimeout: TimeSpan.FromSeconds(2)));

        var result = await harness.Service.TestConnectionAsync(
            new AnprCameraSettings(true, $"https://127.0.0.1:{server.Port}/ISAPI/Event/notification/alertStream", "admin", "secret", AnprAuthenticationMode.Digest, snapshotUrl: $"https://127.0.0.1:{server.Port}/ISAPI/Streaming/channels/101/picture"));

        result.IsSuccess.Should().BeFalse();
        result.Message.Should().NotContain("secret");
    }

    [Fact]
    public async Task StatusChanged_IsRaisedOnlyForRealChanges()
    {
        var (harness, server) = await ConnectedAsync();
        await using var _h = harness;
        await using var _s = server;

        var before = harness.Statuses.Count;
        for (var i = 0; i < 20; i++)
            await server.BroadcastAsync(AnprTestData.XmlPart(AnprTestData.HeartbeatXml()));
        await Task.Delay(150);

        harness.Statuses.Count.Should().Be(before, "heartbeats are not status changes");
    }
}
