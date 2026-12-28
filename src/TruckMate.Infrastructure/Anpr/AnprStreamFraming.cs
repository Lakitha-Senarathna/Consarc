using System.Text;

namespace TruckMate.Infrastructure.Anpr;

/// <summary>The byte stream no longer follows the expected framing (lost boundary, absurd length, endless line).</summary>
public sealed class AnprStreamFramingException : IOException
{
    public AnprStreamFramingException(string message) : base(message)
    {
    }
}

/// <summary>One part of the camera event stream. <see cref="Body"/> is only set for text parts that fit the size limit.</summary>
public sealed class AnprStreamPart
{
    public string? ContentType { get; init; }
    public string? ContentDisposition { get; init; }
    public long? ContentLength { get; init; }
    public bool IsText { get; init; }
    /// <summary>XML/JSON payload or captured image bytes when image buffering is enabled; null for skipped binary parts and oversized payloads.</summary>
    public byte[]? Body { get; init; }
    /// <summary>A part was larger than the configured limit and was discarded without being buffered.</summary>
    public bool Oversized { get; init; }
    public bool IsBinarySkipped => !IsText && Body is null;
}

/// <summary>Splits the (never ending) camera response body into parts. Reads are async and fragment tolerant.</summary>
public interface IAnprStreamFramer
{
    /// <summary>Next part, or null when the stream ended cleanly (EOF or closing boundary).</summary>
    ValueTask<AnprStreamPart?> ReadNextAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Fixed-size read buffer over a <see cref="Stream"/>. Memory use is bounded by the buffer size regardless of how
/// much data flows through, and no assumption is made about how the network chunks the data.
/// </summary>
internal sealed class AnprBufferedReader
{
    private readonly Stream _stream;
    private readonly byte[] _buffer;
    private int _start;
    private int _end;

    public AnprBufferedReader(Stream stream, int bufferSize)
    {
        _stream = stream;
        _buffer = new byte[bufferSize];
    }

    public int Capacity => _buffer.Length;
    public int Buffered => _end - _start;
    public ReadOnlySpan<byte> Window => _buffer.AsSpan(_start, _end - _start);

    public void Consume(int count)
    {
        _start += count;
        if (_start == _end)
            _start = _end = 0;
    }

    /// <summary>Reads more bytes into the buffer. Returns false at end of stream. Throws if the buffer is full.</summary>
    public async ValueTask<bool> FillAsync(CancellationToken cancellationToken)
    {
        if (_start == _end)
        {
            _start = _end = 0;
        }
        else if (_end == _buffer.Length)
        {
            if (_start == 0)
                throw new AnprStreamFramingException("Stream buffer is full without a complete frame.");

            Buffer.BlockCopy(_buffer, _start, _buffer, 0, _end - _start);
            _end -= _start;
            _start = 0;
        }

        var read = await _stream.ReadAsync(_buffer.AsMemory(_end), cancellationToken).ConfigureAwait(false);
        if (read == 0)
            return false;

        _end += read;
        return true;
    }

    /// <summary>Reads one text line (CRLF or LF). Returns null at end of stream.</summary>
    public async ValueTask<string?> ReadLineAsync(int maxLineBytes, CancellationToken cancellationToken)
    {
        while (true)
        {
            if (TryTakeLine(maxLineBytes, out var line))
                return line;

            if (!await FillAsync(cancellationToken).ConfigureAwait(false))
            {
                Consume(Buffered);
                return null;
            }
        }
    }

    // Span handling lives in synchronous helpers: spans cannot be used inside async methods.
    private bool TryTakeLine(int maxLineBytes, out string? line)
    {
        var window = Window;
        var newline = window.IndexOf((byte)'\n');
        if (newline >= 0)
        {
            var length = newline;
            if (length > 0 && window[length - 1] == (byte)'\r')
                length--;

            line = Encoding.Latin1.GetString(window[..length]);
            Consume(newline + 1);
            return true;
        }

        if (window.Length >= maxLineBytes)
            throw new AnprStreamFramingException("Stream line exceeds the allowed length.");

        line = null;
        return false;
    }

    /// <summary>
    /// Copies exactly <paramref name="count"/> bytes to <paramref name="sink"/> (null discards them). Returns false if the
    /// stream ends first.
    /// </summary>
    public async ValueTask<bool> CopyExactAsync(long count, AnprBoundedSink? sink, CancellationToken cancellationToken)
    {
        var remaining = count;
        while (remaining > 0)
        {
            if (Buffered == 0 && !await FillAsync(cancellationToken).ConfigureAwait(false))
                return false;

            remaining -= CopySome(remaining, sink);
        }

        return true;
    }

