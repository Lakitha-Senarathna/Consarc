using System.Text;
using FluentAssertions;
using TruckMate.Infrastructure.Anpr;

namespace TruckMate.Infrastructure.Tests.Anpr;

public sealed class AnprStreamFramingTests
{
    private const int MaxEvent = 64 * 1024;
    private const long MaxPart = 32L * 1024 * 1024;

    private static MultipartAnprFramer Multipart(Stream stream, string boundary = AnprTestData.Boundary, int maxEvent = MaxEvent) =>
        new(stream, boundary, maxEvent, MaxPart);

    private static async Task<List<AnprStreamPart>> ReadAllAsync(IAnprStreamFramer framer)
    {
        var parts = new List<AnprStreamPart>();
        while (await framer.ReadNextAsync(CancellationToken.None) is { } part)
            parts.Add(part);
        return parts;
    }

    private static string PlateOf(AnprStreamPart part) =>
        AnprEventParser.Parse(part.Body!, part.ContentType).Plate!;

    // ---- multipart ---------------------------------------------------------------------------------------------

    [Fact]
    public async Task XmlAndJpegParts_WithContentLength_AreSeparated_AndThePictureIsSkipped()
    {
        var bytes = AnprTestData.Concat(
            AnprTestData.AnprEventWithPicture("AAA1111", 50_000),
            AnprTestData.XmlPart(AnprTestData.HeartbeatXml()),
            AnprTestData.AnprEventWithPicture("BBB2222", 10_000));

        var parts = await ReadAllAsync(Multipart(new MemoryStream(bytes)));

        parts.Should().HaveCount(5);
        PlateOf(parts[0]).Should().Be("AAA1111");
        parts[1].IsText.Should().BeFalse();
        parts[1].Body.Should().BeNull("pictures are never buffered");
        parts[1].ContentType.Should().Be("image/jpeg");
        AnprEventParser.Parse(parts[2].Body!).Kind.Should().Be(AnprParseKind.Heartbeat);
        PlateOf(parts[3]).Should().Be("BBB2222");
    }

    [Fact]
    public async Task PartsWithoutContentLength_AreFramedByTheBoundary()
    {
        var bytes = AnprTestData.Concat(
            AnprTestData.XmlPart(AnprTestData.AnprXml("AAA1111"), withContentLength: false),
            AnprTestData.JpegPart(30_000, withContentLength: false),
            AnprTestData.XmlPart(AnprTestData.AnprXml("BBB2222"), withContentLength: false),
            AnprTestData.ClosingBoundary());

        var parts = await ReadAllAsync(Multipart(new MemoryStream(bytes)));

        parts.Should().HaveCount(3);
        PlateOf(parts[0]).Should().Be("AAA1111");
        parts[1].Body.Should().BeNull();
        PlateOf(parts[2]).Should().Be("BBB2222");
    }

    [Fact]
    public async Task ContentLengthFraming_IsNotFooledByBoundaryTextInsideAPicture()
    {
        // The JPEG body contains "\r\n--boundaryX trap" and must be skipped as one part.
        var bytes = AnprTestData.Concat(
            AnprTestData.JpegPart(5_000, withContentLength: true),
            AnprTestData.XmlPart(AnprTestData.AnprXml("AAA1111")));

        var parts = await ReadAllAsync(Multipart(new MemoryStream(bytes)));

        parts.Should().HaveCount(2);
        PlateOf(parts[1]).Should().Be("AAA1111");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(7)]
    [InlineData(64)]
    [InlineData(4097)]
    public async Task FragmentedReads_GiveTheSameResult_AsOneBigRead(int chunk)
    {
        var bytes = AnprTestData.Concat(
            AnprTestData.AnprEventWithPicture("AAA1111", 9_000),
            AnprTestData.XmlPart(AnprTestData.HeartbeatXml(), withContentLength: false),
            AnprTestData.XmlPart(AnprTestData.AnprXml("BBB2222"), withContentLength: false),
            AnprTestData.AnprEventWithPicture("CCC3333", 100));

        var parts = await ReadAllAsync(Multipart(new ChunkedReadStream(bytes, chunk)));

        var plates = parts.Where(p => p.Body is not null)
            .Select(p => AnprEventParser.Parse(p.Body!, p.ContentType))
            .Where(r => r.Kind == AnprParseKind.Plate)
            .Select(r => r.Plate)
            .ToList();
        plates.Should().Equal("AAA1111", "BBB2222", "CCC3333");
    }

    [Fact]
    public async Task RandomFragmentation_NeverLosesOrSplitsAnEvent()
    {
        var segments = Enumerable.Range(0, 60).Select(i => AnprTestData.AnprEventWithPicture($"PL-{i:D4}", 300 + i * 17)).ToArray();
        var bytes = AnprTestData.Concat(segments);

        var random = new Random(1234);
        var pattern = Enumerable.Range(0, 500).Select(_ => random.Next(1, 40)).ToArray();

        var parts = await ReadAllAsync(Multipart(new ChunkedReadStream(bytes, pattern)));

        var plates = parts.Where(p => p.Body is not null).Select(PlateOf).ToList();
        plates.Should().Equal(Enumerable.Range(0, 60).Select(i => $"PL-{i:D4}"));
    }

