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
    public async Task AnprTransactionSnapshotService_ResizesTo224AndSavesUnderSnapshotsDirectory()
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
            resizer.RequestedSize.Should().Be(224);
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

        tx.AddSnapshot(new WeightSnapshot(WeighStage.FirstWeight, @"C:\snaps\tx_s1_anpr.jpg", null, null, null));
        tx.AddSnapshot(new WeightSnapshot(WeighStage.SecondWeight, @"C:\snaps\tx_s2_anpr.jpg", null, null, null));

        PdfGenerationJobWorker.SelectSnapshotPaths(tx, PdfVersionType.FirstWeightSlip)
            .Should().Equal(@"C:\snaps\tx_s1_anpr.jpg");

        PdfGenerationJobWorker.SelectSnapshotPaths(tx, PdfVersionType.FinalTicket)
            .Should().Equal(@"C:\snaps\tx_s2_anpr.jpg");
    }
}
