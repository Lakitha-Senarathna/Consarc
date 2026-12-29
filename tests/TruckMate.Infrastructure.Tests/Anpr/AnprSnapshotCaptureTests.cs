using System.Net;
using System.Net.Sockets;
using System.Text;
using FluentAssertions;
using TruckMate.Application.Abstractions.Anpr;
using TruckMate.Application.Anpr;
using TruckMate.Domain.Entities;
using TruckMate.Domain.Enums;
using TruckMate.Infrastructure.Anpr;
using TruckMate.Infrastructure.Jobs;

namespace TruckMate.Infrastructure.Tests.Anpr;

public sealed class AnprSnapshotCaptureTests
{
    private sealed class StubSnapshotProvider : IAnprSnapshotProvider
    {
        private readonly byte[]? _bytes;
        public StubSnapshotProvider(byte[]? bytes) => _bytes = bytes;
        public Task<byte[]?> TryGetOrCaptureSnapshotAsync(string? vehicleNumber, CancellationToken cancellationToken = default) =>
            Task.FromResult(_bytes);
    }

    private sealed class FakeSquareResizer : IAnprImageResizer
    {
        public int RequestedSize { get; private set; }

        public byte[] ResizeToSquareJpeg(byte[] imageBytes, int size = AnprSnapshotDimensions.TargetWidth)
        {
            RequestedSize = size;
            return new byte[] { 0xFF, 0xD8, 0xFF, 0xD9 };
        }
    }

    [Fact]
    public void ResolveSnapshotUri_UsesExplicitUrlOrFallsBackToIsapiPicture()
    {
        var withExplicit = new AnprCameraSettings(
            true,
            "http://192.168.1.50/ISAPI/Event/notification/alertStream",
            "admin",
            "pw",
            AnprAuthenticationMode.Digest,
            snapshotUrl: "http://192.168.1.50/custom/snap.jpg");

        AnprHttpStreamOpener.ResolveSnapshotUri(withExplicit)!.ToString()
            .Should().Be("http://192.168.1.50/custom/snap.jpg");

        var withFallback = new AnprCameraSettings(
            true,
            "http://192.168.1.50/ISAPI/Event/notification/alertStream",
            "admin",
            "pw",
            AnprAuthenticationMode.Digest);

        AnprHttpStreamOpener.ResolveSnapshotUri(withFallback)!.ToString()
            .Should().Be("http://192.168.1.50/ISAPI/Streaming/channels/101/picture");
    }

    [Fact]
    public async Task AnprCameraService_CapturesLiveHttpSnapshotOnly_AndDoesNotReuseAlertStreamPhotos()
    {
        await using var server = FakeCameraServer.Start();
        var options = AnprServiceHarness.FastOptions();
        var harness = new AnprServiceHarness(options);

        // 1. Stream sends an ANPR detection + JPEG, which must NOT be cached/reused on save.
        await harness.Service.ApplyConfigurationAsync(AnprServiceHarness.Config(server));
        (await harness.WaitForStateAsync(AnprConnectionState.Connected)).Should().BeTrue();

        var streamPhoto = AnprTestData.Part(
            "image/jpeg",
            new byte[] { 0xFF, 0xD8, 9, 8, 7, 6 },
            extraHeaders: "Content-Disposition: form-data; name=\"detectionPicture.jpg\"; filename=\"detectionPicture.jpg\"\r\n");

        await server.BroadcastAsync(AnprTestData.Concat(
            AnprTestData.XmlPart(AnprTestData.AnprXml("WP-CA-1234")),
            streamPhoto));

        (await harness.WaitForPlateCountAsync(1)).Should().BeTrue();

        // FakeCameraServer has no /ISAPI/Streaming/channels/101/picture endpoint (returns 404/closed),
        // so live capture must return null instead of falling back to the earlier stream photo.
        var whenLiveFails = await harness.Service.TryGetOrCaptureSnapshotAsync("WPCA1234");
        whenLiveFails.Should().BeNull();

        // 2. When a live HTTP snapshot endpoint responds, it captures that fresh photo on demand.
        using var snapListener = new TcpListener(IPAddress.Loopback, 0);
        snapListener.Start();
        var snapPort = ((IPEndPoint)snapListener.LocalEndpoint).Port;
        var expectedLive = new byte[] { 0xFF, 0xD8, 0xAA, 0xBB };
        var serverTask = Task.Run(async () =>
        {
            using var client = await snapListener.AcceptTcpClientAsync();
            await using var stream = client.GetStream();
            var buf = new byte[1024];
            _ = await stream.ReadAsync(buf);
            var headers = Encoding.ASCII.GetBytes(
                $"HTTP/1.1 200 OK\r\nContent-Type: image/jpeg\r\nContent-Length: {expectedLive.Length}\r\nConnection: close\r\n\r\n");
            await stream.WriteAsync(headers);
            await stream.WriteAsync(expectedLive);
        });

        var withSnapUrl = new AnprCameraSettings(
            true,
            $"http://127.0.0.1:{server.Port}/ISAPI/Event/notification/alertStream",
            "admin",
            "secret",
            AnprAuthenticationMode.Basic,
            snapshotUrl: $"http://127.0.0.1:{snapPort}/snap.jpg");

        await harness.Service.ApplyConfigurationAsync(withSnapUrl);
        var liveBytes = await harness.Service.TryGetOrCaptureSnapshotAsync("WPCA1234");
        await serverTask;
        liveBytes.Should().Equal(expectedLive);
    }