    [Fact]
    public async Task QuotedBoundary_AndBoundaryWithSpecialCharacters_Work()
    {
        const string boundary = "MIME_boundary-123";
        var bytes = AnprTestData.Concat(
            AnprTestData.Part("application/xml", AnprTestData.AnprXml("AAA1111"), true, boundary),
            AnprTestData.Part("application/xml", AnprTestData.AnprXml("BBB2222"), false, boundary),
            AnprTestData.Utf8("--" + boundary + "--\r\n"));

        var parts = await ReadAllAsync(new MultipartAnprFramer(new ChunkedReadStream(bytes, 5), "\"" + boundary + "\"", MaxEvent, MaxPart));

        parts.Select(PlateOf).Should().Equal("AAA1111", "BBB2222");
    }

    [Fact]
    public async Task LfOnlyLineEndings_AreAccepted()
    {
        var text = "--boundary\nContent-Type: application/xml\nContent-Length: 0\n\n\n--boundary\nContent-Type: application/xml\n\n" +
                   Encoding.UTF8.GetString(AnprTestData.AnprXml("LF-1234")) + "\n--boundary--\n";

        var parts = await ReadAllAsync(Multipart(new MemoryStream(Encoding.UTF8.GetBytes(text))));

        parts.Should().HaveCount(2);
        PlateOf(parts[1]).Should().Be("LF-1234");
    }

    [Fact]
    public async Task OversizedTextPart_IsSkipped_WithoutBuffering_AndTheNextEventStillArrives()
    {
        var huge = Encoding.UTF8.GetBytes("<EventNotificationAlert><eventType>ANPR</eventType><x>" + new string('a', 200_000) + "</x></EventNotificationAlert>");
        var bytes = AnprTestData.Concat(
            AnprTestData.XmlPart(huge, withContentLength: true),
            AnprTestData.XmlPart(huge, withContentLength: false),
            AnprTestData.XmlPart(AnprTestData.AnprXml("AFTER-1")));

        var parts = await ReadAllAsync(Multipart(new ChunkedReadStream(bytes, 1000), maxEvent: 16 * 1024));

        parts.Should().HaveCount(3);
        parts[0].Oversized.Should().BeTrue();
        parts[0].Body.Should().BeNull();
        parts[1].Oversized.Should().BeTrue();
        parts[1].Body.Should().BeNull();
        PlateOf(parts[2]).Should().Be("AFTER-1");
    }

    [Fact]
    public async Task ClosingBoundary_EndsTheStream()
    {
        var bytes = AnprTestData.Concat(AnprTestData.XmlPart(AnprTestData.AnprXml("AAA1111")), AnprTestData.ClosingBoundary(), AnprTestData.Utf8("trailing junk"));

        var parts = await ReadAllAsync(Multipart(new MemoryStream(bytes)));

        parts.Should().ContainSingle();
    }

    [Fact]
    public async Task StreamEndingMidPart_ReturnsNull_WithoutThrowing()
    {
        var full = AnprTestData.XmlPart(AnprTestData.AnprXml("AAA1111"));
        var truncated = full[..(full.Length - 30)];

        var framer = Multipart(new MemoryStream(truncated));

        (await framer.ReadNextAsync(CancellationToken.None)).Should().BeNull();
    }

    [Fact]
    public async Task EmptyStream_ReturnsNull()
    {
        (await Multipart(new MemoryStream()).ReadNextAsync(CancellationToken.None)).Should().BeNull();
    }

    [Fact]
    public async Task LostFraming_IsReportedAsFramingException()
    {
        var garbage = Encoding.ASCII.GetBytes(string.Join("\r\n", Enumerable.Range(0, 50).Select(i => $"this is not a multipart stream line {i}")) + "\r\n");

        var act = async () => await Multipart(new MemoryStream(garbage)).ReadNextAsync(CancellationToken.None);

        await act.Should().ThrowAsync<AnprStreamFramingException>();
    }

    [Fact]
    public async Task EndlessLineWithoutNewline_IsReportedAsFramingException_NotBufferedForever()
    {
        var bytes = Enumerable.Repeat((byte)'x', 1_000_000).ToArray();

        var act = async () => await Multipart(new MemoryStream(bytes)).ReadNextAsync(CancellationToken.None);

        await act.Should().ThrowAsync<AnprStreamFramingException>();
    }

    [Fact]
    public async Task AbsurdContentLength_IsReportedAsFramingException()
    {
        var text = "--boundary\r\nContent-Type: image/jpeg\r\nContent-Length: 9999999999\r\n\r\n";

        var act = async () => await Multipart(new MemoryStream(Encoding.ASCII.GetBytes(text))).ReadNextAsync(CancellationToken.None);

        await act.Should().ThrowAsync<AnprStreamFramingException>();
    }