    private int CopySome(long remaining, AnprBoundedSink? sink)
    {
        var take = (int)Math.Min(Buffered, remaining);
        sink?.Write(Window[..take]);
        Consume(take);
        return take;
    }

    /// <summary>
    /// Copies bytes up to (not including) the next <paramref name="delimiter"/> to <paramref name="sink"/> (null discards).
    /// The delimiter stays in the buffer. A CR directly in front of the delimiter belongs to the delimiter. Returns false if
    /// the stream ends before the delimiter is found.
    /// </summary>
    public async ValueTask<bool> CopyUntilDelimiterAsync(
        byte[] delimiter,
        AnprBoundedSink? sink,
        CancellationToken cancellationToken)
    {
        while (true)
        {
            if (TryCopyUntil(delimiter, sink))
                return true;

            if (!await FillAsync(cancellationToken).ConfigureAwait(false))
            {
                FlushAll(sink);
                return false;
            }
        }
    }

    private bool TryCopyUntil(byte[] delimiter, AnprBoundedSink? sink)
    {
        var window = Window;
        var searchFrom = 0;

        while (searchFrom < window.Length)
        {
            var relative = window[searchFrom..].IndexOf(delimiter);
            if (relative < 0)
                break;

            var index = searchFrom + relative;
            var after = index + delimiter.Length;

            if (window.Length < after + 1)
            {
                // The match touches the end of the buffer, so the byte after it is not known yet. Keep the match (and the
                // CR in front of it) and wait for more data before deciding.
                var keepFrom = Math.Max(0, index - 1);
                if (keepFrom > 0)
                {
                    sink?.Write(window[..keepFrom]);
                    Consume(keepFrom);
                }

                return false;
            }

            // A real boundary line ends right after the delimiter (CRLF, LF, trailing blanks, or "--" for the closing
            // boundary). "--boundaryX" inside a body is not a boundary.
            if (window[after] is (byte)'\r' or (byte)'\n' or (byte)'-' or (byte)' ' or (byte)'\t')
            {
                var end = index > 0 && window[index - 1] == (byte)'\r' ? index - 1 : index;
                sink?.Write(window[..end]);
                Consume(index);
                return true;
            }

            searchFrom = index + 1;
        }

        // Keep a tail long enough to hold a delimiter split across reads (plus the CR in front of it and the byte after).
        var keep = Math.Min(window.Length, delimiter.Length + 1);
        var flush = window.Length - keep;
        if (flush > 0)
        {
            sink?.Write(window[..flush]);
            Consume(flush);
        }

        return false;
    }

    private void FlushAll(AnprBoundedSink? sink)
    {
        sink?.Write(Window);
        Consume(Buffered);
    }

    /// <summary>
    /// If the buffer holds <paramref name="marker"/>, removes everything up to and including it and returns that data.
    /// </summary>
    public bool TryTakeThrough(byte[] marker, out byte[]? data)
    {
        var window = Window;
        var index = window.IndexOf(marker);
        if (index < 0)
        {
            data = null;
            return false;
        }

        var length = index + marker.Length;
        data = window[..length].ToArray();
        Consume(length);
        return true;
    }

    /// <summary>Drops all buffered data except the last <paramref name="keepTail"/> bytes.</summary>
    public void DiscardAllButTail(int keepTail)
    {
        var drop = Buffered - Math.Min(Buffered, keepTail);
        if (drop > 0)
            Consume(drop);
    }
}

/// <summary>Collects at most <c>limit</c> bytes; beyond that it drops everything and remembers it overflowed.</summary>
internal sealed class AnprBoundedSink
{
    private readonly MemoryStream _stream = new();
    private readonly int _limit;

    public AnprBoundedSink(int limit)
    {
        _limit = limit;
    }

    public bool Overflowed { get; private set; }

    public void Write(ReadOnlySpan<byte> data)
    {
        if (Overflowed || data.IsEmpty)
            return;

        if (_stream.Length + data.Length > _limit)
        {
            Overflowed = true;
            _stream.SetLength(0);
            _stream.Capacity = 0;
            return;
        }

        _stream.Write(data);
    }

    public byte[]? ToArray() => Overflowed ? null : _stream.ToArray();
}

/// <summary>
/// Frames a <c>multipart/mixed</c> event stream:
/// <code>--boundary CRLF headers CRLF CRLF body CRLF --boundary ...</code>
/// Bodies are delimited by <c>Content-Length</c> when present, otherwise by scanning for the next boundary. Binary parts
/// (JPEG snapshots) are skipped as they stream past without ever being buffered.
/// </summary>
public sealed class MultipartAnprFramer : IAnprStreamFramer
{
    private const int MaxLineBytes = 4096;
    private const int MaxHeaderCount = 32;
    private const int MaxJunkLines = 8;
    private const int MaxBoundaryLength = 200;