    [Fact]
    public async Task AnprTransactionSnapshotService_ResizesToTargetDimensionAndSavesUnderSnapshotsDirectory()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "TruckMateSnapTest_" + Guid.NewGuid().ToString("N"));
        try
        {
            var resizer = new FakeSquareResizer();
            var service = new AnprTransactionSnapshotService(
                new StubSnapshotProvider(new byte[] { 1, 2, 3 }),
                resizer,
                tempRoot);

            var path = await service.CaptureAndSaveAsync("26-00042", "WPCA1234", 1, new DateTime(2026, 12, 28, 8, 0, 0, DateTimeKind.Utc));

            path.Should().NotBeNull();
            resizer.RequestedSize.Should().Be(AnprSnapshotDimensions.TargetWidth);
            File.Exists(path!).Should().BeTrue();
            path.Should().Contain(Path.Combine("2026", "12", "26-00042_s1_anpr.jpg"));
        }
        finally
        {
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void SelectSnapshotPaths_FiltersByWeighStageForFirstAndFinalPdfs()
    {
        var tx = WeighTransaction.CreateFirstWeight(
            "26-00099",
            "WPCA1234",
            DirectionType.GR,
            supplierId: 1,
            materialId: 1,
            transporterId: null,
            driverId: null,
            driverName: null,
            firstWeight: 10000m,
            isManualEntry: false,
            operatorId: 1,
            remarks: null,
            printMode: TicketPrintMode.Split,
            utcNow: DateTime.UtcNow);

        tx.AddSnapshot(new WeightSnapshot(WeighStage.FirstWeight, @"C:\snaps\tx_s1_front_anpr.jpg", @"C:\snaps\tx_s1_back_anpr.jpg", null, null));
        tx.AddSnapshot(new WeightSnapshot(WeighStage.SecondWeight, @"C:\snaps\tx_s2_front_anpr.jpg", @"C:\snaps\tx_s2_back_anpr.jpg", null, null));

        PdfGenerationJobWorker.SelectSnapshotPaths(tx, PdfVersionType.FirstWeightSlip)
            .Should().Equal(@"C:\snaps\tx_s1_front_anpr.jpg", @"C:\snaps\tx_s1_back_anpr.jpg");

        PdfGenerationJobWorker.SelectSnapshotPaths(tx, PdfVersionType.FinalTicket)
            .Should().Equal(@"C:\snaps\tx_s2_front_anpr.jpg", @"C:\snaps\tx_s2_back_anpr.jpg");
    }

    [Fact]
    public async Task DualCamera_RunsBothAlertStreams_AndCapturesBothSnapshotsInParallel()
    {
        await using var frontServer = FakeCameraServer.Start();
        await using var backServer = FakeCameraServer.Start();
        var options = AnprServiceHarness.FastOptions();
        var harness = new AnprServiceHarness(options);

        using var frontSnapListener = new TcpListener(IPAddress.Loopback, 0);
        using var backSnapListener = new TcpListener(IPAddress.Loopback, 0);
        frontSnapListener.Start();
        backSnapListener.Start();
        var frontSnapPort = ((IPEndPoint)frontSnapListener.LocalEndpoint).Port;
        var backSnapPort = ((IPEndPoint)backSnapListener.LocalEndpoint).Port;

        var frontImg = new byte[] { 0xFF, 0xD8, 0x11, 0x22 };
        var backImg = new byte[] { 0xFF, 0xD8, 0x33, 0x44 };

        static Task ServeOneSnapshotAsync(TcpListener listener, byte[] payload) => Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync();
            await using var stream = client.GetStream();
            var buf = new byte[1024];
            _ = await stream.ReadAsync(buf);
            var headers = Encoding.ASCII.GetBytes(
                $"HTTP/1.1 200 OK\r\nContent-Type: image/jpeg\r\nContent-Length: {payload.Length}\r\nConnection: close\r\n\r\n");
            await stream.WriteAsync(headers);
            await stream.WriteAsync(payload);
        });

        var settings = new AnprCameraSettings(
            isEnabled: true,
            cameraApiUrl: $"http://127.0.0.1:{frontServer.Port}/ISAPI/Event/notification/alertStream",
            username: "frontadmin",
            password: "frontpassword",
            authenticationMode: AnprAuthenticationMode.Basic,
            snapshotUrl: $"http://127.0.0.1:{frontSnapPort}/front.jpg",
            backCamera: new AnprCameraEndpointSettings(
                isEnabled: true,
                cameraApiUrl: $"http://127.0.0.1:{backServer.Port}/ISAPI/Event/notification/alertStream",
                username: "backadmin",
                password: "backpassword",
                authenticationMode: AnprAuthenticationMode.Basic,
                snapshotUrl: $"http://127.0.0.1:{backSnapPort}/back.jpg"));

        await harness.Service.ApplyConfigurationAsync(settings);
        (await harness.WaitForStateAsync(AnprConnectionState.Connected)).Should().BeTrue();
        for (var i = 0; i < 100 && harness.Service.Status.BackCamera.State != AnprConnectionState.Connected; i++)
            await Task.Delay(20);

        harness.Service.Status.BackCamera.State.Should().Be(AnprConnectionState.Connected);
        harness.Service.ActiveListenerCount.Should().Be(2);

        await frontServer.BroadcastAsync(AnprTestData.XmlPart(AnprTestData.AnprXml("FRONT-1")));
        await backServer.BroadcastAsync(AnprTestData.XmlPart(AnprTestData.AnprXml("BACK-2")));

        (await harness.WaitForPlateCountAsync(2)).Should().BeTrue();
        harness.Plates.Select(p => p.Plate).Should().Contain(new[] { "FRONT-1", "BACK-2" });

        var frontTask = ServeOneSnapshotAsync(frontSnapListener, frontImg);
        var backTask = ServeOneSnapshotAsync(backSnapListener, backImg);

        var dual = await harness.Service.TryCaptureDualSnapshotsAsync();
        await Task.WhenAll(frontTask, backTask);

        dual.FrontImageBytes.Should().Equal(frontImg);
        dual.BackImageBytes.Should().Equal(backImg);
    }

    [Fact]
    public async Task AnprTransactionSnapshotService_SavesBothFrontAndBack224Images()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "TruckMateDualSnapTest_" + Guid.NewGuid().ToString("N"));
        try
        {
            var provider = new DualStubSnapshotProvider(new byte[] { 1, 2 }, new byte[] { 3, 4 });
            var resizer = new FakeSquareResizer();
            var service = new AnprTransactionSnapshotService(provider, resizer, tempRoot);

            var saved = await service.CaptureAndSaveDualAsync("26-00050", "WPCA1234", 2, new DateTime(2026, 12, 29, 10, 0, 0, DateTimeKind.Utc));

            saved.FrontImagePath.Should().NotBeNull();
            saved.BackImagePath.Should().NotBeNull();
            File.Exists(saved.FrontImagePath!).Should().BeTrue();
            File.Exists(saved.BackImagePath!).Should().BeTrue();
            saved.FrontImagePath.Should().Contain("26-00050_s2_front_anpr.jpg");
            saved.BackImagePath.Should().Contain("26-00050_s2_back_anpr.jpg");
        }
        finally
        {
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }
    }

    private sealed class DualStubSnapshotProvider : IAnprSnapshotProvider
    {
        private readonly byte[]? _front;
        private readonly byte[]? _back;

        public DualStubSnapshotProvider(byte[]? front, byte[]? back)
        {
            _front = front;
            _back = back;
        }

        public Task<byte[]?> TryGetOrCaptureSnapshotAsync(string? vehicleNumber, CancellationToken cancellationToken = default) =>
            Task.FromResult(_front);

        public Task<AnprDualSnapshotResult> TryCaptureDualSnapshotsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new AnprDualSnapshotResult(_front, _back));
    }
}