    [Fact]
    public async Task TooManyHeaders_AreRejected()
    {
        var headers = string.Concat(Enumerable.Range(0, 100).Select(i => $"X-H{i}: v\r\n"));
        var text = "--boundary\r\n" + headers + "\r\nbody\r\n--boundary--\r\n";

        var act = async () => await Multipart(new MemoryStream(Encoding.ASCII.GetBytes(text))).ReadNextAsync(CancellationToken.None);

        await act.Should().ThrowAsync<AnprStreamFramingException>();
    }

    [Fact]
    public async Task Cancellation_IsObservedWhileWaitingForData()
    {
        using var blocked = new BlockingStream();
        using var cts = new CancellationTokenSource();
        var framer = Multipart(blocked);

        var read = framer.ReadNextAsync(cts.Token).AsTask();
        cts.CancelAfter(50);

        await read.Awaiting(t => t).Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task SkippingHugePictures_UsesBoundedMemory()
    {
        // 40 events, each with a 1 MB picture: 40 MB flows through, but memory stays flat (nothing is buffered).
        // Everything the generator hands out is built once, up front, so the measurement below only sees what the
        // framer itself allocates while the 40 MB flow past.
        var xmlParts = Enumerable.Range(0, 40).Select(i => AnprTestData.XmlPart(AnprTestData.AnprXml($"BIG-{i:D3}"))).ToArray();
        var pictureWithLength = AnprTestData.JpegPart(1_000_000, withContentLength: true, seed: 1);
        var pictureWithoutLength = AnprTestData.JpegPart(1_000_000, withContentLength: false, seed: 2);
        var closing = AnprTestData.ClosingBoundary();

        IEnumerable<byte[]> Segments()
        {
            for (var i = 0; i < 40; i++)
            {
                yield return xmlParts[i];
                yield return i % 2 == 0 ? pictureWithLength : pictureWithoutLength;
            }

            // A part that is delimited by the next boundary is only complete once that boundary arrives.
            yield return closing;
        }

        var framer = Multipart(new GeneratedStream(Segments()));

        var before = GC.GetAllocatedBytesForCurrentThread();
        var plates = new List<string>();
        var binaryParts = 0;
        while (await framer.ReadNextAsync(CancellationToken.None) is { } part)
        {
            if (part.Body is not null)
                plates.Add(PlateOf(part));
            else
                binaryParts++;
        }

        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        plates.Should().HaveCount(40);
        binaryParts.Should().Be(40);
        allocated.Should().BeLessThan(8L * 1024 * 1024, "40 MB of pictures must be skipped, not loaded");
    }

    // ---- plain (non multipart) --------------------------------------------------------------------------------

    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    [InlineData(1000)]
    public async Task PlainXmlStream_IsSplitIntoDocuments(int chunk)
    {
        var bytes = AnprTestData.Concat(
            AnprTestData.AnprXml("AAA1111"),
            AnprTestData.Utf8("\r\n"),
            AnprTestData.HeartbeatXml(),
            AnprTestData.Utf8("\r\n"),
            AnprTestData.AnprXml("BBB2222"));

        var parts = await ReadAllAsync(new PlainAnprFramer(new ChunkedReadStream(bytes, chunk), "application/xml", MaxEvent));

        parts.Should().HaveCount(3);
        AnprEventParser.Parse(parts[0].Body!).Plate.Should().Be("AAA1111");
        AnprEventParser.Parse(parts[1].Body!).Kind.Should().Be(AnprParseKind.Heartbeat);
        AnprEventParser.Parse(parts[2].Body!).Plate.Should().Be("BBB2222");
    }

    [Fact]
    public async Task PlainJsonStream_IsSplitIntoLines()
    {
        var bytes = AnprTestData.Utf8(
            Encoding.UTF8.GetString(AnprTestData.AnprJson("AAA1111")) + "\n\n" + Encoding.UTF8.GetString(AnprTestData.AnprJson("BBB2222")) + "\n");

        var parts = await ReadAllAsync(new PlainAnprFramer(new ChunkedReadStream(bytes, 3), "application/json", MaxEvent));

        parts.Select(p => AnprEventParser.Parse(p.Body!, "application/json").Plate).Should().Equal("AAA1111", "BBB2222");
    }

    [Fact]
    public async Task PlainXmlStream_WithOversizedGarbage_ResynchronisesInsteadOfGrowing()
    {
        var garbage = Enumerable.Repeat((byte)'g', 300_000).ToArray();
        var bytes = AnprTestData.Concat(garbage, AnprTestData.AnprXml("OK-1234"));

        var parts = await ReadAllAsync(new PlainAnprFramer(new ChunkedReadStream(bytes, 4096), "application/xml", maxEventBytes: 16 * 1024));

        parts.Any(p => p.Oversized).Should().BeTrue();
        parts.Where(p => p.Body is not null).Select(p => AnprEventParser.Parse(p.Body!).Plate).Should().Contain("OK-1234");
    }

    private sealed class BlockingStream : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return 0;
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