    private readonly AnprBufferedReader _reader;
    private readonly string _boundaryLine;
    private readonly byte[] _delimiter;
    private readonly int _maxEventBytes;
    private readonly long _maxPartBytes;
    private readonly int _maxBinaryBytes;

    public MultipartAnprFramer(Stream stream, string boundary, int maxEventBytes, long maxPartBytes, int maxBinaryBytes = 0)
    {
        ArgumentNullException.ThrowIfNull(stream);

        boundary = boundary?.Trim().Trim('"') ?? string.Empty;
        if (boundary.Length == 0 || boundary.Length > MaxBoundaryLength)
            throw new ArgumentException("A multipart boundary of 1 to 200 characters is required.", nameof(boundary));

        _boundaryLine = "--" + boundary;
        _delimiter = Encoding.ASCII.GetBytes("\n--" + boundary);
        _maxEventBytes = maxEventBytes;
        _maxPartBytes = maxPartBytes;
        _maxBinaryBytes = Math.Max(0, maxBinaryBytes);
        _reader = new AnprBufferedReader(stream, bufferSize: 16 * 1024);
    }

    public async ValueTask<AnprStreamPart?> ReadNextAsync(CancellationToken cancellationToken)
    {
        if (!await SeekBoundaryAsync(cancellationToken).ConfigureAwait(false))
            return null;

        string? contentType = null;
        string? contentDisposition = null;
        long? contentLength = null;
        var headerCount = 0;

        while (true)
        {
            var header = await _reader.ReadLineAsync(MaxLineBytes, cancellationToken).ConfigureAwait(false);
            if (header is null)
                return null;

            if (header.Length == 0)
                break;

            if (++headerCount > MaxHeaderCount)
                throw new AnprStreamFramingException("Too many part headers.");

            var colon = header.IndexOf(':');
            if (colon <= 0)
                continue;

            var name = header[..colon].Trim();
            var value = header[(colon + 1)..].Trim();

            if (name.Equals("Content-Type", StringComparison.OrdinalIgnoreCase))
                contentType = value;
            else if (name.Equals("Content-Disposition", StringComparison.OrdinalIgnoreCase))
                contentDisposition = value;
            else if (name.Equals("Content-Length", StringComparison.OrdinalIgnoreCase)
                     && long.TryParse(value, out var length) && length >= 0)
                contentLength = length;
        }

        var isText = IsTextual(contentType);

        if (contentLength.HasValue)
            return await ReadSizedBodyAsync(contentType, contentDisposition, contentLength.Value, isText, cancellationToken).ConfigureAwait(false);

        return await ReadDelimitedBodyAsync(contentType, contentDisposition, isText, cancellationToken).ConfigureAwait(false);
    }

    private async ValueTask<bool> SeekBoundaryAsync(CancellationToken cancellationToken)
    {
        var junk = 0;
        while (true)
        {
            var line = await _reader.ReadLineAsync(MaxLineBytes, cancellationToken).ConfigureAwait(false);
            if (line is null)
                return false;

            if (line.StartsWith(_boundaryLine, StringComparison.Ordinal))
            {
                var rest = line[_boundaryLine.Length..].Trim();
                if (rest.StartsWith("--", StringComparison.Ordinal))
                    return false; // closing boundary

                if (rest.Length == 0)
                    return true;
            }

            // Blank lines between parts are normal; anything else here means the framing slipped.
            if (++junk > MaxJunkLines)
                throw new AnprStreamFramingException("Multipart boundary not found where expected.");
        }
    }

    private async ValueTask<AnprStreamPart?> ReadSizedBodyAsync(
        string? contentType,
        string? contentDisposition,
        long length,
        bool isText,
        CancellationToken cancellationToken)
    {
        if (length > _maxPartBytes)
            throw new AnprStreamFramingException("Part length exceeds the allowed maximum.");

        var captureImage = !isText && _maxBinaryBytes > 0 && IsImage(contentType);
        var limit = isText ? _maxEventBytes : _maxBinaryBytes;
        var store = (isText || captureImage) && length <= limit;
        var sink = store ? new AnprBoundedSink(limit) : null;

        if (!await _reader.CopyExactAsync(length, sink, cancellationToken).ConfigureAwait(false))
            return null;

        return new AnprStreamPart
        {
            ContentType = contentType,
            ContentDisposition = contentDisposition,
            ContentLength = length,
            IsText = isText,
            Body = sink?.ToArray(),
            Oversized = (isText || captureImage) && !store
        };
    }

