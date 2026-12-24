using System.IO;
using System.Text;

namespace TruckMate.Infrastructure.Tests.Anpr;

/// <summary>Builders for Hikvision-style ISAPI alert stream payloads.</summary>
internal static class AnprTestData
{
    public const string Boundary = "boundary";

    public static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text);

    /// <summary>ANPR event as sent by Hikvision firmware; namespaced by default.</summary>
    public static byte[] AnprXml(
        string? plate,
        bool withNamespace = true,
        string eventType = "ANPR",
        string eventState = "active",
        int? confidence = 95,
        bool includeAnprElement = true)
    {
        var ns = withNamespace ? " xmlns=\"http://www.hikvision.com/ver20/XMLSchema\" version=\"2.0\"" : string.Empty;
        var anpr = includeAnprElement
            ? "<ANPR>" +
              (plate is null ? string.Empty : $"<licensePlate>{plate}</licensePlate>") +
              (confidence is null ? string.Empty : $"<confidenceLevel>{confidence}</confidenceLevel>") +
              "<vehicleType>vehicle</vehicleType></ANPR>"
            : string.Empty;

        return Utf8(
            "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\r\n" +
            $"<EventNotificationAlert{ns}>" +
            "<ipAddress>192.168.1.100</ipAddress><channelID>1</channelID>" +
            "<dateTime>2026-11-17T10:15:30+05:30</dateTime>" +
            $"<eventType>{eventType}</eventType><eventState>{eventState}</eventState>" +
            "<eventDescription>ANPR</eventDescription>" +
            anpr +
            "</EventNotificationAlert>");
    }

    public static byte[] HeartbeatXml() => Utf8(
        "<?xml version=\"1.0\" encoding=\"UTF-8\"?>" +
        "<EventNotificationAlert version=\"2.0\" xmlns=\"http://www.hikvision.com/ver20/XMLSchema\">" +
        "<ipAddress>192.168.1.100</ipAddress><channelID>1</channelID>" +
        "<dateTime>2026-11-17T10:15:40+05:30</dateTime>" +
        "<eventType>videoloss</eventType><eventState>inactive</eventState>" +
        "<eventDescription>videoloss alarm</eventDescription></EventNotificationAlert>");

    public static byte[] AnprJson(string plate, int confidence = 90) => Utf8(
        "{\"ipAddress\":\"192.168.1.100\",\"eventType\":\"ANPR\",\"eventState\":\"active\"," +
        $"\"ANPR\":{{\"licensePlate\":\"{plate}\",\"confidenceLevel\":{confidence}}}}}");

    /// <summary>One multipart part: boundary line, headers, blank line, body, trailing CRLF.</summary>
    public static byte[] Part(string contentType, byte[] body, bool withContentLength = true, string boundary = Boundary, string extraHeaders = "")
    {
        var header = $"--{boundary}\r\nContent-Type: {contentType}\r\n" +
                     (withContentLength ? $"Content-Length: {body.Length}\r\n" : string.Empty) +
                     extraHeaders +
                     "\r\n";

        return Concat(Utf8(header), body, Utf8("\r\n"));
    }

    public static byte[] XmlPart(byte[] xml, bool withContentLength = true) =>
        Part("application/xml; charset=\"UTF-8\"", xml, withContentLength);

    public static byte[] JsonPart(byte[] json, bool withContentLength = true) =>
        Part("application/json", json, withContentLength);

    /// <summary>A JPEG-looking binary part. The payload deliberately contains boundary-like text.</summary>
    public static byte[] JpegPart(int size, bool withContentLength = true, int seed = 7)
    {
        var body = new byte[size];
        new Random(seed).NextBytes(body);
        if (size > 64)
        {
            body[0] = 0xFF;
            body[1] = 0xD8;
            // Text that looks like a boundary but sits inside the image: a Content-Length framer must not be fooled.
            var trap = Utf8("\r\n--boundaryX trap\r\n");
            Array.Copy(trap, 0, body, 20, trap.Length);
        }

        return Part("image/jpeg", body, withContentLength, extraHeaders: "Content-Disposition: form-data; name=\"licensePlatePicture.jpg\"; filename=\"licensePlatePicture.jpg\"\r\n");
    }

    /// <summary>Typical camera event: the XML alert followed by the plate picture.</summary>
    public static byte[] AnprEventWithPicture(string plate, int imageBytes = 4096) =>
        Concat(XmlPart(AnprXml(plate)), JpegPart(imageBytes));

    public static byte[] ClosingBoundary() => Utf8($"--{Boundary}--\r\n");

    public static byte[] Concat(params byte[][] parts)
    {
        var result = new byte[parts.Sum(p => p.Length)];
        var offset = 0;
        foreach (var part in parts)
        {
            Buffer.BlockCopy(part, 0, result, offset, part.Length);
            offset += part.Length;
        }

        return result;
    }
}

/// <summary>Delivers an underlying buffer in tiny reads, like a slow or fragmenting network.</summary>
internal sealed class ChunkedReadStream : Stream
{
    private readonly byte[] _data;
    private readonly int[] _chunkPattern;
    private int _position;
    private int _patternIndex;

    public ChunkedReadStream(byte[] data, params int[] chunkPattern)
    {
        _data = data;
        _chunkPattern = chunkPattern.Length == 0 ? new[] { 1 } : chunkPattern;
    }

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => _position; set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer)
    {
        if (_position >= _data.Length)
            return 0;

        var chunk = _chunkPattern[_patternIndex++ % _chunkPattern.Length];
        var take = Math.Min(Math.Min(chunk, buffer.Length), _data.Length - _position);
        _data.AsSpan(_position, take).CopyTo(buffer);
        _position += take;
        return take;
    }

    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
        new(Read(buffer.Span));

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}

/// <summary>Generates a long stream (many events and big images) without holding it in memory.</summary>
internal sealed class GeneratedStream : Stream
{
    private readonly IEnumerator<byte[]> _segments;
    private byte[] _current = Array.Empty<byte>();
    private int _offset;

    public GeneratedStream(IEnumerable<byte[]> segments)
    {
        _segments = segments.GetEnumerator();
    }

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer)
    {
        while (_offset >= _current.Length)
        {
            if (!_segments.MoveNext())
                return 0;

            _current = _segments.Current;
            _offset = 0;
        }

        var take = Math.Min(buffer.Length, _current.Length - _offset);
        _current.AsSpan(_offset, take).CopyTo(buffer);
        _offset += take;
        return take;
    }

    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
        new(Read(buffer.Span));

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