    private async ValueTask<AnprStreamPart?> ReadDelimitedBodyAsync(
        string? contentType,
        string? contentDisposition,
        bool isText,
        CancellationToken cancellationToken)
    {
        var captureImage = !isText && _maxBinaryBytes > 0 && IsImage(contentType);
        var limit = isText ? _maxEventBytes : _maxBinaryBytes;
        var sink = (isText || captureImage) ? new AnprBoundedSink(limit) : null;

        if (!await _reader.CopyUntilDelimiterAsync(_delimiter, sink, cancellationToken).ConfigureAwait(false))
            return null;

        return new AnprStreamPart
        {
            ContentType = contentType,
            ContentDisposition = contentDisposition,
            IsText = isText,
            Body = sink?.ToArray(),
            Oversized = sink?.Overflowed ?? false
        };
    }

    internal static bool IsImage(string? contentType) =>
        !string.IsNullOrWhiteSpace(contentType)
        && contentType.TrimStart().StartsWith("image/", StringComparison.OrdinalIgnoreCase);

    internal static bool IsTextual(string? contentType)
    {
        if (string.IsNullOrWhiteSpace(contentType))
            return true;

        return contentType.Contains("xml", StringComparison.OrdinalIgnoreCase)
            || contentType.Contains("json", StringComparison.OrdinalIgnoreCase)
            || contentType.StartsWith("text/", StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>
/// Frames a non-multipart event stream, which some firmware produces: back-to-back XML documents (split on the closing
/// <c>EventNotificationAlert</c> tag) or line-delimited JSON.
/// </summary>
public sealed class PlainAnprFramer : IAnprStreamFramer
{
    private static readonly byte[] XmlEndTag = Encoding.ASCII.GetBytes("</EventNotificationAlert>");

    private readonly AnprBufferedReader _reader;
    private readonly bool _jsonLines;
    private readonly string? _contentType;

    public PlainAnprFramer(Stream stream, string? contentType, int maxEventBytes)
    {
        ArgumentNullException.ThrowIfNull(stream);

        _contentType = contentType;
        _jsonLines = contentType?.Contains("json", StringComparison.OrdinalIgnoreCase) == true;
        _reader = new AnprBufferedReader(stream, maxEventBytes + 4096);
    }

    public ValueTask<AnprStreamPart?> ReadNextAsync(CancellationToken cancellationToken) =>
        _jsonLines ? ReadJsonLineAsync(cancellationToken) : ReadXmlDocumentAsync(cancellationToken);

    private async ValueTask<AnprStreamPart?> ReadJsonLineAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            string? line;
            try
            {
                line = await _reader.ReadLineAsync(_reader.Capacity - 1, cancellationToken).ConfigureAwait(false);
            }
            catch (AnprStreamFramingException)
            {
                // A single line larger than the buffer cannot be an event of ours: drop what is buffered and resync.
                _reader.Consume(_reader.Buffered);
                return new AnprStreamPart { ContentType = _contentType, IsText = true, Oversized = true };
            }

            if (line is null)
                return null;

            if (line.Trim().Length == 0)
                continue;

            return new AnprStreamPart
            {
                ContentType = _contentType,
                IsText = true,
                Body = Encoding.UTF8.GetBytes(line)
            };
        }
    }

    /// <summary>
    /// Drops anything in front of the XML document (separators, or leftovers after a resynchronisation): the document
    /// starts at its XML declaration, or else at the first element.
    /// </summary>
    private static byte[] TrimToDocumentStart(byte[] data)
    {
        var span = data.AsSpan();
        var start = span.IndexOf("<?xml"u8);
        if (start < 0)
            start = span.IndexOf((byte)'<');

        return start <= 0 ? data : data[start..];
    }

    private async ValueTask<AnprStreamPart?> ReadXmlDocumentAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            if (_reader.TryTakeThrough(XmlEndTag, out var body))
                return new AnprStreamPart { ContentType = _contentType, IsText = true, Body = TrimToDocumentStart(body!) };

            if (_reader.Buffered >= _reader.Capacity - 1)
            {
                // No end tag within the maximum event size: discard and resynchronise, keeping a possible partial tag.
                _reader.DiscardAllButTail(XmlEndTag.Length);
                return new AnprStreamPart { ContentType = _contentType, IsText = true, Oversized = true };
            }

            if (!await _reader.FillAsync(cancellationToken).ConfigureAwait(false))
                return null;
        }
    }
}
